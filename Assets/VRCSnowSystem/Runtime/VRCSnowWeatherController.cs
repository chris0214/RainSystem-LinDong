using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace VRCSnow
{
    /// <summary>
    /// Master PCVR snow weather controller for VRCSnowSystem v1.0.
    /// Drives global _UdonVRCSnow_* uniforms, overhead roof-occlusion depth snapshots,
    /// up to 4 movable 3D exclusion/melt boxes, optional CloudSky / CloudSkyLite sync,
    /// multiplayer Manual UdonSynced presets, and local per-player quality scaling.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VRCSnowWeatherController : UdonSharpBehaviour
    {
        [Header("1. Weather Target State (6+1 Presets / CloudSky Bridge)")]
        [Range(0f, 1f)] public float targetSnowIntensity = 0.82f;
        [Min(0.1f)] public float snowDensityMultiplier = 2.25f;
        [Range(0f, 1f)] public float targetDriftIntensity = 0.52f;
        public Vector3 targetWindVelocity = new Vector3(2.2f, 0f, 1.1f);
        [Min(0f)] public float targetTurbulence = 0.65f;
        public Color targetSkyAmbientTint = new Color(0.84f, 0.90f, 0.98f, 1f);
        [Min(0f)] public float targetSubsurfaceBoost = 1.25f;

        [Header("2. Surface Accumulation, Melting & Style")]
        [Tooltip("When enabled, surface snow builds up during snowfall and melts slowly when snowfall stops.")]
        public bool autoAccumulateFromSnowfall = true;
        [Tooltip("Manual snow cover target when autoAccumulateFromSnowfall is OFF (great for sunny post-storm winter worlds!).")]
        [Range(0f, 1f)] public float manualSnowAccumulation = 0.82f;
        public float snowTransitionSpeed = 0.55f;
        public float snowAccumulateSpeed = 0.08f;
        public float snowMeltSpeed = 0.04f;
        public bool startPreAccumulated = true;
        [Range(0f, 1f)] public float windBuildupWeight = 0.55f;
        [Min(0f)] public float globalGlimmerIntensity = 0.72f;
        [Range(0f, 1f)] public float globalBreakupContrast = 0.45f;
        [Tooltip("Global snow ground/prop coverage: 0.6=sparse dusting, 1.0=natural patchy cobbles, 1.6~2.0=100% full unbroken snow blanket (up to 4.0 via custom numeric entry).")]
        [Min(0f)] public float globalSnowCoverage = 1.02f;
        [Tooltip("Global snow blanket thickness: 0.3=thin frost rime, 0.8=balanced cushion, 1.4~2.0=deep plush snow blanket (up to 4.0 via custom numeric entry).")]
        [Min(0f)] public float globalSnowThickness = 0.82f;
        [Tooltip("Extreme physical deep snow depth in meters: 0.0m=normal snow, 0.4m=calf-deep, 0.7m=knee-deep, 1.0m=waist-deep snowdrifts.")]
        [Range(0f, 1.0f)] public float deepSnowDepthMeters = 0.0f;
        [Tooltip("0 = Wade-Through (趟雪埋腿开深沟, carve up to 0.88m trench), 1 = Walk-On-Top (踩在厚雪顶上, rises walkable collider & carves 25cm craters).")]
        [Range(0, 1)] public int deepSnowWalkMode = 0;
        [Tooltip("Vertical scale multiplier for linked 3D roof snow caps when deepSnowDepthMeters reaches 1.0m.")]
        [Range(1.0f, 4.0f)] public float roofSnowCapMaxScaleY = 2.85f;

        [Header("3. Camera-Centric Snow Rig & Renderers")]
        public Transform snowRigAnchor;
        public Transform heroEmitterAnchor;
        public float heroEmitterHeightOffset = 2.6f;
        public float windUpstreamLeadFactor = 0.45f;
        public Transform editorFallbackTarget;
        public Renderer gpuSnowVolumeRenderer;
        public Renderer parallaxSnowShellsRenderer;
        public Renderer driftingSnowRenderer;
        public Renderer volumetricSnowFogRenderer;

        [Header("4. Optional Near-Field Hero Snowflake Particles (Ultra Tier)")]
        public ParticleSystem heroSnowflakeParticles;
        public float maxHeroEmission = 420f;

        [Header("5. Overhead Height-Depth Roof Occlusion")]
        public bool useOverheadOcclusion = true;
        public Camera occlusionDepthCamera;
        public RenderTexture occlusionDepthTexture;
        [Min(4f)] public float occlusionCameraHeight = 64f;
        [Min(2f)] public float occlusionOrthoSize = 48f;
        [Min(64)] public int occlusionResolution = 2048;
        [Min(0.02f)] public float occlusionRefreshInterval = 0.15f;
        [Tooltip("Static World Optimization: only re-render the depth camera on spawn, teleport, or moving beyond threshold (0 extra camera passes during normal walking!).")]
        public bool staticWorldOcclusion = true;
        [Tooltip("Lock overhead occlusion camera to a fixed world center so distant pavilions/buildings NEVER lose dry shelter when walking or zooming far away (ideal for worlds <= 96x96m).")]
        public bool lockOcclusionToWorldCenter = false;
        public Vector3 worldOcclusionCenter = Vector3.zero;
        [Range(2f, 28f)] public float staticOcclusionMoveThreshold = 14f;
        [Min(0f)] public float occlusionSurfaceBias = 0.30f;
        [Min(0.01f)] public float occlusionVerticalSoftness = 0.34f;

        [Header("5b. Persistent Multiplayer Avatar-Snow Footprints & Puff")]
        public bool enableFootprints = true;
        public RenderTexture footprintTrailA;
        public RenderTexture footprintTrailB;
        public Material footprintAccumulateMaterial;
        [Range(8f, 32f)] public float footprintSpanMeters = 18f;
        [Range(0.06f, 0.22f)] public float footprintRadiusMeters = 0.092f;
        [Range(0.001f, 0.08f)] public float footprintRefillRate = 0.0045f;
        public ParticleSystem footSnowPuffParticles;
        [Range(4, 24)] public int footSnowPuffBurstCount = 10;
        [Tooltip("Optional legacy billboard ground drift (OFF by default: v1.2 uses true 3D Raymarch ground spindrift!).")]
        public bool useLegacyBillboardDrift = false;

        [Header("5c. 1.0m Deep Snow Blanket, Walk Colliders & Roof Snow Caps")]
        public Renderer[] deepSnowBlanketRenderers;
        public Transform[] deepSnowWalkColliderRoots;
        public Transform[] deepSnowRoofCaps;
        public float[] deepSnowRoofCapBaseScaleY;

        [Header("6. Custom 3D Snow Exclusion / Melt Zones (Up to 4 Boxes)")]
        [Tooltip("Assign VRCSnowMaskZone objects to clear snow indoors, under warm overhangs, or around campfires.")]
        public VRCSnowMaskZone[] maskZones;

        [Header("7. CloudSky / CloudSkyLite Bridge (Zero Hard Dependency)")]
        [Tooltip("0 = Standalone, 1 = VRCSnow drives CloudSky/Lite, 2 = Follow CloudSky/Lite")]
        [Range(0, 2)] public int cloudSkySyncMode = 0;
        [Tooltip("Optional skybox override; leave null to auto-use RenderSettings.skybox.")]
        public Material linkedSkyMaterial;
        [Tooltip("Optional directional sun/moon light reference for validator & future extensions.")]
        public Light directionalSkyLight;
        [Tooltip("Drive mode only. Write snow to _WeatherPrecip.y. Follow mode reads the snow channel independently.")]
        public bool driveCloudSkySnowChannel = false;

        [Header("8. Multiplayer Network Sync & Local Quality Tier")]
        [Tooltip("Sync weather presets, snow density, accumulation, wind & turbulence across all players.")]
        public bool syncWeatherOverNetwork = true;
        [Tooltip("Local per-player performance tier (NEVER synced): 0=Ultra, 1=Balanced, 2=VR Lite")]
        [Range(0, 2)] public int qualityTier = 0;

#if UNITY_EDITOR
        // Editor Play-Mode sky material snapshot (restores original skybox cleanly on Play exit)
        private Material _modifiedSkySnapshotMat;
        private bool _hasSkySnapshot;
        private Vector4 _origSkyWind;
        private float _origSkyCoverage;
        private Vector4 _origSkyPrecip;
        private Color _origSkyCloudTint;
#endif

        // Multiplayer Manual-Synced Weather State (0 continuous bandwidth; syncs only on change)
        [UdonSynced] private float _syncedSnowIntensity = 0.82f;
        [UdonSynced] private float _syncedDensityMultiplier = 2.25f;
        [UdonSynced] private float _syncedDriftIntensity = 0.52f;
        [UdonSynced] private bool _syncedAutoAccumulate = true;
        [UdonSynced] private float _syncedManualAccumulation = 0.82f;
        [UdonSynced] private Vector3 _syncedWindVelocity = new Vector3(2.2f, 0f, 1.1f);
        [UdonSynced] private float _syncedTurbulence = 0.65f;
        [UdonSynced] private Color _syncedSkyTint = new Color(0.84f, 0.90f, 0.98f, 1f);
        [UdonSynced] private float _syncedSubsurfaceBoost = 1.25f;
        [UdonSynced] private float _syncedSnowCoverage = 1.02f;
        [UdonSynced] private float _syncedSnowThickness = 0.82f;
        [UdonSynced] private float _syncedDeepSnowDepth = 0.0f;
        [UdonSynced] private int _syncedDeepSnowWalkMode = 0;

        private float _baseOcclusionRefreshInterval = 0.15f;

        // Runtime smoothed weather states
        private float _currentSnow;
        private float _currentAccumulation;
        private float _currentDrift;
        private Vector3 _currentWind;
        private float _currentTurbulence;
        private Color _currentSkyTint;
        private float _currentSubsurface;
        private float _currentSnowCoverage = 1.02f;
        private float _currentSnowThickness = 0.82f;
        private float _currentDeepSnowDepth = 0.0f;

        // Overhead camera throttling & frame-exact origin tracking
        private float _occTimer;
        private float _lastSnappedX = -99999f;
        private float _lastSnappedY = -99999f;
        private float _lastSnappedZ = -99999f;
        private float _lastCapturedOrthoSize = -1f;
        private float _lastCapturedCameraHeight = -1f;
        private float _lastCapturedFarClip = 200f;
        private Vector3 _lastCapturedWorldCenter;
        private bool _lastCapturedLockCenter;
        private Vector3 _committedCaptureOrigin;
        private bool _hasCommittedOrigin;
        private bool _cameraRenderedThisFrame;
        private bool _pendingForcedCapture;
        private int _captureRenderFrame = -1;
        private int _startFrameCount = -1;
        private bool _didPostSpawnCapture;

        // Cached VRCShader global property IDs (MUST start with _Udon)
        private bool _idsInitialized;
        private int _idParams;
        private int _idWind;
        private int _idSkyTint;
        private int _idStyle;
        private int _idCover;
        private int _idQualityTier;
        private int _idOccOrigin;
        private int _idOccRange;
        private int _idOccDepthTex;
        private int _idOccDepthTexelSize;
        private Material _cachedSkyCheckMat;
        private bool _skyIsFullCloudSky;
        private bool _skyHasCoverage;
        private bool _skyIsCloudSkyLite;
        private bool _skyHasWind;
        private bool _skyHasSunColor;
        private bool _skyHasCloudTint;
        private int _idMaskPos0;
        private int _idMaskExt0;
        private int _idMaskPos1;
        private int _idMaskExt1;
        private int _idMaskPos2;
        private int _idMaskExt2;
        private int _idMaskPos3;
        private int _idMaskExt3;
        private int _idTrailTex;
        private int _idTrailOrigin;
        private int _idTrailDeltaUV;
        private int _idStamp0;
        private int _idStamp1;
        private int _idStamp2;
        private int _idStamp3;
        private int _idStamp4;
        private int _idStamp5;
        private int _idStamp6;
        private int _idStamp7;

        // Pre-allocated UdonSharp-safe footprint tracking buffers (zero per-frame GC allocation)
        private VRCPlayerApi[] _playerCache = new VRCPlayerApi[80];
        private int[] _remoteStampIds = new int[80];
        private Vector3[] _remoteLastStampPos = new Vector3[80];
        private int _remoteStampRRCursor;
        private Vector4[] _stampSlots = new Vector4[8];
        private Collider[] _cachedWalkColliders;
        private bool _hasInitialRemoteSync;
        private float _refillDecayAccum;
        private int _trailPingPong;
        private bool _trailInitialized;
        private float _trailOriginX;
        private float _trailOriginY;
        private float _trailOriginZ;
        private RenderTexture _activeTrailRT;
        private Vector3 _lastLocalFootRoot;
        private bool _hasLastLocalFootRoot;
        private float _strideAccumDist;
        private float _walkStepAccum;
        private bool _walkFootToggle;
        private float _lastPuffTime = -10f;
        private bool _puffFootToggle;
        private bool _hasLastLeftStamp;
        private Vector3 _lastLeftStampPos;
        private bool _leftWasPlanted;
        private bool _hasLastRightStamp;
        private Vector3 _lastRightStampPos;
        private bool _rightWasPlanted;

        private VRCPlayerApi _localPlayer;

        private void Start()
        {
            InitShaderPropertyIDs();
            _localPlayer = Networking.LocalPlayer;
            _baseOcclusionRefreshInterval = Mathf.Max(0.05f, occlusionRefreshInterval);
            // Resolve followers before seeding particles, surface wetness and accumulated snow.
            if (cloudSkySyncMode == 2) SyncCloudSkyAtmosphere();

            // Only Owner (or standalone Editor) initializes [UdonSynced] fields so late joiners never overwrite room weather
            if (Networking.LocalPlayer == null || Networking.IsOwner(gameObject))
            {
                _syncedSnowIntensity = targetSnowIntensity;
                _syncedDensityMultiplier = snowDensityMultiplier;
                _syncedDriftIntensity = targetDriftIntensity;
                _syncedAutoAccumulate = autoAccumulateFromSnowfall;
                _syncedManualAccumulation = manualSnowAccumulation;
                _syncedWindVelocity = targetWindVelocity;
                _syncedTurbulence = targetTurbulence;
                _syncedSkyTint = targetSkyAmbientTint;
                _syncedSubsurfaceBoost = targetSubsurfaceBoost;
                _syncedSnowCoverage = globalSnowCoverage;
                _syncedSnowThickness = globalSnowThickness;
                _syncedDeepSnowDepth = deepSnowDepthMeters;
                _syncedDeepSnowWalkMode = deepSnowWalkMode;
            }

            _currentSnow = Mathf.Clamp01(targetSnowIntensity);
            _currentDrift = Mathf.Clamp01(targetDriftIntensity);
            _currentWind = targetWindVelocity;
            _currentTurbulence = Mathf.Clamp(targetTurbulence, 0f, 6.0f);
            _currentSkyTint = targetSkyAmbientTint;
            _currentSubsurface = Mathf.Clamp(targetSubsurfaceBoost, 0f, 6.0f);
            _currentSnowCoverage = Mathf.Clamp(globalSnowCoverage, 0f, 4.0f);
            _currentSnowThickness = Mathf.Clamp(globalSnowThickness, 0f, 4.0f);
            _currentDeepSnowDepth = Mathf.Clamp(deepSnowDepthMeters, 0f, 1.0f);

            if (!autoAccumulateFromSnowfall)
            {
                _currentAccumulation = Mathf.Clamp01(manualSnowAccumulation);
            }
            else if (startPreAccumulated && targetSnowIntensity > 0.04f)
            {
                _currentAccumulation = Mathf.Clamp01(targetSnowIntensity * 1.05f);
            }
            else
            {
                _currentAccumulation = 0f;
            }

            _startFrameCount = Time.frameCount;
            _didPostSpawnCapture = false;
            _captureRenderFrame = -1;

            // Capture baseline roof snow cap Y scales if array was omitted or resized manually (prevents snapping to Y=1!)
            if (deepSnowRoofCaps != null && deepSnowRoofCaps.Length > 0
                && (deepSnowRoofCapBaseScaleY == null || deepSnowRoofCapBaseScaleY.Length != deepSnowRoofCaps.Length))
            {
                deepSnowRoofCapBaseScaleY = new float[deepSnowRoofCaps.Length];
                for (int i = 0; i < deepSnowRoofCaps.Length; i++)
                {
                    deepSnowRoofCapBaseScaleY[i] = (deepSnowRoofCaps[i] != null) ? Mathf.Max(0.05f, deepSnowRoofCaps[i].localScale.y) : 1.0f;
                }
            }

            // Cache deep-snow walk colliders once (zero per-frame GetComponent overhead!)
            if (deepSnowWalkColliderRoots != null && deepSnowWalkColliderRoots.Length > 0)
            {
                _cachedWalkColliders = new Collider[deepSnowWalkColliderRoots.Length];
                for (int i = 0; i < deepSnowWalkColliderRoots.Length; i++)
                {
                    if (deepSnowWalkColliderRoots[i] != null)
                    {
                        _cachedWalkColliders[i] = deepSnowWalkColliderRoots[i].GetComponent<Collider>();
                    }
                }
            }

            ConfigureOcclusionCameraInitial();
            ApplyQualityTierInternal();
            UpdateTrackingAndOcclusion(true);
            if (cloudSkySyncMode == 1) SyncCloudSkyAtmosphere();
            ApplyParticleRates();
            ApplyDeepSnowSceneObjects();
            UpdateFootprintTrail(0f);
            PushGlobalShaderUniforms();
        }

        public override void OnPlayerJoined(VRCPlayerApi player)
        {
            if (syncWeatherOverNetwork && Networking.LocalPlayer != null && Networking.IsOwner(gameObject))
            {
                _syncedSnowIntensity = targetSnowIntensity;
                _syncedDensityMultiplier = snowDensityMultiplier;
                _syncedDriftIntensity = targetDriftIntensity;
                _syncedAutoAccumulate = autoAccumulateFromSnowfall;
                _syncedManualAccumulation = manualSnowAccumulation;
                _syncedWindVelocity = targetWindVelocity;
                _syncedTurbulence = targetTurbulence;
                _syncedSkyTint = targetSkyAmbientTint;
                _syncedSubsurfaceBoost = targetSubsurfaceBoost;
                _syncedSnowCoverage = globalSnowCoverage;
                _syncedSnowThickness = globalSnowThickness;
                _syncedDeepSnowDepth = deepSnowDepthMeters;
                _syncedDeepSnowWalkMode = deepSnowWalkMode;
                RequestSerialization();
            }
        }

        public override void OnDeserialization()
        {
            if (!syncWeatherOverNetwork) return;

            targetSnowIntensity = Mathf.Clamp01(_syncedSnowIntensity);
            snowDensityMultiplier = Mathf.Clamp(_syncedDensityMultiplier, 0.1f, 12.0f);
            targetDriftIntensity = Mathf.Clamp01(_syncedDriftIntensity);
            autoAccumulateFromSnowfall = _syncedAutoAccumulate;
            manualSnowAccumulation = Mathf.Clamp01(_syncedManualAccumulation);
            targetWindVelocity = _syncedWindVelocity;
            targetTurbulence = Mathf.Clamp(_syncedTurbulence, 0f, 6.0f);
            targetSkyAmbientTint = _syncedSkyTint;
            targetSubsurfaceBoost = Mathf.Clamp(_syncedSubsurfaceBoost, 0f, 6.0f);
            globalSnowCoverage = Mathf.Clamp(_syncedSnowCoverage, 0f, 4.0f);
            globalSnowThickness = Mathf.Clamp(_syncedSnowThickness, 0f, 4.0f);
            deepSnowDepthMeters = Mathf.Clamp(_syncedDeepSnowDepth, 0f, 1.0f);
            deepSnowWalkMode = Mathf.Clamp(_syncedDeepSnowWalkMode, 0, 1);
            if (cloudSkySyncMode == 2) SyncCloudSkyAtmosphere();

            // Late-joiner snap: on the very first remote sync packet, match the room's current snow state immediately!
            if (!_hasInitialRemoteSync)
            {
                _hasInitialRemoteSync = true;
                _currentSnow = targetSnowIntensity;
                _currentDrift = targetDriftIntensity;
                _currentWind = targetWindVelocity;
                _currentTurbulence = targetTurbulence;
                _currentSkyTint = targetSkyAmbientTint;
                _currentSubsurface = targetSubsurfaceBoost;
                _currentSnowCoverage = globalSnowCoverage;
                _currentSnowThickness = globalSnowThickness;
                _currentDeepSnowDepth = deepSnowDepthMeters;
                if (!autoAccumulateFromSnowfall)
                {
                    _currentAccumulation = manualSnowAccumulation;
                }
                else
                {
                    _currentAccumulation = (targetSnowIntensity > 0.02f) ? Mathf.Clamp01(0.18f + targetSnowIntensity * 0.88f) : 0f;
                }
                ApplyDeepSnowSceneObjects();
                ApplyParticleRates();
                PushGlobalShaderUniforms();
            }
        }

        public void PublishNetworkState()
        {
            if (!syncWeatherOverNetwork || Networking.LocalPlayer == null) return;

            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer, gameObject);
            }

            _syncedSnowIntensity = targetSnowIntensity;
            _syncedDensityMultiplier = snowDensityMultiplier;
            _syncedDriftIntensity = targetDriftIntensity;
            _syncedAutoAccumulate = autoAccumulateFromSnowfall;
            _syncedManualAccumulation = manualSnowAccumulation;
            _syncedWindVelocity = targetWindVelocity;
            _syncedTurbulence = targetTurbulence;
            _syncedSkyTint = targetSkyAmbientTint;
            _syncedSubsurfaceBoost = targetSubsurfaceBoost;
            _syncedSnowCoverage = globalSnowCoverage;
            _syncedSnowThickness = globalSnowThickness;
            _syncedDeepSnowDepth = deepSnowDepthMeters;
            _syncedDeepSnowWalkMode = deepSnowWalkMode;
            RequestSerialization();
        }

        /// <summary>
        /// Public zero-argument Udon entry point for Editor Play Mode / ClientSim proxy synchronization.
        /// Call via GetBackingUdonBehaviour().SendCustomEvent("ApplySyncedEditorState") after CopyProxyToUdon().
        /// </summary>
        public void ApplySyncedEditorState()
        {
            ApplyQualityTierInternal();
            if (useOverheadOcclusion)
            {
                UpdateTrackingAndOcclusion(true);
            }
            else
            {
                if (occlusionDepthCamera != null) occlusionDepthCamera.enabled = false;
                _cameraRenderedThisFrame = false;
            }
            ApplyDeepSnowSceneObjects();
            ApplyParticleRates();
            PushGlobalShaderUniforms();
            PublishNetworkState();
        }

        private void InitShaderPropertyIDs()
        {
            if (_idsInitialized) return;
            _idParams = VRCShader.PropertyToID("_UdonVRCSnow_Params");
            _idWind = VRCShader.PropertyToID("_UdonVRCSnow_Wind");
            _idSkyTint = VRCShader.PropertyToID("_UdonVRCSnow_SkyTint");
            _idStyle = VRCShader.PropertyToID("_UdonVRCSnow_Style");
            _idCover = VRCShader.PropertyToID("_UdonVRCSnow_Cover");
            _idQualityTier = VRCShader.PropertyToID("_UdonVRCSnow_QualityTier");
            _idOccOrigin = VRCShader.PropertyToID("_UdonVRCSnow_OccOrigin");
            _idOccRange = VRCShader.PropertyToID("_UdonVRCSnow_OccRange");
            _idOccDepthTex = VRCShader.PropertyToID("_UdonVRCSnow_OccDepthTex");
            _idOccDepthTexelSize = VRCShader.PropertyToID("_UdonVRCSnow_OccDepthTex_TexelSize");
            _idMaskPos0 = VRCShader.PropertyToID("_UdonVRCSnow_MaskPos0");
            _idMaskExt0 = VRCShader.PropertyToID("_UdonVRCSnow_MaskExt0");
            _idMaskPos1 = VRCShader.PropertyToID("_UdonVRCSnow_MaskPos1");
            _idMaskExt1 = VRCShader.PropertyToID("_UdonVRCSnow_MaskExt1");
            _idMaskPos2 = VRCShader.PropertyToID("_UdonVRCSnow_MaskPos2");
            _idMaskExt2 = VRCShader.PropertyToID("_UdonVRCSnow_MaskExt2");
            _idMaskPos3 = VRCShader.PropertyToID("_UdonVRCSnow_MaskPos3");
            _idMaskExt3 = VRCShader.PropertyToID("_UdonVRCSnow_MaskExt3");
            _idTrailTex = VRCShader.PropertyToID("_UdonVRCSnow_TrailTex");
            _idTrailOrigin = VRCShader.PropertyToID("_UdonVRCSnow_TrailOrigin");
            _idTrailDeltaUV = VRCShader.PropertyToID("_UdonVRCSnow_TrailDeltaUV");
            _idStamp0 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp0");
            _idStamp1 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp1");
            _idStamp2 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp2");
            _idStamp3 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp3");
            _idStamp4 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp4");
            _idStamp5 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp5");
            _idStamp6 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp6");
            _idStamp7 = VRCShader.PropertyToID("_UdonVRCSnow_Stamp7");
            _idsInitialized = true;
        }

        private void ConfigureOcclusionCameraInitial()
        {
            // Runtime self-healing: recover child OverheadOcclusionCamera & targetTexture if Udon proxy refs were cleared during upgrade
            if (occlusionDepthCamera == null)
            {
                Transform camT = transform.Find("OverheadOcclusionCamera");
                if (camT != null)
                {
                    occlusionDepthCamera = camT.GetComponent<Camera>();
                }
            }
            if (occlusionDepthCamera == null) return;
            if (!occlusionDepthCamera.gameObject.activeSelf)
            {
                occlusionDepthCamera.gameObject.SetActive(true);
            }
            if (occlusionDepthTexture == null && occlusionDepthCamera.targetTexture != null)
            {
                occlusionDepthTexture = occlusionDepthCamera.targetTexture;
            }
            float safeHeight = Mathf.Max(4f, occlusionCameraHeight);
            float safeOrtho = Mathf.Max(2f, occlusionOrthoSize);
            occlusionDepthCamera.orthographic = true;
            occlusionDepthCamera.orthographicSize = safeOrtho;
            float targetFar = Mathf.Max(200f, safeHeight + 120f);
            occlusionDepthCamera.farClipPlane = Mathf.Max(occlusionDepthCamera.farClipPlane, targetFar);
            _lastCapturedFarClip = occlusionDepthCamera.farClipPlane;
            occlusionDepthCamera.depth = -100f;
            if (occlusionDepthTexture != null)
            {
                occlusionDepthCamera.targetTexture = occlusionDepthTexture;
            }
            occlusionDepthCamera.aspect = 1.0f;
            occlusionDepthCamera.clearFlags = CameraClearFlags.Depth;
            occlusionDepthCamera.useOcclusionCulling = false;
            occlusionDepthCamera.stereoTargetEye = StereoTargetEyeMask.None;
            // Exclude TransparentFX(1), Water(4), UI(5), Avatar/Player/Pickup/Mirror layers; explicitly include Layer 2 (IgnoreRaycast) for upgraded scenes!
            int excludedLayers = (1 << 1) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10)
                               | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19);
            occlusionDepthCamera.cullingMask = (occlusionDepthCamera.cullingMask | (1 << 2)) & ~excludedLayers;
            occlusionDepthCamera.enabled = false;
            _cameraRenderedThisFrame = false;
        }

        private void ApplyQualityTierInternal()
        {
            _fogParked = false;
            qualityTier = Mathf.Clamp(qualityTier, 0, 2);

            if (volumetricSnowFogRenderer != null)
            {
                volumetricSnowFogRenderer.enabled = (qualityTier <= 1);
            }
            if (parallaxSnowShellsRenderer != null)
            {
                parallaxSnowShellsRenderer.enabled = true;
            }
            if (gpuSnowVolumeRenderer != null)
            {
                gpuSnowVolumeRenderer.enabled = true;
            }
            if (driftingSnowRenderer != null)
            {
                driftingSnowRenderer.enabled = useLegacyBillboardDrift && (qualityTier <= 1);
            }

            if (qualityTier == 0) occlusionRefreshInterval = _baseOcclusionRefreshInterval;
            else if (qualityTier == 1) occlusionRefreshInterval = Mathf.Max(_baseOcclusionRefreshInterval, 0.28f);
            else occlusionRefreshInterval = Mathf.Max(_baseOcclusionRefreshInterval, 0.45f);
        }

        // The SDK drains its unregister queue after dispatching Update. The last
        // queued tick must not publish weather again after OnDisable cleared it.
        private bool _weatherDisabled;

        private void OnEnable()
        {
            _weatherDisabled = false;
        }

        private void Update()
        {
            if (_weatherDisabled) return;
            float dt = Time.deltaTime;

            // Frame-0 Race Fix: ONLY disable occlusionDepthCamera AFTER Time.frameCount advances past _captureRenderFrame!
            // Prevents Update() on Frame 0 from turning off the camera before Unity renders Start()'s capture pass!
            if (_cameraRenderedThisFrame && occlusionDepthCamera != null && Time.frameCount > _captureRenderFrame)
            {
                occlusionDepthCamera.enabled = false;
                _cameraRenderedThisFrame = false;
            }

            // 1. Optional bidirectional CloudSky / CloudSkyLite sync (Mode 2 reads targets first)
            if (cloudSkySyncMode == 2)
            {
                SyncCloudSkyAtmosphere();
            }

            // 2. Smoothly advance snow intensity, surface accumulation & drift state machine
            _currentSnow = Mathf.MoveTowards(_currentSnow, Mathf.Clamp01(targetSnowIntensity), snowTransitionSpeed * dt);
            _currentDrift = Mathf.MoveTowards(_currentDrift, Mathf.Clamp01(targetDriftIntensity), snowTransitionSpeed * 0.85f * dt);
            float followBlend = Mathf.Clamp01(dt * (cloudSkySyncMode == 2 ? 2.5f : 2.2f));
            _currentWind = Vector3.Lerp(_currentWind, targetWindVelocity, followBlend);
            _currentTurbulence = Mathf.Lerp(_currentTurbulence, Mathf.Clamp(targetTurbulence, 0f, 6.0f), Mathf.Clamp01(dt * 2.2f));
            _currentSkyTint = Color.Lerp(_currentSkyTint, targetSkyAmbientTint, followBlend);
            _currentSubsurface = Mathf.Lerp(_currentSubsurface, Mathf.Clamp(targetSubsurfaceBoost, 0f, 6.0f), Mathf.Clamp01(dt * 2.2f));
            _currentSnowCoverage = Mathf.Lerp(_currentSnowCoverage, Mathf.Clamp(globalSnowCoverage, 0f, 4.0f), Mathf.Clamp01(dt * 2.6f));
            _currentSnowThickness = Mathf.Lerp(_currentSnowThickness, Mathf.Clamp(globalSnowThickness, 0f, 4.0f), Mathf.Clamp01(dt * 2.6f));
            _currentDeepSnowDepth = Mathf.Lerp(_currentDeepSnowDepth, Mathf.Clamp(deepSnowDepthMeters, 0f, 1.0f), Mathf.Clamp01(dt * 2.8f));

            if (autoAccumulateFromSnowfall)
            {
                if (_currentSnow > 0.02f)
                {
                    float accumTarget = Mathf.Clamp01(0.18f + _currentSnow * 0.88f);
                    float rate = snowAccumulateSpeed * (0.35f + _currentSnow);
                    _currentAccumulation = Mathf.MoveTowards(_currentAccumulation, accumTarget, rate * dt);
                }
                else
                {
                    _currentAccumulation = Mathf.MoveTowards(_currentAccumulation, 0f, snowMeltSpeed * dt);
                }
            }
            else
            {
                float manualTarget = Mathf.Clamp01(manualSnowAccumulation);
                float rate = (manualTarget >= _currentAccumulation) ? Mathf.Max(snowAccumulateSpeed, 0.15f) : Mathf.Max(snowMeltSpeed, 0.10f);
                _currentAccumulation = Mathf.MoveTowards(_currentAccumulation, manualTarget, rate * dt);
            }

            if (cloudSkySyncMode == 1)
            {
                SyncCloudSkyAtmosphere();
            }

            // 3. Track local observer head & update overhead depth snapshot
            UpdateTrackingAndOcclusion(false);

            // 3b. Update 1m Deep Snow blankets, walkable snow colliders & synchronized roof snow caps
            ApplyDeepSnowSceneObjects();

            // 3c. Stamp multiplayer avatar footprints / deep-snow wade trenches & emit snow puffs
            UpdateFootprintTrail(dt);

            // 4. Drive optional near-field hero particles & global VRCShader uniforms
            ApplyParticleRates();
            PushGlobalShaderUniforms();
        }

        private Material GetActiveSkyMaterial()
        {
            if (linkedSkyMaterial != null) return linkedSkyMaterial;
            return RenderSettings.skybox;
        }

        private float ReadSkyIntensity(Material sky, bool full)
        {
            if (full)
            {
                // A zero snow channel stays dry even in a downpour.
                return Mathf.Clamp01(sky.GetVector("_WeatherPrecip").y);
            }
            if (sky.HasProperty("_CloudSkyExplicitPrecip") && sky.GetFloat("_CloudSkyExplicitPrecip") > 0.5f)
                return Mathf.Clamp01(sky.GetFloat("_CloudSkySnow"));
            // Legacy Lite infers precipitation from coverage.
            return Mathf.Clamp01((sky.GetFloat("_CloudCoverage") - 5.5f) / 4.0f);
        }

        private Vector3 ReadGroundWind(Material sky)
        {
            Vector4 w = sky.GetVector("_Wind");
            Vector2 dir = new Vector2(w.x, w.y);
            if (dir.sqrMagnitude <= 0.0001f || w.z <= 0f) return Vector3.zero;
            dir.Normalize();
            float speed = Mathf.Clamp(w.z * 0.28f, 0f, 8.0f);
            return new Vector3(dir.x * speed, 0f, dir.y * speed);
        }

