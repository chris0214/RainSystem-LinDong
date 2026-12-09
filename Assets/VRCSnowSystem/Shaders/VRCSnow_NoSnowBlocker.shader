Shader "VRCSnow/Utility/NoSnowBlocker"
{
    Properties
    {
        _EditorColor ("Editor Preview Color", Color) = (0.38, 0.82, 1.0, 0.16)
        _EditorEdgeColor ("Editor Wire Edge Color", Color) = (0.58, 0.92, 1.0, 0.78)
    }

    SubShader
    {
        Tags
        {
            // RenderQueue 2499 (<= 2500): stays inside Unity's opaque/cutout range so VRCSnow's
            // OverheadOcclusionCamera writes its depth cleanly for arbitrary glass roofs, canopies,
            // porches & custom dry indoor shelters (unlimited count & arbitrary mesh shapes!),
            // while ForceNoShadowCasting + zero ShadowCaster pass guarantees ZERO real light shadows!
            "Queue" = "AlphaTest+49"
            "RenderType" = "VRCSnowBlocker"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
        }

        // Pass 1: OverheadOcclusionCamera-Only Depth Writer (0 Real Shadows, 0 GameView / VRChat Footprint!)
        Pass
        {
            Name "OverheadSnowOcclusionDepthWrite"
            Tags { "LightMode" = "Always" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma vertex vertOcc
            #pragma fragment fragOcc
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _UdonVRCSnow_OccOrigin; // xyz: OverheadOcclusionCamera world pos, w: invOrthoDiam

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vertOcc(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Strictly match ONLY VRCSnow's straight-down orthographic OverheadOcclusionCamera!
                // Rejects MainCamera, SceneView, VRChat Mirrors, and any other cameras.
                float isOrtho        = step(0.5, unity_OrthoParams.w);
                float isStraightDown = step(0.998, abs(UNITY_MATRIX_V[2].y));
                float isOccActive    = step(1e-5, _UdonVRCSnow_OccOrigin.w);
                float distToOccCam   = length(_WorldSpaceCameraPos.xyz - _UdonVRCSnow_OccOrigin.xyz);
                float isExactOccCam  = isOrtho * isStraightDown * isOccActive * step(distToOccCam, 0.50);

                if (isExactOccCam < 0.5)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 0.0);
                    return o;
                }

                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 fragOcc(v2f i) : SV_Target
            {
                return 0;
            }
            ENDCG
        }

        // Pass 2: SceneView-Only Translucent Air-Wall Preview (100% clipped & invisible in GameView, Play Mode & VRChat!)
        Pass
        {
            Name "EditorPreviewOnly"
            Tags { "LightMode" = "Always" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _UdonVRCSnow_ShowBlockersInEditor;
            float4 _UdonVRCSnow_OccOrigin;
            fixed4 _EditorColor;
            fixed4 _EditorEdgeColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float isOccCam = step(0.5, unity_OrthoParams.w)
                               * step(0.998, abs(UNITY_MATRIX_V[2].y))
                               * step(1e-5, _UdonVRCSnow_OccOrigin.w)
                               * step(length(_WorldSpaceCameraPos.xyz - _UdonVRCSnow_OccOrigin.xyz), 0.50);
                if (_UdonVRCSnow_ShowBlockersInEditor < 0.5 || isOccCam > 0.5)
                {
                    o.pos = float4(0.0, 0.0, 0.0, 0.0);
                    return o;
                }

                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 edgeD = min(i.uv, 1.0 - i.uv);
                float border = 1.0 - smoothstep(0.012, 0.032, min(edgeD.x, edgeD.y));
                float diag = step(0.92, frac((i.uv.x + i.uv.y) * 8.0)) * 0.14;
                fixed4 col = lerp(_EditorColor, _EditorEdgeColor, saturate(border + diag));
                col.a = lerp(_EditorColor.a, _EditorEdgeColor.a, saturate(border + diag * 0.6));
                return col;
            }
            ENDCG
        }
    }
}
