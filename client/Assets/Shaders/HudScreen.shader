// Splat Viewer's HUD screen shader: the phone skin is a plain texture around a live screen.
//
// The skin (SK_Screen) is yours to paint - the artwork that makes the phone look like a phone. This
// shader only takes that texture and draws the site's RenderTexture into the rectangle you mark on it,
// so a new skin needs no code change: mark the screen area in the alpha channel, or use the
// _ScreenRect values.
Shader "SplatViewer/HudScreen"
{
    Properties
    {
        _SkinTex ("Phone skin", 2D) = "white" {}
        _ScreenTex ("Social Splat screen", 2D) = "black" {}
        _ScreenRect ("Screen rect (xy size, zw centre, in 0-1)", Vector) = (0.86, 0.62, 0.5, 0.5)
        _TintColor ("Tint", Color) = (1,1,1,1)
        _GlowColor ("Glow", Color) = (0.85, 0.55, 0.95, 1)
        _GlowStrength ("Glow strength", Range(0,2)) = 0.45
        _EmissiveBoost ("Screen brightness", Range(0,3)) = 1.35
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "HudScreen"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; float3 positionWS : TEXCOORD2; };

            TEXTURE2D(_SkinTex); SAMPLER(sampler_SkinTex);
            TEXTURE2D(_ScreenTex); SAMPLER(sampler_ScreenTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _SkinTex_ST; float4 _ScreenTex_ST;
                float4 _ScreenRect; float4 _TintColor; float4 _GlowColor;
                float _GlowStrength; float _EmissiveBoost;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            // Screen area: _ScreenRect.zw is the centre, .xy the size, all in skin UV space.
            float screenMask(float2 uv)
            {
                float2 half = _ScreenRect.xy * 0.5;
                float2 d = abs(uv - _ScreenRect.zw);
                float2 edge = smoothstep(half, half - 0.004, d);
                return edge.x * edge.y;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float4 skin = SAMPLE_TEXTURE2D(_SkinTex, sampler_SkinTex, i.uv) * _TintColor;
                float2 suv = (i.uv - (_ScreenRect.zw - _ScreenRect.xy * 0.5)) / _ScreenRect.xy;
                // A phone page, so it reads the right way up on the HUD prim and here.
                float2 flipped = float2(suv.x, 1.0 - suv.y);
                float4 screen = SAMPLE_TEXTURE2D(_ScreenTex, sampler_ScreenTex, saturate(flipped));
                // The page is sRGB UI; bring it into the lit pipeline without crushing it.
                screen.rgb = GammaToLinearSpace(screen.rgb) * _EmissiveBoost;

                float mask = screenMask(i.uv);
                float3 baseColor = lerp(skin.rgb, screen.rgb, mask);
                // Screen light spills onto the skin edge, so the phone reads as lit, not pasted on.
                baseColor += _GlowColor.rgb * _GlowStrength * mask * screen.rgb;

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float3 n = normalize(i.normalWS);
                float ndl = saturate(dot(n, mainLight.direction));
                float3 lit = baseColor * (0.35 + 0.65 * ndl) * mainLight.color;
                return float4(lit, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