#if UNITY_EDITOR && !COMPILER_UDONSHARP
        // Inspect the same material as the runtime without writing to the scene or the proxy.
        public void ReadPreviewWeather(out float intensity, out Vector3 wind)
        {
            ReadPreviewWeather(out intensity, out wind, out _);
        }

        public void ReadPreviewWeather(out float intensity, out Vector3 wind, out Color tint)
        {
            tint = targetSkyAmbientTint;
            intensity = Mathf.Clamp01(targetSnowIntensity);
            wind = targetWindVelocity;
            if (cloudSkySyncMode != 2) return;
            Material sky = GetActiveSkyMaterial();
            if (sky == null) return;
            bool full = sky.HasProperty("_WeatherPrecip") && (sky.HasProperty("_StormLightning") || sky.HasProperty("_CloudCoverage"));
            if (!full && !(sky.HasProperty("_Cloud25DFormTex") && sky.HasProperty("_CloudCoverage"))) return;
            intensity = ReadSkyIntensity(sky, full);
            if (sky.HasProperty("_Wind")) wind = ReadGroundWind(sky);
            if (sky.HasProperty("_SunColor")) tint = ReadCloudLight(sky, full, sky.GetColor("_SunColor"));
        }
#endif

        // Same inputs and weights in both standalone packages. Keep the fog's
        // material tint and the wet surface highlights under one ambient light.
        private Color ReadCloudLight(Material sky, bool full, Color sun)
        {
            Color cloud = sky.HasProperty("_CloudTint") ? sky.GetColor("_CloudTint") : Color.white;
            float rain;
            if (full) rain = sky.GetVector("_WeatherPrecip").x;
            else if (sky.HasProperty("_CloudSkyExplicitPrecip") && sky.GetFloat("_CloudSkyExplicitPrecip") > 0.5f)
                rain = sky.GetFloat("_CloudSkyRain");
            else rain = (sky.GetFloat("_CloudCoverage") - 6f) / 3.8f;
            // Overcast rain reduces the directional contribution. Do not feed
            // unbounded HDR sun energy into both layers of scattering.
            float storm = Mathf.Clamp01(rain);
            Color ambient = Color.Lerp(cloud, sun, Mathf.Lerp(0.32f, 0.08f, storm));
            float light = 1f - 0.16f * storm;
            return new Color(Mathf.Clamp(ambient.r, 0f, 1.5f) * 0.85f * light,
                Mathf.Clamp(ambient.g, 0f, 1.5f) * 0.92f * light,
                Mathf.Clamp(ambient.b, 0f, 1.5f) * light, 1f);
        }

        private void SyncCloudSkyAtmosphere()
        {
            if (cloudSkySyncMode == 0) return;
            Material sky = GetActiveSkyMaterial();
            if (sky == null) return;

            // Cache CloudSky HasProperty flags once per skybox material (zero per-frame HasProperty calls;
            // keeps standard string setters because VRCShader.PropertyToID strictly requires _Udon* prefix!)
            if (_cachedSkyCheckMat != sky)
            {
                _cachedSkyCheckMat = sky;
                bool hasCov = sky.HasProperty("_CloudCoverage");
                _skyHasCoverage = hasCov;
                _skyIsFullCloudSky = sky.HasProperty("_WeatherPrecip") && (hasCov || sky.HasProperty("_StormLightning"));
                _skyIsCloudSkyLite = !_skyIsFullCloudSky && hasCov && sky.HasProperty("_Cloud25DFormTex");
                _skyHasWind = sky.HasProperty("_Wind");
                _skyHasSunColor = sky.HasProperty("_SunColor");
                _skyHasCloudTint = sky.HasProperty("_CloudTint");
            }
            if (!_skyIsFullCloudSky && !_skyIsCloudSkyLite) return;

            if (cloudSkySyncMode == 2)
            {
                targetSnowIntensity = ReadSkyIntensity(sky, _skyIsFullCloudSky);
                if (_skyHasWind) targetWindVelocity = ReadGroundWind(sky);
                if (_skyHasSunColor)
                {
                    Color sc = sky.GetColor("_SunColor");
                    targetSkyAmbientTint = ReadCloudLight(sky, _skyIsFullCloudSky, sc);
                }
            }
            else if (cloudSkySyncMode == 1)
            {
                if (!_skyHasCoverage && !driveCloudSkySnowChannel) return;
                #if UNITY_EDITOR
                if (!_hasSkySnapshot || _modifiedSkySnapshotMat != sky)
                {
                    _modifiedSkySnapshotMat = sky;
                    _hasSkySnapshot = true;
                    if (_skyHasWind) _origSkyWind = sky.GetVector("_Wind");
                    if (_skyHasCoverage) _origSkyCoverage = sky.GetFloat("_CloudCoverage");
                    if (_skyIsFullCloudSky) _origSkyPrecip = sky.GetVector("_WeatherPrecip");
                    if (_skyHasCloudTint) _origSkyCloudTint = sky.GetColor("_CloudTint");
                }
                #endif

                float windMag = Mathf.Sqrt(_currentWind.x * _currentWind.x + _currentWind.z * _currentWind.z);
                float wx = windMag > 0.05f ? (_currentWind.x / windMag) : 0.8f;
                float wz = windMag > 0.05f ? (_currentWind.z / windMag) : 0.6f;

                if (_skyHasWind)
                {
                    sky.SetVector("_Wind", new Vector4(wx, wz, Mathf.Clamp(windMag * 2.8f, 2.0f, 34.0f), 0f));
                }
                if (_skyHasCoverage) sky.SetFloat("_CloudCoverage", Mathf.Lerp(2.2f, 9.4f, _currentSnow));
                if (_skyHasCloudTint)
                {
                    sky.SetColor("_CloudTint", Color.Lerp(new Color(0.98f, 0.99f, 1.0f, 1f), new Color(0.76f, 0.82f, 0.90f, 1f), _currentSnow));
                }
                if (_skyIsFullCloudSky && driveCloudSkySnowChannel)
                {
                    Vector4 curP = sky.GetVector("_WeatherPrecip");
                    sky.SetVector("_WeatherPrecip", new Vector4(curP.x, _currentSnow, curP.z, Mathf.Clamp01(windMag / 7.5f)));
                }
            }
        }

        private Vector3 GetObserverPosition()
        {
            if (!Utilities.IsValid(_localPlayer))
            {
                _localPlayer = Networking.LocalPlayer;
            }
            if (Utilities.IsValid(_localPlayer))
            {
                return _localPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            }
            if (editorFallbackTarget != null)
            {
                return editorFallbackTarget.position;
            }
            return transform.position;
        }

        private bool _roofIdle;
        private bool _fogParked;

        private void UpdateTrackingAndOcclusion(bool forceSnapshot)
        {
            Vector3 headPos = GetObserverPosition();

            if (snowRigAnchor != null)
            {
                // Snap XZ gently to 1m grid so drifting snow & volume bounds stay stable without swimming
                float sx = Mathf.Round(headPos.x);
                float sz = Mathf.Round(headPos.z);
                snowRigAnchor.position = new Vector3(sx, headPos.y, sz);
            }

            if (heroEmitterAnchor != null)
            {
                Vector3 upwindLead = new Vector3(
                    -_currentWind.x * windUpstreamLeadFactor,
                    heroEmitterHeightOffset,
                    -_currentWind.z * windUpstreamLeadFactor);
                heroEmitterAnchor.position = headPos + upwindLead;
            }

            if (!useOverheadOcclusion || occlusionDepthCamera == null || occlusionDepthTexture == null)
            {
                return;
            }
            // Keep tracking the emitter. Sleep only the depth pass, and only
            // after the surface has fully dried/melted. Refresh on wake-up.
            if (cloudSkySyncMode == 2 && _currentSnow <= 0f && _currentAccumulation <= 0f)
            {
                _roofIdle = true;
                return;
            }
            if (_roofIdle)
            {
                forceSnapshot = true;
                _roofIdle = false;
            }

            float safeHeight = Mathf.Max(4f, occlusionCameraHeight);
            float safeOrtho = Mathf.Max(2f, occlusionOrthoSize);
            int res = (occlusionDepthTexture.width > 0) ? occlusionDepthTexture.width : Mathf.Max(32, occlusionResolution);
            float diameter = Mathf.Max(2f, safeOrtho * 2f);
            float texelSize = diameter / res;

            Vector3 occFocus = lockOcclusionToWorldCenter ? worldOcclusionCenter : headPos;
            float snappedX = Mathf.Round(occFocus.x / texelSize) * texelSize;
            float snappedZ = Mathf.Round(occFocus.z / texelSize) * texelSize;
            float snappedY = lockOcclusionToWorldCenter
                ? (worldOcclusionCenter.y + safeHeight)
                : (Mathf.Round(headPos.y * 0.5f) * 2.0f + safeHeight);

            _occTimer += Time.deltaTime;
            float dxSnap = Mathf.Abs(snappedX - _lastSnappedX);
            float dzSnap = Mathf.Abs(snappedZ - _lastSnappedZ);
            float dySnap = Mathf.Abs(snappedY - _lastSnappedY);

            // Also run one clean post-spawn recapture once VRChat/ClientSim finishes placing the avatar at VRC_SpawnPoint
            bool postSpawnTrigger = (!_didPostSpawnCapture && _startFrameCount >= 0 && (Time.frameCount - _startFrameCount) >= 5);
            if (postSpawnTrigger)
            {
                _didPostSpawnCapture = true;
            }

            float targetFar = Mathf.Max(200f, safeHeight + 120f);
            float requiredFar = Mathf.Max(occlusionDepthCamera.farClipPlane, targetFar);
            bool centerMoved = lockOcclusionToWorldCenter && ((worldOcclusionCenter - _lastCapturedWorldCenter).sqrMagnitude > 0.01f);
            bool occSettingsChanged = (Mathf.Abs(safeOrtho - _lastCapturedOrthoSize) > 0.05f)
                                   || (Mathf.Abs(safeHeight - _lastCapturedCameraHeight) > 0.05f)
                                   || (Mathf.Abs(requiredFar - _lastCapturedFarClip) > 0.5f)
                                   || (lockOcclusionToWorldCenter != _lastCapturedLockCenter)
                                   || centerMoved;
            bool needsCapture;
            if (forceSnapshot || _pendingForcedCapture || !_hasCommittedOrigin || postSpawnTrigger || occSettingsChanged)
            {
                needsCapture = true;
            }
            else if (staticWorldOcclusion)
            {
                // Static architectural world mode: zero extra camera passes until player moves beyond safe margin!
                float safeMargin = Mathf.Clamp(staticOcclusionMoveThreshold, 2f, Mathf.Max(2f, safeOrtho * 0.65f));
                needsCapture = (dxSnap >= safeMargin || dzSnap >= safeMargin || dySnap >= 4.0f);
            }
            else
            {
                bool movedCell = (dxSnap > texelSize * 0.5f) || (dzSnap > texelSize * 0.5f) || (dySnap > texelSize * 0.5f);
                needsCapture = (movedCell || _occTimer >= occlusionRefreshInterval);
            }

            if (needsCapture)
            {
                if (_cameraRenderedThisFrame)
                {
                    if (forceSnapshot || occSettingsChanged) _pendingForcedCapture = true;
                }
                else
                {
                    _pendingForcedCapture = false;
                    _occTimer = 0f;
                    _lastSnappedX = snappedX;
                    _lastSnappedY = snappedY;
                    _lastSnappedZ = snappedZ;
                    _lastCapturedOrthoSize = safeOrtho;
                    _lastCapturedCameraHeight = safeHeight;
                    _lastCapturedWorldCenter = worldOcclusionCenter;
                    _lastCapturedLockCenter = lockOcclusionToWorldCenter;

                    // Keep camera ortho size, farClipPlane & RT synced if edited dynamically at runtime
                    occlusionDepthCamera.orthographicSize = safeOrtho;
                    occlusionDepthCamera.farClipPlane = requiredFar;
                    _lastCapturedFarClip = requiredFar;
                    if (occlusionDepthCamera.targetTexture != occlusionDepthTexture)
                    {
                        occlusionDepthCamera.targetTexture = occlusionDepthTexture;
                    }

                    Vector3 snapOrigin = new Vector3(snappedX, snappedY, snappedZ);
                    Transform camTr = occlusionDepthCamera.transform;
                    camTr.position = snapOrigin;
                    camTr.rotation = Quaternion.Euler(90f, 0f, 0f);

                    // Depth camera (depth = -100) renders BEFORE Main Camera (depth = 0) on this exact frame!
                    _committedCaptureOrigin = snapOrigin;
                    _hasCommittedOrigin = true;

                    occlusionDepthCamera.enabled = true;
                    _cameraRenderedThisFrame = true;
                    _captureRenderFrame = Time.frameCount;
                }
            }
        }

        private bool IsFootPositionExposedToSnow(Vector3 worldPos)
        {
            if (useOverheadOcclusion)
            {
                int rayMask = (occlusionDepthCamera != null)
                    ? occlusionDepthCamera.cullingMask
                    : ~((1 << 1) | (1 << 4) | (1 << 5) | (1 << 9) | (1 << 10) | (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 18) | (1 << 19));
                float rayHeight = Mathf.Max(28f, occlusionCameraHeight);
                if (Physics.Raycast(worldPos + new Vector3(0f, 0.45f, 0f), Vector3.up, rayHeight, rayMask, QueryTriggerInteraction.Ignore))
                {
                    return false;
                }
            }

            if (maskZones != null)
            {
                int count = Mathf.Min(maskZones.Length, 4);
                for (int i = 0; i < count; i++)
                {
                    VRCSnowMaskZone z = maskZones[i];
                    if (z == null || !z.maskEnabled || !z.gameObject.activeInHierarchy) continue;
                    Transform zt = z.transform;
                    Vector3 rel = worldPos - zt.position;
                    float yawRad = zt.eulerAngles.y * Mathf.Deg2Rad;
                    float s = Mathf.Sin(yawRad);
                    float c = Mathf.Cos(yawRad);
                    float lx = rel.x * c - rel.z * s;
                    float lz = rel.x * s + rel.z * c;
                    Vector3 sc = zt.lossyScale;
                    float hx = Mathf.Max(0.05f, Mathf.Abs(z.boxSize.x * sc.x) * 0.5f);
                    float hy = Mathf.Max(0.05f, Mathf.Abs(z.boxSize.y * sc.y) * 0.5f);
                    float hz = Mathf.Max(0.05f, Mathf.Abs(z.boxSize.z * sc.z) * 0.5f);
                    if (Mathf.Abs(lx) <= hx && Mathf.Abs(rel.y) <= hy && Mathf.Abs(lz) <= hz)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private int StampPlayerIntoSlots(VRCPlayerApi player, int slotIdx, bool isLocal)
        {
            if (slotIdx >= 8 || !Utilities.IsValid(player)) return slotIdx;

            Vector3 rootPos = player.GetPosition();
            Quaternion rootRot = player.GetRotation();
            Vector3 vel = player.GetVelocity();
            float horizSpeed = Mathf.Sqrt(vel.x * vel.x + vel.z * vel.z);
            bool grounded = player.IsPlayerGrounded() || Mathf.Abs(vel.y) < 0.45f;

            // Compute realistic boot orientation yaw (prefer movement direction when walking, else avatar facing)
            float yawRad;
            if (horizSpeed > 0.25f)
            {
                yawRad = Mathf.Atan2(vel.x, vel.z);
            }
            else
            {
                yawRad = rootRot.eulerAngles.y * Mathf.Deg2Rad;
            }

            Vector3 lf = player.GetBonePosition(HumanBodyBones.LeftFoot);
            Vector3 rf = player.GetBonePosition(HumanBodyBones.RightFoot);
            bool hasValidFeet = ((lf - rootPos).sqrMagnitude < 4.5f)
                             && ((rf - rootPos).sqrMagnitude < 4.5f)
                             && ((lf - rf).sqrMagnitude > 0.0004f);

            float rad = Mathf.Clamp(footprintRadiusMeters, 0.06f, 0.22f);
            bool isWadeDeep = (_currentDeepSnowDepth > 0.08f && deepSnowWalkMode == 0);
            if (isWadeDeep)
            {
                // Wading through knee/waist-deep snow carves a wider continuous leg/body trench!
                rad = Mathf.Clamp(rad + _currentDeepSnowDepth * 0.16f, 0.06f, 0.34f);
            }
            else if (_currentDeepSnowDepth > 0.08f)
            {
                rad = Mathf.Clamp(rad + _currentDeepSnowDepth * 0.03f, 0.06f, 0.25f);
            }

            if (hasValidFeet)
            {
                // Height-adaptive discrete foot-plant detection: crisp alternating boot prints (ZERO dragged ribbon!)
                float minFootY = Mathf.Min(lf.y, rf.y);
                float plantThreshY = minFootY + 0.055f;
                bool feetNearGround = (minFootY - rootPos.y) < 0.28f;
                bool leftPlanted = feetNearGround && (lf.y <= plantThreshY);
                bool rightPlanted = feetNearGround && (rf.y <= plantThreshY);

                if (isLocal)
                {
                    if (leftPlanted && slotIdx < 8)
                    {
                        float dlSq = _hasLastLeftStamp
                            ? ((lf.x - _lastLeftStampPos.x) * (lf.x - _lastLeftStampPos.x) + (lf.z - _lastLeftStampPos.z) * (lf.z - _lastLeftStampPos.z))
                            : 999f;
                        if (!_hasLastLeftStamp || (!_leftWasPlanted && dlSq >= 0.015f) || dlSq >= 0.09f)
                        {
                            _stampSlots[slotIdx] = new Vector4(lf.x, yawRad, lf.z, rad);
                            slotIdx++;
                            _lastLeftStampPos = lf;
                            _hasLastLeftStamp = true;
                        }
                    }
                    if (rightPlanted && slotIdx < 8)
                    {
                        float drSq = _hasLastRightStamp
                            ? ((rf.x - _lastRightStampPos.x) * (rf.x - _lastRightStampPos.x) + (rf.z - _lastRightStampPos.z) * (rf.z - _lastRightStampPos.z))
                            : 999f;
                        if (!_hasLastRightStamp || (!_rightWasPlanted && drSq >= 0.015f) || drSq >= 0.09f)
                        {
                            _stampSlots[slotIdx] = new Vector4(rf.x, yawRad, rf.z, rad);
                            slotIdx++;
                            _lastRightStampPos = rf;
                            _hasLastRightStamp = true;
                        }
                    }
                    _leftWasPlanted = leftPlanted;
                    _rightWasPlanted = rightPlanted;
                }
                else
                {
                    if (leftPlanted && slotIdx < 8)
                    {
                        _stampSlots[slotIdx] = new Vector4(lf.x, yawRad, lf.z, rad);
                        slotIdx++;
                    }
                    if (rightPlanted && slotIdx < 8)
                    {
                        _stampSlots[slotIdx] = new Vector4(rf.x, yawRad, rf.z, rad);
                        slotIdx++;
                    }
                }
                if (slotIdx < 8 && horizSpeed < 0.35f)
                {
                    Vector3 hips = player.GetBonePosition(HumanBodyBones.Hips);
                    float eyeH = player.GetAvatarEyeHeightAsMeters();
                    float seatThresh = (eyeH > 0.25f) ? Mathf.Clamp(eyeH * 0.26f, 0.14f, 0.44f) : 0.40f;
                    if ((hips - rootPos).sqrMagnitude < 2.2f && (hips.y - rootPos.y) < seatThresh)
                    {
                        // Sentinel yaw 999f => circular seated snow impression
                        _stampSlots[slotIdx] = new Vector4(hips.x, 999f, hips.z, rad * 1.95f);
                        slotIdx++;
                    }
                }
            }
            else if (grounded)
            {
                // Fallback for ClientSim / Desktop / non-humanoid avatars: natural wide alternating boot prints!
                Vector3 right = rootRot * Vector3.right;
                Vector3 fwd = rootRot * Vector3.forward;
                if (horizSpeed < 0.15f)
                {
                    if (isLocal)
                    {
                        // Standing still: stamp cleanly once per stop (not 60x/sec) with natural +-14.5cm stance & slight toe-out
                        float idleDistSq = _hasLastLeftStamp
                            ? ((rootPos.x - _lastLeftStampPos.x) * (rootPos.x - _lastLeftStampPos.x) + (rootPos.z - _lastLeftStampPos.z) * (rootPos.z - _lastLeftStampPos.z))
                            : 999f;
                        if (!_hasLastLeftStamp || idleDistSq >= 0.04f)
                        {
                            Vector3 fL = rootPos - right * 0.145f;
                            Vector3 fR = rootPos + right * 0.145f;
                            if (slotIdx < 8) { _stampSlots[slotIdx] = new Vector4(fL.x, yawRad - 0.07f, fL.z, rad); slotIdx++; }
                            if (slotIdx < 8) { _stampSlots[slotIdx] = new Vector4(fR.x, yawRad + 0.07f, fR.z, rad); slotIdx++; }
                            _lastLeftStampPos = rootPos;
                            _hasLastLeftStamp = true;
                        }
                    }
                    else
                    {
                        Vector3 fL = rootPos - right * 0.12f;
                        if (slotIdx < 8) { _stampSlots[slotIdx] = new Vector4(fL.x, yawRad, fL.z, rad); slotIdx++; }
                    }
                }
                else if (isLocal)
                {
                    // Walking: crisp alternating boot prints every 0.48m (or continuous 0.22m trench plowing in deep wade snow!)
                    float stepThresh = isWadeDeep ? 0.22f : 0.48f;
                    if (_walkStepAccum >= stepThresh && slotIdx < 8)
                    {
                        _walkStepAccum = 0f;
                        _walkFootToggle = !_walkFootToggle;
                        float side = (_walkFootToggle ? 1f : -1f) * (isWadeDeep ? 0.11f : 0.145f);
                        float toeOut = _walkFootToggle ? 0.08f : -0.08f;
                        Vector3 stepPos = rootPos + right * side + fwd * 0.04f;
                        _stampSlots[slotIdx] = new Vector4(stepPos.x, isWadeDeep ? 999f : (yawRad + toeOut), stepPos.z, rad);
                        slotIdx++;
                        _lastLeftStampPos = rootPos;
                        _hasLastLeftStamp = true;
                    }
                }
                else
                {
                    // Remote non-humanoid player fallback
                    Vector3 fL = rootPos - right * 0.12f;
                    if (slotIdx < 8) { _stampSlots[slotIdx] = new Vector4(fL.x, yawRad, fL.z, rad); slotIdx++; }
                }
            }

            // Track local stride distance for both discrete boot fallback & footstep snow kick-up puffs
            if (isLocal)
            {
                if (!_hasLastLocalFootRoot)
                {
                    _lastLocalFootRoot = rootPos;
                    _hasLastLocalFootRoot = true;
                }
                else
                {
                    float dx = rootPos.x - _lastLocalFootRoot.x;
                    float dz = rootPos.z - _lastLocalFootRoot.z;
                    float horizDist = Mathf.Sqrt(dx * dx + dz * dz);
                    _lastLocalFootRoot = rootPos;

                    if (grounded && horizDist < 2.5f)
                    {
                        _walkStepAccum += horizDist;
                        if (footSnowPuffParticles != null && _currentAccumulation > 0.18f)
                        {
                            _strideAccumDist += horizDist;
                            if (_strideAccumDist >= 0.56f && (Time.time - _lastPuffTime) >= 0.22f)
                            {
                                _strideAccumDist = 0f;
                                _lastPuffTime = Time.time;
                                _puffFootToggle = !_puffFootToggle;

                                Vector3 puffPos;
                                if (hasValidFeet)
                                {
                                    puffPos = _puffFootToggle ? lf : rf;
                                    puffPos.y = rootPos.y + 0.06f;
                                }
                                else
                                {
                                    Vector3 rDir = rootRot * Vector3.right;
                                    puffPos = rootPos + rDir * (_puffFootToggle ? 0.125f : -0.125f) + new Vector3(0f, 0.06f, 0f);
                                }

                                // Bug 2 Fix: Only kick up snow powder puffs outdoors outside warm melt boxes!
                                if (IsFootPositionExposedToSnow(puffPos))
                                {
                                    if (isWadeDeep)
                                    {
                                        puffPos.y = rootPos.y + Mathf.Clamp(_currentDeepSnowDepth * 0.55f, 0.08f, 0.52f);
                                    }
                                    footSnowPuffParticles.transform.position = puffPos;
                                    int puffCount = Mathf.Clamp(Mathf.RoundToInt(footSnowPuffBurstCount * (1.0f + _currentDeepSnowDepth * 0.85f)), 4, 32);
                                    footSnowPuffParticles.Emit(puffCount);
                                }
                            }
                        }
                    }
                }
            }

            return slotIdx;
        }

        private void UpdateFootprintTrail(float dt)
        {
            InitShaderPropertyIDs();

            if (!enableFootprints || footprintTrailA == null || footprintTrailB == null || footprintAccumulateMaterial == null)
            {
                _activeTrailRT = null;
                VRCShader.SetGlobalVector(_idTrailOrigin, Vector4.zero);
                VRCShader.SetGlobalVector(_idTrailDeltaUV, Vector4.zero);
                return;
            }

            if (!Utilities.IsValid(_localPlayer))
            {
                _localPlayer = Networking.LocalPlayer;
            }

            Vector3 groundCenter;
            if (Utilities.IsValid(_localPlayer))
            {
                groundCenter = _localPlayer.GetPosition();
            }
            else if (editorFallbackTarget != null)
            {
                groundCenter = new Vector3(editorFallbackTarget.position.x, 0f, editorFallbackTarget.position.z);
            }
            else
            {
                groundCenter = new Vector3(transform.position.x, 0f, transform.position.z);
            }

            int rtRes = Mathf.Max(64, footprintTrailA.width);
            float span = Mathf.Max(8f, footprintSpanMeters);
            float invSpan = 1.0f / span;
            float texelWorld = span / (float)rtRes;

            float snapX = Mathf.Round(groundCenter.x / texelWorld) * texelWorld;
            float snapZ = Mathf.Round(groundCenter.z / texelWorld) * texelWorld;
            float groundY = groundCenter.y;

            if (!_trailInitialized)
            {
                _trailOriginX = snapX;
                _trailOriginY = groundY;
                _trailOriginZ = snapZ;

                VRCShader.SetGlobalVector(_idTrailOrigin, new Vector4(snapX, groundY, snapZ, invSpan));
                VRCShader.SetGlobalVector(_idTrailDeltaUV, new Vector4(0f, 0f, 0f, -1f));
                VRCGraphics.Blit(footprintTrailA, footprintTrailB, footprintAccumulateMaterial);
                VRCGraphics.Blit(footprintTrailB, footprintTrailA, footprintAccumulateMaterial);
                _trailPingPong = 0;
                _activeTrailRT = footprintTrailA;
                _trailInitialized = true;
            }

            for (int k = 0; k < 8; k++)
            {
                _stampSlots[k] = Vector4.zero;
            }

            int slotIdx = 0;
            float effSnowAccum = Mathf.Max(_currentAccumulation, Mathf.Clamp01(_currentDeepSnowDepth * 1.4f));
            if (effSnowAccum > 0.05f)
            {
                if (Utilities.IsValid(_localPlayer))
                {
                    slotIdx = StampPlayerIntoSlots(_localPlayer, slotIdx, true);

                    // Stamp nearest moving remote players inside our snow footprint window (multiplayer!)
                    // Uses per-player movement threshold + round-robin cursor so 3-4 stationary players never hog all 8 slots!
                    int totalPlayers = VRCPlayerApi.GetPlayerCount();
                    if (totalPlayers > 1 && slotIdx < 8)
                    {
                        VRCPlayerApi.GetPlayers(_playerCache);
                        float maxDistSq = (span * 0.55f) * (span * 0.55f);
                        int cap = Mathf.Min(totalPlayers, _playerCache.Length);
                        if (cap > 0)
                        {
                            int startIdx = _remoteStampRRCursor % cap;
                            _remoteStampRRCursor = (startIdx + 1) % cap;
                            for (int step = 0; step < cap && slotIdx < 8; step++)
                            {
                                int idx = (startIdx + step) % cap;
                                VRCPlayerApi other = _playerCache[idx];
                                if (!Utilities.IsValid(other) || other == _localPlayer) continue;
                                Vector3 op = other.GetPosition();
                                float dx = op.x - snapX;
                                float dz = op.z - snapZ;
                                if (dx * dx + dz * dz <= maxDistSq && Mathf.Abs(op.y - groundY) < 3.5f)
                                {
                                    int pid = other.playerId;
                                    int bucket = Mathf.Abs(pid) % _remoteStampIds.Length;
                                    bool known = (_remoteStampIds[bucket] == pid);
                                    Vector3 prevP = _remoteLastStampPos[bucket];
                                    float moveSq = (op.x - prevP.x) * (op.x - prevP.x) + (op.z - prevP.z) * (op.z - prevP.z);
                                    if (!known || moveSq >= 0.01f)
                                    {
                                        int before = slotIdx;
                                        slotIdx = StampPlayerIntoSlots(other, slotIdx, false);
                                        if (slotIdx > before)
                                        {
                                            _remoteStampIds[bucket] = pid;
                                            _remoteLastStampPos[bucket] = op;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                else if (editorFallbackTarget != null)
                {
                    // Standalone Unity Editor Play Mode preview oriented boot footprints beneath fallback target
                    float rad = Mathf.Clamp(footprintRadiusMeters, 0.06f, 0.22f);
                    float edYaw = editorFallbackTarget.eulerAngles.y * Mathf.Deg2Rad;
                    Vector3 right = editorFallbackTarget.right;
                    right.y = 0f;
                    if (right.sqrMagnitude < 0.001f) right = Vector3.right;
                    right.Normalize();
                    _stampSlots[0] = new Vector4(groundCenter.x - right.x * 0.125f, edYaw, groundCenter.z - right.z * 0.125f, rad);
                    _stampSlots[1] = new Vector4(groundCenter.x + right.x * 0.125f, edYaw, groundCenter.z + right.z * 0.125f, rad);
                }
            }

            float dU = (snapX - _trailOriginX) * invSpan;
            float dV = (snapZ - _trailOriginZ) * invSpan;
            _trailOriginX = snapX;
            _trailOriginY = groundY;
            _trailOriginZ = snapZ;

            // Natural footprint refill physics (fp16-safe quantized pulse!):
            // At 90/144 FPS, per-frame decay (~5e-5) falls below fp16 ULP (4.88e-4), stalling refill in flat footprint centers.
            // Accumulating until >= 0.0022f guarantees smooth, framerate-independent refill at ZERO extra VRAM!
            float rawDecay = (_currentSnow > 0.04f) ? (footprintRefillRate * dt * (_currentSnow * 1.05f)) : 0f;
            if (effSnowAccum < 0.04f)
            {
                rawDecay = Mathf.Max(rawDecay, 0.40f * dt);
            }
            float decay = 0f;
            if (rawDecay > 0f)
            {
                _refillDecayAccum += rawDecay;
                if (_refillDecayAccum >= 0.0022f)
                {
                    decay = Mathf.Min(_refillDecayAccum, 0.25f);
                    _refillDecayAccum = 0f;
                }
            }
            else
            {
                _refillDecayAccum = 0f;
            }
            float activeWeight = Mathf.Clamp01(effSnowAccum * 3.0f);

            VRCShader.SetGlobalVector(_idTrailOrigin, new Vector4(snapX, groundY, snapZ, invSpan));
            VRCShader.SetGlobalVector(_idTrailDeltaUV, new Vector4(dU, dV, decay, activeWeight));
            VRCShader.SetGlobalVector(_idStamp0, _stampSlots[0]);
            VRCShader.SetGlobalVector(_idStamp1, _stampSlots[1]);
            VRCShader.SetGlobalVector(_idStamp2, _stampSlots[2]);
            VRCShader.SetGlobalVector(_idStamp3, _stampSlots[3]);
            VRCShader.SetGlobalVector(_idStamp4, _stampSlots[4]);
            VRCShader.SetGlobalVector(_idStamp5, _stampSlots[5]);
            VRCShader.SetGlobalVector(_idStamp6, _stampSlots[6]);
            VRCShader.SetGlobalVector(_idStamp7, _stampSlots[7]);

            RenderTexture src = (_trailPingPong == 0) ? footprintTrailA : footprintTrailB;
            RenderTexture dst = (_trailPingPong == 0) ? footprintTrailB : footprintTrailA;
            VRCGraphics.Blit(src, dst, footprintAccumulateMaterial);
            _trailPingPong = 1 - _trailPingPong;
            _activeTrailRT = dst;
            VRCShader.SetGlobalTexture(_idTrailTex, _activeTrailRT);
        }

        private void ApplyParticleRates()
        {
            if (heroSnowflakeParticles == null) return;

            float dens = Mathf.Clamp(snowDensityMultiplier, 0.1f, 12.0f);
            float tierScale = (qualityTier == 0) ? 1.0f : 0.0f;
            float rate = Mathf.Min(1200f, _currentSnow * dens * maxHeroEmission * tierScale);

            ParticleSystem.EmissionModule em = heroSnowflakeParticles.emission;
            em.rateOverTime = new ParticleSystem.MinMaxCurve(rate);

            ParticleSystem.VelocityOverLifetimeModule vel = heroSnowflakeParticles.velocityOverLifetime;
            vel.x = new ParticleSystem.MinMaxCurve(_currentWind.x * 0.45f, _currentWind.x * 0.85f);
            vel.z = new ParticleSystem.MinMaxCurve(_currentWind.z * 0.45f, _currentWind.z * 0.85f);
        }

        private void PushGlobalShaderUniforms()
        {
            if (_weatherDisabled) return;
            InitShaderPropertyIDs();

            // In follow mode a clear, bare scene must not inherit the prefab's blowing snow.
            float drift = _currentDrift;
            if (cloudSkySyncMode == 2) drift *= Mathf.Max(_currentSnow, _currentAccumulation);
            // Skip both transparent fog passes only when they contribute nothing.
            bool parkFog = cloudSkySyncMode == 2 && _currentSnow <= 0f && drift <= 0f;
            if (volumetricSnowFogRenderer != null && parkFog != _fogParked)
            {
                _fogParked = parkFog;
                volumetricSnowFogRenderer.enabled = !parkFog && qualityTier <= 1;
            }
            VRCShader.SetGlobalVector(_idParams, new Vector4(_currentSnow, _currentAccumulation, drift, 1.0f));
            VRCShader.SetGlobalVector(_idWind, new Vector4(_currentWind.x, _currentWind.y, _currentWind.z, _currentTurbulence));
            VRCShader.SetGlobalVector(_idSkyTint, new Vector4(_currentSkyTint.r, _currentSkyTint.g, _currentSkyTint.b, _currentSubsurface));
            VRCShader.SetGlobalVector(_idStyle, new Vector4(
                Mathf.Clamp(snowDensityMultiplier, 0.1f, 12.0f),
                Mathf.Clamp01(windBuildupWeight),
                Mathf.Clamp(globalGlimmerIntensity, 0f, 6.0f),
                Mathf.Clamp01(globalBreakupContrast)));
            VRCShader.SetGlobalVector(_idCover, new Vector4(
                Mathf.Clamp(_currentSnowCoverage, 0f, 4.0f),
                Mathf.Clamp(_currentSnowThickness, 0f, 4.0f),
                Mathf.Clamp(_currentDeepSnowDepth, 0f, 1.25f),
                (deepSnowWalkMode == 1) ? 2.0f : 1.0f));
            VRCShader.SetGlobalFloat(_idQualityTier, (float)qualityTier);

            // Push up to 4 custom 3D exclusion / melt boxes
            Vector4 mp0 = Vector4.zero, me0 = Vector4.zero;
            Vector4 mp1 = Vector4.zero, me1 = Vector4.zero;
            Vector4 mp2 = Vector4.zero, me2 = Vector4.zero;
            Vector4 mp3 = Vector4.zero, me3 = Vector4.zero;

            if (maskZones != null)
            {
                int len = maskZones.Length;
                if (len > 0 && maskZones[0] != null) { mp0 = maskZones[0].GetPackedPositionYaw(); me0 = maskZones[0].GetPackedExtentsFalloff(); }
                if (len > 1 && maskZones[1] != null) { mp1 = maskZones[1].GetPackedPositionYaw(); me1 = maskZones[1].GetPackedExtentsFalloff(); }
                if (len > 2 && maskZones[2] != null) { mp2 = maskZones[2].GetPackedPositionYaw(); me2 = maskZones[2].GetPackedExtentsFalloff(); }
                if (len > 3 && maskZones[3] != null) { mp3 = maskZones[3].GetPackedPositionYaw(); me3 = maskZones[3].GetPackedExtentsFalloff(); }
            }

            VRCShader.SetGlobalVector(_idMaskPos0, mp0);
            VRCShader.SetGlobalVector(_idMaskExt0, me0);
            VRCShader.SetGlobalVector(_idMaskPos1, mp1);
            VRCShader.SetGlobalVector(_idMaskExt1, me1);
            VRCShader.SetGlobalVector(_idMaskPos2, mp2);
            VRCShader.SetGlobalVector(_idMaskExt2, me2);
            VRCShader.SetGlobalVector(_idMaskPos3, mp3);
            VRCShader.SetGlobalVector(_idMaskExt3, me3);

            if (enableFootprints && _activeTrailRT != null)
            {
                VRCShader.SetGlobalTexture(_idTrailTex, _activeTrailRT);
            }

            if (useOverheadOcclusion && occlusionDepthCamera != null && occlusionDepthTexture != null && _hasCommittedOrigin)
            {
                Vector3 camPos = _committedCaptureOrigin;
                float capturedOrtho = (_lastCapturedOrthoSize > 0f) ? _lastCapturedOrthoSize : Mathf.Max(2.0f, occlusionOrthoSize);
                float invDiam = 1.0f / Mathf.Max(2.0f, capturedOrtho * 2.0f);
                float capturedFar = (_lastCapturedFarClip > 1f) ? _lastCapturedFarClip : occlusionDepthCamera.farClipPlane;
                VRCShader.SetGlobalVector(_idOccOrigin, new Vector4(camPos.x, camPos.y, camPos.z, invDiam));
                VRCShader.SetGlobalVector(_idOccRange, new Vector4(
                    occlusionDepthCamera.nearClipPlane,
                    capturedFar,
                    Mathf.Max(0f, occlusionSurfaceBias),
                    Mathf.Max(0.01f, occlusionVerticalSoftness)));
                VRCShader.SetGlobalTexture(_idOccDepthTex, occlusionDepthTexture);
                float rtW = Mathf.Max(1f, (float)occlusionDepthTexture.width);
                float rtH = Mathf.Max(1f, (float)occlusionDepthTexture.height);
                VRCShader.SetGlobalVector(_idOccDepthTexelSize, new Vector4(1.0f / rtW, 1.0f / rtH, rtW, rtH));
            }
            else
            {
                VRCShader.SetGlobalVector(_idOccOrigin, Vector4.zero);
            }
        }

        private void OnDisable()
        {
            _weatherDisabled = true;
            if (occlusionDepthCamera != null)
            {
                occlusionDepthCamera.enabled = false;
            }
            _cameraRenderedThisFrame = false;
            if (_idsInitialized)
            {
                VRCShader.SetGlobalVector(_idParams, Vector4.zero);
                VRCShader.SetGlobalVector(_idCover, Vector4.zero);
                VRCShader.SetGlobalVector(_idOccOrigin, Vector4.zero);
                VRCShader.SetGlobalVector(_idMaskExt0, Vector4.zero);
                VRCShader.SetGlobalVector(_idMaskExt1, Vector4.zero);
                VRCShader.SetGlobalVector(_idMaskExt2, Vector4.zero);
                VRCShader.SetGlobalVector(_idMaskExt3, Vector4.zero);
                VRCShader.SetGlobalVector(_idTrailOrigin, Vector4.zero);
                VRCShader.SetGlobalVector(_idTrailDeltaUV, Vector4.zero);
            }
            #if UNITY_EDITOR
            if (_hasSkySnapshot && _modifiedSkySnapshotMat != null)
            {
                if (_modifiedSkySnapshotMat.HasProperty("_Wind")) _modifiedSkySnapshotMat.SetVector("_Wind", _origSkyWind);
                if (_modifiedSkySnapshotMat.HasProperty("_CloudCoverage")) _modifiedSkySnapshotMat.SetFloat("_CloudCoverage", _origSkyCoverage);
                if (_modifiedSkySnapshotMat.HasProperty("_WeatherPrecip")) _modifiedSkySnapshotMat.SetVector("_WeatherPrecip", _origSkyPrecip);
                if (_modifiedSkySnapshotMat.HasProperty("_CloudTint")) _modifiedSkySnapshotMat.SetColor("_CloudTint", _origSkyCloudTint);
                _hasSkySnapshot = false;
            }
            #endif
        }

        // ====================================================================
        // Public Integration API (Zero-argument methods callable via Udon SendCustomEvent;
        // parameterized methods callable directly from UdonSharp scripts!)
        // ====================================================================
        public void SetWeatherState(
            float snowIntensity,
            float densityMul,
            float driftIntensity,
            Vector3 windVelocity,
            float turbulence,
            Color skyTint,
            float subsurfaceBoost,
            bool autoAccum,
            float manualAccum)
        {
            // Exit Follow-CloudSky mode when an explicit preset / API override is requested so it isn't overwritten next frame
            if (cloudSkySyncMode == 2)
            {
                cloudSkySyncMode = 0;
            }
            targetSnowIntensity = Mathf.Clamp01(snowIntensity);
            snowDensityMultiplier = Mathf.Clamp(densityMul, 0.1f, 12.0f);
            targetDriftIntensity = Mathf.Clamp01(driftIntensity);
            targetWindVelocity = windVelocity;
            targetTurbulence = Mathf.Clamp(turbulence, 0f, 6.0f);
            targetSkyAmbientTint = skyTint;
            targetSubsurfaceBoost = Mathf.Clamp(subsurfaceBoost, 0f, 6.0f);
            autoAccumulateFromSnowfall = autoAccum;
            manualSnowAccumulation = Mathf.Clamp01(manualAccum);
            PublishNetworkState();
        }

        public void SetSnowIntensity(float intensity)
        {
            targetSnowIntensity = Mathf.Clamp01(intensity);
            PublishNetworkState();
        }

        public void SetManualAccumulation(float accumulation)
        {
            autoAccumulateFromSnowfall = false;
            manualSnowAccumulation = Mathf.Clamp01(accumulation);
            PublishNetworkState();
        }

        public void SetWindVelocity(Vector3 windVelocity)
        {
            targetWindVelocity = windVelocity;
            PublishNetworkState();
        }

        public void SetSnowCoverageAndThickness(float coverage, float thickness)
        {
            globalSnowCoverage = Mathf.Clamp(coverage, 0f, 4.0f);
            globalSnowThickness = Mathf.Clamp(thickness, 0f, 4.0f);
            PublishNetworkState();
        }

        public void ApplyCoverPatchy()
        {
            deepSnowDepthMeters = 0.0f;
            SetSnowCoverageAndThickness(1.00f, 0.80f);
        }

        public void ApplyCoverFullBlanket()
        {
            deepSnowDepthMeters = 0.0f;
            SetSnowCoverageAndThickness(1.80f, 1.55f);
        }

        public void SetDeepSnowSettings(float depthMeters, int walkMode)
        {
            deepSnowDepthMeters = Mathf.Clamp(depthMeters, 0f, 1.0f);
            deepSnowWalkMode = Mathf.Clamp(walkMode, 0, 1);
            if (deepSnowDepthMeters > 0.05f && globalSnowCoverage < 1.55f)
            {
                globalSnowCoverage = 1.85f;
                globalSnowThickness = Mathf.Max(globalSnowThickness, 1.65f);
            }
            PublishNetworkState();
        }

        public void ApplyDeepSnow1MeterWade()
        {
            globalSnowCoverage = 1.88f;
            globalSnowThickness = 1.85f;
            deepSnowDepthMeters = 1.0f;
            deepSnowWalkMode = 0;
            PublishNetworkState();
        }

        public void ApplyDeepSnow1MeterWalkTop()
        {
            globalSnowCoverage = 1.88f;
            globalSnowThickness = 1.85f;
            deepSnowDepthMeters = 1.0f;
            deepSnowWalkMode = 1;
            PublishNetworkState();
        }

        public void ApplyDeepSnowOff()
        {
            deepSnowDepthMeters = 0.0f;
            PublishNetworkState();
        }

        private void ApplyDeepSnowSceneObjects()
        {
            float d = Mathf.Clamp(_currentDeepSnowDepth, 0f, 1.0f);
            bool showBlanket = (d > 0.015f);

            if (deepSnowBlanketRenderers != null)
            {
                for (int i = 0; i < deepSnowBlanketRenderers.Length; i++)
                {
                    Renderer r = deepSnowBlanketRenderers[i];
                    if (r != null && r.enabled != showBlanket)
                    {
                        r.enabled = showBlanket;
                    }
                }
            }

            if (deepSnowWalkColliderRoots != null)
            {
                bool enableWalkTop = (deepSnowWalkMode == 1 && d > 0.03f);
                // Snap walkable snow collider to target height immediately when enabled (avoids slow 2s creep trapping player feet)
                float colScaleY = Mathf.Max(0.02f, Mathf.Clamp(deepSnowDepthMeters, 0f, 1.0f));
                for (int i = 0; i < deepSnowWalkColliderRoots.Length; i++)
                {
                    Transform t = deepSnowWalkColliderRoots[i];
                    if (t == null) continue;
                    Vector3 sc = t.localScale;
                    if (Mathf.Abs(sc.y - colScaleY) > 0.002f)
                    {
                        t.localScale = new Vector3(sc.x, colScaleY, sc.z);
                    }
                    Collider col = (_cachedWalkColliders != null && i < _cachedWalkColliders.Length)
                        ? _cachedWalkColliders[i]
                        : t.GetComponent<Collider>();
                    if (col != null && col.enabled != enableWalkTop)
                    {
                        col.enabled = enableWalkTop;
                    }
                }
            }

            if (deepSnowRoofCaps != null)
            {
                float capMul = Mathf.Lerp(1.0f, Mathf.Max(1.0f, roofSnowCapMaxScaleY), d);
                bool hasBase = (deepSnowRoofCapBaseScaleY != null && deepSnowRoofCapBaseScaleY.Length == deepSnowRoofCaps.Length);
                for (int i = 0; i < deepSnowRoofCaps.Length; i++)
                {
                    Transform cap = deepSnowRoofCaps[i];
                    if (cap == null) continue;
                    float baseY = hasBase ? Mathf.Max(0.05f, deepSnowRoofCapBaseScaleY[i]) : 1.0f;
                    float targetY = baseY * capMul;
                    Vector3 sc = cap.localScale;
                    if (Mathf.Abs(sc.y - targetY) > 0.002f)
                    {
                        cap.localScale = new Vector3(sc.x, targetY, sc.z);
                    }
                }
            }
        }

        // Local per-player quality controls (never synced)
        public void SetQualityTier(int tier)
        {
            qualityTier = Mathf.Clamp(tier, 0, 2);
            ApplyQualityTierInternal();
            ApplyParticleRates();
            PushGlobalShaderUniforms();
        }

        public void CycleQualityTier()
        {
            SetQualityTier((qualityTier + 1) % 3);
        }

        public void ApplyQualityUltra() { SetQualityTier(0); }
        public void ApplyQualityBalanced() { SetQualityTier(1); }
        public void ApplyQualityVRLite() { SetQualityTier(2); }

        public void SetRoofOcclusionEnabled(bool enabledState)
        {
            useOverheadOcclusion = enabledState;
            if (enabledState)
            {
                UpdateTrackingAndOcclusion(true);
            }
            else
            {
                if (occlusionDepthCamera != null)
                {
                    occlusionDepthCamera.enabled = false;
                }
                _cameraRenderedThisFrame = false;
            }
            PushGlobalShaderUniforms();
        }

        public void ToggleRoofOcclusion()
        {
            SetRoofOcclusionEnabled(!useOverheadOcclusion);
        }

        // ====================================================================
        // Built-in Weather Presets (EasySnow 5 Presets + Clear + Post-Storm Sunny)
        // ====================================================================
        public void ApplyPresetClear()
        {
            globalSnowCoverage = 0.4f;
            globalSnowThickness = 0.25f;
            deepSnowDepthMeters = 0.0f;
            SetWeatherState(0.0f, 1.0f, 0.0f, new Vector3(0.5f, 0f, 0.2f), 0.15f,
                new Color(0.95f, 0.97f, 1.0f, 1f), 1.0f, true, 0.0f);
        }

        public void ApplyPresetClearSnowyGround()
        {
            globalSnowCoverage = 1.38f;
            globalSnowThickness = 1.15f;
            SetWeatherState(0.0f, 1.0f, 0.0f, new Vector3(0.5f, 0f, 0.2f), 0.15f,
                new Color(0.96f, 0.98f, 1.0f, 1f), 1.35f, false, 0.85f);
        }

        public void ApplyPresetLightSnow()
        {
            globalSnowCoverage = 0.72f;
            globalSnowThickness = 0.45f;
            SetWeatherState(0.28f, 0.85f, 0.05f, new Vector3(0.8f, 0f, 0.4f), 0.35f,
                new Color(0.88f, 0.93f, 0.99f, 1f), 1.15f, true, 0.30f);
        }

        public void ApplyPresetFlurries()
        {
            globalSnowCoverage = 0.88f;
            globalSnowThickness = 0.62f;
            SetWeatherState(0.48f, 1.35f, 0.25f, new Vector3(2.6f, 0f, 1.2f), 0.95f,
                new Color(0.84f, 0.90f, 0.97f, 1f), 1.20f, true, 0.45f);
        }

        public void ApplyPresetHeavySnow()
        {
            globalSnowCoverage = 1.02f;
            globalSnowThickness = 0.82f;
            SetWeatherState(0.82f, 2.25f, 0.52f, new Vector3(2.4f, 0f, 1.2f), 0.72f,
                new Color(0.82f, 0.88f, 0.96f, 1f), 1.25f, true, 0.82f);
        }

        public void ApplyPresetBlizzard()
        {
            globalSnowCoverage = 1.82f;
            globalSnowThickness = 1.65f;
            SetWeatherState(1.0f, 4.60f, 1.0f, new Vector3(9.2f, 0f, 4.0f), 1.75f,
                new Color(0.72f, 0.80f, 0.90f, 1f), 1.40f, true, 1.0f);
        }

        public void ApplyPresetFoggySnow()
        {
            globalSnowCoverage = 1.15f;
            globalSnowThickness = 0.95f;
            SetWeatherState(0.42f, 1.10f, 0.35f, new Vector3(1.0f, 0f, 0.5f), 0.30f,
                new Color(0.86f, 0.91f, 0.97f, 1f), 1.30f, true, 0.65f);
        }
    }
}
