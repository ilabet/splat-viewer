// Social Splat Mobile - the loading screen shown between sign-in and the world.
//
// A spinning green crystal, a progress bar and rotating tips over a dark teal gradient, in the spirit
// of a life-sim loading screen. It is built in code (no prefab), sits above every other canvas, and
// plays the user's chosen music (see MusicPlayer) while it is up.
using UnityEngine;
using UnityEngine.UI;

namespace SplatViewer.UI
{
    public sealed class LoadingScreen : MonoBehaviour
    {
        static LoadingScreen _inst;

        static readonly string[] Tips =
        {
            "Your avatar is your first impression. Dress it well.",
            "Second Life has been running since 2003.",
            "Say hi. Most residents are friendly.",
            "Drag the right side of the screen to look around.",
            "Social Splat is on your phone's HUD. Tap the dock to open it.",
        };

        Canvas _canvas;
        RectTransform _gem;
        Image _gemImg;
        Image _fill;
        Text _tip, _status;
        float _progress, _target = 0.15f, _tipAt;
        int _tipIx;
        bool _hiding;
        float _hideAt;

        public static void Show(string status = "Connecting to Second Life")
        {
            if (_inst == null) _inst = new GameObject("Loading Screen").AddComponent<LoadingScreen>();
            _inst.gameObject.SetActive(true);
            _inst._hiding = false;
            _inst._progress = 0f; _inst._target = 0.15f;
            _inst._tipAt = Time.unscaledTime + 4f;
            _inst.SetStatus(status);
            MusicPlayer.Play();
        }

        public static void Progress(float to, string status = null)
        {
            if (_inst == null) return;
            _inst._target = Mathf.Max(_inst._target, Mathf.Clamp01(to));
            if (status != null) _inst.SetStatus(status);
        }

        // Fills the bar, holds it a moment, then removes the screen. Music keeps playing, in the
        // small strip MusicPlayer leaves at the bottom of the world view.
        public static void Hide()
        {
            if (_inst == null) return;
            _inst._target = 1f; _inst._hiding = true; _inst._hideAt = Time.unscaledTime + 0.8f;
            _inst.SetStatus("Welcome");
        }

        void SetStatus(string s) { if (_status) _status.text = s; }

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 500;
            var sc = gameObject.AddComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1080, 1920);
            sc.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();

            var bg = Img("bg", transform, new Color(0.03f, 0.1f, 0.14f, 1f));
            Stretch(bg.rectTransform);
            bg.raycastTarget = true;             // swallow taps so nothing under the screen reacts

            var glow = Img("glow", transform, new Color(0.13f, 0.89f, 0.63f, 0.10f));
            glow.sprite = Disc(128);
            Anchor(glow.rectTransform, 0.5f, 0.58f, 900, 900);

            _gemImg = Img("gem", transform, new Color(0.13f, 0.89f, 0.63f, 1f));
            _gemImg.sprite = Diamond(256);
            _gem = _gemImg.rectTransform;
            Anchor(_gem, 0.5f, 0.58f, 260, 420);

            _tip = Txt("tip", 34, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.85f));
            Anchor(_tip.rectTransform, 0.5f, 0.36f, 860, 160);
            _status = Txt("status", 28, TextAnchor.MiddleCenter, new Color(1, 1, 1, 0.5f));
            Anchor(_status.rectTransform, 0.5f, 0.27f, 860, 50);

            var track = Img("track", transform, new Color(1, 1, 1, 0.15f));
            Anchor(track.rectTransform, 0.5f, 0.31f, 760, 14);
            _fill = Img("fill", track.transform, new Color(0.13f, 0.89f, 0.63f, 1f));
            _fill.rectTransform.anchorMin = Vector2.zero;
            _fill.rectTransform.anchorMax = new Vector2(0f, 1f);
            _fill.rectTransform.offsetMin = _fill.rectTransform.offsetMax = Vector2.zero;

            var title = Txt("title", 40, TextAnchor.MiddleCenter, Color.white);
            title.text = "SOCIAL SPLAT";
            Anchor(title.rectTransform, 0.5f, 0.9f, 860, 80);
            _tip.text = Tips[0];
        }

        void Update()
        {
            float t = Time.unscaledTime;
            // The gem turns about its vertical axis: width follows |cos|, brightness follows facing.
            float c = Mathf.Cos(t * 2.2f);
            _gem.localScale = new Vector3(Mathf.Max(0.18f, Mathf.Abs(c)), 1f, 1f);
            _gem.anchoredPosition = new Vector2(0f, Mathf.Sin(t * 1.6f) * 18f);
            if (_gemImg != null)
                _gemImg.color = Color.Lerp(new Color(0.07f, 0.55f, 0.4f), new Color(0.45f, 1f, 0.8f), 0.5f + 0.5f * c);

            if (_target < 0.9f && !_hiding) _target = Mathf.Min(0.9f, _target + Time.unscaledDeltaTime * 0.03f);
            _progress = Mathf.MoveTowards(_progress, _target, Time.unscaledDeltaTime * 0.6f);
            _fill.rectTransform.anchorMax = new Vector2(_progress, 1f);

            if (t > _tipAt) { _tipAt = t + 4f; _tip.text = Tips[_tipIx++ % Tips.Length]; }
            if (_hiding && Time.unscaledTime > _hideAt && _progress >= 0.99f) gameObject.SetActive(false);
        }

        // ---- small builders ----

        Image Img(string n, Transform p, Color c)
        {
            var go = new GameObject(n, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(p, false);
            var i = go.GetComponent<Image>(); i.color = c; i.raycastTarget = false;
            return i;
        }

        Text Txt(string n, int size, TextAnchor a, Color c)
        {
            var go = new GameObject(n, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(transform, false);
            var t = go.GetComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            t.fontSize = size; t.alignment = a; t.color = c; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return t;
        }

        static void Stretch(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }
        static void Anchor(RectTransform r, float x, float y, float w, float h)
        { r.anchorMin = r.anchorMax = new Vector2(x, y); r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(w, h); r.anchoredPosition = Vector2.zero; }

        static Sprite Diamond(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = Mathf.Abs(x - n / 2f) / (n / 2f), dy = Mathf.Abs(y - n / 2f) / (n / 2f);
                    float d = dx + dy;                                   // 1 at the rim
                    float a = Mathf.Clamp01((1f - d) * n * 0.25f);       // soft edge
                    float shade = (y > n / 2f ? 1f : 0.75f) - dx * 0.25f; // lit top half
                    tex.SetPixel(x, y, new Color(shade, shade, shade, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        static Sprite Disc(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                    tex.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d)));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }
    }
}
