// Social Splat Mobile - Sims-inspired split-screen login & mobile preferences.
//
// Landscape / tablet: left 64% embeds live Social Splat (https://www.socialsplat.online/) with
// quick tabs (Home, HUD, Wallet, Shop, News); right 36% is the Second Life sign-in sidebar in
// Social Splat's brand palette (dark charcoal + Blush + Lilac) with a prominent Play/Sign In
// button and bottom Social Splat + Settings actions.
// Portrait phone: top tab bar switches cleanly between Sign In, Social Splat site, and Settings.
//
// Policy compliance lives here:
//  - Terms of Service must be accepted before sign-in (Policy 1.f)
//  - Viewer name, version and "not provided or supported by Linden Lab" are visible (Policy 1.c/1.g)
//  - Password goes straight to Linden Lab from this device and is never stored
using System;
using System.Threading.Tasks;
using SplatViewer.Input;
using SplatViewer.Net;
using SplatViewer.World;
using UnityEngine;
using UnityEngine.UI;
using Vector2 = UnityEngine.Vector2;

namespace SplatViewer.UI
{
    public sealed class LoginScreen : MonoBehaviour
    {
        public InputField Username;       // "Firstname Lastname"
        public InputField Password;
        public Toggle TosAccepted;
        public Toggle BetaGrid;
        public Button SignIn;
        public Text Status;
        public Text About;                // version + disclaimer
        public Button PrivacyPolicy;
        public Button AboutViewer;

        // The Social Splat gateway. When it answers, the app uses its login token and its texture
        // proxy; when it does not, it logs in against Linden Lab directly after one second.
        public const string DefaultGateway = "https://social-splat-mobile.up.railway.app";
        public string GatewayUrl = DefaultGateway;

        public InputField GatewayField;
        public Action<LoginResult> OnLoggedIn;
        public Action<string> OnError;

        bool _busy;
        bool _built;
        bool _lastLandscape;
        int _lastW, _lastH;
        string _splatPath = "/";
        bool _webLoaded;
        bool _settingsOpen;
        bool _portraitBrowse;

        Canvas _canvas;
        RectTransform _leftPane, _rightPane, _portraitTabs, _settingsSheet;
        RectTransform _settingsBody;

        void Start()
        {
            ApplySavedPrefs();
            BuildUiIfMissing();
            if (About)
                About.text = $"{Release.Channel} {Release.Version}  \u00b7  {Release.Disclaimer}\nSupport: {Release.Support}";
            if (SignIn) SignIn.onClick.AddListener(() => _ = Submit());
            if (PrivacyPolicy) PrivacyPolicy.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/privacy"));
            if (AboutViewer) AboutViewer.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/viewer/about"));
            if (Password) Password.contentType = InputField.ContentType.Password;
            SetStatus("");
            RefreshLayout(true);
        }

        void Update()
        {
            if (!_built) return;
            if (Screen.width != _lastW || Screen.height != _lastH)
                RefreshLayout(false);
        }

        void OnDisable() => SplatScreen.HideOverlay();
        void OnDestroy() => SplatScreen.HideOverlay();

        static void ApplySavedPrefs()
        {
            var fps = PlayerPrefs.GetInt("splat.fps", 60);
            Application.targetFrameRate = fps == 30 ? 30 : 60;
        }

        void BuildUiIfMissing()
        {
            if (Username && Password && SignIn) return;
            _built = true;

            _canvas = new GameObject("Login UI", typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            _canvas.pixelPerfect = false;

            var scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var bg = _canvas.gameObject.AddComponent<Image>();
            bg.color = Theme.Surface;
            bg.raycastTarget = false;

            if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
                                        typeof(UnityEngine.EventSystems.StandaloneInputModule));
                es.transform.SetParent(_canvas.transform, false);
            }

