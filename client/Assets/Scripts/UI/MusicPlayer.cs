// Social Splat Mobile - custom music from a Spotify or SoundCloud link.
//
// Neither service gives apps a raw audio stream, so this plays their own embedded player in a small
// Android WebView strip pinned to the bottom of the screen: that keeps music inside the app, through
// the service's licensed player. Spotify's embed plays full tracks only for a listener signed in to
// Spotify in that WebView; otherwise it plays 30-second previews. Off Android (the editor) the link
// is opened in the browser instead.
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

        // Turns a pasted link into the service's embeddable player URL, or null if it is neither.
        public static string EmbedUrl(string link)
        {
            if (string.IsNullOrWhiteSpace(link)) return null;
            if (link.Contains("soundcloud.com"))
                return "https://w.soundcloud.com/player/?auto_play=true&visual=false&url=" + Uri.EscapeDataString(link);
            if (link.Contains("open.spotify.com"))
            {
                // open.spotify.com/track/ID?si=...  ->  open.spotify.com/embed/track/ID
                var u = link.Split('?')[0].Replace("open.spotify.com/", "open.spotify.com/embed/");
                return u.Contains("/embed/embed/") ? u.Replace("/embed/embed/", "/embed/") : u;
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
            act.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try
                {
                    if (_web == null)
                    {
                        _web = new AndroidJavaObject("android.webkit.WebView", act);
                        var s = _web.Call<AndroidJavaObject>("getSettings");
                        s.Call("setJavaScriptEnabled", true);
                        s.Call("setDomStorageEnabled", true);
                        s.Call("setMediaPlaybackRequiresUserGesture", false);
                        float d = Screen.dpi > 0 ? Screen.dpi / 160f : 2f;
                        var lp = new AndroidJavaObject("android.widget.FrameLayout$LayoutParams", -1, (int)(90 * d), 80 /* bottom */);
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
            act.Call("runOnUiThread", new AndroidJavaRunnable(() => { _web.Call("loadUrl", "about:blank"); _web.Call("setVisibility", 8); }));
        }
#else
        public static void Play() { var l = Link; if (EmbedUrl(l) != null) Debug.Log("Social Splat Mobile: music (Android WebView only): " + l); }
        public static void Stop() { }
#endif
    }
}
