Shader "Hidden/VRCSnow/OccDepthOnly"
{
    Properties
    {
        _MainTex ("Base (RGB) Trans (A)", 2D) = "white" {}
        _Color ("Main Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
    }

    // Pure depth-only replacement for Edit-Mode OverheadOcclusionCamera (DX11 & DX12 safe, no GrabPass):
    //   - Uses Cull Back for standard Opaque/Cutout/Tree RenderTypes so Edit-Mode matches Play-Mode WYSIWYG!
    //   - Uses Cull Off strictly for double-sided VRCSnowBlocker & OpaqueDoubleSided.
    //   - Guards zero-defaulted _Color / _Cutoff / _MainTex_ST under Camera.RenderWithShader.
    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_ST;
    fixed4 _Color;
    fixed _Cutoff;

    struct appdata_solid
    {
        float4 vertex : POSITION;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct v2f_solid
    {
        float4 pos : SV_POSITION;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    v2f_solid vertSolid(appdata_solid v)
    {
        v2f_solid o;
        UNITY_SETUP_INSTANCE_ID(v);
        UNITY_INITIALIZE_OUTPUT(v2f_solid, o);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
        o.pos = UnityObjectToClipPos(v.vertex);
        return o;
    }

    fixed4 fragSolid(v2f_solid i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return 0;
    }

    struct appdata_cut
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct v2f_cut
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
        UNITY_VERTEX_OUTPUT_STEREO
    };

    v2f_cut vertCut(appdata_cut v)
    {
        v2f_cut o;
        UNITY_SETUP_INSTANCE_ID(v);
        UNITY_INITIALIZE_OUTPUT(v2f_cut, o);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
        o.pos = UnityObjectToClipPos(v.vertex);
        // Guard missing _MainTex_ST (reads as 0 under RenderWithShader on custom shaders)
        o.uv = (dot(_MainTex_ST.xy, _MainTex_ST.xy) > 1e-6) ? (v.uv * _MainTex_ST.xy + _MainTex_ST.zw) : v.uv;
        return o;
    }

    fixed4 fragCut(v2f_cut i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        // Guard missing _Color (reads as 0 -> would clip 100% of leaves) & missing _Cutoff (reads as 0 -> would never clip)
        fixed colA   = (dot(_Color, fixed4(1.0, 1.0, 1.0, 1.0)) > 1e-4) ? _Color.a : 1.0;
        fixed cutoff = (_Cutoff > 1e-4) ? _Cutoff : 0.5;
        fixed alpha  = tex2D(_MainTex, i.uv).a * colA;
        clip(alpha - cutoff);
        return 0;
    }

    fixed4 fragOpaqueDS(v2f_cut i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        // Only alpha-clip OpaqueDoubleSided materials that explicitly declare a non-zero _Cutoff;
        // prevents clipping opaque double-sided cloth/wood roofs packing smoothness in _MainTex.a!
        if (_Cutoff > 1e-4)
        {
            fixed colA = (dot(_Color, fixed4(1.0, 1.0, 1.0, 1.0)) > 1e-4) ? _Color.a : 1.0;
            clip(tex2D(_MainTex, i.uv).a * colA - _Cutoff);
        }
        return 0;
    }
    ENDCG

    // 1. Standard Opaque geometry & Terrains (Cull Back matches Play-Mode WYSIWYG)
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            CGPROGRAM
            #pragma vertex vertSolid
            #pragma fragment fragSolid
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    // 2. VRCSnow NoSnowBlocker air-walls & 1:1 glass roof seals (explicitly double-sided)
    SubShader
    {
        Tags { "RenderType" = "VRCSnowBlocker" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma vertex vertSolid
            #pragma fragment fragSolid
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    // 3. Cutout foliage / fences / perforated roofs (zero-default safe)
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma vertex vertCut
            #pragma fragment fragCut
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    // 4. Unity Terrain / SpeedTree opaque trunks
    SubShader
    {
        Tags { "RenderType" = "TreeOpaque" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            CGPROGRAM
            #pragma vertex vertSolid
            #pragma fragment fragSolid
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    // 5. Unity Terrain / SpeedTree cutout leaves
    SubShader
    {
        Tags { "RenderType" = "TreeTransparentCutout" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma vertex vertCut
            #pragma fragment fragCut
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    // 6. Explicit double-sided opaque/cutout third-party shaders (only clips when _Cutoff > 0)
    SubShader
    {
        Tags { "RenderType" = "OpaqueDoubleSided" }
        Pass
        {
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma vertex vertCut
            #pragma fragment fragOpaqueDS
            #pragma multi_compile_instancing
            ENDCG
        }
    }
}
