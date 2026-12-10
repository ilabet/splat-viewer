// Splat Viewer - a sky that is a gradient rather than one flat colour.
//
// Two colour bands split at the horizon: the top colour overhead, the horizon colour where the eye
// lands, and a ground colour below, so a region has distance to it. It follows the camera, so it is
// always behind everything, and it costs one full-screen draw.
Shader "SplatViewer/SkyGradient"
{
    Properties
    {
        _Top ("Top", Color) = (0.36, 0.50, 0.76, 1)
        _Horizon ("Horizon", Color) = (0.76, 0.81, 0.88, 1)
        _Ground ("Ground", Color) = (0.30, 0.28, 0.26, 1)
        _Sharpness ("Sharpness", Range(0.2, 8)) = 1.6
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Top, _Horizon, _Ground;
            float _Sharpness;

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float h = normalize(i.dir).y;
                float up = saturate(h);
                float down = saturate(-h);
                // Above the horizon the sky lightens toward the horizon; below it darkens.
                float3 above = lerp(_Horizon.rgb, _Top.rgb, pow(up, 1.0 / _Sharpness));
                float3 below = lerp(_Horizon.rgb, _Ground.rgb, pow(down, 1.0 / _Sharpness));
                return fixed4(h >= 0 ? above : below, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
