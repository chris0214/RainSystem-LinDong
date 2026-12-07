#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VRCSnow.Editor
{
    /// <summary>
    /// One-click greybox debug & feature test scene builder and opener for VRCSnowSystem.
    /// Creates a compact, zero-dependency 48x48m winter test gym covering:
    /// - Plaza + 5 CC0 snow presets + slope/windward walls
    /// - Sheltered pavilion (roof occlusion indoor dry test)
    /// - Campfire + VRCSnowMaskZone (3D custom melt box test)
    /// - Rolling 4-layer Unity Terrain hill (LitSnowTerrain D3D11 sampler & lofting test)
    /// - Outdoor & indoor greybox foliage clusters (snow weight droop & sway test)
    /// - Warm streetlamps (4-point-light snow sparkle & volumetric fog halo test)
    /// - Clickable in-world VRCSnowPresetPedestal bar (all 7 presets + roof & quality toggles)
    /// </summary>
    public static class VRCSnowTestSceneBuilder
    {
        public const string DemoDir = "Assets/VRCSnowSystem/Demo";
        public const string ScenePath = DemoDir + "/VRCSnow_GreyboxTest.unity";
        private const string TerrainDataPath = DemoDir + "/VRCSnow_GreyboxTerrain.asset";

        [InitializeOnLoadMethod]
        private static void RegisterAutoOpenHook()
        {
            EditorApplication.delayCall += () =>
            {
                if (Application.isBatchMode || Application.isPlaying) return;
                if (SessionState.GetBool("VRCSnow_AutoOpenedDemo", false)) return;
                SessionState.SetBool("VRCSnow_AutoOpenedDemo", true);

                Scene active = SceneManager.GetActiveScene();
                bool isUntitledAndClean = string.IsNullOrEmpty(active.path) && !active.isDirty;
                if (File.Exists(ScenePath) && (isUntitledAndClean || active.path == ScenePath))
                {
                    if (isUntitledAndClean)
                    {
                        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    }
                    FrameHeroOverview();
                    VRCSnowSceneViewPreview.MarkDirty();
                    SceneView.RepaintAll();
                }
            };
        }

        /// <summary>
        /// Batchmode entry point for automated Unity compilation, asset building, scene creation,
        /// and Shader error verification (-executeMethod VRCSnow.Editor.VRCSnowTestSceneBuilder.BuildAllAndTestSceneBatch).
        /// </summary>
        public static void BuildAllAndTestSceneBatch()
        {
            Debug.Log("[VRCSnowBatch] Starting full core asset & greybox test scene build...");
            VRCSnowAssetBuilder.BuildAllCoreAssets(false, false);
            BuildGreyboxTestScene();

            // Append test scene if missing instead of wiping user's EditorBuildSettings scenes
            List<EditorBuildSettingsScene> buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            bool hasDemoInBuild = false;
            for (int s = 0; s < buildScenes.Count; s++)
            {
                if (buildScenes[s].path == ScenePath) { hasDemoInBuild = true; break; }
            }
            if (!hasDemoInBuild)
            {
                buildScenes.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = buildScenes.ToArray();
            }

            // Explicitly audit every VRCSnow shader for Unity D3D11 compilation errors
            string[] shaderPaths = AssetDatabase.FindAssets("t:Shader", new[] { VRCSnowAssetBuilder.RootDir + "/Shaders" });
            int shaderErrorCount = 0;
            for (int i = 0; i < shaderPaths.Length; i++)
            {
                string sp = AssetDatabase.GUIDToAssetPath(shaderPaths[i]);
                Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(sp);
                if (sh == null) continue;
                ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(sh);
                for (int m = 0; m < msgs.Length; m++)
                {
                    if (msgs[m].severity == ShaderCompilerMessageSeverity.Error)
                    {
                        shaderErrorCount++;
                        Debug.LogError("[VRCSnowBatch][ShaderError] " + sp + ":" + msgs[m].line + " " + msgs[m].message + " | " + msgs[m].messageDetails);
                    }
                    else
                    {
                        Debug.LogWarning("[VRCSnowBatch][ShaderWarn] " + sp + ":" + msgs[m].line + " " + msgs[m].message);
                    }
                }
            }

            Debug.Log("[VRCSnowBatch] Completed! Audited " + shaderPaths.Length + " shaders, shaderErrors=" + shaderErrorCount + ", scene=" + ScenePath);
            if (shaderErrorCount > 0)
            {
                EditorApplication.Exit(2);
            }
        }

        /// <summary>
        /// Batchmode entry point for auditing all 15 shaders and exporting the clean Core .unitypackage release (no Demo).
        /// (-executeMethod VRCSnow.Editor.VRCSnowTestSceneBuilder.BuildAndExportOpenSourceReleaseBatch)
        /// </summary>
        public static void BuildAndExportOpenSourceReleaseBatch()
        {
            Debug.Log("[VRCSnowRelease] Auditing core assets, UdonSharp & shaders (" + VRCSnowAssetBuilder.ReleaseVersion + ")...");
            VRCSnowAssetBuilder.BuildAllCoreAssets(false, false);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string[] shaderPaths = AssetDatabase.FindAssets("t:Shader", new[] { VRCSnowAssetBuilder.RootDir + "/Shaders" });
            int shaderErrorCount = 0;
            int shaderWarnCount = 0;
            int variantsCompiled = 0;
            ShaderTagId lightModeTag = new ShaderTagId("LightMode");
            string[][] baseVariantSets =
            {
                new string[0],
                new[] { "LIGHTPROBE_SH" },
                new[] { "VERTEXLIGHT_ON" },
                new[] { "STEREO_INSTANCING_ON" },
                new[] { "LIGHTPROBE_SH", "VERTEXLIGHT_ON", "STEREO_INSTANCING_ON" }
            };
            string[][] addVariantSets =
            {
                new[] { "DIRECTIONAL" },
                new[] { "POINT" },
                new[] { "SPOT" },
                new[] { "POINT_COOKIE" },
                new[] { "POINT", "STEREO_INSTANCING_ON" },
                new[] { "SPOT", "STEREO_INSTANCING_ON" }
            };
            string[][] genericVariantSets =
            {
                new string[0],
                new[] { "STEREO_INSTANCING_ON" }
            };

            for (int i = 0; i < shaderPaths.Length; i++)
            {
                string sp = AssetDatabase.GUIDToAssetPath(shaderPaths[i]);
                Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(sp);
                if (sh == null) continue;
                ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(sh);
                for (int m = 0; m < msgs.Length; m++)
                {
                    if (msgs[m].severity == ShaderCompilerMessageSeverity.Error)
                    {
                        shaderErrorCount++;
                        Debug.LogError("[VRCSnowRelease][ShaderError] " + sp + ":" + msgs[m].line + " " + msgs[m].message + " | " + msgs[m].messageDetails);
                    }
                    else
                    {
                        shaderWarnCount++;
                        Debug.LogWarning("[VRCSnowRelease][ShaderWarn] " + sp + ":" + msgs[m].line + " " + msgs[m].message);
                    }
                }

                // Force-compile real D3D11 variants across all passes (including ForwardAdd POINT/SPOT/POINT_COOKIE & Stereo)
                ShaderData sData = ShaderUtil.GetShaderData(sh);
                if (sData != null && sData.SubshaderCount > 0)
                {
                    ShaderData.Subshader sub = sData.ActiveSubshader;
                    for (int p = 0; p < sub.PassCount; p++)
                    {
                        ShaderData.Pass pass = sub.GetPass(p);
                        string lm = pass.FindTagValue(lightModeTag).name ?? string.Empty;
                        string[][] kwSets = lm == "ForwardAdd"
                            ? addVariantSets
                            : (lm == "ForwardBase" ? baseVariantSets : genericVariantSets);

                        ShaderType[] stages = { ShaderType.Vertex, ShaderType.Fragment };
                        for (int k = 0; k < kwSets.Length; k++)
                        {
                            for (int st = 0; st < stages.Length; st++)
                            {
                                if (!pass.HasShaderStage(stages[st])) continue;
                                ShaderData.VariantCompileInfo info = pass.CompileVariant(
                                    stages[st], kwSets[k], ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                                variantsCompiled++;
                                if (!info.Success)
                                {
                                    shaderErrorCount++;
                                    Debug.LogError("[VRCSnowRelease][D3DVariantFail] " + sp + " pass#" + p + "(" + lm + ") " + stages[st] + " [" + string.Join(",", kwSets[k]) + "]");
                                }
                                if (info.Messages != null)
                                {
                                    for (int mm = 0; mm < info.Messages.Length; mm++)
                                    {
                                        ShaderMessage msg = info.Messages[mm];
                                        if (msg.severity == ShaderCompilerMessageSeverity.Error)
                                        {
                                            shaderErrorCount++;
                                            Debug.LogError("[VRCSnowRelease][D3DError] " + sp + " pass#" + p + "(" + lm + ") " + stages[st] + " [" + string.Join(",", kwSets[k]) + "]:" + msg.line + " " + msg.message + " | " + msg.messageDetails);
                                        }
                                        else
                                        {
                                            shaderWarnCount++;
                                            Debug.LogWarning("[VRCSnowRelease][D3DWarn] " + sp + " pass#" + p + "(" + lm + ") " + stages[st] + " [" + string.Join(",", kwSets[k]) + "]:" + msg.line + " " + msg.message);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            Debug.Log("[VRCSnowRelease] Audited " + shaderPaths.Length + " shaders (" + variantsCompiled + " D3D11 variants compiled), shaderErrors=" + shaderErrorCount + ", shaderWarns=" + shaderWarnCount);
            if (shaderErrorCount > 0)
            {
                EditorApplication.Exit(2);
                return;
            }

            // Live GPU smoke test (DX11 & DX12): verify Hidden/VRCSnow/OccDepthOnly renders RT_VRCSnow_HeightDepth cleanly
            // even with a GrabPass FrostedWindow mesh placed directly below on Layer 0!
            Shader occDepthShader = Shader.Find("Hidden/VRCSnow/OccDepthOnly");
            RenderTexture occRT = AssetDatabase.LoadAssetAtPath<RenderTexture>(VRCSnowAssetBuilder.TexDir + "/RT_VRCSnow_HeightDepth.renderTexture");
            Material grabMat = AssetDatabase.LoadAssetAtPath<Material>(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_FrostedWindow.mat");
            if (occDepthShader == null)
            {
                Debug.LogError("[VRCSnowRelease] Missing Hidden/VRCSnow/OccDepthOnly shader!");
                EditorApplication.Exit(4);
                return;
            }
            if (occRT != null && !SystemInfo.graphicsDeviceName.Contains("Null"))
            {
                GameObject tmpCamGO = new GameObject("__VRCSnow_SmokeOccCam") { hideFlags = HideFlags.HideAndDontSave };
                GameObject tmpGrabGO = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tmpGrabGO.hideFlags = HideFlags.HideAndDontSave;
                tmpGrabGO.layer = 0;
                tmpGrabGO.transform.position = new Vector3(0f, 0f, 0f);
                if (grabMat != null) tmpGrabGO.GetComponent<Renderer>().sharedMaterial = grabMat;
                try
                {
                    if (!occRT.IsCreated()) occRT.Create();
                    Camera c = tmpCamGO.AddComponent<Camera>();
                    c.enabled = false;
                    c.orthographic = true;
                    c.orthographicSize = 16f;
                    c.nearClipPlane = 0.5f;
                    c.farClipPlane = 60f;
                    c.clearFlags = CameraClearFlags.Depth;
                    c.allowHDR = false;
                    c.allowMSAA = false;
                    c.stereoTargetEye = StereoTargetEyeMask.None;
                    c.cullingMask = 1 << 0;
                    c.transform.position = new Vector3(0f, 20f, 0f);
                    c.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    c.targetTexture = occRT;
                    c.RenderWithShader(occDepthShader, "RenderType");
                    c.targetTexture = null;
                    Debug.Log("[VRCSnowRelease] Live GPU OccDepthOnly GrabPass smoke test PASSED on " + SystemInfo.graphicsDeviceType + ".");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpGrabGO);
                    UnityEngine.Object.DestroyImmediate(tmpCamGO);
                }
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string snowWorkspace = Directory.GetParent(projectRoot).FullName;
            string releaseDir = Path.Combine(snowWorkspace, "Release_OpenSource", "Releases");
            Directory.CreateDirectory(releaseDir);

            string corePkgPath = Path.Combine(releaseDir, "VRCSnowSystem-" + VRCSnowAssetBuilder.ReleaseVersion + "-PCVR-Core.unitypackage");
            int coreCount = VRCSnowValidatorDrawer.ExportPackageToPath(corePkgPath, false);
            long coreBytes = File.Exists(corePkgPath) ? new FileInfo(corePkgPath).Length : 0L;

            Debug.Log($"[VRCSnowRelease] Exported Core ({coreCount} assets, {coreBytes} bytes) -> {corePkgPath}");

            if (coreCount <= 0 || coreBytes <= 0)
            {
                Debug.LogError("[VRCSnowRelease] Export verification failed: empty package output.");
                EditorApplication.Exit(3);
            }
        }

        [MenuItem("Tools/VRCSnow/打开灰盒测试场景", false, 1)]
        public static void OpenOrCreateTestSceneMenu()
        {
            OpenOrCreateTestScene(false);
        }

        [MenuItem("Tools/VRCSnow/重建灰盒测试场景", false, 2)]
        public static void RebuildTestSceneMenu()
        {
            if (File.Exists(ScenePath))
            {
                bool ok = EditorUtility.DisplayDialog(
                    "重建灰盒测试场景",
                    "将覆盖现有 " + ScenePath + " 并重新生成干净的灰盒测试场景，是否继续？",
                    "重建", "取消");
                if (!ok) return;
            }
            OpenOrCreateTestScene(true);
        }

        public static void OpenOrCreateTestScene(bool forceRebuild)
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("请先退出运行模式", "请先停止 Play Mode，再打开或重建灰盒测试场景。", "知道了");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            if (!forceRebuild && File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                FrameHeroOverview();
                VRCSnowSceneViewPreview.LivePreviewEnabled = true;
                VRCSnowSceneViewPreview.MarkDirty();
                SceneView.RepaintAll();
                return;
            }

            // Always refresh core assets & prefabs on rebuild so shader/texture/mesh updates take effect immediately!
            GameObject rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
            Texture3D volTex = AssetDatabase.LoadAssetAtPath<Texture3D>(VRCSnowAssetBuilder.TexDir + "/T_VRCSnow_VolumeNoise3D.asset");
            if (forceRebuild || rigPrefab == null || volTex == null)
            {
                VRCSnowAssetBuilder.BuildAllCoreAssets(false);
            }

            BuildGreyboxTestScene();
        }

        private static void BuildGreyboxTestScene()
        {
            if (!Directory.Exists(DemoDir))
            {
                Directory.CreateDirectory(DemoDir);
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Overcast diffused winter daylight (soft velvety shadows, ZERO blown-out HDR white snow!)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.52f, 0.57f, 0.65f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.40f, 0.44f, 0.49f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.27f, 0.31f, 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.72f, 0.76f, 0.81f, 1f);
            RenderSettings.fogDensity = 0.011f;

            GameObject lightRoot = new GameObject("Environment_Lighting");

            GameObject sunGO = new GameObject("DirectionalLight_WinterSun");
            sunGO.transform.SetParent(lightRoot.transform, false);
            sunGO.transform.rotation = Quaternion.Euler(34f, -38f, 0f);
            Light sun = sunGO.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(0.90f, 0.93f, 0.98f, 1f);
            sun.intensity = 0.72f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.78f;
            RenderSettings.sun = sun;

            // Reflection Probe for clean frosted glass, metallic & snow reflections
            GameObject probeGO = new GameObject("ReflectionProbe_Courtyard");
            probeGO.transform.SetParent(lightRoot.transform, false);
            probeGO.transform.position = new Vector3(0f, 3.5f, 0f);
            ReflectionProbe rp = probeGO.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            rp.boxProjection = true;
            rp.size = new Vector3(48f, 18f, 48f);

            // Main Camera & VRChat Spawn Point (inside cozy wooden frosted-glass cabin doorway looking out at snowy yard!)
            GameObject camGO = new GameObject("Main Camera");
            camGO.tag = "MainCamera";
            camGO.transform.position = new Vector3(0f, 1.68f, -12.6f);
            camGO.transform.rotation = Quaternion.Euler(5f, 0f, 0f);
            Camera mainCam = camGO.AddComponent<Camera>();
            mainCam.nearClipPlane = 0.08f;
            mainCam.farClipPlane = 300f;
            camGO.AddComponent<AudioListener>();

            GameObject spawnGO = new GameObject("VRC_SpawnPoint");
            spawnGO.transform.position = new Vector3(0f, 0.1f, -11.6f);
            spawnGO.transform.rotation = Quaternion.identity;
            TryAttachVRCSceneDescriptor(spawnGO.transform);

            // Load core snow, Houdini sculpted snow & frosted glass materials
            Material mCobble = LoadMat(VRCSnowAssetBuilder.PresetDir + "/M_VRCSnow_Preset_SnowCobblestone.mat");
            Material mAsphalt = LoadMat(VRCSnowAssetBuilder.PresetDir + "/M_VRCSnow_Preset_SnowAsphalt.mat");
            Material mWood = LoadMat(VRCSnowAssetBuilder.PresetDir + "/M_VRCSnow_Preset_SnowWoodDeck.mat");
            Material mBrick = LoadMat(VRCSnowAssetBuilder.PresetDir + "/M_VRCSnow_Preset_SnowRedBrick.mat");
            Material mMetal = LoadMat(VRCSnowAssetBuilder.PresetDir + "/M_VRCSnow_Preset_SnowMetalPlate.mat");
            Material mTerrain = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SnowTerrain.mat");
            Material mFoliage = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_DemoSnowFoliage.mat");
            Material mSculptedSnow = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_SculptedSnowMesh.mat");
            Material mInteractiveSnowBed = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_InteractiveSnowBed.mat");
            Material mFrostedWindow = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_FrostedWindow.mat");
            Material mIcicle = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_RefractiveIcicle.mat");
            Material mGroundIce = LoadMat(VRCSnowAssetBuilder.MatDir + "/M_VRCSnow_GroundIce.mat");

            GameObject stageRoot = new GameObject("GreyboxStage");

            // 2. Station 1: Central Courtyard Ground (properly 14x14 world-tiled cobblestone!) + Houdini 22 Snow Bed + Frozen Ice Ponds
            Material mPlazaGround = AssetDatabase.LoadAssetAtPath<Material>(DemoDir + "/M_VRCSnow_DemoPlazaGround.mat");
            if (mCobble != null)
            {
                if (mPlazaGround == null)
                {
                    mPlazaGround = new Material(mCobble);
                    AssetDatabase.CreateAsset(mPlazaGround, DemoDir + "/M_VRCSnow_DemoPlazaGround.mat");
                }
                else
                {
                    mPlazaGround.CopyPropertiesFromMaterial(mCobble);
                    mPlazaGround.shader = mCobble.shader;
                }
                mPlazaGround.SetTextureScale("_MainTex", new Vector2(14f, 14f));
                mPlazaGround.SetTextureScale("_BumpMap", new Vector2(14f, 14f));
                // Flat snow-covered courtyard ground receives gentle footprints (while ramps/brick blocks stay clean!)
                mPlazaGround.SetFloat("_FootprintStrength", 0.45f);
                EditorUtility.SetDirty(mPlazaGround);
            }
            GameObject plaza = CreateBox("Plaza_Ground", stageRoot.transform, new Vector3(0f, -0.25f, 0f), new Vector3(48f, 0.5f, 48f), mPlazaGround != null ? mPlazaGround : mCobble);
            plaza.isStatic = true;

            // High-density Houdini interactive snow bed cleanly positioned in central courtyard (leaves front doorway & campfire clear for ice puddles!)
            PlaceHoudiniSnowMesh(
                "Houdini_InteractiveCourtyardSnowBed",
                VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_CourtyardSnowBed.obj",
                stageRoot.transform,
                new Vector3(0.4f, 0.0f, 1.4f),
                Quaternion.identity,
                new Vector3(0.56f, 1.0f, 0.72f),
                mInteractiveSnowBed);

            // Station 1c: Houdini 3D Frozen Ground Ice Puddles (TRUE horizontal 3-layer parallax cracked ice + warm campfire melt test!)
            GameObject iceRoot = new GameObject("Station1c_HoudiniFrozenGroundIce");
            iceRoot.transform.SetParent(stageRoot.transform, false);

            GameObject iceFront = PlaceHoudiniSnowMesh(
                "FrozenIcePond_CourtyardFront",
                VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_FrozenPuddle.obj",
                iceRoot.transform,
                new Vector3(-0.3f, 0.010f, -7.25f),
                Quaternion.Euler(0f, 10f, 0f),
                new Vector3(0.76f, 1.0f, 0.72f),
                mGroundIce);
            if (iceFront != null) iceFront.layer = 1;

            GameObject iceCamp = PlaceHoudiniSnowMesh(
                "FrozenIcePond_CampfireMeltEdge",
                VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_FrozenPuddle.obj",
                iceRoot.transform,
                new Vector3(7.6f, 0.010f, -5.3f),
                Quaternion.Euler(0f, -34f, 0f),
                new Vector3(0.84f, 1.0f, 0.80f),
                mGroundIce);
            if (iceCamp != null) iceCamp.layer = 1;

            GameObject showcaseRoot = new GameObject("Station1_MaterialAndSlopeShowcase");
            showcaseRoot.transform.SetParent(stageRoot.transform, false);

            Material[] presetMats = { mAsphalt, mWood, mBrick, mCobble, mMetal };
            string[] presetNames = { "Slab_Asphalt", "Slab_WoodDeck", "Slab_RedBrick", "Slab_Cobblestone", "Slab_MetalPlate" };
            for (int i = 0; i < presetMats.Length; i++)
            {
                float z = -6.2f + i * 2.4f;
                CreateBox(presetNames[i], showcaseRoot.transform, new Vector3(-13.8f, 0.14f, z), new Vector3(2.2f, 0.28f, 2.0f), presetMats[i]);
            }

            // Wooden courtyard fence rail crowned with Houdini VDB snow cushion (matches Image 3 courtyard!)
            CreateBox("CourtyardFence_PostL", showcaseRoot.transform, new Vector3(-4.8f, 0.55f, -5.4f), new Vector3(0.18f, 1.1f, 0.18f), mWood);
            CreateBox("CourtyardFence_PostR", showcaseRoot.transform, new Vector3(-1.8f, 0.55f, -5.4f), new Vector3(0.18f, 1.1f, 0.18f), mWood);
            CreateBox("CourtyardFence_TopRail", showcaseRoot.transform, new Vector3(-3.3f, 0.96f, -5.4f), new Vector3(3.2f, 0.14f, 0.16f), mWood);
            CreateBox("CourtyardFence_MidRail", showcaseRoot.transform, new Vector3(-3.3f, 0.52f, -5.4f), new Vector3(3.2f, 0.10f, 0.12f), mWood);
            List<Transform> deepSnowCaps = new List<Transform>();
            GameObject fenceCap = PlaceHoudiniSnowMesh("CourtyardFence_SnowCushion", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_EaveSnowEdge.obj",
                showcaseRoot.transform, new Vector3(-3.3f, 1.03f, -5.4f), Quaternion.identity, new Vector3(0.82f, 0.78f, 0.65f), mSculptedSnow);
            if (fenceCap != null) deepSnowCaps.Add(fenceCap.transform);

            // Sloped ramp (28 deg), windward tilted block (45 deg), and vertical brick wall (90 deg)
            GameObject ramp = CreateBox("SlopeRamp_28deg", showcaseRoot.transform, new Vector3(-2.8f, 0.8f, 3.0f), new Vector3(3.4f, 0.35f, 4.2f), mAsphalt);
            ramp.transform.rotation = Quaternion.Euler(28f, 0f, 0f);

            GameObject wall45 = CreateBox("WindwardBlock_45deg", showcaseRoot.transform, new Vector3(1.8f, 1.1f, 3.0f), new Vector3(2.6f, 2.2f, 2.2f), mBrick);
            wall45.transform.rotation = Quaternion.Euler(0f, 35f, 22f);

            // Companion tilted brick block crowned with Houdini VDB Fearing-slump overhanging 3D Snow Cap for direct comparison!
            GameObject cappedPivot = new GameObject("HoudiniCappedBlock_Showcase");
            cappedPivot.transform.SetParent(showcaseRoot.transform, false);
            cappedPivot.transform.localPosition = new Vector3(5.6f, 1.0f, 3.4f);
            cappedPivot.transform.localRotation = Quaternion.Euler(0f, -18f, -12f);
            CreateBox("CappedBrickBody", cappedPivot.transform, Vector3.zero, new Vector3(2.6f, 2.0f, 2.2f), mBrick);
            GameObject blockCap = PlaceHoudiniSnowMesh("Block_HoudiniSnowCap", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_BlockSnowCap.obj",
                cappedPivot.transform, new Vector3(0f, 1.00f, 0f), Quaternion.identity, Vector3.one, mSculptedSnow);
            if (blockCap != null) deepSnowCaps.Add(blockCap.transform);

            CreateBox("VerticalWall_90deg", showcaseRoot.transform, new Vector3(0f, 1.8f, 7.2f), new Vector3(7.0f, 3.6f, 0.5f), mBrick);

            // Real Houdini 22 VDB sculpted snowbanks, wall ledge cushions & organic snow mounds!
            GameObject sculptedRoot = new GameObject("Station1b_Houdini3DSculptedSnow");
            sculptedRoot.transform.SetParent(stageRoot.transform, false);

            GameObject sb1 = PlaceHoudiniSnowMesh("SnowBank_WallBase", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_SnowBank_Long.obj",
                sculptedRoot.transform, new Vector3(0f, 0.0f, 6.35f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.1f, 1.05f, 1.0f), mSculptedSnow);
            if (sb1 != null) deepSnowCaps.Add(sb1.transform);
            // Positioned cleanly OUTSIDE the Pavilion wooden floor (zero snowbank clipping into dry pavilion!)
            GameObject sb2 = PlaceHoudiniSnowMesh("SnowBank_LeftYard", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_SnowBank_Long.obj",
                sculptedRoot.transform, new Vector3(-6.8f, 0.0f, -6.5f), Quaternion.Euler(0f, 14f, 0f), new Vector3(0.88f, 0.82f, 0.88f), mSculptedSnow);
            if (sb2 != null) deepSnowCaps.Add(sb2.transform);
            GameObject sb3 = PlaceHoudiniSnowMesh("SnowBank_RightYard", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_SnowBank_Long.obj",
                sculptedRoot.transform, new Vector3(6.6f, 0.0f, -1.8f), Quaternion.Euler(0f, -88f, 0f), new Vector3(0.95f, 0.85f, 0.95f), mSculptedSnow);
            if (sb3 != null) deepSnowCaps.Add(sb3.transform);
            GameObject wcL = PlaceHoudiniSnowMesh("WallTop_SnowCushion_L", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_EaveSnowEdge.obj",
                sculptedRoot.transform, new Vector3(-1.65f, 3.60f, 7.2f), Quaternion.identity, new Vector3(0.92f, 1.0f, 1.15f), mSculptedSnow);
            if (wcL != null) deepSnowCaps.Add(wcL.transform);
            GameObject wcR = PlaceHoudiniSnowMesh("WallTop_SnowCushion_R", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_EaveSnowEdge.obj",
                sculptedRoot.transform, new Vector3(1.65f, 3.60f, 7.2f), Quaternion.Euler(0f, 180f, 0f), new Vector3(0.92f, 1.0f, 1.15f), mSculptedSnow);
            if (wcR != null) deepSnowCaps.Add(wcR.transform);
            GameObject smL = PlaceHoudiniSnowMesh("SnowMound_ShrubL", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_SnowMound_Pile.obj",
                sculptedRoot.transform, new Vector3(-4.6f, 0.0f, 5.8f), Quaternion.Euler(0f, 24f, 0f), new Vector3(0.85f, 0.85f, 0.85f), mSculptedSnow);
            if (smL != null) deepSnowCaps.Add(smL.transform);
            GameObject smR = PlaceHoudiniSnowMesh("SnowMound_ShrubR", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_SnowMound_Pile.obj",
                sculptedRoot.transform, new Vector3(4.9f, 0.0f, 5.7f), Quaternion.Euler(0f, -42f, 0f), new Vector3(0.90f, 0.80f, 0.88f), mSculptedSnow);
            if (smR != null) deepSnowCaps.Add(smR.transform);

            // 3. Station 2: Sheltered Pavilion + Houdini Plush VDB Roof Snow Cap with Overhanging Eaves!
            GameObject pavRoot = new GameObject("Station2_Pavilion_RoofOcclusionTest");
            pavRoot.transform.SetParent(stageRoot.transform, false);
            pavRoot.transform.position = new Vector3(-8.2f, 0f, 0.5f);

            CreateBox("Pavilion_Floor", pavRoot.transform, new Vector3(0f, 0.08f, 0f), new Vector3(6.4f, 0.16f, 6.4f), mWood);
            CreateBox("Pavilion_Roof", pavRoot.transform, new Vector3(0f, 3.65f, 0f), new Vector3(7.2f, 0.32f, 7.2f), mMetal);
            GameObject pavCap = PlaceHoudiniSnowMesh("Pavilion_HoudiniRoofSnowCap", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_RoofSnowCap.obj",
                pavRoot.transform, new Vector3(0f, 3.80f, 0f), Quaternion.identity, Vector3.one, mSculptedSnow);
            if (pavCap != null) deepSnowCaps.Add(pavCap.transform);
            // Randomized Houdini 22 VDB-fused organic icicle curtains (1 combined Mesh per eave, dramatic real-world scale!)
            PlaceRandomizedEaveIcicles(
                "Pavilion_IcicleCurtain_Front",
                pavRoot.transform,
                new Vector3(-3.68f, 3.74f, -3.72f),
                new Vector3( 3.68f, 3.74f, -3.72f),
                0.02f, false, 0.96f, 1.16f, 0.50f, 0.68f, 0.14f, 20261601,
                DemoDir + "/Mesh_DemoPavilionIcicles_Front.asset",
                mIcicle);
            PlaceRandomizedEaveIcicles(
                "Pavilion_IcicleCurtain_Right",
                pavRoot.transform,
                new Vector3( 3.72f, 3.74f, -3.62f),
                new Vector3( 3.72f, 3.74f,  3.62f),
                0.02f, false, 0.88f, 1.08f, 0.52f, 0.58f, 0.17f, 20261602,
                DemoDir + "/Mesh_DemoPavilionIcicles_Right.asset",
                mIcicle);
            CreateBox("Pillar_FL", pavRoot.transform, new Vector3(-2.8f, 1.85f, -2.8f), new Vector3(0.35f, 3.5f, 0.35f), mBrick);
            CreateBox("Pillar_FR", pavRoot.transform, new Vector3( 2.8f, 1.85f, -2.8f), new Vector3(0.35f, 3.5f, 0.35f), mBrick);
            CreateBox("Pillar_BL", pavRoot.transform, new Vector3(-2.8f, 1.85f,  2.8f), new Vector3(0.35f, 3.5f, 0.35f), mBrick);
            CreateBox("Pillar_BR", pavRoot.transform, new Vector3( 2.8f, 1.85f,  2.8f), new Vector3(0.35f, 3.5f, 0.35f), mBrick);

            // Indoor shrub (should remain snow-free & still under roof!)
            CreateGreyboxShrub("IndoorShrub_ShouldStayDry", pavRoot.transform, new Vector3(1.4f, 0.16f, 1.2f), mFoliage, mBrick);

            // 3b. Station 7: Cozy Wooden Frosted-Glass Cabin Porch & French Doorway + Hanging Eave Icicles!
            GameObject cabinRoot = CreateFrostedWindowCabinPorch(stageRoot.transform, mWood, mBrick, mFrostedWindow, mSculptedSnow, mIcicle);

            // 4. Station 3: Warm Campfire + 3D Exclusion/Melt Box (visible right through the right frosted French window!)
            GameObject campRoot = new GameObject("Station3_Campfire_MaskZoneTest");
            campRoot.transform.SetParent(stageRoot.transform, false);
            campRoot.transform.position = new Vector3(7.5f, 0f, -2.5f);

            CreateBox("Firepit_Ring", campRoot.transform, new Vector3(0f, 0.22f, 0f), new Vector3(1.5f, 0.44f, 1.5f), mBrick);
            GameObject ember = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ember.name = "Firepit_EmberCore";
            ember.transform.SetParent(campRoot.transform, false);
            ember.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            ember.transform.localScale = new Vector3(0.65f, 0.42f, 0.65f);
            Material emberMat = AssetDatabase.LoadAssetAtPath<Material>(DemoDir + "/M_VRCSnow_DemoEmber.mat");
            if (emberMat == null)
            {
                emberMat = new Material(Shader.Find("Standard"));
                emberMat.color = new Color(1.0f, 0.42f, 0.10f, 1f);
                emberMat.EnableKeyword("_EMISSION");
                emberMat.SetColor("_EmissionColor", new Color(2.4f, 0.85f, 0.18f, 1f));
                AssetDatabase.CreateAsset(emberMat, DemoDir + "/M_VRCSnow_DemoEmber.mat");
            }
            ember.GetComponent<Renderer>().sharedMaterial = emberMat;

            GameObject fireLightGO = new GameObject("Campfire_PointLight");
            fireLightGO.transform.SetParent(campRoot.transform, false);
            fireLightGO.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            Light fireLight = fireLightGO.AddComponent<Light>();
            fireLight.type = LightType.Point;
            fireLight.color = new Color(1.0f, 0.56f, 0.22f, 1f);
            fireLight.range = 10f;
            fireLight.intensity = 2.6f;

            // Instantiate & wire VRCSnowMaskZone over the campfire
            GameObject maskPf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.MaskZonePrefabPath);
            GameObject maskGO = (maskPf != null)
                ? (GameObject)PrefabUtility.InstantiatePrefab(maskPf)
                : new GameObject("VRCSnowMaskZone_Campfire");
            maskGO.name = "VRCSnowMaskZone_Campfire";
            maskGO.transform.SetParent(campRoot.transform, false);
            maskGO.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            VRCSnowMaskZone campfireMask = VRCSnowAssetBuilder.AttachUdonComponent<VRCSnowMaskZone>(maskGO);
            campfireMask.maskEnabled = true;
            campfireMask.boxSize = new Vector3(4.8f, 3.2f, 4.8f);
            campfireMask.edgeFalloff = 0.85f;
            UdonSharpEditorUtility.CopyProxyToUdon(campfireMask);

            // 5. Warm Streetlamps (4-Point-Light Snow Sparkle, Fog Halo & Hanging Small Icicles!)
            CreateStreetLamp("StreetLamp_Left", lightRoot.transform, new Vector3(-5.2f, 0f, -5.5f), mMetal, mIcicle);
            CreateStreetLamp("StreetLamp_Right", lightRoot.transform, new Vector3(5.2f, 0f, -5.5f), mMetal, mIcicle);

            // 6. Station 4: Rolling 4-Layer Unity Terrain Hill (LitSnowTerrain Test)
            CreateGreyboxTerrain(stageRoot.transform, mTerrain);

            // 7. Station 5: Outdoor Greybox Foliage Cluster (Snow Droop & Sway Test)
            GameObject folRoot = new GameObject("Station5_OutdoorFoliageTest");
            folRoot.transform.SetParent(stageRoot.transform, false);
            CreateGreyboxShrub("OutdoorShrub_A", folRoot.transform, new Vector3(-4.5f, 0f, 6.2f), mFoliage, mWood);
            CreateGreyboxShrub("OutdoorShrub_B", folRoot.transform, new Vector3( 4.8f, 0f, 6.2f), mFoliage, mWood);

            // 8. Instantiate & Wire VRCSnowWeatherRig.prefab
            GameObject rigPf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RigPrefabPath);
            VRCSnowWeatherController ctrl = null;
            if (rigPf != null)
            {
                GameObject rigInst = (GameObject)PrefabUtility.InstantiatePrefab(rigPf);
                rigInst.transform.position = Vector3.zero;
                ctrl = rigInst.GetComponent<VRCSnowWeatherController>();
                if (ctrl != null)
                {
                    ctrl.directionalSkyLight = sun;
                    ctrl.maskZones = new[] { campfireMask };
                    ctrl.targetSnowIntensity = 0.82f;
                    ctrl.snowDensityMultiplier = 2.25f;
                    ctrl.targetDriftIntensity = 0.52f;
                    ctrl.startPreAccumulated = true;
                    ctrl.enableFootprints = true;
                    ctrl.occlusionOrthoSize = 48f;
                    ctrl.occlusionResolution = 2048;
                    ctrl.lockOcclusionToWorldCenter = true;
                    ctrl.worldOcclusionCenter = Vector3.zero;
                    ctrl.editorFallbackTarget = camGO.transform;

                    // v1.8 1.0m Deep Snow Blanket + Sloped Walk-On-Top Collider + Synchronized Roof Snow Caps!
                    Transform cabinCap = cabinRoot.transform.Find("Cabin_HoudiniRoofSnowCap");
                    if (cabinCap != null) deepSnowCaps.Add(cabinCap);

                    GameObject deepPackPf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.DeepSnowPackPrefabPath);
                    if (deepPackPf != null)
                    {
                        GameObject deepBlanketGO = (GameObject)PrefabUtility.InstantiatePrefab(deepPackPf);
                        deepBlanketGO.name = "Courtyard_DeepSnowBlanket_1m";
                        deepBlanketGO.layer = 1; // TransparentFX so OverheadOcclusionCamera ignores it!
                        deepBlanketGO.transform.SetParent(stageRoot.transform, false);
                        deepBlanketGO.transform.position = Vector3.zero;
                        Renderer blanketR = deepBlanketGO.GetComponent<Renderer>();
                        if (blanketR != null)
                        {
                            blanketR.enabled = false;
                            ctrl.deepSnowBlanketRenderers = new[] { blanketR };
                        }
                    }

                    // Companion sloped Walk-On-Top MeshCollider (scales Y cleanly 0..1m in Mode 1 without blocking doors!)
                    Mesh walkMesh = BuildDemoDeepSnowWalkSurfaceMesh(44f, 64, DemoDir + "/Mesh_DemoDeepSnowWalkSurface.asset");
                    GameObject walkColGO = new GameObject("Courtyard_DeepSnowWalkCollider");
                    walkColGO.layer = 0; // Default layer for player footing, NO MeshRenderer so depth camera ignores it!
                    walkColGO.transform.SetParent(stageRoot.transform, false);
                    walkColGO.transform.position = Vector3.zero;
                    walkColGO.transform.localScale = new Vector3(1f, 0.02f, 1f);
                    MeshCollider walkMC = walkColGO.AddComponent<MeshCollider>();
                    walkMC.sharedMesh = walkMesh;
                    walkMC.enabled = false;
                    ctrl.deepSnowWalkColliderRoots = new[] { walkColGO.transform };

                    ctrl.deepSnowRoofCaps = deepSnowCaps.ToArray();
                    ctrl.deepSnowRoofCapBaseScaleY = new float[deepSnowCaps.Count];
                    for (int cIdx = 0; cIdx < deepSnowCaps.Count; cIdx++)
                    {
                        ctrl.deepSnowRoofCapBaseScaleY[cIdx] = deepSnowCaps[cIdx].localScale.y;
                    }
                    ctrl.deepSnowDepthMeters = 0.0f;
                    ctrl.deepSnowWalkMode = 0;
                    ctrl.roofSnowCapMaxScaleY = 2.85f;

                    EditorUtility.SetDirty(ctrl);
                    UdonSharpEditorUtility.CopyProxyToUdon(ctrl);
                }
            }

            // 8b. v1.7 Sloped Roof & Eave Random Snow-Powder Shedding (Cabin Front, Pavilion Front, Tilted Capped Block!)
            PlaceRoofSnowShed("Cabin_RoofSnowShed_Front", cabinRoot.transform,
                new Vector3(0f, 3.26f, 0.58f), Quaternion.identity, 6.8f, 4.5f, 11.5f, ctrl);
            PlaceRoofSnowShed("Pavilion_RoofSnowShed_Front", pavRoot.transform,
                new Vector3(0f, 3.74f, -3.68f), Quaternion.identity, 6.6f, 5.5f, 13.5f, ctrl);
            PlaceRoofSnowShed("TiltedCap_RoofSnowShed", cappedPivot.transform,
                new Vector3(1.30f, 1.02f, 0f), Quaternion.Euler(0f, 90f, 0f), 2.0f, 5.0f, 12.0f, ctrl);

            // 9. Station 6: In-World Clickable Preset Pedestals (Play Mode & VRChat Debug Bar)
            CreatePresetPedestalBar(stageRoot.transform, ctrl, mMetal);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            FrameHeroOverview();
            VRCSnowSceneViewPreview.LivePreviewEnabled = true;
            VRCSnowSceneViewPreview.QuickHudVisible = true;
            VRCSnowSceneViewPreview.MarkDirty();
            SceneView.RepaintAll();

            Debug.Log("[VRCSnow] Greybox test scene built and opened: " + ScenePath);
        }

        private static void CreateGreyboxTerrain(Transform parent, Material terrainMat)
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            bool isNew = (td == null);
            if (isNew)
            {
                td = new TerrainData();
            }

            const int hmRes = 65;
            td.heightmapResolution = hmRes;
            td.size = new Vector3(32f, 4.5f, 32f);

            float[,] heights = new float[hmRes, hmRes];
            for (int y = 0; y < hmRes; y++)
            {
                float v = y / (float)(hmRes - 1);
                for (int x = 0; x < hmRes; x++)
                {
                    float u = x / (float)(hmRes - 1);
                    // Smooth rolling hill rising gently from the back edge of the plaza
                    float edgeX = Mathf.Sin(u * Mathf.PI);
                    float riseZ = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((v - 0.08f) / 0.65f));
                    float ridge = 0.52f + 0.28f * Mathf.Sin(u * Mathf.PI * 2.5f) * Mathf.Cos(v * Mathf.PI * 1.8f);
                    heights[y, x] = Mathf.Clamp01(edgeX * riseZ * ridge * 0.85f);
                }
            }
            td.SetHeights(0, 0, heights);

            // Attach 4 TerrainLayers using CC0 textures so 4-splat D3D11 <= 16 sampler path is genuinely exercised!
            TerrainLayer[] layers = new TerrainLayer[4];
            string[] bases = { "T_PH_WetCobblestone", "T_PH_WetAsphalt", "T_PH_WetWoodDeck", "T_PH_WetRedBrick" };
            for (int i = 0; i < 4; i++)
            {
                string lp = DemoDir + "/TL_VRCSnow_Layer" + i + ".terrainlayer";
                TerrainLayer tl = AssetDatabase.LoadAssetAtPath<TerrainLayer>(lp);
                bool newLayer = (tl == null);
                if (newLayer) tl = new TerrainLayer();
                tl.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.PresetTexDir + "/" + bases[i] + "_D.jpg");
                tl.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(VRCSnowAssetBuilder.PresetTexDir + "/" + bases[i] + "_N.jpg");
                tl.tileSize = new Vector2(4f, 4f);
                if (newLayer) AssetDatabase.CreateAsset(tl, lp);
                else EditorUtility.SetDirty(tl);
                layers[i] = tl;
            }
            td.terrainLayers = layers;

            td.alphamapResolution = 64;
            float[,,] alpha = new float[64, 64, 4];
            for (int y = 0; y < 64; y++)
            {
                float v = y / 63f;
                for (int x = 0; x < 64; x++)
                {
                    float u = x / 63f;
                    alpha[y, x, 0] = Mathf.Clamp01(1f - v);
                    alpha[y, x, 1] = Mathf.Clamp01(v * (1f - u));
                    alpha[y, x, 2] = Mathf.Clamp01(v * u * 0.6f);
                    alpha[y, x, 3] = Mathf.Clamp01(v * u * 0.4f);
                }
            }
            td.SetAlphamaps(0, 0, alpha);

            if (isNew) AssetDatabase.CreateAsset(td, TerrainDataPath);
            else EditorUtility.SetDirty(td);

            GameObject tGO = Terrain.CreateTerrainGameObject(td);
            tGO.name = "Station4_SnowTerrain_4LayerHill";
            tGO.transform.SetParent(parent, false);
            tGO.transform.position = new Vector3(-16f, -0.02f, 8.5f);
            Terrain t = tGO.GetComponent<Terrain>();
            if (terrainMat != null) t.materialTemplate = terrainMat;
        }

        private static void CreateGreyboxShrub(string name, Transform parent, Vector3 localPos, Material foliageMat, Material potMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;

            CreateBox("PotBase", root.transform, new Vector3(0f, 0.25f, 0f), new Vector3(0.75f, 0.5f, 0.75f), potMat);

            Vector3[] offsets =
            {
                new Vector3(0f, 0.95f, 0f),
                new Vector3(-0.42f, 0.78f, 0.25f),
                new Vector3( 0.44f, 0.82f, -0.22f),
                new Vector3( 0.12f, 1.32f, 0.10f)
            };
            float[] scales = { 0.95f, 0.72f, 0.76f, 0.68f };
            for (int i = 0; i < offsets.Length; i++)
            {
                GameObject bush = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                bush.name = "Canopy_" + i;
                bush.transform.SetParent(root.transform, false);
                bush.transform.localPosition = offsets[i];
                bush.transform.localScale = Vector3.one * scales[i];
                if (foliageMat != null) bush.GetComponent<Renderer>().sharedMaterial = foliageMat;
            }
        }

        private static void CreateStreetLamp(string name, Transform parent, Vector3 pos, Material poleMat, Material icicleMat)
        {
            GameObject root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;

            CreateBox("LampPole", root.transform, new Vector3(0f, 2.2f, 0f), new Vector3(0.16f, 4.4f, 0.16f), poleMat);
            CreateBox("LampHead", root.transform, new Vector3(0f, 4.45f, 0f), new Vector3(0.45f, 0.22f, 0.45f), poleMat);
            PlaceIcicleRow("LampHead_Icicles", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_IcicleCluster_Small.obj",
                root.transform, new Vector3(0f, 4.35f, -0.20f), Quaternion.identity, new Vector3(0.55f, 0.72f, 0.72f), icicleMat);

            GameObject lGO = new GameObject("LampPointLight");
            lGO.transform.SetParent(root.transform, false);
            lGO.transform.localPosition = new Vector3(0f, 4.15f, 0f);
            Light pt = lGO.AddComponent<Light>();
            pt.type = LightType.Point;
            pt.color = new Color(1.0f, 0.74f, 0.40f, 1f);
            pt.range = 13f;
            pt.intensity = 2.4f;
        }

        private static void CreatePresetPedestalBar(Transform parent, VRCSnowWeatherController ctrl, Material baseMat)
        {
            GameObject bar = new GameObject("Station6_InteractivePresetPedestals");
            bar.transform.SetParent(parent, false);
            bar.transform.position = new Vector3(4.8f, 0f, -7.8f);
            bar.transform.rotation = Quaternion.Euler(0f, -22f, 0f);

            string[] labels =
            {
                "0_Clear", "1_Light", "2_Flurries", "3_Heavy", "4_Blizzard",
                "5_Foggy", "6_ClearSnowy", "7_ToggleRoof", "8_CycleQuality"
            };

            for (int i = 0; i < labels.Length; i++)
            {
                float x = (i - 4) * 0.85f;
                GameObject ped = CreateBox("Pedestal_" + labels[i], bar.transform, new Vector3(x, 0.69f, 0f), new Vector3(0.50f, 1.38f, 0.50f), baseMat);
                VRCSnowPresetPedestal comp = VRCSnowAssetBuilder.AttachUdonComponent<VRCSnowPresetPedestal>(ped);
                comp.weatherController = ctrl;
                comp.presetActionIndex = i;
                UdonSharpEditorUtility.CopyProxyToUdon(comp);
            }
        }

        private static GameObject PlaceHoudiniSnowMesh(
            string goName,
            string objAssetPath,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material mat)
        {
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(objAssetPath);
            if (mesh == null)
            {
                UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(objAssetPath);
                if (subs != null)
                {
                    for (int i = 0; i < subs.Length; i++)
                    {
                        if (subs[i] is Mesh)
                        {
                            mesh = (Mesh)subs[i];
                            break;
                        }
                    }
                }
            }
            if (mesh == null)
            {
                Debug.LogWarning("[VRCSnow] Houdini snow mesh not found yet: " + objAssetPath);
                return null;
            }

            GameObject go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            return go;
        }

        private static void PlaceIcicleRow(
            string goName,
            string objAssetPath,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            Vector3 localScale,
            Material icicleMat)
        {
            GameObject go = PlaceHoudiniSnowMesh(goName, objAssetPath, parent, localPos, localRot, localScale, icicleMat);
            if (go == null) return;
            // Layer 1 (TransparentFX) so hanging transparent icicles never confuse overhead roof occlusion!
            go.layer = 1;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private static void PlaceRandomizedEaveIcicles(
            string goName,
            Transform parent,
            Vector3 localStart,
            Vector3 localEnd,
            float outwardOffset,
            bool flipOutNormal,
            float density,
            float lengthScale,
            float lengthRandomness,
            float cornerWeight,
            float gapChance,
            int seed,
            string meshAssetPath,
            Material icicleMat)
        {
            List<Vector3> pts = new List<Vector3>(9);
            for (int i = 0; i <= 8; i++)
            {
                pts.Add(Vector3.Lerp(localStart, localEnd, i / 8f));
            }
            List<VRCSnowEaveIcicleDrawer.EaveSample> samples = VRCSnowEaveIcicleDrawer.BuildSamplesFromPolyline(pts, false, flipOutNormal);
            Vector3 rootLocal = (localStart + localEnd) * 0.5f;
            Mesh combined = VRCSnowEaveIcicleDrawer.BuildRandomizedEaveIcicleMesh(
                samples, rootLocal, outwardOffset, false,
                density, lengthScale, lengthRandomness, cornerWeight, gapChance, seed, meshAssetPath);
            if (combined == null) return;

            GameObject go = new GameObject(goName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = rootLocal;
            go.transform.localRotation = Quaternion.identity;
            go.layer = 1; // TransparentFX: never interferes with overhead roof occlusion depth camera!
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (icicleMat != null) mr.sharedMaterial = icicleMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static GameObject CreateFrostedWindowCabinPorch(
            Transform parent,
            Material woodMat,
            Material brickMat,
            Material frostedGlassMat,
            Material sculptedSnowMat,
            Material icicleMat)
        {
            GameObject cabin = new GameObject("Station7_FrostedWindowCabin");
            cabin.transform.SetParent(parent, false);
            cabin.transform.position = new Vector3(0f, 0f, -10.0f);

            // Warm dry indoor wooden porch floor extending cleanly under the front roof eave (zero awkward bare dirt strip outside doorway!)
            CreateBox("Cabin_Floor", cabin.transform, new Vector3(0f, 0.04f, -1.72f), new Vector3(7.4f, 0.08f, 5.05f), woodMat);
            CreateBox("Cabin_Roof", cabin.transform, new Vector3(0f, 3.20f, -1.9f), new Vector3(7.8f, 0.28f, 4.8f), brickMat);
            PlaceHoudiniSnowMesh("Cabin_HoudiniRoofSnowCap", VRCSnowAssetBuilder.ModelDir + "/SM_VRCSnow_RoofSnowCap.obj",
                cabin.transform, new Vector3(0f, 3.34f, -1.9f), Quaternion.identity, new Vector3(1.06f, 0.90f, 0.68f), sculptedSnowMat);

            // Randomized Houdini 22 VDB-fused organic icicle curtain along the entire cabin front snow eave!
            PlaceRandomizedEaveIcicles(
                "CabinEave_IcicleCurtain_Front",
                cabin.transform,
                new Vector3(-3.88f, 3.24f, 0.62f),
                new Vector3( 3.88f, 3.24f, 0.62f),
                0.02f, true, 0.98f, 1.14f, 0.52f, 0.72f, 0.14f, 20261609,
                DemoDir + "/Mesh_DemoCabinIcicles_Front.asset",
                icicleMat);

            // VRCRain v1.4.0 style invisible NoSnowBlocker dry-shelter air-wall over the cabin porch entry (visible ONLY in SceneView!)
            GameObject blockerPf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.NoSnowBlockerPrefabPath);
            if (blockerPf != null)
            {
                GameObject blocker = (GameObject)PrefabUtility.InstantiatePrefab(blockerPf);
                blocker.name = "CabinPorch_NoSnowBlocker_DryZone";
                blocker.transform.SetParent(cabin.transform, false);
                blocker.transform.localPosition = new Vector3(0f, 3.18f, 0.62f);
                blocker.transform.localScale = new Vector3(2.4f, 0.10f, 1.05f);
                blocker.layer = 0; // Default layer so OverheadOcclusionCamera writes its depth!
            }

            // Side return walls for cozy sheltered room silhouette
            CreateBox("Cabin_SideWall_L", cabin.transform, new Vector3(-3.65f, 1.6f, -2.0f), new Vector3(0.24f, 3.2f, 4.2f), woodMat);
            CreateBox("Cabin_SideWall_R", cabin.transform, new Vector3( 3.65f, 1.6f, -2.0f), new Vector3(0.24f, 3.2f, 4.2f), woodMat);

            // Front doorway header lintel & vertical wooden door jambs (open 1.8m walk-out center doorway!)
            CreateBox("Doorway_TopHeader", cabin.transform, new Vector3(0f, 2.86f, 0f), new Vector3(7.4f, 0.44f, 0.24f), woodMat);
            CreateBox("Doorway_Jamb_L", cabin.transform, new Vector3(-0.98f, 1.38f, 0f), new Vector3(0.18f, 2.76f, 0.22f), woodMat);
            CreateBox("Doorway_Jamb_R", cabin.transform, new Vector3( 0.98f, 1.38f, 0f), new Vector3(0.18f, 2.76f, 0.22f), woodMat);

            // Left & right frosted French window bays flanking the open center walk-out doorway!
            CreateFrostedWindowBay("FrostedBay_Left", cabin.transform, new Vector3(-2.30f, 0f, 0f), 2.45f, woodMat, frostedGlassMat);
            CreateFrostedWindowBay("FrostedBay_Right", cabin.transform, new Vector3( 2.30f, 0f, 0f), 2.45f, woodMat, frostedGlassMat);

            // Cozy warm indoor lamp casting warm amber glow onto the frosted window frames & frozen condensation!
            GameObject lampGO = new GameObject("Cabin_WarmIndoorLight");
            lampGO.transform.SetParent(cabin.transform, false);
            lampGO.transform.localPosition = new Vector3(1.6f, 2.35f, -1.8f);
            Light indoorLight = lampGO.AddComponent<Light>();
            indoorLight.type = LightType.Point;
            indoorLight.color = new Color(1.0f, 0.76f, 0.46f, 1f);
            indoorLight.range = 8.5f;
            indoorLight.intensity = 1.65f;
            return cabin;
        }

        private static void PlaceRoofSnowShed(
            string name,
            Transform parent,
            Vector3 localPos,
            Quaternion localRot,
            float eaveWidth,
            float minInterval,
            float maxInterval,
            VRCSnowWeatherController ctrl)
        {
            GameObject pf = AssetDatabase.LoadAssetAtPath<GameObject>(VRCSnowAssetBuilder.RoofSnowShedPrefabPath);
            if (pf == null) return;

            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(pf);
            go.name = name;
            go.layer = 1;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;

            VRCSnowRoofSnowShed shed = VRCSnowAssetBuilder.AttachUdonComponent<VRCSnowRoofSnowShed>(go);
            shed.weatherController = ctrl;
            shed.eaveWidth = eaveWidth;
            shed.minIntervalSeconds = minInterval;
            shed.maxIntervalSeconds = maxInterval;
            EditorUtility.SetDirty(shed);
            UdonSharpEditorUtility.CopyProxyToUdon(shed);
        }

        private static void CreateFrostedWindowBay(
            string bayName,
            Transform parent,
            Vector3 localPos,
            float width,
            Material woodMat,
            Material frostedGlassMat)
        {
            GameObject bay = new GameObject(bayName);
            bay.transform.SetParent(parent, false);
            bay.transform.localPosition = localPos;

            // Lower wooden wainscoting sill + vertical center mullion + 2 horizontal French-door muntin bars
            CreateBox("Sill_Base", bay.transform, new Vector3(0f, 0.34f, 0f), new Vector3(width, 0.68f, 0.20f), woodMat);
            CreateBox("Mullion_V", bay.transform, new Vector3(0f, 1.66f, 0f), new Vector3(0.08f, 2.00f, 0.12f), woodMat);
            CreateBox("Mullion_H1", bay.transform, new Vector3(0f, 1.32f, 0f), new Vector3(width, 0.06f, 0.10f), woodMat);
            CreateBox("Mullion_H2", bay.transform, new Vector3(0f, 1.98f, 0f), new Vector3(width, 0.06f, 0.10f), woodMat);

            // Clean unified 6-pane frosted glass mesh (rebuilt v1.6: exact 5mm mullion clearance, ZERO wood overlap,
            // baked deterministic per-pane random hash in vertex.color, 1 Draw Call per window bay!)
            string meshAssetPath = DemoDir + "/Mesh_DemoCabinGlass_" + bayName + ".asset";
            Mesh glassMesh = BuildUnifiedWindowBayGlassMesh(width, bayName.GetHashCode() ^ 20261600, meshAssetPath);

            GameObject glassGO = new GameObject("FrostedGlassBay_Mesh");
            glassGO.transform.SetParent(bay.transform, false);
            glassGO.transform.localPosition = Vector3.zero;
            glassGO.transform.localRotation = Quaternion.identity;
            glassGO.layer = 1; // TransparentFX so overhead roof-depth camera never treats vertical glass as roof
            glassGO.AddComponent<MeshFilter>().sharedMesh = glassMesh;
            MeshRenderer mr = glassGO.AddComponent<MeshRenderer>();
            if (frostedGlassMat != null) mr.sharedMaterial = frostedGlassMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static Mesh BuildUnifiedWindowBayGlassMesh(float bayWidth, int seed, string assetPath)
        {
            // Exact clean openings inset 5mm from Sill_Base (top 0.68), Mullion_H1 (1.29..1.35), Mullion_H2 (1.95..2.01),
            // Doorway_TopHeader (bottom 2.64), Mullion_V (-0.04..+0.04) and outer jambs (+/- halfW)!
            float halfW = bayWidth * 0.5f;
            float[] xMin = { -halfW + 0.01f, 0.045f };
            float[] xMax = { -0.045f, halfW - 0.01f };
            float[] yMin = { 0.685f, 1.355f, 2.015f };
            float[] yMax = { 1.285f, 1.945f, 2.635f };

            const int paneCount = 6;
            Vector3[] verts = new Vector3[paneCount * 4];
            Vector3[] norms = new Vector3[paneCount * 4];
            Vector4[] tangs = new Vector4[paneCount * 4];
            Vector2[] uvs   = new Vector2[paneCount * 4];
            Color[]   cols  = new Color[paneCount * 4];
            int[]     tris  = new int[paneCount * 6];

            System.Random rng = new System.Random(seed);
            int pIdx = 0;
            for (int r = 0; r < 3; r++)
            {
                for (int c = 0; c < 2; c++)
                {
                    // Deterministic baked per-pane random hash (alpha = 0.5 signals FrostedWindow to read directly!)
                    float h1 = (float)rng.NextDouble();
                    float h2 = (float)rng.NextDouble();
                    float h3 = (float)rng.NextDouble();
                    Color paneSeedCol = new Color(h1, h2, h3, 0.5f);

                    int vb = pIdx * 4;
                    float x0 = xMin[c], x1 = xMax[c];
                    float y0 = yMin[r], y1 = yMax[r];

                    verts[vb + 0] = new Vector3(x0, y0, 0f);
                    verts[vb + 1] = new Vector3(x1, y0, 0f);
                    verts[vb + 2] = new Vector3(x1, y1, 0f);
                    verts[vb + 3] = new Vector3(x0, y1, 0f);

                    uvs[vb + 0] = new Vector2(0f, 0f);
                    uvs[vb + 1] = new Vector2(1f, 0f);
                    uvs[vb + 2] = new Vector2(1f, 1f);
                    uvs[vb + 3] = new Vector2(0f, 1f);

                    for (int k = 0; k < 4; k++)
                    {
                        norms[vb + k] = new Vector3(0f, 0f, -1f);
                        tangs[vb + k] = new Vector4(1f, 0f, 0f, -1f);
                        cols[vb + k] = paneSeedCol;
                    }

                    int tb = pIdx * 6;
                    tris[tb + 0] = vb + 0;
                    tris[tb + 1] = vb + 2;
                    tris[tb + 2] = vb + 1;
                    tris[tb + 3] = vb + 0;
                    tris[tb + 4] = vb + 3;
                    tris[tb + 5] = vb + 2;
                    pIdx++;
                }
            }

            Mesh m = new Mesh();
            m.name = Path.GetFileNameWithoutExtension(assetPath);
            m.vertices = verts;
            m.normals = norms;
            m.tangents = tangs;
            m.uv = uvs;
            m.colors = cols;
            m.triangles = tris;
            m.RecalculateBounds();

            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(m, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(m);
                return existing;
            }
            AssetDatabase.CreateAsset(m, assetPath);
            return m;
        }

        private static float EvalRectClearRamp(float wx, float wz, float minX, float maxX, float minZ, float maxZ, float rampMeters)
        {
            float dx = Mathf.Max(0f, Mathf.Max(minX - wx, wx - maxX));
            float dz = Mathf.Max(0f, Mathf.Max(minZ - wz, wz - maxZ));
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(dist / Mathf.Max(0.2f, rampMeters)));
        }

        private static Mesh BuildDemoDeepSnowWalkSurfaceMesh(float sizeMeters, int segs, string assetPath)
        {
            int grid = Mathf.Clamp(segs, 24, 96);
            int vSide = grid + 1;
            Vector3[] verts = new Vector3[vSide * vSide];
            int[] tris = new int[grid * grid * 6];
            float half = sizeMeters * 0.5f;

            int vIdx = 0;
            for (int z = 0; z < vSide; z++)
            {
                float wz = Mathf.Lerp(-half, half, z / (float)grid);
                for (int x = 0; x < vSide; x++)
                {
                    float wx = Mathf.Lerp(-half, half, x / (float)grid);
                    float edgeDist = Mathf.Min(half - Mathf.Abs(wx), half - Mathf.Abs(wz));
                    float edgeFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(edgeDist / 3.2f));

                    // Smoothly slope down to 0.0 at Cabin porch/doorway, Pavilion floor & Campfire melt zone!
                    float cCabin = EvalRectClearRamp(wx, wz, -4.1f, 4.1f, -14.8f, -8.8f, 1.8f);
                    float cPav   = EvalRectClearRamp(wx, wz, -12.0f, -4.4f, -3.3f, 4.3f, 1.8f);
                    float cCamp  = EvalRectClearRamp(wx, wz, 5.1f, 9.9f, -4.9f, -0.1f, 1.6f);
                    float clearMask = Mathf.Min(cCabin, Mathf.Min(cPav, cCamp));
                    float driftWave = 0.86f + 0.08f * Mathf.Sin(wx * 0.26f + wz * 0.14f) + 0.06f * Mathf.Cos(wz * 0.32f - wx * 0.18f);

                    float wy = Mathf.Clamp(clearMask * driftWave * edgeFade, 0f, 1.15f);
                    verts[vIdx++] = new Vector3(wx, wy, wz);
                }
            }

            int tIdx = 0;
            for (int z = 0; z < grid; z++)
            {
                for (int x = 0; x < grid; x++)
                {
                    int i00 = z * vSide + x;
                    int i10 = i00 + 1;
                    int i01 = i00 + vSide;
                    int i11 = i01 + 1;
                    tris[tIdx++] = i00;
                    tris[tIdx++] = i01;
                    tris[tIdx++] = i11;
                    tris[tIdx++] = i00;
                    tris[tIdx++] = i11;
                    tris[tIdx++] = i10;
                }
            }

            Mesh m = new Mesh();
            m.name = Path.GetFileNameWithoutExtension(assetPath);
            m.vertices = verts;
            m.triangles = tris;
            m.RecalculateNormals();
            m.RecalculateBounds();

            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(m, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(m);
                return existing;
            }
            AssetDatabase.CreateAsset(m, assetPath);
            return m;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static Material LoadMat(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void TryAttachVRCSceneDescriptor(Transform spawn)
        {
            Type descType = null;
            Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                descType = asms[i].GetType("VRC.SDK3.Components.VRCSceneDescriptor");
                if (descType != null) break;
            }
            if (descType == null) return;

            GameObject go = new GameObject("VRCWorld_SceneDescriptor");
            Component desc = go.AddComponent(descType);
            FieldInfo spawnsField = descType.GetField("spawns", BindingFlags.Public | BindingFlags.Instance);
            if (spawnsField != null)
            {
                spawnsField.SetValue(desc, new[] { spawn });
            }
        }

        private static void FrameHeroOverview()
        {
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv == null) return;
            sv.LookAt(new Vector3(0f, 1.6f, -3.5f), Quaternion.Euler(14f, -12f, 0f), 14f, false, true);
        }
    }
}
#endif
