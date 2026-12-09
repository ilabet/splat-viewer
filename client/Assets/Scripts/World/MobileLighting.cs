// Splat Viewer - mobile lighting: sun/moon + short cascaded shadows, nothing that heats a phone.
//
// Rules: one real-time directional light, shadows only to 24 m, point/spot lights never cast shadows,
// and at night the sky ambient is a flat colour rather than a probe.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SplatViewer.World
{
    public sealed class MobileLighting : MonoBehaviour
    {
        public Light Sun;
        public float ShadowDistance = 24f;
        public Color DayAmbient = new Color(0.42f, 0.45f, 0.50f);
        public Color NightAmbient = new Color(0.10f, 0.11f, 0.16f);
        public bool FollowsSecondLifeTime = true;

        // Second Life time: 4 hours in world to 1 hour real, starting from the region's day offset.
        public float SlHours = 12f;

        void Reset() => Sun = GetComponent<Light>();

        void OnEnable() => Apply();

        public void SetWorldTime(float hours)
        {
            SlHours = Mathf.Repeat(hours, 24f);
            Apply();
        }

        public void Apply()
        {
            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (rp)
            {
                rp.shadowDistance = ShadowDistance;
                rp.supportsHDR = false;                     // halves bandwidth on mobile
                rp.msaaSampleCount = 2;                     // URP Forward+ with the least cost MSAA
            }
            QualitySettings.shadowCascades = 2;             // 2 cascades: near shadows only
            QualitySettings.shadowResolution = UnityEngine.ShadowResolution.Medium;
            QualitySettings.shadowDistance = ShadowDistance;
            QualitySettings.antiAliasing = 2;
            QualitySettings.pixelLightCount = 4;

            if (!Sun) return;
            Sun.type = LightType.Directional;
            Sun.shadows = LightShadows.Soft;
            Sun.shadowStrength = 0.55f;
            Sun.shadowBias = 0.04f;
            Sun.shadowNormalBias = 0.4f;
            Sun.shadowNearPlane = 0.2f;

            // Sun/moon arc: 6 -> noon -> 18 -> midnight.
            var t = (SlHours - 6f) / 24f * Mathf.PI * 2f;
            Sun.transform.rotation = Quaternion.Euler(SlHours < 6f || SlHours > 18f ? 200f : 60f, 30f, 0f) *
                                     Quaternion.Euler(0f, 0f, 0f);
            var elevation = Mathf.Sin(t);
            var day = elevation > 0f;
            Sun.color = day ? new Color(1f, 0.96f, 0.87f) : new Color(0.62f, 0.71f, 1f);
            Sun.intensity = Mathf.Clamp(Mathf.Abs(elevation) * 1.2f, 0.05f, 1.15f);
            Sun.transform.rotation = Quaternion.Euler(elevation * 90f, 144f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;   // no probe: cheap and stable in crowds
            RenderSettings.ambientLight = day ? DayAmbient : NightAmbient;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 40f;
            RenderSettings.fogEndDistance = 120f;            // matches the LOD cull ring
            RenderSettings.fogColor = day ? new Color(0.62f, 0.72f, 0.85f) : new Color(0.07f, 0.08f, 0.13f);
        }
    }
}
