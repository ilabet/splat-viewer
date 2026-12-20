// Social Splat Mobile - saved in-game photo gallery.
//
// Captures in-world PNG snapshots into Application.persistentDataPath/gallery and loads them
// for the Sims-style Gallery view on the login screen.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SplatViewer.UI
{
    public static class PhotoGallery
    {
        public static string Folder
        {
            get
            {
                var dir = Path.Combine(Application.persistentDataPath, "gallery");
                try { Directory.CreateDirectory(dir); } catch { }
                return dir;
            }
        }

        public static string Capture(string regionName = null)
        {
            try
            {
                var safe = string.IsNullOrWhiteSpace(regionName)
                    ? "world"
                    : string.Concat(regionName.Trim().Split(Path.GetInvalidFileNameChars()));
                if (safe.Length > 24) safe = safe.Substring(0, 24);
                var name = $"splat_{DateTime.Now:yyyyMMdd_HHmmss}_{safe}.png";
                var fullPath = Path.Combine(Folder, name);
                // On Android, ScreenCapture.CaptureScreenshot prepends Application.persistentDataPath.
                var captureArg = Application.platform == RuntimePlatform.Android
                    ? Path.Combine("gallery", name)
                    : fullPath;
                ScreenCapture.CaptureScreenshot(captureArg);
                return fullPath;
            }
            catch { return null; }
        }

        public static List<string> ListNewestFirst()
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(Folder)) return list;
                var files = Directory.GetFiles(Folder, "*.png");
                Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
                list.AddRange(files);
            }
            catch { }
            return list;
        }

        public static Texture2D LoadTexture(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var bytes = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes)) return tex;
                UnityEngine.Object.Destroy(tex);
            }
            catch { }
            return null;
        }

        public static void Delete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
