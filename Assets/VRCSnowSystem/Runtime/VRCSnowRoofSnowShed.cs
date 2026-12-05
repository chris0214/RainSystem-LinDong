using UdonSharp;
using UnityEngine;

namespace VRCSnow
{
    /// <summary>
    /// Random sloped-roof & overhanging-eave snow-powder shedding component (VRCSnowSystem v1.7).
    /// Periodically releases organic dual-layer snow-powder cascades (falling powder clumps + wind-whipped
    /// billowing snow mist) along a configurable roof eave line. Responds automatically to VRCSnowWeatherController
    /// accumulation, wind velocity, and local quality tier, with zero continuous network traffic.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VRCSnowRoofSnowShed : UdonSharpBehaviour
    {
        [Header("1. Weather Link & Eave Geometry")]
        [Tooltip("Optional link to VRCSnowWeatherController (drives snow gating, wind drift & quality scaling).")]
        public VRCSnowWeatherController weatherController;
        [Tooltip("Enable automatic random roof snow shedding.")]
        public bool enableShedding = true;
        [Tooltip("Length of the roof eave edge along local X axis (meters).")]
        [Range(0.4f, 24.0f)] public float eaveWidth = 6.2f;
        [Tooltip("Minimum snow accumulation (0..1) required before roof starts shedding snow powder.")]
        [Range(0.05f, 0.95f)] public float minSnowToShed = 0.22f;

        [Header("2. Random Shedding Cadence & Wind Trigger")]
        [Tooltip("Shortest quiet interval between random roof snow falls (seconds).")]
        [Range(1.5f, 45.0f)] public float minIntervalSeconds = 5.5f;
        [Tooltip("Longest quiet interval between random roof snow falls (seconds).")]
        [Range(2.5f, 90.0f)] public float maxIntervalSeconds = 15.0f;
        [Tooltip("How strongly high wind / blizzards speed up roof snow shedding frequency.")]
        [Range(0.0f, 2.0f)] public float windFrequencyBoost = 1.15f;
        [Tooltip("How strongly global snow wind blows falling snow dust sideways.")]
        [Range(0.0f, 1.5f)] public float windVelocityFollow = 0.62f;

        [Header("3. Dual-Layer Cascade Particle Systems")]
        public ParticleSystem powderCascadeParticles;
        public ParticleSystem mistPlumeParticles;
        [Range(8, 120)] public int minPowderBurst = 30;
        [Range(16, 180)] public int maxPowderBurst = 68;
        [Range(4, 60)] public int minMistBurst = 12;
        [Range(8, 90)] public int maxMistBurst = 26;

        private float _nextShedTime;
        private bool _pendingFollowup;
        private float _followupTime;
        private float _followupLocalX;
        private float _followupScale;

        private void Start()
        {
            // Trigger first organic roof snow cascade within 2..5.5s so players immediately notice living roof eaves!
            _nextShedTime = Time.time + Random.Range(2.0f, 5.5f);
            _pendingFollowup = false;
        }

        private void Update()
        {
            if (!enableShedding) return;

            float now = Time.time;

            // Optional secondary loose-snow dribble 0.3..0.75s after main clump breaks off
            if (_pendingFollowup && now >= _followupTime)
            {
                _pendingFollowup = false;
                EmitCascadeAt(_followupLocalX + Random.Range(-0.28f, 0.28f), _followupScale * 0.45f);
            }

            if (now < _nextShedTime) return;

            float accum = GetEffectiveAccumulation();
            float windMag = GetEffectiveWindSpeed();
            if (accum >= minSnowToShed)
            {
                float halfW = Mathf.Max(0.2f, eaveWidth * 0.46f);
                float spawnX = Random.Range(-halfW, halfW);
                float strengthScale = Mathf.Lerp(0.62f, 1.32f, Mathf.Clamp01(accum * 0.75f + windMag * 0.045f));

                EmitCascadeAt(spawnX, strengthScale);

                // 68% chance of an organic secondary trailing snow-dust cascade right beside the main slide
                if (Random.value < 0.68f)
                {
                    _pendingFollowup = true;
                    _followupTime = now + Random.Range(0.28f, 0.72f);
                    _followupLocalX = spawnX;
                    _followupScale = strengthScale;
                }
            }

            // Shorter intervals during heavy wind / blizzards; calm gentle intervals in light snow
            float windSpeedFactor = 1.0f / (1.0f + Mathf.Clamp01(windMag / 8.0f) * windFrequencyBoost);
            float lo = Mathf.Max(1.2f, minIntervalSeconds * windSpeedFactor);
            float hi = Mathf.Max(lo + 0.8f, maxIntervalSeconds * windSpeedFactor);
            _nextShedTime = now + Random.Range(lo, hi);
        }

        public void TriggerShedNow()
        {
            float halfW = Mathf.Max(0.2f, eaveWidth * 0.46f);
            float spawnX = Random.Range(-halfW, halfW);
            EmitCascadeAt(spawnX, 1.15f);
            _pendingFollowup = true;
            _followupTime = Time.time + Random.Range(0.25f, 0.55f);
            _followupLocalX = spawnX;
            _followupScale = 1.0f;
        }

        private float GetEffectiveAccumulation()
        {
            if (weatherController == null) return 0.85f;
            if (!weatherController.autoAccumulateFromSnowfall)
            {
                return Mathf.Clamp01(weatherController.manualSnowAccumulation);
            }
            float s = Mathf.Clamp01(weatherController.targetSnowIntensity);
            return (s > 0.02f) ? Mathf.Clamp01(0.20f + s * 0.88f) : 0.0f;
        }

        private float GetEffectiveWindSpeed()
        {
            if (weatherController == null) return 2.2f;
            Vector3 w = weatherController.targetWindVelocity;
            return Mathf.Sqrt(w.x * w.x + w.z * w.z);
        }

        private Vector3 GetEffectiveWindVelocity()
        {
            if (weatherController == null) return new Vector3(2.2f, 0f, 1.1f);
            return weatherController.targetWindVelocity;
        }

        private float GetQualityBurstScale()
        {
            if (weatherController == null) return 1.0f;
            if (weatherController.qualityTier == 1) return 0.65f;
            if (weatherController.qualityTier >= 2) return 0.35f;
            return 1.0f;
        }

        private void EmitCascadeAt(float localX, float strengthScale)
        {
            float qScale = GetQualityBurstScale();
            Vector3 wind = GetEffectiveWindVelocity() * windVelocityFollow;
            Vector3 localPos = new Vector3(localX, 0f, Random.Range(-0.07f, 0.07f));

            if (powderCascadeParticles != null)
            {
                powderCascadeParticles.transform.localPosition = localPos;
                ParticleSystem.VelocityOverLifetimeModule vel = powderCascadeParticles.velocityOverLifetime;
                vel.x = new ParticleSystem.MinMaxCurve(wind.x * 0.55f - 0.18f, wind.x * 1.10f + 0.18f);
                vel.z = new ParticleSystem.MinMaxCurve(wind.z * 0.55f - 0.18f, wind.z * 1.10f + 0.18f);

                int rawCount = Random.Range(minPowderBurst, Mathf.Max(minPowderBurst + 1, maxPowderBurst + 1));
                int count = Mathf.Clamp(Mathf.RoundToInt(rawCount * strengthScale * qScale), 6, 180);
                powderCascadeParticles.Emit(count);
            }

            if (mistPlumeParticles != null)
            {
                mistPlumeParticles.transform.localPosition = localPos + new Vector3(0f, -0.05f, 0f);
                ParticleSystem.VelocityOverLifetimeModule mVel = mistPlumeParticles.velocityOverLifetime;
                mVel.x = new ParticleSystem.MinMaxCurve(wind.x * 0.72f - 0.25f, wind.x * 1.35f + 0.25f);
                mVel.z = new ParticleSystem.MinMaxCurve(wind.z * 0.72f - 0.25f, wind.z * 1.35f + 0.25f);

                int rawMist = Random.Range(minMistBurst, Mathf.Max(minMistBurst + 1, maxMistBurst + 1));
                int mistCount = Mathf.Clamp(Mathf.RoundToInt(rawMist * strengthScale * qScale), 4, 90);
                mistPlumeParticles.Emit(mistCount);
            }
        }

        #if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Matrix4x4 oldMat = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;

            float halfW = Mathf.Max(0.2f, eaveWidth * 0.5f);
            Gizmos.color = enableShedding ? new Color(0.70f, 0.92f, 1.0f, 0.92f) : new Color(0.55f, 0.55f, 0.55f, 0.55f);
            Gizmos.DrawLine(new Vector3(-halfW, 0f, 0f), new Vector3(halfW, 0f, 0f));

            // Draw downward snow-cascade arrows along the roof eave line
            int arrows = Mathf.Clamp(Mathf.RoundToInt(eaveWidth * 1.2f), 3, 9);
            for (int i = 0; i < arrows; i++)
            {
                float t = (arrows > 1) ? (i / (float)(arrows - 1)) : 0.5f;
                float x = Mathf.Lerp(-halfW, halfW, t);
                Gizmos.DrawLine(new Vector3(x, 0f, 0f), new Vector3(x, -0.65f, 0.16f));
                Gizmos.DrawSphere(new Vector3(x, 0f, 0f), 0.045f);
            }

            Gizmos.matrix = oldMat;
        }
        #endif
    }
}
