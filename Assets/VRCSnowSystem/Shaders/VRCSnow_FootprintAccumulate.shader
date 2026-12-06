Shader "VRCSnow/Internal/FootprintAccumulate"
{
    Properties
    {
        _MainTex ("Previous Footprint Map", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "FootprintAccumulateBlit"

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "Includes/VRCSnow_Common.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;

            inline float VRCSnow_FPNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = frac(sin(dot(i, float2(127.1, 311.7))) * 43758.5453);
                float b = frac(sin(dot(i + float2(1.0, 0.0), float2(127.1, 311.7))) * 43758.5453);
                float c = frac(sin(dot(i + float2(0.0, 1.0), float2(127.1, 311.7))) * 43758.5453);
                float d = frac(sin(dot(i + float2(1.0, 1.0), float2(127.1, 311.7))) * 43758.5453);
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            inline void VRCSnow_ApplySingleStamp(
                float2 texelXZ,
                float4 stamp,
                float crumbleCoarse,
                float crumbleFine,
                inout float pit,
                inout float rim)
            {
                float R = stamp.w;
                if (R <= 0.01)
                {
                    return;
                }

                float2 delta = texelXZ - stamp.xz;
                float maxReach = R * 3.4;
                if (abs(delta.x) > maxReach || abs(delta.y) > maxReach)
                {
                    return;
                }

                float normDist;
                float soleDepthMul = 1.0;
                if (stamp.y > 100.0)
                {
                    // Circular seated hip/body snow impression (stamp.y sentinel = 999)
                    normDist = length(delta) / R;
                }
                else
                {
                    // High-precision winter boot sole silhouette (1.07cm/px: forefoot + arch notch + heel + lug tread!)
                    float s, c;
                    sincos(stamp.y, s, c);
                    // Unity yaw forward = (sin, cos), right = (cos, -sin)
                    float lx = delta.x * c - delta.y * s;
                    float lz = delta.x * s + delta.y * c;

                    // Clean organic winter boot capsule sole (smooth-min forefoot + full arch + heel -> ZERO peanut figure-8!)
                    float w = R;
                    float halfL = R * 1.58;

                    float2 pToe  = float2(lx / (w * 0.95), (lz - halfL * 0.30) / (halfL * 0.58));
                    float2 pMid  = float2(lx / (w * 0.86), (lz + halfL * 0.02) / (halfL * 0.48));
                    float2 pHeel = float2(lx / (w * 0.84), (lz + halfL * 0.46) / (halfL * 0.44));

                    float dToe  = length(pToe);
                    float dMid  = length(pMid);
                    float dHeel = length(pHeel);
                    // Polynomial smooth-min fuses toe, midfoot & heel into a single clean winter boot sole!
                    float h1 = saturate(0.5 + 0.5 * (dMid - dToe) / 0.28);
                    float dTM = lerp(dMid, dToe, h1) - 0.28 * h1 * (1.0 - h1);
                    float h2 = saturate(0.5 + 0.5 * (dHeel - dTM) / 0.28);
                    normDist = lerp(dHeel, dTM, h2) - 0.28 * h2 * (1.0 - h2);

                    // Natural weight distribution: slightly firmer toe/heel with gentle boot tread ribs
                    float archDip = 1.0 - smoothstep(0.55, 0.10, dMid) * smoothstep(0.75, 1.08, min(dToe, dHeel)) * 0.14;
                    float treadRibs = 0.94 + 0.06 * sin(lz * (1.0 / max(0.02, R)) * 9.5);
                    soleDepthMul = archDip * treadRibs;
                }

                if (normDist > 2.05)
                {
                    return;
                }

                // Dual-frequency snow crumble breakup along boot edge (powdery fractured snow, NOT rubber!)
                float crumble = (crumbleCoarse - 0.5) * 0.20 + (crumbleFine - 0.5) * 0.13;
                float effD = normDist + crumble;

                // Crisp compressed boot cavity in R (weighted by sole pressure & tread ribs)
                float newPit = smoothstep(1.04, 0.44, effD) * soleDepthMul;

                // Powdery pushed-out snow rim ridge around sole perimeter in G
                float innerRim = smoothstep(0.78, 1.10, effD);
                float outerRim = 1.0 - smoothstep(1.10, 1.76, effD);
                float newRim = innerRim * outerRim * (0.78 + 0.38 * crumbleCoarse);

                pit = max(pit, newPit);
                rim = max(rim, newRim);
            }

            float4 frag(v2f_img i) : SV_Target
            {
                // Explicit initialization clear pass (w < -0.5 clears buffer cleanly on Start / world reset)
                if (_UdonVRCSnow_TrailDeltaUV.w < -0.5)
                {
                    return float4(0.0, 0.0, 0.0, 1.0);
                }

                float2 uv = i.uv;

                // World-locked sliding window reprojection (exact texel-snapped delta -> zero blur/smear!)
                float2 prevUV = uv + _UdonVRCSnow_TrailDeltaUV.xy;
                float2 prev = float2(0.0, 0.0);
                bool inBounds = (prevUV.x > 0.002 && prevUV.x < 0.998 && prevUV.y > 0.002 && prevUV.y < 0.998);
                if (inBounds)
                {
                    prev = tex2D(_MainTex, prevUV).rg;
                }

                float invSpan = _UdonVRCSnow_TrailOrigin.w;
                float span = (invSpan > 1e-5) ? (1.0 / invSpan) : 18.0;
                float2 texelXZ = _UdonVRCSnow_TrailOrigin.xz + (uv - 0.5) * span;
                float crumbleCoarse = VRCSnow_FPNoise(texelXZ * 13.5);
                float crumbleFine   = VRCSnow_FPNoise(texelXZ * 31.0 + float2(7.3, 11.9));

                // Natural snowfall refill physics:
                // - When NOT snowing (decay == 0): footprints stay crisp and persistent (zero self-erasure!)
                // - When actively snowing: wind-blown flakes softly round sharp boot walls & multiplicatively fill
                //   the cavity with organic drift breakup (ZERO weird inward shrinking mini-holes!)
                float decay = max(0.0, _UdonVRCSnow_TrailDeltaUV.z);
                float pit = prev.r;
                float rim = prev.g;
                if (decay > 1e-5 && inBounds && (prev.r > 0.002 || prev.g > 0.002))
                {
                    float2 tStep = (_MainTex_TexelSize.x > 1e-6) ? (_MainTex_TexelSize.xy * 1.25) : float2(1.25 / 1024.0, 1.25 / 1024.0);
                    float2 nAvg = (
                        tex2D(_MainTex, clamp(prevUV + float2( tStep.x, 0.0), 0.002, 0.998)).rg +
                        tex2D(_MainTex, clamp(prevUV - float2( tStep.x, 0.0), 0.002, 0.998)).rg +
                        tex2D(_MainTex, clamp(prevUV + float2(0.0,  tStep.y), 0.002, 0.998)).rg +
                        tex2D(_MainTex, clamp(prevUV - float2(0.0,  tStep.y), 0.002, 0.998)).rg
                    ) * 0.25;
                    float softenW = saturate(decay * 3.5);
                    float2 softPrev = lerp(prev, nAvg, softenW);
                    float driftVar = 0.72 + 0.56 * crumbleCoarse;
                    pit = softPrev.r * saturate(1.0 - decay * 1.55 * driftVar);
                    rim = softPrev.g * saturate(1.0 - decay * 2.10 * driftVar);
                    if (pit < 0.005) pit = 0.0;
                    if (rim < 0.005) rim = 0.0;
                }

                if (invSpan > 1e-5)
                {
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp0, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp1, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp2, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp3, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp4, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp5, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp6, crumbleCoarse, crumbleFine, pit, rim);
                    VRCSnow_ApplySingleStamp(texelXZ, _UdonVRCSnow_Stamp7, crumbleCoarse, crumbleFine, pit, rim);

                    // Stepping on top of an older raised rim flattens the rim cleanly into the new crater
                    rim *= (1.0 - smoothstep(0.30, 0.68, pit));
                }

                return float4(saturate(pit), saturate(rim), 0.0, 1.0);
            }
            ENDCG
        }
    }
}
