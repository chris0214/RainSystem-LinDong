#if UNITY_EDITOR
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Live Edit-Mode SceneView preview & compact collapsible quick-control HUD for VRCSnowSystem v1.5.3.
    /// Keeps overhead roof-occlusion depth snapshots (including NoSnowBlocker air-walls!),
    /// _UdonVRCSnow_* uniforms, and Coverage/Thickness controls synced live in Scene View
    /// using HideFlags.HideAndDontSave transient camera objects (NEVER dirties scene or prefab files!).
    /// Automatically yields to VRCSnowWeatherController in Play Mode.
    /// </summary>
    [InitializeOnLoad]
    public static class VRCSnowSceneViewPreview
    {
        private const string PrefKeyEnabled = "VRCSnow_SceneViewLivePreview";
        private const string PrefKeyHudVisible = "VRCSnow_SceneViewQuickHud";
        private const string PrefKeyHudExpanded = "VRCSnow_SceneViewHudExpanded";
        private const string PrefKeyShowBlockers = "VRCSnow_SceneViewShowBlockers";

        private static double _nextOccTime;
        private static bool _forceDirty = true;
        private static Camera _hiddenPreviewCam;
        private static Shader _occDepthOnlyShader;
        private static Texture3D _fallbackBlack3D;
        private static Vector3 _lastCamOrigin = new Vector3(-99999f, -99999f, -99999f);
        private static float _lastCamOrtho = -1f;
        private static float _lastCamNear = -1f;
        private static float _lastCamFar = -1f;
        private static int _lastCamMask = -1;
        private static bool _hasSnapshot;
        private static VRCSnowWeatherController _cachedController;
        private static bool _controllerLookupDirty = true;
        private static float _lastAppliedEditDeepDepth = -1f;
        private static int _lastAppliedEditWalkMode = -1;

        // Live WYSIWYG refresh tracking for selected NoSnowBlocker air-walls (cached on selection change!)
        private static int _cachedSelGOId;
        private static Renderer _cachedSelBlockerRenderer;
        private static int _lastSelBlockerId;
        private static Matrix4x4 _lastSelBlockerMatrix;
        private static bool _lastSelBlockerActive;

        public static bool LivePreviewEnabled
        {
            get => EditorPrefs.GetBool(PrefKeyEnabled, true);
            set
            {
                if (value == LivePreviewEnabled) return;
                EditorPrefs.SetBool(PrefKeyEnabled, value);
                _forceDirty = true;
                _lastAppliedEditDeepDepth = -1f;
                SceneView.RepaintAll();
            }
        }

        public static bool QuickHudVisible
        {
            get => EditorPrefs.GetBool(PrefKeyHudVisible, true);
            set
            {
                if (value == QuickHudVisible) return;
                EditorPrefs.SetBool(PrefKeyHudVisible, value);
                SceneView.RepaintAll();
            }
        }

        public static bool ShowBlockersInEditor
        {
            get => EditorPrefs.GetBool(PrefKeyShowBlockers, true);
            set
            {
                if (value == ShowBlockersInEditor) return;
                EditorPrefs.SetBool(PrefKeyShowBlockers, value);
                SceneView.RepaintAll();
            }
        }

        public static VRCSnowWeatherController GetCachedController()
        {
            if (_controllerLookupDirty || _cachedController == null)
            {
                _cachedController = UnityEngine.Object.FindObjectOfType<VRCSnowWeatherController>();
                _controllerLookupDirty = false;
            }
            return _cachedController;
        }

        private static void OnHierarchyChanged()
        {
            _controllerLookupDirty = true;
            _lastAppliedEditDeepDepth = -1f;
        }

        private static bool HudExpanded
        {
            get => EditorPrefs.GetBool(PrefKeyHudExpanded, true);
            set { EditorPrefs.SetBool(PrefKeyHudExpanded, value); }
        }

        static VRCSnowSceneViewPreview()
        {
            if (Application.isBatchMode) return;

            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            Undo.undoRedoPerformed += OnUndoRedo;
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            Camera.onPreCull -= OnCameraPreCull;
            Camera.onPreCull += OnCameraPreCull;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= CleanupAll;
            AssemblyReloadEvents.beforeAssemblyReload += CleanupAll;
        }

        private static void OnUndoRedo()
        {
            _controllerLookupDirty = true;
            _cachedSelGOId = 0;
            _cachedSelBlockerRenderer = null;
            MarkDirty();
            SceneView.RepaintAll();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                EnsureSafeVRCLVFallbackTexture();
                CleanupHiddenCam();
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                // Force clean RT handle re-validation after Unity re-imports RenderTexture assets on Play exit (DX12 safe!)
                _hasSnapshot = false;
                _forceDirty = true;
                _nextOccTime = EditorApplication.timeSinceStartup + 0.15;
            }
        }

        private static void OnCameraPreCull(Camera cam)
        {
            if (cam == null) return;
            // Show translucent NoSnowBlocker air-walls ONLY in Unity Edit-Mode SceneView (100% hidden in GameView, Play Mode & VRChat!)
            bool show = !Application.isBatchMode
                && !EditorApplication.isPlayingOrWillChangePlaymode
                && ShowBlockersInEditor
                && cam.cameraType == CameraType.SceneView;
            Shader.SetGlobalFloat("_UdonVRCSnow_ShowBlockersInEditor", show ? 1.0f : 0.0f);
        }

        [MenuItem("Tools/VRCSnow/视口预览/显示防雪空气墙", false, 23)]
        public static void ToggleShowBlockersMenu()
        {
            ShowBlockersInEditor = !ShowBlockersInEditor;
        }

        [MenuItem("Tools/VRCSnow/视口预览/显示防雪空气墙", true, 23)]
        private static bool ToggleShowBlockersMenuValidate()
        {
            Menu.SetChecked("Tools/VRCSnow/视口预览/显示防雪空气墙", ShowBlockersInEditor);
            return true;
        }

        public static void MarkDirty()
        {
            _forceDirty = true;
            _nextOccTime = 0.0;
        }

        private static void CleanupAll()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            Camera.onPreCull -= OnCameraPreCull;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            Shader.SetGlobalFloat("_UdonVRCSnow_ShowBlockersInEditor", 0.0f);
            CleanupHiddenCam();
            if (_fallbackBlack3D != null)
            {
                UnityEngine.Object.DestroyImmediate(_fallbackBlack3D);
                _fallbackBlack3D = null;
            }
        }

        private static void EnsureSafeVRCLVFallbackTexture()
        {
            // Prevent D3D12 unbound Texture3D descriptor hazards when VRC Light Volumes is not installed.
            // Never overrides a real VRCLV atlas if _UdonLightVolumeEnabled > 0.5 or texture is already bound!
            if (Shader.GetGlobalFloat("_UdonLightVolumeEnabled") > 0.5f) return;
            if (Shader.GetGlobalTexture("_UdonLightVolume") != null) return;
            if (_fallbackBlack3D == null)
            {
                _fallbackBlack3D = new Texture3D(1, 1, 1, TextureFormat.RGBA32, false)
                {
                    name = "__VRCSnow_FallbackBlack3D",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point
                };
                _fallbackBlack3D.SetPixels32(new[] { new Color32(0, 0, 0, 0) });
                _fallbackBlack3D.Apply(false, true);
            }
            Shader.SetGlobalTexture("_UdonLightVolume", _fallbackBlack3D);
        }

        private static Renderer FindNoSnowBlockerRenderer(GameObject go)
        {
            Renderer direct = go.GetComponent<Renderer>();
            if (direct != null && direct.sharedMaterial != null && direct.sharedMaterial.shader != null
                && direct.sharedMaterial.shader.name == "VRCSnow/Utility/NoSnowBlocker")
            {
                return direct;
            }
            Renderer[] children = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Renderer r = children[i];
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.shader != null
                    && r.sharedMaterial.shader.name == "VRCSnow/Utility/NoSnowBlocker")
                {
                    return r;
                }
            }
            return null;
        }

        private static void OnEditorUpdate()
        {
            if (Application.isBatchMode || EditorApplication.isCompiling) return;

            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EnsureSafeVRCLVFallbackTexture();
                CleanupHiddenCam();
                return;
            }

            if (!LivePreviewEnabled)
            {
                Shader.SetGlobalVector("_UdonVRCSnow_Params", Vector4.zero);
                Shader.SetGlobalVector("_UdonVRCSnow_Cover", Vector4.zero);
                if (_lastAppliedEditDeepDepth > 0.001f || _lastAppliedEditDeepDepth < 0f)
                {
                    VRCSnowWeatherController inactiveCtrl = GetCachedController();
                    if (inactiveCtrl != null)
                    {
                        ApplyEditModeDeepSnowVisuals(inactiveCtrl, 0f);
                    }
                    _lastAppliedEditDeepDepth = 0f;
                    _lastAppliedEditWalkMode = -1;
                }
                return;
            }

            VRCSnowWeatherController ctrl = GetCachedController();
            if (ctrl == null || !ctrl.gameObject.activeInHierarchy)
            {
                return;
            }

            // Live WYSIWYG refresh when user drags/scales/rotates a NoSnowBlocker (selection lookup cached!)
            GameObject activeGO = Selection.activeGameObject;
            int activeId = activeGO != null ? activeGO.GetInstanceID() : 0;
            if (activeId != _cachedSelGOId)
            {
                _cachedSelGOId = activeId;
                _cachedSelBlockerRenderer = activeGO != null ? FindNoSnowBlockerRenderer(activeGO) : null;
            }
            if (activeGO != null && _cachedSelBlockerRenderer != null)
            {
                Matrix4x4 mat = activeGO.transform.localToWorldMatrix;
                bool act = activeGO.activeInHierarchy && _cachedSelBlockerRenderer.enabled;
                if (activeId != _lastSelBlockerId || mat != _lastSelBlockerMatrix || act != _lastSelBlockerActive)
                {
                    _lastSelBlockerId = activeId;
                    _lastSelBlockerMatrix = mat;
                    _lastSelBlockerActive = act;
                    _forceDirty = true;
                }
            }

            ResolvePreviewOcclusionRefs(ctrl, out Camera srcOccCam, out RenderTexture occRT);

            double now = EditorApplication.timeSinceStartup;
            if (ctrl.useOverheadOcclusion && occRT != null && (_forceDirty || now >= _nextOccTime))
            {
                _nextOccTime = now + 0.25;
                Vector3 focusPos = ctrl.lockOcclusionToWorldCenter ? ctrl.worldOcclusionCenter : ctrl.transform.position;
                if (!ctrl.lockOcclusionToWorldCenter)
                {
                    SceneView sv = SceneView.lastActiveSceneView;
                    if (sv != null && sv.camera != null)
                    {
                        if (sv.orthographic)
                        {
                            focusPos = sv.pivot;
                        }
                        else
                        {
                            Vector3 camPos = sv.camera.transform.position;
                            Vector3 camFwd = sv.camera.transform.forward;
                            float maxReach = Mathf.Max(8f, ctrl.occlusionOrthoSize * 0.72f);
                            int solidMask = ~((1 << 1) | (1 << 4) | (1 << 5) | (1 << 13) | (1 << 14));
                            if (Physics.Raycast(camPos, camFwd, out RaycastHit hit, 160f, solidMask, QueryTriggerInteraction.Ignore))
                            {
                                Vector3 anchor = Vector3.MoveTowards(camPos, hit.point, Mathf.Min(hit.distance, maxReach));
                                focusPos = new Vector3(anchor.x, hit.point.y, anchor.z);
                            }
                            else
                            {
                                Vector3 anchor = Vector3.MoveTowards(camPos, sv.pivot, Mathf.Min(Vector3.Distance(camPos, sv.pivot), maxReach));
                                focusPos = new Vector3(anchor.x, Mathf.Min(camPos.y, sv.pivot.y), anchor.z);
                            }
                        }
                    }
                    else if (ctrl.editorFallbackTarget != null)
                    {
                        focusPos = ctrl.editorFallbackTarget.position;
                    }
                }
                CaptureEditModeOcclusion(ctrl, srcOccCam, occRT, focusPos);
            }

            PushEditModeUniforms(ctrl, srcOccCam, occRT);
            _forceDirty = false;
        }

        private static void ResolvePreviewOcclusionRefs(VRCSnowWeatherController ctrl, out Camera srcCam, out RenderTexture occRT)
        {
            srcCam = ctrl.occlusionDepthCamera;
            if (srcCam == null)
            {
                Transform camT = ctrl.transform.Find("OverheadOcclusionCamera");
                if (camT != null) srcCam = camT.GetComponent<Camera>();
                if (srcCam == null) srcCam = ctrl.GetComponentInChildren<Camera>(true);
            }
            occRT = ctrl.occlusionDepthTexture;
            if (occRT == null && srcCam != null) occRT = srcCam.targetTexture;
            if (occRT == null) occRT = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_HeightDepth.renderTexture");
        }

        private static void CaptureEditModeOcclusion(VRCSnowWeatherController ctrl, Camera srcOccCam, RenderTexture occRT, Vector3 focusPos)
        {
            if (occRT == null || occRT.width <= 0 || occRT.height <= 0) return;
            if (!occRT.IsCreated()) occRT.Create();

            if (_hiddenPreviewCam == null)
            {
                GameObject go = new GameObject("__VRCSnow_HiddenPreviewOccCam");
                go.hideFlags = HideFlags.HideAndDontSave;
                _hiddenPreviewCam = go.AddComponent<Camera>();
                _hiddenPreviewCam.enabled = false;
                _hiddenPreviewCam.orthographic = true;
                _hiddenPreviewCam.clearFlags = CameraClearFlags.Depth;
                _hiddenPreviewCam.stereoTargetEye = StereoTargetEyeMask.None;
                _hiddenPreviewCam.allowHDR = false;
                _hiddenPreviewCam.allowMSAA = false;
                _hiddenPreviewCam.useOcclusionCulling = false;
                _hiddenPreviewCam.depth = -100f;
                _hiddenPreviewCam.aspect = 1.0f;
            }

            int res = (occRT.width > 0) ? occRT.width : Mathf.Max(64, ctrl.occlusionResolution);
            float ortho = Mathf.Max(4f, ctrl.occlusionOrthoSize);
            float diam = ortho * 2f;
            float texel = diam / res;

            float sx = Mathf.Round(focusPos.x / texel) * texel;
            float sz = Mathf.Round(focusPos.z / texel) * texel;
            float sy = ctrl.lockOcclusionToWorldCenter
                ? (ctrl.worldOcclusionCenter.y + ctrl.occlusionCameraHeight)
                : (Mathf.Round(focusPos.y * 0.5f) * 2.0f + ctrl.occlusionCameraHeight);
            Vector3 origin = new Vector3(sx, sy, sz);

            float nearP = (srcOccCam != null) ? srcOccCam.nearClipPlane : 0.5f;
            float farP = Mathf.Max(200f, Mathf.Max((srcOccCam != null ? srcOccCam.farClipPlane : 200f), Mathf.Max(4f, ctrl.occlusionCameraHeight) + 120f));
            int baseMask = (srcOccCam != null)
                ? (srcOccCam.cullingMask | (1 << 2))
                : ~VRCSnowQuickSetupDrawer.ExcludedOcclusionLayers;
            int effMask = baseMask & ~VRCSnowQuickSetupDrawer.ExcludedOcclusionLayers;

            bool camParamsMatch = Mathf.Abs(ortho - _lastCamOrtho) < 0.01f
                               && Mathf.Abs(nearP - _lastCamNear) < 0.001f
                               && Mathf.Abs(farP - _lastCamFar) < 0.1f
                               && effMask == _lastCamMask;
            if (!_forceDirty && _hasSnapshot && camParamsMatch && (origin - _lastCamOrigin).sqrMagnitude < 0.01f)
            {
                return;
            }

            // CRITICAL (VRCRain v1.4.0 pattern): Push _UdonVRCSnow_OccOrigin BEFORE _hiddenPreviewCam.Render()
            // so VRCSnow_NoSnowBlocker's OverheadSnowOcclusionDepthWrite pass matches _WorldSpaceCameraPos!
            Shader.SetGlobalVector("_UdonVRCSnow_OccOrigin", new Vector4(sx, sy, sz, 1.0f / diam));
            Shader.SetGlobalVector("_UdonVRCSnow_OccRange", new Vector4(nearP, farP, Mathf.Max(0f, ctrl.occlusionSurfaceBias), Mathf.Max(0.01f, ctrl.occlusionVerticalSoftness)));

            _hiddenPreviewCam.orthographicSize = ortho;
            _hiddenPreviewCam.nearClipPlane = nearP;
            _hiddenPreviewCam.farClipPlane = farP;
            _hiddenPreviewCam.cullingMask = effMask;
            _hiddenPreviewCam.targetTexture = occRT;
            _hiddenPreviewCam.transform.position = origin;
            _hiddenPreviewCam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            // Render strictly with Hidden/VRCSnow/OccDepthOnly so GrabPass water/glass shaders
            // NEVER trigger 'RenderTexture.Create failed' or DX12 Device Removed (80070057 / 0x887A0001)!
            if (_occDepthOnlyShader == null)
            {
                _occDepthOnlyShader = Shader.Find("Hidden/VRCSnow/OccDepthOnly");
            }
            if (_occDepthOnlyShader != null)
            {
                _hiddenPreviewCam.RenderWithShader(_occDepthOnlyShader, "RenderType");
            }
            else
            {
                _hiddenPreviewCam.Render();
            }
            _hiddenPreviewCam.targetTexture = null;

            _lastCamOrigin = origin;
            _lastCamOrtho = ortho;
            _lastCamNear = nearP;
            _lastCamFar = farP;
            _lastCamMask = effMask;
            _hasSnapshot = true;
            SceneView.RepaintAll();
        }

        private static void PushEditModeUniforms(VRCSnowWeatherController ctrl, Camera srcOccCam, RenderTexture occRT)
        {
            EnsureSafeVRCLVFallbackTexture();
            float snow = Mathf.Clamp01(ctrl.targetSnowIntensity);
            float accum = ctrl.autoAccumulateFromSnowfall
                ? (snow > 0.02f ? Mathf.Clamp01(0.18f + snow * 0.88f) : 0f)
                : Mathf.Clamp01(ctrl.manualSnowAccumulation);
            float drift = Mathf.Clamp01(ctrl.targetDriftIntensity);

            Shader.SetGlobalVector("_UdonVRCSnow_Params", new Vector4(snow, accum, drift, 1.0f));
            Shader.SetGlobalVector("_UdonVRCSnow_Wind", new Vector4(
                ctrl.targetWindVelocity.x, ctrl.targetWindVelocity.y, ctrl.targetWindVelocity.z, Mathf.Clamp(ctrl.targetTurbulence, 0f, 6.0f)));
            Shader.SetGlobalVector("_UdonVRCSnow_SkyTint", new Vector4(
                ctrl.targetSkyAmbientTint.r, ctrl.targetSkyAmbientTint.g, ctrl.targetSkyAmbientTint.b, Mathf.Clamp(ctrl.targetSubsurfaceBoost, 0f, 6.0f)));
            Shader.SetGlobalVector("_UdonVRCSnow_Style", new Vector4(
                Mathf.Clamp(ctrl.snowDensityMultiplier, 0.1f, 12.0f),
                Mathf.Clamp01(ctrl.windBuildupWeight),
                Mathf.Clamp(ctrl.globalGlimmerIntensity, 0f, 6.0f),
                Mathf.Clamp01(ctrl.globalBreakupContrast)));
            float deepD = Mathf.Clamp(ctrl.deepSnowDepthMeters, 0f, 1.0f);
            Shader.SetGlobalVector("_UdonVRCSnow_Cover", new Vector4(
                Mathf.Clamp(ctrl.globalSnowCoverage, 0f, 4.0f),
                Mathf.Clamp(ctrl.globalSnowThickness, 0f, 4.0f),
                deepD,
                (ctrl.deepSnowWalkMode == 1) ? 2.0f : 1.0f));
            Shader.SetGlobalFloat("_UdonVRCSnow_QualityTier", (float)ctrl.qualityTier);

            if (Mathf.Abs(deepD - _lastAppliedEditDeepDepth) > 0.001f || ctrl.deepSnowWalkMode != _lastAppliedEditWalkMode)
            {
                ApplyEditModeDeepSnowVisuals(ctrl, deepD);
                _lastAppliedEditDeepDepth = deepD;
                _lastAppliedEditWalkMode = ctrl.deepSnowWalkMode;
            }

            Vector4[] mp = new Vector4[4];
            Vector4[] me = new Vector4[4];
            if (ctrl.maskZones != null)
            {
                int n = Mathf.Min(4, ctrl.maskZones.Length);
                for (int k = 0; k < n; k++)
                {
                    if (ctrl.maskZones[k] != null)
                    {
                        mp[k] = ctrl.maskZones[k].GetPackedPositionYaw();
                        me[k] = ctrl.maskZones[k].GetPackedExtentsFalloff();
                    }
                }
            }
            Shader.SetGlobalVector("_UdonVRCSnow_MaskPos0", mp[0]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskExt0", me[0]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskPos1", mp[1]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskExt1", me[1]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskPos2", mp[2]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskExt2", me[2]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskPos3", mp[3]);
            Shader.SetGlobalVector("_UdonVRCSnow_MaskExt3", me[3]);

            if (ctrl.useOverheadOcclusion && occRT != null && _hasSnapshot)
            {
                if (!occRT.IsCreated()) occRT.Create();
                float effOrtho = _lastCamOrtho > 0.1f ? _lastCamOrtho : Mathf.Clamp(ctrl.occlusionOrthoSize, 4f, 96f);
                float invDiam = 1.0f / Mathf.Max(2f, effOrtho * 2f);
                float nearP = _lastCamNear > 0f ? _lastCamNear : ((srcOccCam != null) ? srcOccCam.nearClipPlane : 0.5f);
                float farP = _lastCamFar > 0f ? _lastCamFar : Mathf.Max(200f, Mathf.Max((srcOccCam != null ? srcOccCam.farClipPlane : 200f), ctrl.occlusionCameraHeight + 120f));
                Shader.SetGlobalVector("_UdonVRCSnow_OccOrigin", new Vector4(_lastCamOrigin.x, _lastCamOrigin.y, _lastCamOrigin.z, invDiam));
                Shader.SetGlobalVector("_UdonVRCSnow_OccRange", new Vector4(nearP, farP, Mathf.Max(0f, ctrl.occlusionSurfaceBias), Mathf.Max(0.01f, ctrl.occlusionVerticalSoftness)));
                Shader.SetGlobalTexture("_UdonVRCSnow_OccDepthTex", occRT);
                float rtW = Mathf.Max(1f, (float)occRT.width);
                float rtH = Mathf.Max(1f, (float)occRT.height);
                Shader.SetGlobalVector("_UdonVRCSnow_OccDepthTex_TexelSize", new Vector4(1.0f / rtW, 1.0f / rtH, rtW, rtH));
            }
            else
            {
                Shader.SetGlobalVector("_UdonVRCSnow_OccOrigin", Vector4.zero);
            }

            Shader.SetGlobalVector("_UdonVRCSnow_TrailOrigin", Vector4.zero);
            Shader.SetGlobalVector("_UdonVRCSnow_TrailDeltaUV", Vector4.zero);
        }

        private static void CleanupHiddenCam()
        {
            if (_hiddenPreviewCam != null)
            {
                UnityEngine.Object.DestroyImmediate(_hiddenPreviewCam.gameObject);
                _hiddenPreviewCam = null;
            }
        }

        private static void ApplyEditModeDeepSnowVisuals(VRCSnowWeatherController ctrl, float deepD)
        {
            GameObject selectedGO = Selection.activeGameObject;
            bool showBlanket = (deepD > 0.015f);
            if (ctrl.deepSnowBlanketRenderers != null)
            {
                for (int i = 0; i < ctrl.deepSnowBlanketRenderers.Length; i++)
                {
                    Renderer r = ctrl.deepSnowBlanketRenderers[i];
                    if (r == null || r.gameObject == selectedGO) continue;
                    if (r.enabled != showBlanket)
                    {
                        r.enabled = showBlanket;
                    }
                }
            }

            if (ctrl.deepSnowWalkColliderRoots != null)
            {
                bool enableWalkTop = (ctrl.deepSnowWalkMode == 1 && deepD > 0.03f);
                float colScaleY = Mathf.Max(0.02f, deepD);
                for (int i = 0; i < ctrl.deepSnowWalkColliderRoots.Length; i++)
                {
                    Transform t = ctrl.deepSnowWalkColliderRoots[i];
                    if (t == null || t.gameObject == selectedGO) continue;
                    Vector3 sc = t.localScale;
                    if (Mathf.Abs(sc.y - colScaleY) > 0.002f)
                    {
                        t.localScale = new Vector3(sc.x, colScaleY, sc.z);
                    }
                    Collider col = t.GetComponent<Collider>();
                    if (col != null && col.enabled != enableWalkTop)
                    {
                        col.enabled = enableWalkTop;
                    }
                }
            }

            if (ctrl.deepSnowRoofCaps != null && ctrl.deepSnowRoofCaps.Length > 0)
            {
                float capMul = Mathf.Lerp(1.0f, Mathf.Max(1.0f, ctrl.roofSnowCapMaxScaleY), deepD);
                if (ctrl.deepSnowRoofCapBaseScaleY == null || ctrl.deepSnowRoofCapBaseScaleY.Length != ctrl.deepSnowRoofCaps.Length)
                {
                    float[] bases = new float[ctrl.deepSnowRoofCaps.Length];
                    for (int bi = 0; bi < ctrl.deepSnowRoofCaps.Length; bi++)
                    {
                        Transform capB = ctrl.deepSnowRoofCaps[bi];
                        bases[bi] = (capB != null) ? Mathf.Max(0.05f, capB.localScale.y) : 1.0f;
                    }
                    ctrl.deepSnowRoofCapBaseScaleY = bases;
                    EditorUtility.SetDirty(ctrl);
                }
                for (int i = 0; i < ctrl.deepSnowRoofCaps.Length; i++)
                {
                    Transform cap = ctrl.deepSnowRoofCaps[i];
                    if (cap == null || cap.gameObject == selectedGO) continue;
                    float baseY = Mathf.Max(0.05f, ctrl.deepSnowRoofCapBaseScaleY[i]);
                    float targetY = baseY * capMul;
                    Vector3 sc = cap.localScale;
                    if (Mathf.Abs(sc.y - targetY) > 0.002f)
                    {
                        cap.localScale = new Vector3(sc.x, targetY, sc.z);
                    }
                }
            }
        }

        private static void ApplyQuickCover(VRCSnowWeatherController ctrl, float cov, float thick, float deepMeters)
        {
            if (ctrl == null) return;
            VRCSnowEditorPresets.ApplyControllerMutation(ctrl, "VRCSnow Quick Cover", c =>
            {
                if (c.autoAccumulateFromSnowfall && c.targetSnowIntensity < 0.05f)
                {
                    c.autoAccumulateFromSnowfall = false;
                    c.manualSnowAccumulation = 0.92f;
                }
                c.globalSnowCoverage = cov;
                c.globalSnowThickness = thick;
                c.deepSnowDepthMeters = deepMeters;
            });
        }

        private static void OnSceneGUI(SceneView sv)
        {
            if (Application.isBatchMode || !QuickHudVisible) return;
            VRCSnowWeatherController ctrl = GetCachedController();
            if (ctrl == null) return;

            Handles.BeginGUI();
            float desiredW = HudExpanded ? 536f : 90f;
            float w = Mathf.Max(90f, Mathf.Min(desiredW, sv.position.width - 20f));
            float h = 28f;
            Rect area = new Rect(10f, sv.position.height - 56f, w, h);

            GUILayout.BeginArea(area, EditorStyles.helpBox);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(HudExpanded ? "VRCSnow ▾" : "VRCSnow ▸", EditorStyles.miniButton, GUILayout.Width(76f)))
            {
                HudExpanded = !HudExpanded;
                GUIUtility.ExitGUI();
            }

            if (HudExpanded)
            {
                if (GUILayout.Button("晴", EditorStyles.miniButtonLeft, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyClearPresetMenu();
                if (GUILayout.Button("晴雪", EditorStyles.miniButtonMid, GUILayout.Width(34f))) VRCSnowEditorPresets.ApplyClearSnowyPresetMenu();
                if (GUILayout.Button("微", EditorStyles.miniButtonMid, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyLightPresetMenu();
                if (GUILayout.Button("阵", EditorStyles.miniButtonMid, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyFlurriesPresetMenu();
                if (GUILayout.Button("大", EditorStyles.miniButtonMid, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyHeavyPresetMenu();
                if (GUILayout.Button("暴", EditorStyles.miniButtonMid, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyBlizzardPresetMenu();
                if (GUILayout.Button("雾", EditorStyles.miniButtonRight, GUILayout.Width(26f))) VRCSnowEditorPresets.ApplyFoggyPresetMenu();

                GUILayout.Space(4f);
                if (GUILayout.Button(new GUIContent("斑驳", "覆盖 1.00 / 厚度 0.80"), EditorStyles.miniButtonLeft, GUILayout.Width(36f)))
                {
                    ApplyQuickCover(ctrl, 1.00f, 0.80f, 0.0f);
                }
                if (GUILayout.Button(new GUIContent("铺满", "覆盖 1.80 / 厚度 1.55"), EditorStyles.miniButtonMid, GUILayout.Width(36f)))
                {
                    ApplyQuickCover(ctrl, 1.80f, 1.55f, 0.0f);
                }
                if (GUILayout.Button(new GUIContent("深雪", "1.0m 深雪，深雪毯与屋顶雪帽同步加厚"), EditorStyles.miniButtonRight, GUILayout.Width(36f)))
                {
                    ApplyQuickCover(ctrl, 1.88f, 1.85f, 1.0f);
                }

                GUILayout.Space(4f);
                if (GUILayout.Button("面板", EditorStyles.miniButton, GUILayout.Width(40f)))
                {
                    VRCSnowControlPanelWindow.OpenWindow();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            Handles.EndGUI();
        }
    }
}
#endif
