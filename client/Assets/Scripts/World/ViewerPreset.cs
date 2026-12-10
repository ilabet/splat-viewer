// Splat Viewer - the look of the viewer, in two presets.
//
// The same world is drawn two ways, and the app switches between them from Settings:
//
//   Preset 1  soft, bright, flattering: a warm key light, a big fill, bloom, a pastel sky and a
//             gentle grade. Characters read like they are in a studio, which is the phone look.
//   Preset 2  grounded and neutral: a higher, whiter sun with hard contact shadows, a real sky
//             gradient, less bloom and a natural grade, so a region looks like the region.
//
// The preset drives the lighting, the sky, the avatar materials and the camera framing, so nothing
// else in the viewer has to know which one is on.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SplatViewer.World
{
    public enum Preset { One, Two }

    [Serializable]
    public sealed class PresetLook
    {
        public string Name;
        public Color Sun;
        public float SunIntensity;
        public float ShadowStrength;
        public bool SoftShadows;
        public Color Fill;
        public float FillIntensity;
        public Color Rim;
        public float RimIntensity;
        public Color SkyTop, SkyHorizon, SkyGround;
        public Color Fog;
        public float FogStart, FogEnd;
        public float Bloom, BloomThreshold, Scatter;
        public float Contrast, Saturation, Exposure;
        public float WarmHighlights, CoolShadows;
        public float Vignette;
        public int Cascades;
        public float ShadowDistance;
        public float CameraHeight = 2.2f;
        public float CameraPitch = 12f;
        public float CameraDistance = 0f;      // 0 = first person, otherwise a chase distance
    }

    public static class Looks
    {
        public static PresetLook Of(Preset p) => p == Preset.One ? One : Two;

        // Preset 1: bright, soft, warm - the studio look.
        public static readonly PresetLook One = new PresetLook
        {
            Name = "Preset 1",
            Sun = new Color(1f, 0.95f, 0.88f), SunIntensity = 1.30f,
            ShadowStrength = 0.55f, SoftShadows = true,
            Fill = new Color(0.66f, 0.76f, 1f), FillIntensity = 0.45f,
            Rim = new Color(1f, 0.98f, 0.94f), RimIntensity = 0.65f,
            SkyTop = new Color(0.52f, 0.63f, 0.86f), SkyHorizon = new Color(0.90f, 0.86f, 0.90f),
            SkyGround = new Color(0.42f, 0.39f, 0.40f),
            Fog = new Color(0.80f, 0.82f, 0.92f), FogStart = 55f, FogEnd = 170f,
            Bloom = 0.62f, BloomThreshold = 0.95f, Scatter = 0.75f,
            Contrast = 10f, Saturation = 12f, Exposure = 0.20f,
            WarmHighlights = 12f, CoolShadows = -14f, Vignette = 0.26f,
            Cascades = 2, ShadowDistance = 26f,
            CameraHeight = 2.1f, CameraPitch = 10f,
        };

        // Preset 2: neutral, grounded, a little cooler and more contrast.
        public static readonly PresetLook Two = new PresetLook
        {
            Name = "Preset 2",
            Sun = new Color(1f, 0.99f, 0.96f), SunIntensity = 1.15f,
            ShadowStrength = 0.82f, SoftShadows = false,
            Fill = new Color(0.55f, 0.63f, 0.78f), FillIntensity = 0.22f,
            Rim = new Color(0.92f, 0.95f, 1f), RimIntensity = 0.28f,
            SkyTop = new Color(0.36f, 0.50f, 0.76f), SkyHorizon = new Color(0.76f, 0.81f, 0.88f),
            SkyGround = new Color(0.30f, 0.28f, 0.26f),
            Fog = new Color(0.70f, 0.75f, 0.84f), FogStart = 40f, FogEnd = 145f,
            Bloom = 0.20f, BloomThreshold = 1.25f, Scatter = 0.55f,
            Contrast = 18f, Saturation = -4f, Exposure = 0.0f,
            WarmHighlights = 4f, CoolShadows = -8f, Vignette = 0.12f,
            Cascades = 4, ShadowDistance = 40f,
            CameraHeight = 2.35f, CameraPitch = 16f,
        };
    }

    public sealed class ViewerPreset : MonoBehaviour
    {
        public Preset Current = Preset.One;
        public ViewerLighting Lighting;
        public Camera Cam;

        public event Action<Preset> Changed;

        public PresetLook Look => Looks.Of(Current);

        public void Set(Preset p)
        {
            Current = p;
            PlayerPrefs.SetInt("splat.viewer.preset", p == Preset.One ? 1 : 2);
            PlayerPrefs.Save();
            Apply();
            Changed?.Invoke(p);
        }

        public static Preset Load() =>
            PlayerPrefs.GetInt("splat.viewer.preset", 1) == 2 ? Preset.Two : Preset.One;

        public void Apply()
        {
            var look = Look;
            if (Lighting != null)
            {
                Lighting.Preset = look;
                Lighting.Apply();
            }
            ApplySky(look);
        }

        // A real sky: a gradient from the preset's three colours, drawn behind everything.
        void ApplySky(PresetLook look)
        {
            var sky = RenderSettings.skybox;
            if (sky == null || !sky.HasProperty("_Top"))
            {
                var shader = Shader.Find("SplatViewer/SkyGradient");
                if (shader == null) return;
                sky = new Material(shader);
                RenderSettings.skybox = sky;
            }
            sky.SetColor("_Top", look.SkyTop);
            sky.SetColor("_Horizon", look.SkyHorizon);
            sky.SetColor("_Ground", look.SkyGround);
            RenderSettings.fogColor = look.Fog;
            RenderSettings.fogStartDistance = look.FogStart;
            RenderSettings.fogEndDistance = look.FogEnd;
            if (Cam != null) Cam.clearFlags = CameraClearFlags.Skybox;
        }
    }
}
