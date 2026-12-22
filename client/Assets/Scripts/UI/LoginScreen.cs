// Social Splat Mobile - Sims 4-inspired split-screen login, Social Splat hub, Photo Gallery & Settings.
//
// Landscape / tablet:
//   - Left 72%: top bar (MY HOME / SOCIAL SPLAT, linked Social Splat profile badge, and rounded
//     HUD / WALLET / SHOP / NEWS / UPDATES / HELP? pills) above the full live Social Splat website.
//   - Right 28%: sleek Social Splat gradient sidebar with brand wordmark, large circular Play/Login
//     button, two white pill inputs (Second Life Username & Password), circular Gallery & Options
//     buttons, and version/policy footer.
// Portrait phone:
//   - Top tab bar switches cleanly between Sign In, Social Splat, Gallery, and Options.
//
// Policy compliance:
//  - Terms of Service must be accepted before sign-in (Policy 1.f)
//  - Viewer name, version and "not provided or supported by Linden Lab" are visible (Policy 1.c/1.g)
//  - Password goes straight to Linden Lab from this device and is never stored
using System;
using System.Collections.Generic;
using System.IO;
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
        public InputField Username;       // "Firstname Lastname" or single-word Resident username
        public InputField Password;
        public Toggle TosAccepted;
        public Toggle BetaGrid;
        public Button SignIn;
        public Text Status;
        public Text About;
        public Button PrivacyPolicy;
        public Button AboutViewer;

        public const string DefaultGateway = "https://social-splat-mobile.up.railway.app";
        public string GatewayUrl = DefaultGateway;

        public InputField GatewayField;
        public Action<LoginResult> OnLoggedIn;
        public Action<string> OnError;

        static readonly Color SplatDark   = new Color(0.08f, 0.07f, 0.11f, 1.00f); // #14121c
        static readonly Color SplatBar    = new Color(0.11f, 0.09f, 0.15f, 0.98f); // #1b1726
        static readonly Color SplatCard   = new Color(0.16f, 0.14f, 0.21f, 0.98f);
        static readonly Color SplatBlush  = new Color(0.96f, 0.45f, 0.71f, 1.00f); // #f472b6
        static readonly Color SplatPink   = new Color(0.96f, 0.71f, 0.82f, 1.00f); // #f4b6d0
        static readonly Color SplatLilac  = new Color(0.66f, 0.33f, 0.97f, 1.00f); // #a855f7
        static readonly Color PillWhite   = new Color(0.98f, 0.97f, 0.99f, 1.00f);
        static readonly Color PillInk     = new Color(0.15f, 0.12f, 0.20f, 1.00f);
        static readonly Color PillHint    = new Color(0.48f, 0.44f, 0.54f, 1.00f);

        static readonly (string label, string path)[] NavTabs =
        {
            ("HUD",     "/hud-screen"),
            ("WALLET",  "/wallet"),
            ("SHOP",    "/shop"),
            ("NEWS",    "/news"),
            ("UPDATES", "/updates"),
            ("HELP?",   "/help"),
        };

        bool _busy;
        bool _built;
        bool _lastLandscape;
        int _lastW, _lastH;
        string _splatPath = "/";
        bool _webLoaded;
        bool _settingsOpen;
        bool _galleryOpen;
        bool _linkPopupOpen;
        bool _portraitBrowse;
        float _nextProfilePoll;
        string _pendingLinkUser = "";
        string _pendingLinkAvatar = "";
        string _dismissedLinkUser = "";

        Canvas _canvas;
        RectTransform _leftPane, _rightPane, _portraitTabs, _webSlot;
        RectTransform _settingsSheet, _settingsBody;
        RectTransform _gallerySheet, _galleryBody;
        RectTransform _linkPopup;
        Text _linkPopupBody;
        int _galleryPage;
        Button _galleryPrevBtn, _galleryNextBtn;
        Text _galleryPageLabel;
        RectTransform _lightbox;
        RawImage _lightboxImg;
        Texture2D _lightboxTex;
        Text _lightboxCaption;
        string _lightboxPath;
        Text _profileLabel;
        Text _profileInitial;

        readonly List<(string path, Image bg, Text txt)> _navPills = new();
        readonly List<Texture2D> _galleryTextures = new();

        Sprite _circleSprite;
        Sprite _pillSprite;
        Sprite _playSprite;
        Sprite _galleryIconSprite;
        Sprite _dotsIconSprite;

        void Awake()
        {
            LockLandscape();
        }

        static void LockLandscape()
        {
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;
        }

        void Start()
        {
            LockLandscape();
            ApplySavedPrefs();
            BuildUiIfMissing();
            if (About)
                About.text = $"v{Release.Version}  \u00b7  {Release.Channel}\n{Release.Disclaimer}";
            if (SignIn) SignIn.onClick.AddListener(() => _ = Submit());
            if (PrivacyPolicy) PrivacyPolicy.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/privacy"));
            if (AboutViewer) AboutViewer.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/viewer/about"));
            if (Password) Password.contentType = InputField.ContentType.Password;
            SetStatus("");
            RefreshLayout(false);
        }

        void Update()
        {
            if (!_built) return;
            if (Screen.width != _lastW || Screen.height != _lastH)
                RefreshLayout(false);

            if (Time.unscaledTime >= _nextProfilePoll)
            {
                _nextProfilePoll = Time.unscaledTime + 1f;
                if (!_linkPopupOpen && !_busy && SplatScreen.PollDetectedProfile(out var user, out var avatar))
                {
                    var linked = PlayerPrefs.GetString("splat.linked.user", "").Trim();
                    if (!string.Equals(linked, user, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(_dismissedLinkUser, user, StringComparison.OrdinalIgnoreCase))
                    {
                        ShowLinkProfilePopup(user, avatar);
                    }
                }
            }
        }

        void OnDisable() => SplatScreen.HideOverlay();

        void OnDestroy()
        {
            SplatScreen.HideOverlay();
            ClearGalleryTextures();
        }

        static void ApplySavedPrefs()
        {
            var fps = PlayerPrefs.GetInt("splat.fps", 60);
            Application.targetFrameRate = fps == 30 ? 30 : 60;
        }

        void BuildUiIfMissing()
        {
            if (Username && Password && SignIn) return;
            _built = true;

            _circleSprite      = CircleSprite(128);
            _pillSprite        = RoundedPillSprite(256, 72, 34);
            _playSprite        = PlayTriangleSprite(96);
            _galleryIconSprite = GalleryIconSprite(64);
            _dotsIconSprite    = DotsIconSprite(64);

            _canvas = new GameObject("Login UI", typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            _canvas.pixelPerfect = false;

            var scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                new GameObject("EventSystem",
                    typeof(UnityEngine.EventSystems.EventSystem),
                    typeof(UnityEngine.EventSystems.StandaloneInputModule));
            }

            // Full-screen dark base.
            var bg = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(_canvas.transform, false);
            Stretch(bg.GetComponent<RectTransform>());
            bg.GetComponent<Image>().color = SplatDark;

            // Portrait top switcher bar (hidden in landscape).
            _portraitTabs = MakeRect(_canvas.transform, "PortraitTabs");
            _portraitTabs.anchorMin = new Vector2(0f, 1f);
            _portraitTabs.anchorMax = new Vector2(1f, 1f);
            _portraitTabs.pivot = new Vector2(0.5f, 1f);
            _portraitTabs.sizeDelta = new Vector2(0f, 88f);
            _portraitTabs.anchoredPosition = Vector2.zero;
            _portraitTabs.gameObject.AddComponent<Image>().color = SplatBar;
            var ptRow = _portraitTabs.gameObject.AddComponent<HorizontalLayoutGroup>();
            ptRow.padding = new RectOffset(14, 14, 12, 12);
            ptRow.spacing = 10f;
            ptRow.childControlWidth = true;
            ptRow.childControlHeight = true;
            ptRow.childForceExpandWidth = true;
            ptRow.childForceExpandHeight = true;
            PillBtn(_portraitTabs, "Sign In", SplatBlush, PillInk, () =>
            {
                _portraitBrowse = false;
                CloseModals(false);
                RefreshLayout(false);
            });
            PillBtn(_portraitTabs, "Social Splat", SplatCard, Theme.Primary, () =>
            {
                _portraitBrowse = true;
                CloseModals(false);
                RefreshLayout(true);
            });
            PillBtn(_portraitTabs, "Gallery", SplatCard, SplatPink, OpenGallery);
            PillBtn(_portraitTabs, "Options", SplatCard, Theme.Lilac, OpenSettings);

            // ================================================================================
            // LEFT PANE (72% in landscape): Top Social Splat Header + Pill Tabs + Live Website
            // ================================================================================
            _leftPane = MakeRect(_canvas.transform, "LeftSocialSplat");
            _leftPane.gameObject.AddComponent<Image>().color = SplatDark;

            var header = MakeRect(_leftPane, "Header");
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, 136f);
            header.anchoredPosition = Vector2.zero;
            header.gameObject.AddComponent<Image>().color = SplatBar;

            // Subtle blush divider under header.
            var div = MakeRect(header, "Divider");
            div.anchorMin = new Vector2(0f, 0f);
            div.anchorMax = new Vector2(1f, 0f);
            div.pivot = new Vector2(0.5f, 0f);
            div.sizeDelta = new Vector2(0f, 2f);
            div.gameObject.AddComponent<Image>().color = new Color(SplatBlush.r, SplatBlush.g, SplatBlush.b, 0.45f);

            // Header Row 1: SOCIAL SPLAT brand on left, User Social Splat Profile on right.
            var row1 = MakeRect(header, "TopRow");
            row1.anchorMin = new Vector2(0f, 0.52f);
            row1.anchorMax = new Vector2(1f, 1f);
            row1.offsetMin = new Vector2(24f, 4f);
            row1.offsetMax = new Vector2(-24f, -6f);

            var homeNav = MakeText(row1, "<color=#f4b6d0>SOCIAL</color> <color=#ccb3f2>SPLAT</color>", 28, FontStyle.Bold, SplatPink, TextAnchor.MiddleLeft);
            homeNav.supportRichText = true;
            var hnr = homeNav.rectTransform;
            hnr.anchorMin = new Vector2(0f, 0f);
            hnr.anchorMax = new Vector2(0.50f, 1f);
            hnr.offsetMin = Vector2.zero;
            hnr.offsetMax = Vector2.zero;
            var homeBtn = homeNav.gameObject.AddComponent<Button>();
            homeBtn.onClick.AddListener(() => NavigateSplat("/"));

            // User Social Splat Profile badge (top right of left header).
            var profGo = new GameObject("ProfileBadge", typeof(RectTransform), typeof(Image), typeof(Button));
            profGo.transform.SetParent(row1, false);
            var pr = profGo.GetComponent<RectTransform>();
            pr.anchorMin = new Vector2(0.52f, 0.1f);
            pr.anchorMax = new Vector2(1f, 0.9f);
            pr.offsetMin = Vector2.zero;
            pr.offsetMax = Vector2.zero;
            var pImg = profGo.GetComponent<Image>();
            pImg.sprite = _pillSprite;
            pImg.type = Image.Type.Sliced;
            pImg.color = new Color(1f, 1f, 1f, 0.10f);
            profGo.GetComponent<Button>().onClick.AddListener(() => NavigateSplat("/profile"));

            var avatarDot = MakeRect(profGo.transform, "AvatarDot");
            avatarDot.anchorMin = avatarDot.anchorMax = new Vector2(0f, 0.5f);
            avatarDot.pivot = new Vector2(0f, 0.5f);
            avatarDot.sizeDelta = new Vector2(36f, 36f);
            avatarDot.anchoredPosition = new Vector2(10f, 0f);
            var aImg = avatarDot.gameObject.AddComponent<Image>();
            aImg.sprite = _circleSprite;
            aImg.color = SplatBlush;
            _profileInitial = MakeText(avatarDot, "S", 20, FontStyle.Bold, PillInk, TextAnchor.MiddleCenter);
            Stretch(_profileInitial.rectTransform);

            var savedUser = PlayerPrefs.GetString("splat.lastuser", "").Trim();
            _profileLabel = MakeText(profGo.transform, "Link Social Splat Profile", 20, FontStyle.Bold, Theme.Primary, TextAnchor.MiddleLeft);
            var plr = _profileLabel.rectTransform;
            plr.anchorMin = new Vector2(0f, 0f);
            plr.anchorMax = new Vector2(1f, 1f);
            plr.offsetMin = new Vector2(56f, 0f);
            plr.offsetMax = new Vector2(-14f, 0f);
            RefreshLinkedProfileBadge();

            // Header Row 2: Pill tabs (HUD, WALLET, SHOP, NEWS, UPDATES, HELP?) + Back button.
            var row2 = MakeRect(header, "PillRow");
            row2.anchorMin = new Vector2(0f, 0f);
            row2.anchorMax = new Vector2(1f, 0.52f);
            row2.offsetMin = new Vector2(20f, 10f);
            row2.offsetMax = new Vector2(-20f, -4f);
            var pillLayout = row2.gameObject.AddComponent<HorizontalLayoutGroup>();
            pillLayout.spacing = 10f;
            pillLayout.childControlWidth = true;
            pillLayout.childControlHeight = true;
            pillLayout.childForceExpandWidth = true;
            pillLayout.childForceExpandHeight = true;

            _navPills.Clear();
            foreach (var tab in NavTabs)
            {
                var p = tab.path;
                var (bgImg, txt) = NavPill(row2, tab.label, () => NavigateSplat(p));
                _navPills.Add((p, bgImg, txt));
            }
            var (backImg, _) = NavPill(row2, "\u2190", () => SplatScreen.GoBackOverlay());
            backImg.GetComponent<LayoutElement>().flexibleWidth = 0.45f;
            UpdateNavPillHighlight();

            // Live website slot below header (exact world corners drive the native Android WebView!).
            _webSlot = MakeRect(_leftPane, "WebSiteSlot");
            _webSlot.anchorMin = new Vector2(0f, 0f);
            _webSlot.anchorMax = new Vector2(1f, 1f);
            _webSlot.offsetMin = new Vector2(12f, 12f);
            _webSlot.offsetMax = new Vector2(-12f, -148f);
            _webSlot.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.09f, 0.14f, 1f);

            var fallback = MakeText(_webSlot,
                "SOCIAL SPLAT\nhttps://www.socialsplat.online\n\nLive Social Splat site loads here on Android.",
                24, FontStyle.Normal, Theme.Secondary, TextAnchor.MiddleCenter);
            Stretch(fallback.rectTransform);

            // ================================================================================
            // RIGHT SIDEBAR (28% in landscape): Sims 4 layout in sleek Social Splat palette
            // ================================================================================
            _rightPane = MakeRect(_canvas.transform, "RightLoginSidebar");
            var rImg = _rightPane.gameObject.AddComponent<Image>();
            rImg.sprite = BrandGradient();
            rImg.type = Image.Type.Simple;

            // Sleek vertical blush hairline separating left & right panes.
            var leftEdge = MakeRect(_rightPane, "LeftEdge");
            leftEdge.anchorMin = new Vector2(0f, 0f);
            leftEdge.anchorMax = new Vector2(0f, 1f);
            leftEdge.pivot = new Vector2(0f, 0.5f);
            leftEdge.sizeDelta = new Vector2(3f, 0f);
            leftEdge.gameObject.AddComponent<Image>().color = new Color(SplatBlush.r, SplatBlush.g, SplatBlush.b, 0.55f);

            var scroll = _rightPane.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;

            var vp = MakeRect(_rightPane, "Viewport");
            Stretch(vp);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            var form = MakeRect(vp, "Form");
            form.anchorMin = new Vector2(0f, 1f);
            form.anchorMax = new Vector2(1f, 1f);
            form.pivot = new Vector2(0.5f, 1f);
            form.anchoredPosition = Vector2.zero;
            scroll.content = form;

            var vlg = form.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(32, 32, 38, 28);
            vlg.spacing = 16f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            form.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // 1. Brand Wordmark (top right, Sims 4 logo slot).
            var mark = MakeText(form, "<color=#f4b6d0>SOCIAL</color> <color=#ccb3f2>SPLAT</color>", 44, FontStyle.Bold, SplatPink, TextAnchor.MiddleCenter);
            mark.supportRichText = true;
            mark.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;

            var sub = MakeText(form, "SECOND LIFE MOBILE", 16, FontStyle.Bold, new Color(0.95f, 0.85f, 0.94f, 0.80f), TextAnchor.MiddleCenter);
            sub.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            // 2. Giant Circular Play / Login Button (Sims 4 centerpiece!).
            var playWrap = MakeRect(form, "PlayWrap");
            playWrap.gameObject.AddComponent<LayoutElement>().preferredHeight = 204f;

            // Soft drop shadow behind circle.
            var shadowGo = MakeRect(playWrap, "PlayShadow");
            shadowGo.anchorMin = shadowGo.anchorMax = new Vector2(0.5f, 0.5f);
            shadowGo.sizeDelta = new Vector2(188f, 188f);
            shadowGo.anchoredPosition = new Vector2(0f, -6f);
            var shImg = shadowGo.gameObject.AddComponent<Image>();
            shImg.sprite = _circleSprite;
            shImg.color = new Color(0f, 0f, 0f, 0.35f);

            var playGo = new GameObject("PlayButton", typeof(RectTransform), typeof(Image), typeof(Button));
            playGo.transform.SetParent(playWrap, false);
            var playRt = playGo.GetComponent<RectTransform>();
            playRt.anchorMin = playRt.anchorMax = new Vector2(0.5f, 0.5f);
            playRt.sizeDelta = new Vector2(180f, 180f);
            var playImg = playGo.GetComponent<Image>();
            playImg.sprite = _circleSprite;
            playImg.color = PillWhite;
            SignIn = playGo.GetComponent<Button>();
            var colors = SignIn.colors;
            colors.highlightedColor = new Color(1f, 0.94f, 0.98f, 1f);
            colors.pressedColor = SplatPink;
            colors.disabledColor = new Color(0.75f, 0.72f, 0.78f, 0.85f);
            SignIn.colors = colors;

            var triGo = MakeRect(playGo.transform, "PlayTriangle");
            triGo.anchorMin = triGo.anchorMax = new Vector2(0.5f, 0.5f);
            triGo.sizeDelta = new Vector2(78f, 78f);
            triGo.anchoredPosition = new Vector2(8f, 0f);
            var triImg = triGo.gameObject.AddComponent<Image>();
            triImg.sprite = _playSprite;
            triImg.color = SplatBlush;
            triImg.raycastTarget = false;

            // 3. Two White Rounded Pill Inputs (matching Sims 4 "New Game" / "Load Game" pills!).
            Username = WhitePillField(form, "Second Life Username", InputField.ContentType.Standard);
            if (!string.IsNullOrEmpty(savedUser)) Username.text = savedUser;

            Password = WhitePillField(form, "Password", InputField.ContentType.Password);

            // Compact ToS checkbox (persisted once accepted so returning users don't hit an error).
            TosAccepted = CompactCheck(form, "I accept Second Life Terms of Service");
            TosAccepted.isOn = PlayerPrefs.GetInt("splat.tos", 0) != 0;
            TosAccepted.onValueChanged.AddListener(on => PlayerPrefs.SetInt("splat.tos", on ? 1 : 0));

            // Status feedback line.
            Status = MakeText(form, "", 19, FontStyle.Bold, SplatPink, TextAnchor.MiddleCenter);
            Status.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;

            // 4. Two Circular Icon Buttons side by side: Gallery & Options (matching Image 1!).
            var iconsRow = MakeRect(form, "GalleryOptionsRow");
            iconsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 132f;
            var ih = iconsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            ih.spacing = 36f;
            ih.childAlignment = TextAnchor.MiddleCenter;
            ih.childControlWidth = false;
            ih.childControlHeight = false;
            ih.childForceExpandWidth = false;
            ih.childForceExpandHeight = false;

            CircularIconButton(iconsRow, _galleryIconSprite, "Gallery", OpenGallery);
            CircularIconButton(iconsRow, _dotsIconSprite, "Options", OpenSettings);

            // 5. Compact footer: version + Privacy / About links + policy disclaimer.
            var footerRow = MakeRect(form, "FooterLinks");
            footerRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            var fh = footerRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            fh.spacing = 18f;
            fh.childAlignment = TextAnchor.MiddleCenter;
            fh.childControlWidth = false;
            fh.childControlHeight = true;
            PrivacyPolicy = TextLink(footerRow, "Privacy");
            AboutViewer   = TextLink(footerRow, "About & Terms");

            About = MakeText(form, "", 14, FontStyle.Normal, new Color(0.92f, 0.88f, 0.95f, 0.65f), TextAnchor.MiddleCenter);
            About.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;

            // Normalize gateway URL (auto-migrate retired viewer.socialsplat.online).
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
                    if (!string.IsNullOrEmpty(v) && (UnityEngine.Input.GetKeyDown(KeyCode.Return) || UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter)))
                        _ = Submit();
                });

            BuildSettingsModal();
            BuildGalleryModal();
            BuildLightbox();
            BuildLinkProfilePopup();
        }

        void RefreshLinkedProfileBadge()
        {
            var linked = PlayerPrefs.GetString("splat.linked.user", "").Trim();
            if (_profileLabel != null)
                _profileLabel.text = string.IsNullOrEmpty(linked) ? "Link Social Splat Profile" : linked;
            if (_profileInitial != null)
                _profileInitial.text = string.IsNullOrEmpty(linked) ? "S" : linked.Substring(0, 1).ToUpperInvariant();
        }

        void BuildLinkProfilePopup()
        {
            _linkPopup = MakeRect(_canvas.transform, "LinkProfilePopup");
            Stretch(_linkPopup);
            _linkPopup.gameObject.AddComponent<Image>().color = new Color(0.04f, 0.03f, 0.07f, 0.88f);

            var card = MakeRect(_linkPopup, "Card");
            card.anchorMin = new Vector2(0.28f, 0.30f);
            card.anchorMax = new Vector2(0.72f, 0.70f);
            card.offsetMin = Vector2.zero;
            card.offsetMax = Vector2.zero;
            card.gameObject.AddComponent<Image>().color = SplatBar;

            var title = MakeText(card, "Link Social Splat Profile?", 32, FontStyle.Bold, SplatPink, TextAnchor.MiddleCenter);
            title.rectTransform.anchorMin = new Vector2(0.06f, 0.68f);
            title.rectTransform.anchorMax = new Vector2(0.94f, 0.90f);
            title.rectTransform.offsetMin = Vector2.zero;
            title.rectTransform.offsetMax = Vector2.zero;

            _linkPopupBody = MakeText(card, "", 22, FontStyle.Normal, Theme.Primary, TextAnchor.MiddleCenter);
            _linkPopupBody.rectTransform.anchorMin = new Vector2(0.08f, 0.36f);
            _linkPopupBody.rectTransform.anchorMax = new Vector2(0.92f, 0.66f);
            _linkPopupBody.rectTransform.offsetMin = Vector2.zero;
            _linkPopupBody.rectTransform.offsetMax = Vector2.zero;

            var btnRow = MakeRect(card, "Buttons");
            btnRow.anchorMin = new Vector2(0.08f, 0.10f);
            btnRow.anchorMax = new Vector2(0.92f, 0.30f);
            btnRow.offsetMin = Vector2.zero;
            btnRow.offsetMax = Vector2.zero;
            var h = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 18f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;

            PillBtn(btnRow, "Not Now", SplatCard, Theme.Primary, () =>
            {
                _dismissedLinkUser = _pendingLinkUser;
                _linkPopupOpen = false;
                _linkPopup.gameObject.SetActive(false);
                UpdateWebView(false);
            });
            PillBtn(btnRow, "Yes, Link Profile", SplatBlush, PillInk, () =>
            {
                PlayerPrefs.SetString("splat.linked.user", _pendingLinkUser);
                PlayerPrefs.SetString("splat.linked.avatar", _pendingLinkAvatar ?? "");
                RefreshLinkedProfileBadge();
                _linkPopupOpen = false;
                _linkPopup.gameObject.SetActive(false);
                UpdateWebView(false);
            });

            _linkPopup.gameObject.SetActive(false);
        }

        void ShowLinkProfilePopup(string username, string avatarUrl)
        {
            _pendingLinkUser = username;
            _pendingLinkAvatar = avatarUrl ?? "";
            _linkPopupOpen = true;
            if (_linkPopupBody)
                _linkPopupBody.text = $"You signed into Social Splat as {username}.\nShow this profile in your viewer header?";
            SplatScreen.HideOverlay();
            if (_linkPopup) _linkPopup.gameObject.SetActive(true);
        }

        // ---- Settings / Options Modal ---------------------------------------------------------
        void BuildSettingsModal()
        {
            _settingsSheet = MakeRect(_canvas.transform, "SettingsModal");
            Stretch(_settingsSheet);
            _settingsSheet.gameObject.AddComponent<Image>().color = new Color(0.05f, 0.04f, 0.08f, 0.90f);

            var card = MakeRect(_settingsSheet, "Card");
            card.anchorMin = new Vector2(0.14f, 0.06f);
            card.anchorMax = new Vector2(0.86f, 0.94f);
            card.offsetMin = Vector2.zero;
            card.offsetMax = Vector2.zero;
            card.gameObject.AddComponent<Image>().color = SplatBar;

            var top = MakeRect(card, "Top");
            top.anchorMin = new Vector2(0f, 1f);
            top.anchorMax = new Vector2(1f, 1f);
            top.pivot = new Vector2(0.5f, 1f);
            top.sizeDelta = new Vector2(0f, 84f);
            top.gameObject.AddComponent<Image>().color = SplatCard;

            var title = MakeText(top, "Options & Preferences", 30, FontStyle.Bold, SplatPink, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 0f);
            title.rectTransform.anchorMax = new Vector2(0.75f, 1f);
            title.rectTransform.offsetMin = new Vector2(28f, 0f);
            title.rectTransform.offsetMax = Vector2.zero;

            var closeBtn = PillBtn(top, "Done", SplatBlush, PillInk, () => CloseModals(true));
            var cbr = closeBtn.GetComponent<RectTransform>();
            cbr.anchorMin = cbr.anchorMax = new Vector2(1f, 0.5f);
            cbr.pivot = new Vector2(1f, 0.5f);
            cbr.sizeDelta = new Vector2(130f, 52f);
            cbr.anchoredPosition = new Vector2(-18f, 0f);

            var scroll = card.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            var vp = MakeRect(card, "VP");
            vp.anchorMin = new Vector2(0f, 0f);
            vp.anchorMax = new Vector2(1f, 1f);
            vp.offsetMin = new Vector2(0f, 12f);
            vp.offsetMax = new Vector2(0f, -92f);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            _settingsBody = MakeRect(vp, "Body");
            _settingsBody.anchorMin = new Vector2(0f, 1f);
            _settingsBody.anchorMax = new Vector2(1f, 1f);
            _settingsBody.pivot = new Vector2(0.5f, 1f);
            scroll.content = _settingsBody;
            var v = _settingsBody.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(28, 28, 16, 28);
            v.spacing = 14f;
            v.childControlWidth = true;
            v.childControlHeight = false;
            v.childForceExpandWidth = true;
            _settingsBody.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _settingsSheet.gameObject.SetActive(false);
        }

        void PopulateSettings()
        {
            for (int i = _settingsBody.childCount - 1; i >= 0; i--) Destroy(_settingsBody.GetChild(i).gameObject);

            SectionLabel(_settingsBody, "Graphics & Battery");
            var q = (Quality)PlayerPrefs.GetInt("splat.quality", (int)Quality.Medium);
            var qRow = ChoiceRow(_settingsBody);
            ChoiceBtn(qRow, "Low",    q == Quality.Low,    () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.Low);    PopulateSettings(); });
            ChoiceBtn(qRow, "Medium", q == Quality.Medium, () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.Medium); PopulateSettings(); });
            ChoiceBtn(qRow, "High",   q == Quality.High,   () => { PlayerPrefs.SetInt("splat.quality", (int)Quality.High);   PopulateSettings(); });

            var fps = PlayerPrefs.GetInt("splat.fps", 60);
            var fRow = ChoiceRow(_settingsBody);
            ChoiceBtn(fRow, "30 fps (Battery)", fps == 30, () => { PlayerPrefs.SetInt("splat.fps", 30); Application.targetFrameRate = 30; PopulateSettings(); });
            ChoiceBtn(fRow, "60 fps (Smooth)",  fps != 30, () => { PlayerPrefs.SetInt("splat.fps", 60); Application.targetFrameRate = 60; PopulateSettings(); });

            SectionLabel(_settingsBody, "Mobile Controls");
            var layout = ControlLayout.Load();
            var mRow = ChoiceRow(_settingsBody);
            ChoiceBtn(mRow, "Hybrid",     layout.Mode == ControlMode.Hybrid,      () => { layout.Mode = ControlMode.Hybrid;      layout.Save(); PopulateSettings(); });
            ChoiceBtn(mRow, "Thumbstick", layout.Mode == ControlMode.Thumbstick,  () => { layout.Mode = ControlMode.Thumbstick;  layout.Save(); PopulateSettings(); });
            ChoiceBtn(mRow, "Tap-to-Move",layout.Mode == ControlMode.ClickToMove, () => { layout.Mode = ControlMode.ClickToMove; layout.Save(); PopulateSettings(); });

            var flip = CompactCheck(_settingsBody, "Left-handed thumbstick");
            flip.isOn = layout.FlipThumbstick;
            flip.onValueChanged.AddListener(on => { layout.FlipThumbstick = on; layout.Save(); });

            SectionLabel(_settingsBody, "Data Saver & Audio");
            var ds = CompactCheck(_settingsBody, "Data saver (smaller textures, uses less mobile data)");
            ds.isOn = TextureProxy.DataSaver;
            ds.onValueChanged.AddListener(on => TextureProxy.DataSaver = on);

            var mute = CompactCheck(_settingsBody, "Mute in-world audio");
            mute.isOn = WorldAudio.Muted;
            mute.onValueChanged.AddListener(on => WorldAudio.Muted = on);

            var musicField = DarkField(_settingsBody, "Spotify or SoundCloud link (optional)");
            musicField.text = MusicPlayer.Link;
            musicField.onEndEdit.AddListener(v => MusicPlayer.Link = v);

            SectionLabel(_settingsBody, "Grid & Connection");
            BetaGrid = CompactCheck(_settingsBody, "Connect to Second Life Beta Grid (Aditi)");
            BetaGrid.isOn = PlayerPrefs.GetInt("splat.betagrid", 0) != 0;
            BetaGrid.onValueChanged.AddListener(on => PlayerPrefs.SetInt("splat.betagrid", on ? 1 : 0));

            GatewayField = DarkField(_settingsBody, "Texture gateway URL");
            GatewayField.text = GatewayUrl;
            GatewayField.onEndEdit.AddListener(v =>
            {
                GatewayUrl = v.Trim();
                PlayerPrefs.SetString("splat.gateway", GatewayUrl);
            });
        }

        // ---- Saved In-game Photo Gallery Modal ------------------------------------------------
        void BuildGalleryModal()
        {
            _gallerySheet = MakeRect(_canvas.transform, "GalleryModal");
            Stretch(_gallerySheet);
            _gallerySheet.gameObject.AddComponent<Image>().color = new Color(0.05f, 0.04f, 0.08f, 0.92f);

            var card = MakeRect(_gallerySheet, "Card");
            card.anchorMin = new Vector2(0.08f, 0.06f);
            card.anchorMax = new Vector2(0.92f, 0.94f);
            card.offsetMin = Vector2.zero;
            card.offsetMax = Vector2.zero;
            card.gameObject.AddComponent<Image>().color = SplatBar;

            var top = MakeRect(card, "Top");
            top.anchorMin = new Vector2(0f, 1f);
            top.anchorMax = new Vector2(1f, 1f);
            top.pivot = new Vector2(0.5f, 1f);
            top.sizeDelta = new Vector2(0f, 84f);
            top.gameObject.AddComponent<Image>().color = SplatCard;

            var title = MakeText(top, "Saved In-Game Photo Gallery", 28, FontStyle.Bold, SplatPink, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 0f);
            title.rectTransform.anchorMax = new Vector2(0.50f, 1f);
            title.rectTransform.offsetMin = new Vector2(28f, 0f);
            title.rectTransform.offsetMax = Vector2.zero;

            _galleryPrevBtn = PillBtn(top, "\u2190 Prev", SplatBar, Theme.Primary, () => { _galleryPage = Mathf.Max(0, _galleryPage - 1); PopulateGallery(); });
            var pbr = _galleryPrevBtn.GetComponent<RectTransform>();
            pbr.anchorMin = pbr.anchorMax = new Vector2(1f, 0.5f);
            pbr.pivot = new Vector2(1f, 0.5f);
            pbr.sizeDelta = new Vector2(110f, 48f);
            pbr.anchoredPosition = new Vector2(-380f, 0f);

            _galleryPageLabel = MakeText(top, "", 18, FontStyle.Bold, Theme.Secondary, TextAnchor.MiddleCenter);
            var gpl = _galleryPageLabel.rectTransform;
            gpl.anchorMin = gpl.anchorMax = new Vector2(1f, 0.5f);
            gpl.pivot = new Vector2(1f, 0.5f);
            gpl.sizeDelta = new Vector2(100f, 48f);
            gpl.anchoredPosition = new Vector2(-272f, 0f);

            _galleryNextBtn = PillBtn(top, "Next \u2192", SplatBar, Theme.Primary, () => { _galleryPage++; PopulateGallery(); });
            var nbr = _galleryNextBtn.GetComponent<RectTransform>();
            nbr.anchorMin = nbr.anchorMax = new Vector2(1f, 0.5f);
            nbr.pivot = new Vector2(1f, 0.5f);
            nbr.sizeDelta = new Vector2(110f, 48f);
            nbr.anchoredPosition = new Vector2(-158f, 0f);

            var closeBtn = PillBtn(top, "Done", SplatBlush, PillInk, () => CloseModals(true));
            var cbr = closeBtn.GetComponent<RectTransform>();
            cbr.anchorMin = cbr.anchorMax = new Vector2(1f, 0.5f);
            cbr.pivot = new Vector2(1f, 0.5f);
            cbr.sizeDelta = new Vector2(130f, 52f);
            cbr.anchoredPosition = new Vector2(-18f, 0f);

            var scroll = card.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            var vp = MakeRect(card, "VP");
            vp.anchorMin = new Vector2(0f, 0f);
            vp.anchorMax = new Vector2(1f, 1f);
            vp.offsetMin = new Vector2(0f, 12f);
            vp.offsetMax = new Vector2(0f, -92f);
            vp.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = vp;

            _galleryBody = MakeRect(vp, "Grid");
            _galleryBody.anchorMin = new Vector2(0f, 1f);
            _galleryBody.anchorMax = new Vector2(1f, 1f);
            _galleryBody.pivot = new Vector2(0.5f, 1f);
            scroll.content = _galleryBody;

            var grid = _galleryBody.gameObject.AddComponent<GridLayoutGroup>();
            grid.padding = new RectOffset(24, 24, 20, 24);
            grid.cellSize = new Vector2(360f, 230f);
            grid.spacing = new Vector2(18f, 18f);
            grid.constraint = GridLayoutGroup.Constraint.Flexible;
            _galleryBody.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _gallerySheet.gameObject.SetActive(false);
        }

        void BuildLightbox()
        {
            _lightbox = MakeRect(_canvas.transform, "PhotoLightbox");
            Stretch(_lightbox);
            _lightbox.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.02f, 0.05f, 0.96f);

            var imgGo = new GameObject("Preview", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(_lightbox, false);
            var rt = imgGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.08f, 0.14f);
            rt.anchorMax = new Vector2(0.92f, 0.88f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            _lightboxImg = imgGo.GetComponent<RawImage>();

            _lightboxCaption = MakeText(_lightbox, "", 22, FontStyle.Bold, Theme.Primary, TextAnchor.MiddleCenter);
            var cr = _lightboxCaption.rectTransform;
            cr.anchorMin = new Vector2(0.1f, 0.04f);
            cr.anchorMax = new Vector2(0.65f, 0.12f);
            cr.offsetMin = Vector2.zero;
            cr.offsetMax = Vector2.zero;

            var del = PillBtn(_lightbox, "Delete", new Color(0.75f, 0.22f, 0.34f, 1f), Color.white, () =>
            {
                PhotoGallery.Delete(_lightboxPath);
                CloseLightbox();
                PopulateGallery();
            });
            var dr = del.GetComponent<RectTransform>();
            dr.anchorMin = dr.anchorMax = new Vector2(0.76f, 0.08f);
            dr.sizeDelta = new Vector2(140f, 52f);

            var back = PillBtn(_lightbox, "Close", SplatBlush, PillInk, CloseLightbox);
            var br = back.GetComponent<RectTransform>();
            br.anchorMin = br.anchorMax = new Vector2(0.89f, 0.08f);
            br.sizeDelta = new Vector2(140f, 52f);

            _lightbox.gameObject.SetActive(false);
        }

        void CloseLightbox()
        {
            if (_lightbox) _lightbox.gameObject.SetActive(false);
            if (_lightboxImg) _lightboxImg.texture = null;
            if (_lightboxTex != null) { Destroy(_lightboxTex); _lightboxTex = null; }
        }

        void ClearGalleryTextures()
        {
            CloseLightbox();
            foreach (var tex in _galleryTextures) if (tex != null) Destroy(tex);
            _galleryTextures.Clear();
        }

        void PopulateGallery()
        {
            for (int i = _galleryBody.childCount - 1; i >= 0; i--) Destroy(_galleryBody.GetChild(i).gameObject);
            ClearGalleryTextures();
            _galleryBody.anchoredPosition = Vector2.zero;

            var files = PhotoGallery.ListNewestFirst();
            if (files.Count == 0)
            {
                _galleryPage = 0;
                if (_galleryPrevBtn) _galleryPrevBtn.gameObject.SetActive(false);
                if (_galleryNextBtn) _galleryNextBtn.gameObject.SetActive(false);
                if (_galleryPageLabel) _galleryPageLabel.text = "";
                var empty = MakeRect(_galleryBody, "Empty");
                empty.gameObject.AddComponent<Image>().color = SplatCard;
                var msg = MakeText(empty, "No saved photos yet.\n\nTap Photo in-world to snap pictures into your Gallery.", 20, FontStyle.Normal, Theme.Secondary, TextAnchor.MiddleCenter);
                Stretch(msg.rectTransform);
                return;
            }

            const int PageSize = 24;
            int totalPages = Mathf.Max(1, (files.Count + PageSize - 1) / PageSize);
            _galleryPage = Mathf.Clamp(_galleryPage, 0, totalPages - 1);
            int start = _galleryPage * PageSize;
            int end = Mathf.Min(files.Count, start + PageSize);

            if (_galleryPrevBtn) _galleryPrevBtn.gameObject.SetActive(totalPages > 1 && _galleryPage > 0);
            if (_galleryNextBtn) _galleryNextBtn.gameObject.SetActive(totalPages > 1 && _galleryPage < totalPages - 1);
            if (_galleryPageLabel) _galleryPageLabel.text = totalPages > 1 ? $"{_galleryPage + 1} / {totalPages}" : "";

            for (int idx = start; idx < end; idx++)
            {
                var path = files[idx];
                var tex = PhotoGallery.LoadThumbnail(path, 360, 240);
                if (tex == null) continue;
                _galleryTextures.Add(tex);

                var tile = new GameObject("PhotoTile", typeof(RectTransform), typeof(Image), typeof(Button));
                tile.transform.SetParent(_galleryBody, false);
                tile.GetComponent<Image>().color = SplatCard;

                var rawGo = new GameObject("Img", typeof(RectTransform), typeof(RawImage));
                rawGo.transform.SetParent(tile.transform, false);
                var rr = rawGo.GetComponent<RectTransform>();
                rr.anchorMin = new Vector2(0f, 0.18f);
                rr.anchorMax = new Vector2(1f, 1f);
                rr.offsetMin = new Vector2(6f, 0f);
                rr.offsetMax = new Vector2(-6f, -6f);
                rawGo.GetComponent<RawImage>().texture = tex;

                var label = Path.GetFileNameWithoutExtension(path).Replace("splat_", "");
                var cap = MakeText(tile.transform, label, 15, FontStyle.Bold, Theme.Primary, TextAnchor.MiddleCenter);
                var cr = cap.rectTransform;
                cr.anchorMin = new Vector2(0f, 0f);
                cr.anchorMax = new Vector2(1f, 0.18f);
                cr.offsetMin = new Vector2(8f, 0f);
                cr.offsetMax = new Vector2(-8f, 0f);

                var capturedPath = path;
                var capturedThumb = tex;
                var capturedLabel = label;
                tile.GetComponent<Button>().onClick.AddListener(() =>
                {
                    CloseLightbox();
                    _lightboxPath = capturedPath;
                    _lightboxTex = PhotoGallery.LoadTexture(capturedPath);
                    _lightboxImg.texture = _lightboxTex != null ? _lightboxTex : capturedThumb;
                    _lightboxCaption.text = capturedLabel;
                    _lightbox.gameObject.SetActive(true);
                });
            }
        }

        void OpenSettings()
        {
            _galleryOpen = false;
            _gallerySheet.gameObject.SetActive(false);
            _lightbox.gameObject.SetActive(false);
            _settingsOpen = true;
            PopulateSettings();
            _settingsSheet.gameObject.SetActive(true);
            SplatScreen.HideOverlay();
        }

        void OpenGallery()
        {
            _settingsOpen = false;
            _settingsSheet.gameObject.SetActive(false);
            _galleryOpen = true;
            PopulateGallery();
            _gallerySheet.gameObject.SetActive(true);
            SplatScreen.HideOverlay();
        }

        void CloseModals(bool restoreWebView)
        {
            _settingsOpen = false;
            _galleryOpen = false;
            if (_settingsSheet) _settingsSheet.gameObject.SetActive(false);
            if (_gallerySheet) _gallerySheet.gameObject.SetActive(false);
            if (_lightbox) _lightbox.gameObject.SetActive(false);
            if (restoreWebView) UpdateWebView(false);
        }

        void NavigateSplat(string path)
        {
            _splatPath = string.IsNullOrEmpty(path) ? "/" : (path.StartsWith("/") ? path : "/" + path);
            UpdateNavPillHighlight();
            UpdateWebView(true);
        }

        void UpdateNavPillHighlight()
        {
            foreach (var item in _navPills)
            {
                var active = string.Equals(item.path, _splatPath, StringComparison.OrdinalIgnoreCase);
                item.bg.color = active ? SplatBlush : new Color(1f, 1f, 1f, 0.10f);
                item.txt.color = active ? PillInk : Theme.Primary;
            }
        }

        void RefreshLayout(bool forceWeb)
        {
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
                _leftPane.anchorMax = new Vector2(0.72f, 1f);
                _leftPane.offsetMin = Vector2.zero;
                _leftPane.offsetMax = Vector2.zero;

                _rightPane.anchorMin = new Vector2(0.72f, 0f);
                _rightPane.anchorMax = new Vector2(1f, 1f);
                _rightPane.offsetMin = Vector2.zero;
                _rightPane.offsetMax = Vector2.zero;
            }
            else
            {
                _portraitTabs.gameObject.SetActive(true);
                _leftPane.gameObject.SetActive(_portraitBrowse);
                _rightPane.gameObject.SetActive(!_portraitBrowse);

                _leftPane.anchorMin = new Vector2(0f, 0f);
                _leftPane.anchorMax = new Vector2(1f, 1f);
                _leftPane.offsetMin = Vector2.zero;
                _leftPane.offsetMax = new Vector2(0f, -88f);

                _rightPane.anchorMin = new Vector2(0f, 0f);
                _rightPane.anchorMax = new Vector2(1f, 1f);
                _rightPane.offsetMin = Vector2.zero;
                _rightPane.offsetMax = new Vector2(0f, -88f);
            }

            UpdateWebView(forceWeb);
        }

        void UpdateWebView(bool navigate)
        {
            if (_settingsOpen || _galleryOpen || _linkPopupOpen || _busy)
            {
                SplatScreen.HideOverlay();
                return;
            }
            var show = _lastLandscape || _portraitBrowse;
            if (!show || _webSlot == null)
            {
                SplatScreen.HideOverlay();
                return;
            }
            // Outside Android, SplatScreen.ShowOverlay opens the system browser; only do that on explicit nav clicks.
            if (!SplatScreen.NativeAndroid && !navigate) return;

            Canvas.ForceUpdateCanvases();
            var corners = new Vector3[4];
            _webSlot.GetWorldCorners(corners);
            // ScreenSpaceOverlay world corners are already in screen pixels (bottom-left origin).
            float left = Mathf.Clamp(corners[0].x, 0f, Screen.width);
            float right = Mathf.Clamp(corners[2].x, left, Screen.width);
            float bottom = Mathf.Clamp(corners[0].y, 0f, Screen.height);
            float topPx = Mathf.Clamp(corners[2].y, bottom, Screen.height);
            float width = Mathf.Max(0f, right - left);
            float height = Mathf.Max(0f, topPx - bottom);
            float androidTop = Mathf.Max(0f, Screen.height - topPx);

            var url = (navigate || !_webLoaded) ? (SplatScreen.DefaultSite + _splatPath) : "";
            _webLoaded = true;
            SplatScreen.ShowOverlay(url, new Rect(left, androidTop, width, height));
        }

        // ---- Sleek UI builders ----------------------------------------------------------------
        static RectTransform MakeRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        static Font Face => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        static Text MakeText(Transform parent, string text, int size, FontStyle style, Color color, TextAnchor align)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = Face;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.text = text;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        (Image bg, Text txt) NavPill(Transform parent, string label, Action onClick)
        {
            var go = new GameObject("Nav_" + label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = _pillSprite;
            img.type = Image.Type.Sliced;
            img.color = new Color(1f, 1f, 1f, 0.10f);
            go.GetComponent<LayoutElement>().flexibleWidth = 1f;
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
            var txt = MakeText(go.transform, label, 18, FontStyle.Bold, Theme.Primary, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform);
            return (img, txt);
        }

        Button PillBtn(Transform parent, string label, Color bg, Color fg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = _pillSprite;
            img.type = Image.Type.Sliced;
            img.color = bg;
            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            var txt = MakeText(go.transform, label, 20, FontStyle.Bold, fg, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform);
            return btn;
        }

        void CircularIconButton(Transform parent, Sprite icon, string caption, Action onClick)
        {
            var wrap = MakeRect(parent, "Circle_" + caption);
            wrap.sizeDelta = new Vector2(108f, 124f);

            var btnGo = new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(wrap, false);
            var br = btnGo.GetComponent<RectTransform>();
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 1f);
            br.pivot = new Vector2(0.5f, 1f);
            br.sizeDelta = new Vector2(86f, 86f);
            br.anchoredPosition = Vector2.zero;
            var bImg = btnGo.GetComponent<Image>();
            bImg.sprite = _circleSprite;
            bImg.color = PillWhite;
            btnGo.GetComponent<Button>().onClick.AddListener(() => onClick());

            var ico = MakeRect(btnGo.transform, "Icon");
            ico.anchorMin = ico.anchorMax = new Vector2(0.5f, 0.5f);
            ico.sizeDelta = new Vector2(44f, 44f);
            var iImg = ico.gameObject.AddComponent<Image>();
            iImg.sprite = icon;
            iImg.color = SplatBlush;
            iImg.raycastTarget = false;

            var lbl = MakeText(wrap, caption, 18, FontStyle.Bold, Theme.Primary, TextAnchor.MiddleCenter);
            var lr = lbl.rectTransform;
            lr.anchorMin = new Vector2(0f, 0f);
            lr.anchorMax = new Vector2(1f, 0f);
            lr.pivot = new Vector2(0.5f, 0f);
            lr.sizeDelta = new Vector2(0f, 30f);
        }

        InputField WhitePillField(Transform parent, string placeholder, InputField.ContentType type)
        {
            var go = new GameObject("Pill_" + placeholder, typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 64f;
            var img = go.GetComponent<Image>();
            img.sprite = _pillSprite;
            img.type = Image.Type.Sliced;
            img.color = PillWhite;

            var ph = MakeText(go.transform, placeholder, 22, FontStyle.Bold, PillHint, TextAnchor.MiddleCenter);
            ph.rectTransform.anchorMin = Vector2.zero;
            ph.rectTransform.anchorMax = Vector2.one;
            ph.rectTransform.offsetMin = new Vector2(22f, 6f);
            ph.rectTransform.offsetMax = new Vector2(-22f, -6f);

            var tx = MakeText(go.transform, "", 22, FontStyle.Bold, PillInk, TextAnchor.MiddleCenter);
            tx.rectTransform.anchorMin = Vector2.zero;
            tx.rectTransform.anchorMax = Vector2.one;
            tx.rectTransform.offsetMin = new Vector2(22f, 6f);
            tx.rectTransform.offsetMax = new Vector2(-22f, -6f);

            var field = go.GetComponent<InputField>();
            field.textComponent = tx;
            field.placeholder = ph;
            field.contentType = type;
            field.caretColor = SplatBlush;
            return field;
        }

        InputField DarkField(Transform parent, string placeholder)
        {
            var go = new GameObject("Field_" + placeholder, typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 58f;
            var img = go.GetComponent<Image>();
            img.sprite = _pillSprite;
            img.type = Image.Type.Sliced;
            img.color = SplatCard;

            var ph = MakeText(go.transform, placeholder, 20, FontStyle.Normal, Theme.Secondary, TextAnchor.MiddleLeft);
            ph.rectTransform.anchorMin = Vector2.zero;
            ph.rectTransform.anchorMax = Vector2.one;
            ph.rectTransform.offsetMin = new Vector2(20f, 6f);
            ph.rectTransform.offsetMax = new Vector2(-20f, -6f);

            var tx = MakeText(go.transform, "", 20, FontStyle.Normal, Theme.Primary, TextAnchor.MiddleLeft);
            tx.rectTransform.anchorMin = Vector2.zero;
            tx.rectTransform.anchorMax = Vector2.one;
            tx.rectTransform.offsetMin = new Vector2(20f, 6f);
            tx.rectTransform.offsetMax = new Vector2(-20f, -6f);

            var field = go.GetComponent<InputField>();
            field.textComponent = tx;
            field.placeholder = ph;
            field.caretColor = SplatBlush;
            return field;
        }

        static Toggle CompactCheck(Transform parent, string label)
        {
            var go = new GameObject("Check_" + label, typeof(RectTransform), typeof(Toggle), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 38f;

            var box = new GameObject("Box", typeof(RectTransform), typeof(Image));
            box.transform.SetParent(go.transform, false);
            var br = box.GetComponent<RectTransform>();
            br.anchorMin = br.anchorMax = new Vector2(0f, 0.5f);
            br.pivot = new Vector2(0f, 0.5f);
            br.sizeDelta = new Vector2(28f, 28f);
            br.anchoredPosition = new Vector2(6f, 0f);
            box.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.16f);

            var mark = new GameObject("Mark", typeof(RectTransform), typeof(Image));
            mark.transform.SetParent(box.transform, false);
            var mr = mark.GetComponent<RectTransform>();
            mr.anchorMin = new Vector2(0.18f, 0.18f);
            mr.anchorMax = new Vector2(0.82f, 0.82f);
            mr.offsetMin = Vector2.zero;
            mr.offsetMax = Vector2.zero;
            var mi = mark.GetComponent<Image>();
            mi.color = SplatBlush;

            var txt = MakeText(go.transform, label, 17, FontStyle.Normal, new Color(0.95f, 0.90f, 0.96f, 0.88f), TextAnchor.MiddleLeft);
            txt.rectTransform.anchorMin = new Vector2(0f, 0f);
            txt.rectTransform.anchorMax = new Vector2(1f, 1f);
            txt.rectTransform.offsetMin = new Vector2(44f, 0f);
            txt.rectTransform.offsetMax = Vector2.zero;

            var tog = go.GetComponent<Toggle>();
            tog.targetGraphic = box.GetComponent<Image>();
            tog.graphic = mi;
            return tog;
        }

        static Button TextLink(Transform parent, string label)
        {
            var go = new GameObject("Link_" + label, typeof(RectTransform), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredWidth = 130f;
            var txt = MakeText(go.transform, label, 16, FontStyle.Bold, SplatPink, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform);
            return go.GetComponent<Button>();
        }

        static void SectionLabel(Transform parent, string title)
        {
            var t = MakeText(parent, title.ToUpperInvariant(), 16, FontStyle.Bold, SplatPink, TextAnchor.MiddleLeft);
            t.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
        }

        static Transform ChoiceRow(Transform parent)
        {
            var row = MakeRect(parent, "ChoiceRow");
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
            var h = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 10f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            return row;
        }

        void ChoiceBtn(Transform parent, string text, bool active, Action onClick)
            => PillBtn(parent, text, active ? SplatBlush : SplatCard, active ? PillInk : Theme.Primary, onClick);

        // ---- Procedural sleek sprites ---------------------------------------------------------
        static Sprite BrandGradient()
        {
            var tex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var top = new Color(0.16f, 0.11f, 0.24f, 1f);    // deep lilac-plum
            var mid = new Color(0.196f, 0.192f, 0.192f, 1f); // Social Splat #323131
            var bot = new Color(0.32f, 0.15f, 0.27f, 1f);    // blush-berry accent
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
            float r = n * 0.5f - 1f;
            var center = new Vector2(n * 0.5f, n * 0.5f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    float a = Mathf.Clamp01((r - d) * 1.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        static Sprite RoundedPillSprite(int w, int h, int radius)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float r = Mathf.Min(radius, Mathf.Min(w, h) * 0.5f - 1f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float cx = Mathf.Clamp(px, r + 1f, w - r - 1f);
                    float cy = Mathf.Clamp(py, r + 1f, h - r - 1f);
                    float d = Vector2.Distance(new Vector2(px, py), new Vector2(cx, cy));
                    float a = Mathf.Clamp01((r - d) * 1.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            var border = new Vector4(radius, radius, radius, radius);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }

        static Sprite PlayTriangleSprite(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var a = new Vector2(n * 0.20f, n * 0.14f);
            var b = new Vector2(n * 0.20f, n * 0.86f);
            var c = new Vector2(n * 0.88f, n * 0.50f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = SignedTriangleDist(p, a, b, c);
                    float alpha = Mathf.Clamp01(-d * 1.5f + 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        static float SignedTriangleDist(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var e0 = b - a; var e1 = c - b; var e2 = a - c;
            var v0 = p - a; var v1 = p - b; var v2 = p - c;
            var pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
            var pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
            var pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            var d0 = new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x));
            var d1 = new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x));
            var d2 = new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x));
            float minDistSq = Mathf.Min(d0.x, Mathf.Min(d1.x, d2.x));
            float minEdge = Mathf.Min(d0.y, Mathf.Min(d1.y, d2.y));
            return -Mathf.Sqrt(minDistSq) * Mathf.Sign(minEdge);
        }

        static Sprite GalleryIconSprite(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                    bool border = u >= 0.12f && u <= 0.88f && v >= 0.18f && v <= 0.82f &&
                                  (u <= 0.20f || u >= 0.80f || v <= 0.26f || v >= 0.74f);
                    bool sun = Vector2.Distance(new Vector2(u, v), new Vector2(0.34f, 0.60f)) <= 0.08f;
                    bool hill1 = u >= 0.20f && u <= 0.60f && v >= 0.26f && v <= 0.26f + (0.20f - Mathf.Abs(u - 0.40f)) * 1.1f;
                    bool hill2 = u >= 0.44f && u <= 0.80f && v >= 0.26f && v <= 0.26f + (0.18f - Mathf.Abs(u - 0.62f)) * 1.5f;
                    tex.SetPixel(x, y, (border || sun || hill1 || hill2) ? Color.white : Color.clear);
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        static Sprite DotsIconSprite(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float r = n * 0.10f;
            float[] xs = { n * 0.24f, n * 0.50f, n * 0.76f };
            float cy = n * 0.50f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float a = 0f;
                    foreach (var cx in xs)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                        a = Mathf.Max(a, Mathf.Clamp01((r - d) * 1.5f));
                    }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        // ---- Login submission -----------------------------------------------------------------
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
            if (parts.Length < 1 || string.IsNullOrEmpty(pass))
            {
                SetStatus("Enter your Second Life username and password.");
                return;
            }

            // Single-word Second Life usernames default to Last Name "Resident".
            var first = parts[0];
            var last = parts.Length >= 2 ? parts[1] : "Resident";

            _busy = true;
            var signedIn = false;
            SplatScreen.HideOverlay();
            if (SignIn) SignIn.interactable = false;
            SetStatus("Logging in\u2026");
            var useBeta = (BetaGrid != null && BetaGrid.isOn) || PlayerPrefs.GetInt("splat.betagrid", 0) != 0;
            var grid = useBeta ? "aditi" : "agni";
            try
            {
                var result = await LoginBridge.SignIn(first, last, pass, grid, GatewayUrl);
                if (result.Ok)
                {
                    signedIn = true;
                    PlayerPrefs.SetString("splat.lastuser", name);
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