            // ---- Portrait top switcher (only shown when Screen.height > Screen.width) ----
            _portraitTabs = MakePanel(_canvas.transform, "PortraitTabs", new Color(0.14f, 0.13f, 0.16f, 1f));
            _portraitTabs.anchorMin = new Vector2(0f, 1f);
            _portraitTabs.anchorMax = new Vector2(1f, 1f);
            _portraitTabs.pivot = new Vector2(0.5f, 1f);
            _portraitTabs.sizeDelta = new Vector2(0f, 92f);
            _portraitTabs.anchoredPosition = Vector2.zero;
            var pBar = _portraitTabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            pBar.padding = new RectOffset(16, 16, 12, 12);
            pBar.spacing = 12f;
            pBar.childControlWidth = true;
            pBar.childControlHeight = true;
            pBar.childForceExpandWidth = true;
            pBar.childForceExpandHeight = true;
            PillBtn(_portraitTabs, "Sign In", Theme.Blush, new Color(0.14f, 0.10f, 0.13f), () => { _portraitBrowse = false; CloseSettings(); RefreshLayout(true); });
            PillBtn(_portraitTabs, "Social Splat", Theme.Lilac, new Color(0.13f, 0.10f, 0.18f), () => { _portraitBrowse = true; CloseSettings(); RefreshLayout(true); });
            PillBtn(_portraitTabs, "Settings", Theme.Fill, Theme.Primary, OpenSettings);

            // ---- Left Pane: Social Splat Embedded Site ----
            _leftPane = MakePanel(_canvas.transform, "SocialSplatPane", new Color(0.196f, 0.192f, 0.192f, 1f)); // #323131
            var nav = MakePanel(_leftPane, "SplatNav", new Color(0.13f, 0.13f, 0.15f, 1f));
            nav.anchorMin = new Vector2(0f, 1f);
            nav.anchorMax = new Vector2(1f, 1f);
            nav.pivot = new Vector2(0.5f, 1f);
            nav.sizeDelta = new Vector2(0f, 84f);
            nav.anchoredPosition = Vector2.zero;
            var h = nav.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(16, 16, 12, 12);
            h.spacing = 10f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;

            NavTab(nav, "\u2190", 72f, Theme.Fill, Theme.Primary, () => SplatScreen.GoBackOverlay());
            NavTab(nav, "SOCIAL SPLAT", 210f, Theme.Blush, new Color(0.14f, 0.10f, 0.13f), () => NavigateSplat("/"));
            NavTab(nav, "HUD", 110f, Theme.Fill, Theme.Primary, () => NavigateSplat("/hud-screen"));
            NavTab(nav, "WALLET", 140f, Theme.Fill, Theme.Primary, () => NavigateSplat("/wallet"));
            NavTab(nav, "SHOP", 120f, Theme.Fill, Theme.Primary, () => NavigateSplat("/shop"));
            NavTab(nav, "NEWS", 120f, Theme.Fill, Theme.Primary, () => NavigateSplat("/news"));

            // Fallback body shown on non-Android platforms or while WebView loads
            var fallback = Label(_leftPane, new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), 30, TextAnchor.MiddleCenter);
            fallback.text = "SOCIAL SPLAT\nhttps://www.socialsplat.online\n\nLive site loads here on Android.";
            fallback.color = Theme.Secondary;
            fallback.rectTransform.sizeDelta = new Vector2(720f, 260f);

            // ---- Right Pane: Social Splat Brand Sidebar (Sims 4 style) ----
            _rightPane = MakePanel(_canvas.transform, "LoginSidebar", Color.white);
            var sideImg = _rightPane.GetComponent<Image>();
            sideImg.sprite = BrandGradient();
            sideImg.color = Color.white;
            sideImg.raycastTarget = false;

            Scroll(_rightPane, out var form);
            var v = form.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(36, 36, 36, 48);
            v.spacing = 18f;
            v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            var fit = form.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Wordmark
            var mark = FlowLabel(form, "SOCIAL SPLAT !", 56, FontStyle.Bold, Theme.Blush, 68f);
            mark.alignment = TextAnchor.MiddleCenter;
            var sub = FlowLabel(form, "SECOND LIFE MOBILE", 22, FontStyle.Bold, Theme.Lilac, 32f);
            sub.alignment = TextAnchor.MiddleCenter;

            // Big circular Play / Sign In button (Sims 4 signature hero CTA)
            var heroRow = new GameObject("HeroPlayRow", typeof(RectTransform), typeof(LayoutElement));
            heroRow.transform.SetParent(form, false);
            heroRow.GetComponent<LayoutElement>().preferredHeight = 156f;
            var playCircle = new GameObject("PlayCircle", typeof(RectTransform), typeof(Image), typeof(Button));
            playCircle.transform.SetParent(heroRow.transform, false);
            var prt = playCircle.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(144f, 144f);
            var pImg = playCircle.GetComponent<Image>();
            pImg.sprite = CircleSprite(128);
            pImg.color = Theme.Blush;
            var playTxt = Label(playCircle.transform, new Vector2(0.5f, 0.5f), new Vector2(6f, 0f), 64, TextAnchor.MiddleCenter);
            playTxt.text = "\u25b6";
            playTxt.color = new Color(0.14f, 0.10f, 0.14f);
            playTxt.rectTransform.sizeDelta = new Vector2(120f, 120f);
            playCircle.GetComponent<Button>().onClick.AddListener(() => _ = Submit());

