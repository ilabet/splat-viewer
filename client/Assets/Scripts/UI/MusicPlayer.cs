// Social Splat Mobile - custom music from a Spotify or SoundCloud link.
//
// Neither service gives apps a raw audio stream, so this plays their own embedded player in a small
// Android WebView strip pinned to the bottom of the screen: that keeps music inside the app, through
// the service's licensed player. Spotify's embed plays full tracks only for a listener signed in to
// Spotify in that WebView; otherwise it plays 30-second previews.
using System;
using UnityEngine;

namespace SplatViewer.UI
{
    public static class MusicPlayer
    {
        public const string PrefKey = "splat.music";
        public static string Link
        {
            get => PlayerPrefs.GetString(PrefKey, "");
            set { PlayerPrefs.SetString(PrefKey, (value ?? "").Trim()); }
        }

        // Turns a pasted Spotify or SoundCloud HTTPS link into the service's embeddable player URL.
        public static string EmbedUrl(string link)
        {
            if (string.IsNullOrWhiteSpace(link)) return null;
            if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)) return null;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return null;
            var host = uri.Host.ToLowerInvariant();
            if (host == "soundcloud.com" || host.EndsWith(".soundcloud.com"))
                return "https://w.soundcloud.com/player/?auto_play=true&visual=false&url=" + Uri.EscapeDataString(uri.AbsoluteUri);
            if (host == "open.spotify.com")
            {
                var path = uri.AbsolutePath.TrimStart('/');
                if (path.StartsWith("embed/", StringComparison.OrdinalIgnoreCase))
                    return "https://open.spotify.com/" + path;
                return "https://open.spotify.com/embed/" + path;
            }
            return null;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject _web;

        public static void Play()
        {
            var url = EmbedUrl(Link);
            if (url == null) return;
            var act = new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");
            if (act == null) return;
            act.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (_web == null)
                    {
                        _web = new AndroidJavaObject("android.webkit.WebView", act);
                        _web.Call("setWebViewClient", new AndroidJavaObject("android.webkit.WebViewClient"));
                        var s = _web.Call<AndroidJavaObject>("getSettings");
                        s.Call("setJavaScriptEnabled", true);
                        s.Call("setDomStorageEnabled", true);
                        s.Call("setMediaPlaybackRequiresUserGesture", false);
                        float d = Screen.dpi > 0 ? Screen.dpi / 160f : 2f;
                        var lp = new AndroidJavaObject("android.widget.FrameLayout$LayoutParams", -1, (int)(86 * d), 80 /* bottom */);
                        act.Call("addContentView", _web, lp);
                    }
                    _web.Call("setVisibility", 0);
                    _web.Call("loadUrl", url);
                }
                catch (Exception e) { Debug.LogWarning("Social Splat Mobile: music player failed: " + e.Message); }
            }));
        }

        public static void Stop()
        {
            if (_web == null) return;
            var act = new AndroidJavaClass("com.unity3d.player.UnityPlayer").GetStatic<AndroidJavaObject>("currentActivity");
            if (act == null) return;
            act.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try { _web.Call("loadUrl", "about:blank"); _web.Call("setVisibility", 8); }
                catch { }
            }));
        }
#else
        public static void Play() { var l = Link; if (EmbedUrl(l) != null) Debug.Log("Social Splat Mobile: music (Android WebView only): " + l); }
        public static void Stop() { }
#endif
    }
}
