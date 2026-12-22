// Splat Viewer - the in-world Social Splat HUD screen & native Android WebView overlay.
//
// Shows the same page the HUD's media prim shows (socialsplat.online/hud-screen): the site's home,
// with Splat Coins, shop, news and SL HUD controls. On Android, renders in a native WebView overlay
// positioned inside the AppShell sheet; on desktop/editor, opens in the system browser.
using SplatViewer.Net;
using UnityEngine;

namespace SplatViewer.UI
{
    public sealed class SplatScreen : MonoBehaviour
    {
        public const string DefaultSite = "https://www.socialsplat.online";
        public const string DefaultPage = "/hud-screen";

        public string Site = DefaultSite;
        public string Page = DefaultPage;
        public RenderTexture Target;
        public Material ScreenMaterial;      // SK_Screen: the phone skin + this texture in the middle
        public int Width = 540;              // the HUD prim's own size, so the site uses its mobile layout
        public int Height = 960;

        public string Url => Site + Page;
        public bool Visible => gameObject.activeSelf;
        public static bool NativeAndroid => Application.platform == RuntimePlatform.Android;

        public void Show() => gameObject.SetActive(true);

        public void Hide()
        {
            gameObject.SetActive(false);
            HideOverlay();
        }

        public void Navigate(string path)
        {
            Page = path.StartsWith("/") ? path : "/" + path;
            SendMessage("OnNavigate", Url, SendMessageOptions.DontRequireReceiver);
        }

        public static void ShowOverlay(string url, Rect screenPx)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var web = new AndroidJavaClass("online.socialsplat.viewer.SplatWebView"))
                web.CallStatic("show", act, url ?? (DefaultSite + DefaultPage),
                    Mathf.RoundToInt(screenPx.x), Mathf.RoundToInt(screenPx.y),
                    Mathf.Max(1, Mathf.RoundToInt(screenPx.width)),
                    Mathf.Max(1, Mathf.RoundToInt(screenPx.height)),
                    Release.Version);
#else
            if (!string.IsNullOrEmpty(url)) Application.OpenURL(url);
#endif
        }

        public static void GoBackOverlay()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var web = new AndroidJavaClass("online.socialsplat.viewer.SplatWebView"))
                web.CallStatic("goBack", act);
#endif
        }

        public static void HideOverlay()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var web = new AndroidJavaClass("online.socialsplat.viewer.SplatWebView"))
                web.CallStatic("hide", act);
#endif
        }

        public static bool PollDetectedProfile(out string username, out string avatarUrl)
        {
            username = "";
            avatarUrl = "";
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var web = new AndroidJavaClass("online.socialsplat.viewer.SplatWebView"))
                {
                    if (!web.CallStatic<bool>("hasPendingProfile")) return false;
                    username = web.CallStatic<string>("consumeDetectedUser") ?? "";
                    avatarUrl = web.CallStatic<string>("getDetectedAvatar") ?? "";
                    return !string.IsNullOrEmpty(username);
                }
            }
            catch { }
#endif
            return false;
        }

        void Awake()
        {
            if (Target)
            {
                Target.width = Width;
                Target.height = Height;
            }
            if (ScreenMaterial && Target) ScreenMaterial.SetTexture("_ScreenTex", Target);
        }
    }
}
