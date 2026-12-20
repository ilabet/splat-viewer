// Splat Viewer - lighting that makes people look like people.
//
// The IMVU look is not a trick of the engine; it is a small set of things done well on every
// frame: a soft key light with real contact shadows, a sky that is brighter overhead than at the
// horizon, a fill light so faces are never black, a gentle rim so silhouettes read against the
// background, bloom on the bright parts, and a colour grade that warms the skin and cools the
// shadows. All of it has to fit in a phone's frame budget, so it is built out of what URP already
// has rather than custom passes.
//
// Profiles:
//   Low     one cascade, 16 m shadows, no rim, no bloom        (older phones)
//   Medium  two cascades, 24 m shadows, rim, bloom             (the default)
//   High    four cascades, 40 m shadows, rim, bloom, SSAO      (newer phones)
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SplatViewer.World
{
    public enum Quality { Low, Medium, High }

    public sealed class ViewerLighting : MonoBehaviour
    {
        public Quality Level = Quality.Medium;
        public PresetLook Preset;              // set by ViewerPreset; drives every value below
        public Light Sun;
        public Light Fill;
        public Light Rim;
        public float SlHours = 12f;
        public bool AutoCycle = true;
        float _nextCycle;

        public Color DaySun = new Color(1f, 0.95f, 0.86f);
        public Color DuskSun = new Color(1f, 0.68f, 0.45f);
        public Color NightSun = new Color(0.55f, 0.66f, 1f);
        public Color DaySky = new Color(0.47f, 0.58f, 0.78f);
        public Color DayEquator = new Color(0.78f, 0.82f, 0.88f);
        public Color DayGround = new Color(0.34f, 0.31f, 0.28f);
        public Color NightSky = new Color(0.05f, 0.06f, 0.12f);
        public Color NightGround = new Color(0.02f, 0.02f, 0.04f);

        void Awake()
        {
            if (PlayerPrefs.HasKey("splat.quality"))
                Level = (Quality)Mathf.Clamp(PlayerPrefs.GetInt("splat.quality", (int)Quality.Medium), 0, 2);
            if (!Sun) Sun = MakeLight("Sun", LightType.Directional, 1.15f);
            if (!Fill) Fill = MakeLight("Fill", LightType.Directional, 0.35f);
            if (!Rim) Rim = MakeLight("Rim", LightType.Directional, 0.45f);
            if (AutoCycle) SlHours = CurrentSlHours();
            Apply();
        }

        void Update()
        {
            if (!AutoCycle || Time.time < _nextCycle) return;
            _nextCycle = Time.time + 10f;
            SetWorldTime(CurrentSlHours());
        }

        // Second Life's default day cycle is 4 real hours (14,400 seconds) per 24 SL hours.
        static float CurrentSlHours()
        {
            var secs = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 14400L;
            return (secs / 14400f) * 24f;
        }

        Light MakeLight(string name, LightType type, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = type;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        public void SetWorldTime(float hours)
        {
            SlHours = Mathf.Repeat(hours, 24f);
            Apply();
        }

        public void SetQuality(Quality q)
        {
            Level = q;
            PlayerPrefs.SetInt("splat.quality", (int)q);
            Apply();
        }

        public void Apply()
        {
            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (rp)
            {
                rp.supportsHDR = Level != Quality.Low;
                rp.msaaSampleCount = Level == Quality.High ? 4 : 2;
                rp.shadowDistance = Preset?.ShadowDistance ?? Level switch { Quality.Low => 16f, Quality.Medium => 24f, _ => 40f };
                rp.shadowCascadeCount = Preset?.Cascades ?? Level switch { Quality.Low => 1, Quality.Medium => 2, _ => 4 };
                rp.shadowDepthBias = 0.9f;
                rp.shadowNormalBias = 0.6f;

            }
            QualitySettings.shadowCascades = Level switch { Quality.Low => 1, Quality.Medium => 2, _ => 4 };
            QualitySettings.shadowResolution = Level switch
            {
                Quality.Low => UnityEngine.ShadowResolution.Low,
                Quality.Medium => UnityEngine.ShadowResolution.Medium,
                _ => UnityEngine.ShadowResolution.High,
            };
            QualitySettings.antiAliasing = Level == Quality.High ? 4 : 2;
            QualitySettings.pixelLightCount = Level == Quality.Low ? 2 : 4;

            var look = Preset;
            // ---- the sun: angle, colour and shadow behaviour by time of day -------------------
            var elevation = Mathf.Sin((SlHours - 6f) / 24f * Mathf.PI * 2f);
            var day = elevation > 0f;
            var horizon = Mathf.Abs(elevation) < 0.25f;
            Sun.transform.rotation = Quaternion.Euler(Mathf.Max(4f, Mathf.Abs(elevation) * 88f), 144f, 0f);
            Sun.color = !day ? NightSun : horizon ? DuskSun : DaySun;
            Sun.intensity = Mathf.Clamp(Mathf.Abs(elevation) * 1.35f + 0.06f, 0.06f, 1.25f);
            Sun.shadows = look != null
                ? (look.SoftShadows && Level != Quality.Low ? LightShadows.Soft : LightShadows.Hard)
                : (Level == Quality.Low ? LightShadows.Hard : LightShadows.Soft);
            Sun.shadowStrength = look != null ? look.ShadowStrength * (horizon ? 0.7f : 1f)
                                              : (horizon ? 0.42f : 0.72f);
            if (look != null)
            {
                Sun.color = !day ? NightSun : horizon ? DuskSun : look.Sun;
                Sun.intensity = Mathf.Clamp(Sun.intensity, 0f, 1f) * look.SunIntensity;
            }
            Sun.shadowBias = 0.03f;
            Sun.shadowNormalBias = 0.35f;
            Sun.shadowNearPlane = 0.2f;

            // ---- fill: from the opposite side, so nothing is ever flat black ------------------
            Fill.enabled = Level != Quality.Low;
            Fill.color = look != null ? look.Fill : day ? new Color(0.62f, 0.72f, 0.95f) : new Color(0.32f, 0.38f, 0.62f);
            Fill.intensity = look != null ? (day ? look.FillIntensity : look.FillIntensity * 0.5f)
                                          : (day ? 0.32f : 0.18f);
            Fill.shadows = LightShadows.None;
            Fill.transform.rotation = Quaternion.Euler(28f, 144f + 150f, 0f);

            // ---- rim: a light behind the subject, which is what separates a figure from a wall --
            Rim.enabled = Level != Quality.Low;
            Rim.color = look != null ? look.Rim : day ? new Color(1f, 0.97f, 0.92f) : new Color(0.7f, 0.78f, 1f);
            Rim.intensity = look != null ? (day ? look.RimIntensity : look.RimIntensity * 0.5f)
                                         : (day ? 0.55f : 0.3f);
            Rim.shadows = LightShadows.None;
            Rim.transform.rotation = Quaternion.Euler(18f, 144f + 190f, 0f);

            // ---- sky: a gradient, not a flat colour, which is most of the IMVU look -----------
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = look != null ? (day ? look.SkyTop : NightSky) : day ? DaySky : NightSky;
            RenderSettings.ambientEquatorColor = look != null ? (day ? look.SkyHorizon : NightSky * 1.4f) : day ? DayEquator : NightSky * 1.4f;
            RenderSettings.ambientGroundColor = look != null ? (day ? look.SkyGround : NightGround) : day ? DayGround : NightGround;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = look?.FogStart ?? 45f;
            RenderSettings.fogEndDistance = look?.FogEnd ?? 150f;   // matches the far LOD ring
            RenderSettings.fogColor = day ? (look?.Fog ?? new Color(0.68f, 0.76f, 0.88f)) : new Color(0.06f, 0.07f, 0.12f);

            RenderSettings.reflectionIntensity = 0.7f;
            ApplyGrade(day);
        }

        // A grade on the camera's post stack: bloom on the bright parts and a warm/cool split that
        // gives skin its glow without washing the world out.
        void ApplyGrade(bool day)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var data = cam.GetComponent<UniversalAdditionalCameraData>()
                       ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = Level != Quality.Low;
            data.antialiasing = Level == Quality.High
                ? AntialiasingMode.SubpixelMorphologicalAntiAliasing
                : AntialiasingMode.FastApproximateAntialiasing;
            data.antialiasingQuality = AntialiasingQuality.Medium;
            data.renderShadows = true;

            var volume = GetComponent<Volume>() ?? gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            var profile = volume.profile;
            if (profile == null) { profile = ScriptableObject.CreateInstance<VolumeProfile>(); volume.profile = profile; }

            var bloom = profile.Has<Bloom>() ? profile.components.Find(c => c is Bloom) as Bloom
                                              : profile.Add<Bloom>(true);
            bloom.active = Level != Quality.Low;
            var look = Preset;
            bloom.intensity.Override(day ? (look?.Bloom ?? 0.55f) : 0.35f);
            bloom.threshold.Override(look?.BloomThreshold ?? 1.05f);
            bloom.scatter.Override(look?.Scatter ?? 0.72f);

            var color = profile.Has<ColorAdjustments>() ? profile.components.Find(c => c is ColorAdjustments) as ColorAdjustments
                                                        : profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(day ? (look?.Exposure ?? 0.12f) : -0.15f);
            color.contrast.Override(look?.Contrast ?? 12f);
            color.saturation.Override(look?.Saturation ?? 8f);

            var wb = profile.Has<WhiteBalance>() ? profile.components.Find(c => c is WhiteBalance) as WhiteBalance
                                                 : profile.Add<WhiteBalance>(true);
            wb.temperature.Override(day ? 6f : -12f);
            wb.tint.Override(day ? 4f : 0f);

            var split = profile.Has<SplitToning>() ? profile.components.Find(c => c is SplitToning) as SplitToning
                                                   : profile.Add<SplitToning>(true);
            split.shadows.Override(new Color(0.42f, 0.48f, 0.68f));
            split.highlights.Override(new Color(0.95f, 0.88f, 0.78f));
            split.balance.Override(look?.CoolShadows ?? -10f);

            var vignette = profile.Has<Vignette>() ? profile.components.Find(c => c is Vignette) as Vignette
                                                   : profile.Add<Vignette>(true);
            vignette.intensity.Override(look?.Vignette ?? 0.22f);
            vignette.smoothness.Override(0.55f);

            // Ambient occlusion is a renderer feature in URP, not a volume override; it is added by
            // the renderer asset on the High profile only, so nothing to do per frame here.
        }
    }
}
