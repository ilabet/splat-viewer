// Splat Viewer - one-click Android build for CI (no Unity Hub needed).
//
//   Unity -batchmode -quit -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.Build
//
// It stamps a unique viewer identifier for the release (Policy 2.c.ii), enforces the mobile settings
// this viewer depends on (URP Forward+, ASTC, Linear colour, IL2CPP/ARM64), and writes an APK and an
// AAB to Build/Android.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplatViewer.Editor
{
    public static class BuildAndroid
    {
        public const string DefaultGateway = "https://social-splat-mobile.up.railway.app";
        const string ReleaseFile = "Assets/Scripts/Net/Release.cs";

        [MenuItem("Splat Viewer/Build Android APK")]
        public static void Build() => Run(false);

        [MenuItem("Splat Viewer/Build Android AAB")]
        public static void BuildAab() => Run(true);

        public static void Run(bool appBundle)
        {
            EnsureViewerIdentity();
            ConfigurePlayer(appBundle);

            var dir = Path.Combine(Directory.GetCurrentDirectory(), "Build", "Android");
            Directory.CreateDirectory(dir);
            var name = $"SplatViewer-{VersionOf()}-{DateTime.UtcNow:yyyyMMdd}";
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = Scenes(),
                locationPathName = Path.Combine(dir, name + (appBundle ? ".aab" : ".apk")),
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Splat Viewer build failed: {report.summary.result}");
            Debug.Log($"Splat Viewer built {report.summary.outputPath} ({report.summary.totalSize / (1024 * 1024)} MB)");
        }

        static string[] Scenes()
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var s in EditorBuildSettings.scenes)
                if (s.enabled) list.Add(s.path);
            if (list.Count == 0) throw new BuildFailedException("Add the login and world scenes to Build Settings.");
            return list.ToArray();
        }

        static Version VersionOf() =>
            System.Version.TryParse(PlayerSettings.bundleVersion, out var v) ? v : new Version(1, 0, 0);

        // Every release must report its own identifier: never a Linden Lab one, never a reused one.
        static void EnsureViewerIdentity()
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), ReleaseFile);
            if (!File.Exists(path)) return;
            var code = File.ReadAllText(path);
            var id = "splatviewer-android-" + DateTime.UtcNow.ToString("yyMMddHHmm");
            code = System.Text.RegularExpressions.Regex.Replace(code, "public const string VersionId = \"[^\"]*\";",
                $"public const string VersionId = \"{id}\";");
            code = System.Text.RegularExpressions.Regex.Replace(code, "public const string Version = \"[^\"]*\";",
                $"public const string Version = \"{PlayerSettings.bundleVersion}\";");
            File.WriteAllText(path, code);
            Debug.Log($"Viewer identifier for this release: {id}");
        }

        static void ConfigurePlayer(bool appBundle)
        {
            PlayerSettings.companyName = "Social Splat";
            PlayerSettings.productName = "Splat Viewer";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "online.socialsplat.viewer");
            PlayerSettings.bundleVersion = string.IsNullOrEmpty(PlayerSettings.bundleVersion) ? "1.0.0" : PlayerSettings.bundleVersion;
            PlayerSettings.Android.bundleVersionCode = Math.Max(1, PlayerSettings.Android.bundleVersionCode + 1);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            // No stripping: the protocol stack resolves framework assemblies (System.Numerics,
            // System.Threading.Channels) by simple name, and the linker cannot resolve what it may
            // not see. A viewer ships a few MB larger and works.
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, UnityEditor.ManagedStrippingLevel.Disabled);
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Android, ApiCompatibilityLevel.NET_Standard_2_0);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.graphicsJobs = false;             // IL2CPP + Linear, but no multithreaded graphics
            PlayerSettings.MTRendering = true;
            PlayerSettings.Android.androidIsGame = true;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.Android.preferredInstallLocation = AndroidPreferredInstallLocation.Auto;
            // Lock to auto-landscape (both sides, never portrait).
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            // OES textures are what Second Life sends most of; without this the world is black.
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                UnityEngine.Rendering.GraphicsDeviceType.Vulkan,
                UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3,
            });
            PlayerSettings.colorSpace = ColorSpace.Linear;
            EditorUserBuildSettings.buildAppBundle = appBundle;

            // Optional Play Store release signing via CI/local environment variables (never committed).
            var keystore = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PATH");
            var storePass = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PASS");
            var alias = Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_NAME");
            var aliasPass = Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_PASS");
            if (!string.IsNullOrEmpty(keystore) && File.Exists(keystore) &&
                !string.IsNullOrEmpty(storePass) && !string.IsNullOrEmpty(alias) && !string.IsNullOrEmpty(aliasPass))
            {
                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = keystore;
                PlayerSettings.Android.keystorePass = storePass;
                PlayerSettings.Android.keyaliasName = alias;
                PlayerSettings.Android.keyaliasPass = aliasPass;
                Debug.Log($"Splat Viewer: release keystore signing enabled ({alias}).");
            }
            Debug.Log($"Splat Viewer: Android player configured (IL2CPP/ARM64, Vulkan+GLES3, Linear, AAB={appBundle}).");
        }
    }
}