            // Login credentials
            Username = FlowField(form, "Firstname Lastname", InputField.ContentType.Standard);
            Password = FlowField(form, "Password", InputField.ContentType.Password);

            TosAccepted = FlowCheck(form, "I accept the Terms of Service & Third-Party Viewer Policy");
            SignIn = FlowPrimary(form, "Sign in to Second Life");
            BetaGrid = FlowCheck(form, "Beta grid (Aditi)");

            Status = FlowLabel(form, "", 22, FontStyle.Normal, Theme.Blush, 54f);
            Status.alignment = TextAnchor.MiddleCenter;

            // Bottom Sims-style action buttons: Social Splat + Settings
            var iconRow = new GameObject("ActionRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            iconRow.transform.SetParent(form, false);
            iconRow.GetComponent<LayoutElement>().preferredHeight = 96f;
            var ih = iconRow.GetComponent<HorizontalLayoutGroup>();
            ih.spacing = 16f;
            ih.childControlWidth = true;
            ih.childControlHeight = true;
            ih.childForceExpandWidth = true;
            ih.childForceExpandHeight = true;
            PillBtn(iconRow.transform, "Social Splat", Theme.Lilac, new Color(0.13f, 0.10f, 0.18f), () =>
            {
                if (Screen.height > Screen.width) { _portraitBrowse = true; RefreshLayout(true); }
                else NavigateSplat("/");
            });
            PillBtn(iconRow.transform, "\u2699  Settings", Theme.Fill, Theme.Primary, OpenSettings);

            // Privacy & About links + Linden Lab policy disclaimer
            var linkRow = new GameObject("Links", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            linkRow.transform.SetParent(form, false);
            linkRow.GetComponent<LayoutElement>().preferredHeight = 52f;
            var lh = linkRow.GetComponent<HorizontalLayoutGroup>();
            lh.spacing = 12f;
            lh.childControlWidth = true;
            lh.childControlHeight = true;
            lh.childForceExpandWidth = true;
            lh.childForceExpandHeight = true;
            PrivacyPolicy = PillBtn(linkRow.transform, "Privacy Policy", new Color(1f, 1f, 1f, 0.08f), Theme.Secondary, null);
            AboutViewer = PillBtn(linkRow.transform, "About Viewer", new Color(1f, 1f, 1f, 0.08f), Theme.Secondary, null);

            About = FlowLabel(form, "", 18, FontStyle.Normal, Theme.Tertiary, 64f);
            About.alignment = TextAnchor.MiddleCenter;

            // Gateway migration (runs even before opening Settings)
            if (string.IsNullOrWhiteSpace(GatewayUrl) ||
                GatewayUrl.IndexOf("viewer.socialsplat.online", StringComparison.OrdinalIgnoreCase) >= 0)
                GatewayUrl = DefaultGateway;
            var savedGw = PlayerPrefs.GetString("splat.gateway", GatewayUrl) ?? GatewayUrl;
            if (savedGw.IndexOf("viewer.socialsplat.online", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                savedGw = DefaultGateway;
                PlayerPrefs.SetString("splat.gateway", savedGw);
            }
            if (!PlayerPrefs.HasKey("splat.gateway")) PlayerPrefs.SetString("splat.gateway", GatewayUrl);
            GatewayUrl = savedGw.Trim();

            if (Password)
                Password.onEndEdit.AddListener(v =>
                {
                    if (UnityEngine.Input.GetKeyDown(KeyCode.Return) ||
                        UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter)) _ = Submit();
                });

            BuildSettingsOverlay();
        }

        // ---- Mobile-friendly Viewer Preferences Sheet ----
        void BuildSettingsOverlay()
        {
            _settingsSheet = MakePanel(_canvas.transform, "LoginSettings", new Color(0.11f, 0.11f, 0.14f, 0.98f));
            _settingsSheet.anchorMin = Vector2.zero;
            _settingsSheet.anchorMax = Vector2.one;
            _settingsSheet.offsetMin = _settingsSheet.offsetMax = Vector2.zero;

            var header = MakePanel(_settingsSheet, "Header", new Color(0.16f, 0.15f, 0.20f, 1f));
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, 108f);
            header.anchoredPosition = Vector2.zero;

            var title = Label(header, new Vector2(0f, 0.5f), new Vector2(36f, 0f), 36, TextAnchor.MiddleLeft);
            title.text = "Viewer Preferences";
            title.fontStyle = FontStyle.Bold;
            title.color = Theme.Blush;
            title.rectTransform.pivot = new Vector2(0f, 0.5f);
            title.rectTransform.sizeDelta = new Vector2(540f, 70f);

            var done = PillBtn(header, "Done", Theme.Blush, new Color(0.14f, 0.10f, 0.13f), CloseSettings);
            var drt = done.GetComponent<RectTransform>();
            drt.anchorMin = drt.anchorMax = new Vector2(1f, 0.5f);
            drt.pivot = new Vector2(1f, 0.5f);
            drt.sizeDelta = new Vector2(180f, 72f);
            drt.anchoredPosition = new Vector2(-28f, 0f);

            var scrollHost = new GameObject("BodyHost", typeof(RectTransform));
            scrollHost.transform.SetParent(_settingsSheet, false);
            var shrt = scrollHost.GetComponent<RectTransform>();
            shrt.anchorMin = Vector2.zero;
            shrt.anchorMax = Vector2.one;
            shrt.offsetMin = new Vector2(0f, 0f);
            shrt.offsetMax = new Vector2(0f, -112f);

            Scroll(shrt, out _settingsBody);
            var v = _settingsBody.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(40, 40, 28, 60);
            v.spacing = 18f;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            var fit = _settingsBody.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _settingsSheet.gameObject.SetActive(false);
        }

