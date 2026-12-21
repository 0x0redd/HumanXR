// Anatomy layer shader for the skinned BodyParts3D meshes (URP, single-pass instanced stereo safe).
//  - vertex colour = per-structure base colour (baked by build_anatomy_rig.py)
//  - TEXCOORD1.x  = structure index into _PartState (r: selected/hover, g: activity, b: visibility)
//  - pass 1 writes depth only, pass 2 blends colour against it, so each layer shows one clean
//    translucent surface instead of every inner face of the mesh.
Shader "HumanXR/AnatomySkinned"
{
    Properties
    {
        _Tint ("Tint", Color) = (1,1,1,1)
        _Alpha ("Layer alpha", Range(0,1)) = 1
        _PartState ("Part state", 2D) = "white" {}
        _HighlightColor ("Highlight", Color) = (1,0.9,0.3,1)
        _ActiveColor ("Activity", Color) = (1,0.45,0.15,1)
        _Rim ("Rim", Range(0,2)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_PartState); SAMPLER(sampler_PartState);
        CBUFFER_START(UnityPerMaterial)
            float4 _Tint;
            float _Alpha;
            float4 _PartState_TexelSize;
            float4 _HighlightColor;
            float4 _ActiveColor;
            float _Rim;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 color      : COLOR;
            float2 uv1        : TEXCOORD1;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS   : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
            float4 color      : TEXCOORD2;
            float4 state      : TEXCOORD3;
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.color = v.color;
            float u = (floor(v.uv1.x) + 0.5) * _PartState_TexelSize.x;
            o.state = SAMPLE_TEXTURE2D_LOD(_PartState, sampler_PartState, float2(u, 0.5), 0);
            return o;
        }

        float AlphaOf(Varyings i)
        {
            float a = _Alpha * i.state.b;
            a = max(a, i.state.r * 0.9 * step(0.001, _Alpha));     // selected structures stay readable
            a = max(a, i.state.g * 0.85 * step(0.001, _Alpha * i.state.b));
            return a;
        }
        ENDHLSL

        Pass
        {
            Name "AnatomyDepth"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            half4 Frag(Varyings i) : SV_Target
            {
                clip(AlphaOf(i) - 0.02);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "AnatomyColor"
            Tags { "LightMode"="UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float a = AlphaOf(i);
                clip(a - 0.02);
                float3 n = normalize(i.normalWS);
                float3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                float ndv = abs(dot(n, viewDir));               // double sided: thin membranes light from both faces
                float3 keyDir = normalize(float3(0.3, 0.8, 0.5));
                float key = abs(dot(n, keyDir));
                float3 baseCol = i.color.rgb * _Tint.rgb;
                float3 col = baseCol * (0.42 + 0.38 * ndv + 0.25 * key);
                col += _Rim * pow(1.0 - ndv, 3.0) * 0.35;
                col = lerp(col, _ActiveColor.rgb * (0.7 + 0.5 * ndv), saturate(i.state.g));
                col = lerp(col, _HighlightColor.rgb * (0.75 + 0.35 * ndv), saturate(i.state.r));
                // translucent layers read better with stronger silhouettes
                float alpha = saturate(a * (0.75 + 0.5 * (1.0 - ndv)));
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
