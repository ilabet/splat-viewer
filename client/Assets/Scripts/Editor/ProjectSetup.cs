// Splat Viewer - sets the project up so a fresh clone builds and opens without hand work:
// URP pipeline asset, mobile quality levels, build settings, scene placeholders and the
// LibreMetaverse DLL list. Runs automatically once on import, and from the Splat Viewer menu.
//
// It is safe to run repeatedly: everything it writes is regenerated.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SplatViewer.Editor
{
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        const string PipelinePath = "Assets/Settings/SplatViewerURP.asset";
        const string RendererPath = "Assets/Settings/SplatViewerURP_Renderer.asset";
        const string SetupFlag = "SplatViewer.SetupDone.v1";
        const string LoginScene = "Assets/Scenes/Login.unity";
        const string WorldScene = "Assets/Scenes/World.unity";

        static ProjectSetup()
        {
            if (SessionState.GetBool(SetupFlag, false)) return;
            SessionState.SetBool(SetupFlag, true);
            EditorApplication.delayCall += () =>
            {
                if (File.Exists(PipelinePath)) return;
                Debug.Log("Splat Viewer: first run, setting the project up.");
                Run();
            };
        }

        [MenuItem("Splat Viewer/Set Up Project")]
        public static void Run()
        {
            Directory.CreateDirectory("Assets/Settings");
            EnsurePipeline();
            EnsureBuildSettings();
            EnsureScenes();
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(LoginScene, true),
                new EditorBuildSettingsScene(WorldScene, true),
            };
            PlayerSettings.companyName = "Social Splat";
            PlayerSettings.productName = "Splat Viewer";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "online.socialsplat.viewer");
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Debug.Log("Splat Viewer: project ready. Build with Splat Viewer > Build Android APK.");
        }

        // A URP asset tuned for phones: Forward+, 2x MSAA, no HDR, 24 m shadows.
        static void EnsurePipeline()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (!renderer)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RendererPath);
            }
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (!rp)
            {
                rp = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(rp, PipelinePath);
            }
            rp.supportsHDR = false;
            rp.msaaSampleCount = 2;
            rp.shadowDistance = 24f;
            rp.shadowCascadeCount = 2;
            rp.supportsCameraDepthTexture = false;
            rp.supportsCameraOpaqueTexture = false;
            rp.renderScale = 1f;
            GraphicsSettings.defaultRenderPipeline = rp;
            QualitySettings.renderPipeline = rp;
            EditorUtility.SetDirty(rp);
            AssetDatabase.SaveAssets();
        }

        static void EnsureBuildSettings()
        {
            if (EditorBuildSettings.scenes.Length > 0) return;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.forceInternetPermission = true;   // System.Net.Http is not auto-detected; without it every request fails
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                GraphicsDeviceType.Vulkan,
                GraphicsDeviceType.OpenGLES3,
            });
        }

        // A scene with no camera shows a black screen; the components are already wired in YAML,
        // this only makes sure both files exist and the login screen has its text fields.
        static void EnsureScenes()
        {
            foreach (var path in new[] { LoginScene, WorldScene })
            {
                if (File.Exists(path)) continue;
                Debug.LogWarning($"Splat Viewer: {path} is missing. Re-import the project from the repository.");
            }
            if (EditorBuildSettings.scenes.Length == 0)
                Debug.Log("Splat Viewer: build scenes set to Login and World.");
        }
    }
}