        void PopulateSettings()
        {
            for (int i = _settingsBody.childCount - 1; i >= 0; i--)
                Destroy(_settingsBody.GetChild(i).gameObject);

            // Graphics quality
            FlowLabel(_settingsBody, "GRAPHICS QUALITY", 22, FontStyle.Bold, Theme.Lilac, 36f);
            var q = (Quality)PlayerPrefs.GetInt("splat.quality", (int)Quality.Medium);
            var qRow = ChoiceRow(_settingsBody);
            ChoiceBtn(qRow, "Low", q == Quality.Low, () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.Low); PopulateSettings(); });
            ChoiceBtn(qRow, "Medium", q == Quality.Medium, () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.Medium); PopulateSettings(); });
            ChoiceBtn(qRow, "High", q == Quality.High, () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.High); PopulateSettings(); });

            // Frame rate / battery
            FlowLabel(_settingsBody, "BATTERY & FRAME RATE", 22, FontStyle.Bold, Theme.Lilac, 36f);
            var fps = PlayerPrefs.GetInt("splat.fps", 60);
            var fRow = ChoiceRow(_settingsBody);
            ChoiceBtn(fRow, "30 fps (Battery)", fps == 30, () => { PlayerPrefs.SetInt("splat.fps", 30); Application.targetFrameRate = 30; PopulateSettings(); });
            ChoiceBtn(fRow, "60 fps (Smooth)", fps != 30, () => { PlayerPrefs.SetInt("splat.fps", 60); Application.targetFrameRate = 60; PopulateSettings(); });

            // Mobile controls
            FlowLabel(_settingsBody, "MOBILE CONTROLS", 22, FontStyle.Bold, Theme.Lilac, 36f);
            var layout = ControlLayout.Load();
            var mRow = ChoiceRow(_settingsBody);
            ChoiceBtn(mRow, "Hybrid", layout.Mode == ControlMode.Hybrid, () => { layout.Mode = ControlMode.Hybrid; layout.Save(); PopulateSettings(); });
            ChoiceBtn(mRow, "Thumbstick", layout.Mode == ControlMode.Thumbstick, () => { layout.Mode = ControlMode.Thumbstick; layout.Save(); PopulateSettings(); });
            ChoiceBtn(mRow, "Tap to Move", layout.Mode == ControlMode.ClickToMove, () => { layout.Mode = ControlMode.ClickToMove; layout.Save(); PopulateSettings(); });

            var flip = FlowCheck(_settingsBody, "Left-handed thumbstick");
            flip.isOn = layout.FlipThumbstick;
            flip.onValueChanged.AddListener(on => { layout.FlipThumbstick = on; layout.Save(); });

            // Data saver
            var saver = FlowCheck(_settingsBody, "Data saver (cap textures to 256 px)");
            saver.isOn = TextureProxy.DataSaver;
            saver.onValueChanged.AddListener(on => TextureProxy.DataSaver = on);

            // Music
            FlowLabel(_settingsBody, "MUSIC  \u00b7  Spotify or SoundCloud HTTPS link", 22, FontStyle.Bold, Theme.Lilac, 36f);
            var musicField = FlowField(_settingsBody, "https://open.spotify.com/...", InputField.ContentType.Standard);
            musicField.text = MusicPlayer.Link;
            musicField.onValueChanged.AddListener(v => MusicPlayer.Link = v);

            // Gateway
            FlowLabel(_settingsBody, "GATEWAY  \u00b7  leave empty to log in directly", 22, FontStyle.Bold, Theme.Lilac, 36f);
            GatewayField = FlowField(_settingsBody, DefaultGateway, InputField.ContentType.Standard);
            GatewayField.text = GatewayUrl;
            GatewayField.onValueChanged.AddListener(v =>
            {
                GatewayUrl = v.Trim();
                PlayerPrefs.SetString("splat.gateway", GatewayUrl);
            });
        }

        void OpenSettings()
        {
            _settingsOpen = true;
            SplatScreen.HideOverlay();
            PopulateSettings();
            _settingsSheet.gameObject.SetActive(true);
            _settingsSheet.SetAsLastSibling();
        }

        void CloseSettings()
        {
            _settingsOpen = false;
            if (_settingsSheet) _settingsSheet.gameObject.SetActive(false);
            RefreshLayout(true);
        }

        void NavigateSplat(string path)
        {
            _splatPath = string.IsNullOrEmpty(path) ? "/" : (path.StartsWith("/") ? path : "/" + path);
            UpdateWebView(true);
        }

        void RefreshLayout(bool forceWeb)
        {
            if (!_built) return;
            _lastW = Screen.width;
            _lastH = Screen.height;
            var landscape = Screen.width >= Screen.height;
            _lastLandscape = landscape;

            if (landscape)
            {
                _portraitTabs.gameObject.SetActive(false);
                _leftPane.gameObject.SetActive(true);
                _rightPane.gameObject.SetActive(true);

                _leftPane.anchorMin = new Vector2(0f, 0f);
                _leftPane.anchorMax = new Vector2(0.64f, 1f);
                _leftPane.offsetMin = _leftPane.offsetMax = Vector2.zero;

                _rightPane.anchorMin = new Vector2(0.64f, 0f);
                _rightPane.anchorMax = new Vector2(1f, 1f);
                _rightPane.offsetMin = _rightPane.offsetMax = Vector2.zero;
            }
            else
            {
                _portraitTabs.gameObject.SetActive(true);
                _leftPane.gameObject.SetActive(_portraitBrowse);
                _rightPane.gameObject.SetActive(!_portraitBrowse);

                _leftPane.anchorMin = new Vector2(0f, 0f);
                _leftPane.anchorMax = new Vector2(1f, 1f);
                _leftPane.offsetMin = Vector2.zero;
                _leftPane.offsetMax = new Vector2(0f, -92f);

                _rightPane.anchorMin = new Vector2(0f, 0f);
                _rightPane.anchorMax = new Vector2(1f, 1f);
                _rightPane.offsetMin = Vector2.zero;
                _rightPane.offsetMax = new Vector2(0f, -92f);
            }

            if (forceWeb || !_settingsOpen) UpdateWebView(false);
        }

        void UpdateWebView(bool navigate)
        {
            if (_settingsOpen || _busy)
            {
                SplatScreen.HideOverlay();
                return;
            }
            var showWeb = _lastLandscape || _portraitBrowse;
            if (!showWeb)
            {
                SplatScreen.HideOverlay();
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            var sa = Screen.safeArea;
            var safeTop = Screen.height - (sa.y + sa.height);
            var safeLeft = sa.x;
            var scale = Screen.height / 1080f;
            var navPx = Mathf.RoundToInt((_lastLandscape ? 84f : 176f) * scale);
            var top = Mathf.RoundToInt(safeTop) + navPx;
            var left = Mathf.RoundToInt(safeLeft);
            var width = _lastLandscape
                ? Mathf.RoundToInt(sa.width * 0.64f)
                : Mathf.RoundToInt(sa.width);
            var height = Mathf.Max(200, Mathf.RoundToInt(sa.height) - navPx);
            var url = (navigate || !_webLoaded) ? (SplatScreen.DefaultSite + _splatPath) : "";
            _webLoaded = true;
            SplatScreen.ShowOverlay(url, new Rect(left, top, width, height));
#endif
        }

        // ---- UI helpers ----
        static RectTransform MakePanel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            return go.GetComponent<RectTransform>();
        }

        static void Scroll(Transform parent, out RectTransform content)
        {
            var view = new GameObject("scroll", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D));
            view.transform.SetParent(parent, false);
            var vrt = view.GetComponent<RectTransform>();
            vrt.anchorMin = Vector2.zero;
            vrt.anchorMax = Vector2.one;
            vrt.offsetMin = vrt.offsetMax = Vector2.zero;

            var body = new GameObject("content", typeof(RectTransform));
            body.transform.SetParent(view.transform, false);
            content = body.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            var sr = view.GetComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = vrt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40f;
        }

        static Font UiFont() => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

        static Text Label(Transform parent, Vector2 anchor, Vector2 pos, int size, TextAnchor align)
        {
            var go = new GameObject("label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(600f, 60f);
            var t = go.GetComponent<Text>();
            t.font = UiFont();
            t.fontSize = size;
            t.color = Theme.Primary;
            t.alignment = align;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        static Text FlowLabel(Transform parent, string text, int size, FontStyle style, Color color, float height)
        {
            var go = new GameObject("lbl", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = height;
            var t = go.GetComponent<Text>();
            t.font = UiFont();
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleLeft;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return t;
        }

        static InputField FlowField(Transform parent, string hint, InputField.ContentType type)
        {
            var go = new GameObject("field", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 84f;
            var img = go.GetComponent<Image>();
            img.color = new Color(0.14f, 0.13f, 0.18f, 0.94f);
            img.raycastTarget = true;

            var textGo = new GameObject("text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(22f, 6f); trt.offsetMax = new Vector2(-22f, -6f);
            var txt = textGo.GetComponent<Text>();
            txt.font = UiFont();
            txt.fontSize = 26;
            txt.color = Theme.Primary;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.supportRichText = false;
            txt.raycastTarget = false;

            var phGo = new GameObject("hint", typeof(RectTransform), typeof(Text));
            phGo.transform.SetParent(go.transform, false);
            var prt = phGo.GetComponent<RectTransform>();
            prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(22f, 6f); prt.offsetMax = new Vector2(-22f, -6f);
            var ph = phGo.GetComponent<Text>();
            ph.font = txt.font;
            ph.fontSize = 26;
            ph.color = Theme.Tertiary;
            ph.alignment = TextAnchor.MiddleLeft;
            ph.raycastTarget = false;
            ph.text = hint;

            var field = go.GetComponent<InputField>();
            field.targetGraphic = img;
            field.textComponent = txt;
            field.placeholder = ph;
            return PhoneInput.Prepare(field, TouchScreenKeyboardType.Default, type);
        }

        static Toggle FlowCheck(Transform parent, string text)
        {
            var go = new GameObject("check", typeof(RectTransform), typeof(Image), typeof(Toggle), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 76f;
            var rowImg = go.GetComponent<Image>();
            rowImg.color = new Color(1f, 1f, 1f, 0.08f);
            rowImg.raycastTarget = true;

            var box = new GameObject("box", typeof(RectTransform), typeof(Image));
            box.transform.SetParent(go.transform, false);
            var brt = box.GetComponent<RectTransform>();
            brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(18f, 0f);
            brt.sizeDelta = new Vector2(40f, 40f);
            box.GetComponent<Image>().color = Theme.SurfaceRaised;
            box.GetComponent<Image>().raycastTarget = false;

            var tick = new GameObject("tick", typeof(RectTransform), typeof(Image));
            tick.transform.SetParent(box.transform, false);
            var krt = tick.GetComponent<RectTransform>();
            krt.anchorMin = Vector2.zero; krt.anchorMax = Vector2.one;
            krt.offsetMin = new Vector2(7f, 7f); krt.offsetMax = new Vector2(-7f, -7f);
            var tickImg = tick.GetComponent<Image>();
            tickImg.color = Theme.Blush;
            tickImg.raycastTarget = false;

            var lbl = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, 22, TextAnchor.MiddleLeft);
            lbl.text = text;
            lbl.color = Theme.Secondary;
            var lr = lbl.rectTransform;
            lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(72f, 4f); lr.offsetMax = new Vector2(-14f, -4f);

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = rowImg;
            toggle.graphic = tickImg;
            toggle.isOn = false;
            return toggle;
        }

        static Button FlowPrimary(Transform parent, string text)
        {
            var btn = PillBtn(parent, text, Theme.Blush, new Color(0.14f, 0.10f, 0.14f), null);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 86f;
            return btn;
        }

        static Button PillBtn(Transform parent, string text, Color bg, Color fg, Action onClick)
        {
            var go = new GameObject("btn_" + text, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = bg;
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var lbl = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, 24, TextAnchor.MiddleCenter);
            lbl.text = text;
            lbl.color = fg;
            lbl.fontStyle = FontStyle.Bold;
            lbl.rectTransform.anchorMin = Vector2.zero;
            lbl.rectTransform.anchorMax = Vector2.one;
            lbl.rectTransform.offsetMin = lbl.rectTransform.offsetMax = Vector2.zero;
            return btn;
        }

        static void NavTab(Transform parent, string text, float width, Color bg, Color fg, Action onClick)
        {
            var btn = PillBtn(parent, text, bg, fg, onClick);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
        }

        static Transform ChoiceRow(Transform parent)
        {
            var go = new GameObject("ChoiceRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 76f;
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 12f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            return go.transform;
        }

        static void ChoiceBtn(Transform parent, string text, bool active, Action onClick)
            => PillBtn(parent, text, active ? Theme.Blush : Theme.Fill, active ? new Color(0.14f, 0.10f, 0.14f) : Theme.Primary, onClick);

        static Sprite BrandGradient()
        {
            var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var top = new Color(0.16f, 0.14f, 0.22f, 1f);    // deep lilac-charcoal
            var mid = new Color(0.196f, 0.192f, 0.192f, 1f); // Social Splat #323131
            var bot = new Color(0.24f, 0.15f, 0.22f, 1f);    // warm blush-charcoal
            for (int y = 0; y < 64; y++)
            {
                float t = y / 63f;
                var c = t < 0.5f ? Color.Lerp(bot, mid, t * 2f) : Color.Lerp(mid, top, (t - 0.5f) * 2f);
                tex.SetPixel(0, y, c);
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 1, 64), new Vector2(0.5f, 0.5f));
        }

        static Sprite CircleSprite(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float r = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(r, r));
                    float a = Mathf.Clamp01((r - d) * 1.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        async Task Submit()
        {
            if (_busy) return;
            if (TosAccepted && !TosAccepted.isOn)
            {
                SetStatus("Accept the Terms of Service first.");
                return;
            }
            var name = (Username ? Username.text : "").Trim();
            var pass = Password ? Password.text : "";
            var parts = name.Split(new[] { ' ', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || string.IsNullOrEmpty(pass))
            {
                SetStatus("Enter your Firstname Lastname and password.");
                return;
            }

            _busy = true;
            var signedIn = false;
            SplatScreen.HideOverlay();
            if (SignIn) SignIn.interactable = false;
            SetStatus("Logging in\u2026");
            var grid = BetaGrid && BetaGrid.isOn ? "aditi" : "agni";
            try
            {
                var result = await LoginBridge.SignIn(parts[0], parts[1], pass, grid, GatewayUrl);
                if (result.Ok)
                {
                    signedIn = true;
                    if (Password) Password.text = "";   // never keep the password around
                    SetStatus($"In world as {result.Avatar}");
                    OnLoggedIn?.Invoke(result);
                }
                else
                {
                    SetStatus(string.IsNullOrEmpty(result.Message) ? "Second Life refused the login." : result.Message);
                    OnError?.Invoke(result.Message);
                }
            }
            catch (Exception e)
            {
                var detail = e.InnerException != null ? $"{e.Message} ({e.InnerException.Message})" : e.Message;
                SetStatus("Couldn't reach the login service: " + detail);
                OnError?.Invoke(detail);
            }
            finally
            {
                _busy = false;
                if (SignIn) SignIn.interactable = true;
                if (!signedIn) UpdateWebView(false);
            }
        }

        void SetStatus(string text) { if (Status) Status.text = text; }
    }
}
