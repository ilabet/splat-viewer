// Splat Viewer - avatar skin.
//
// A lit material with the three things that make a figure read as a person on a small screen: light
// that scatters through the silhouette (a wrapped diffuse term), a rim that separates the body from
// whatever is behind it, and a soft sheen that stops the baked skin looking like painted plastic.
Shader "SplatViewer/Skin"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Baked skin", 2D) = "white" {}
        _Softness ("Scatter", Range(0,1)) = 0.65
        _Rim ("Rim", Range(0,2)) = 0.55
        _Sheen ("Sheen", Range(0,1)) = 0.35
        _Smoothness ("Smoothness", Range(0,1)) = 0.22
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Color; float4 _MainTex_ST;
                float _Softness, _Rim, _Sheen, _Smoothness;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
                float4 shadowCoord : TEXCOORD3;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.normalWS = GetVertexNormalInputs(v.normalOS).normalWS;
                o.viewWS = GetWorldSpaceViewDir(p.positionWS);
                o.shadowCoord = GetShadowCoord(p);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                half3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * _Color.rgb;
                float3 n = normalize(i.normalWS);
                float3 v = normalize(i.viewWS);

                Light main = GetMainLight(i.shadowCoord);
                // Wrapped diffuse: the terminator softens, which is the scatter through skin.
                float ndl = dot(n, main.direction);
                float wrapped = saturate((ndl + _Softness) / (1.0 + _Softness));
                half3 diffuse = albedo * main.color * wrapped * main.shadowAttenuation;

                // Rim: strongest where the surface turns away, which outlines the figure.
                float rim = pow(1.0 - saturate(dot(n, v)), 2.5) * _Rim;
                diffuse += albedo * rim * (main.color * 0.5 + 0.5);

                // Sheen: a broad highlight, never a hard specular dot.
                float3 h = normalize(main.direction + v);
                diffuse += main.color * pow(saturate(dot(n, h)), 24.0) * _Sheen * 0.25;

                // Ambient, so nothing goes flat black under the chin.
                diffuse += albedo * SampleSH(n) * 0.55;

                return half4(diffuse, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = ApplyShadowClampedBias(posWS, nWS, _LightDirection, TransformWorldToHClip(posWS));
                return o;
            }
            half4 frag (Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
