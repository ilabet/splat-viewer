// Splat Viewer - lets Unity compile against LibreMetaverse without the user touching plugins.
//
// The DLLs live in Assets/Plugins/libremetaverse (published from api/). Unity's plugin importer
// marks DLLs under Assets/Plugins as native on some platforms; this makes sure every one of them is
// treated as a managed plugin for the editor and for Android, and that the asmdef can reference them.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SplatViewer.Editor
{
    [InitializeOnLoad]
    public static class ImportLibreMetaverse
    {
        const string Dir = "Assets/Plugins/libremetaverse";

        static ImportLibreMetaverse() => EditorApplication.delayCall += Fix;

        [MenuItem("Splat Viewer/Re-import LibreMetaverse DLLs")]
        public static void Fix()
        {
            if (!Directory.Exists(Dir))
            {
                Debug.LogWarning($"Splat Viewer: {Dir} is missing. Publish it with " +
                                 "`dotnet publish -c Release -o ../client/Assets/Plugins/libremetaverse` from api/.");
                return;
            }
            foreach (var path in Directory.GetFiles(Dir, "*.dll", SearchOption.AllDirectories))
            {
                var importer = AssetImporter.GetAtPath(path) as PluginImporter;
                if (!importer) continue;
                importer.SetCompatibleWithAnyPlatform(false);
                importer.SetCompatibleWithEditor(true);
                importer.SetCompatibleWithPlatform(BuildTarget.Android, true);
                importer.SetPlatformData(BuildTarget.Android, "CPU", "ARM64");
                importer.SaveAndReimport();
            }
            Debug.Log("Splat Viewer: LibreMetaverse DLLs set as managed plugins.");
        }
    }
}
