// Social Splat Mobile - login screen.
//
// Policy compliance lives here:
//  - the Terms of Service must be accepted before the first login (Policy 1.f)
//  - the viewer name, version and "not provided or supported by Linden Lab" are on this screen
//    (Policy 1.c and 1.g), with a link to the privacy policy
//  - the password goes straight to Linden Lab's login server from this device and is never stored
using System;
using System.Threading.Tasks;
using SplatViewer.Net;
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
        // proxy; when it does not, it logs in against Linden Lab directly after one second. So a
        // dead or moved host can never stop someone getting into Second Life.
        public const string DefaultGateway = "https://social-splat-mobile.up.railway.app";
        public string GatewayUrl = DefaultGateway;

        // A hosted gateway is a moving target: this field is saved on the device so a new URL can be
        // typed in without a new build.
        public InputField GatewayField;
        public Action<LoginResult> OnLoggedIn;
        public Action<string> OnError;

        bool _busy;

        void Start()
        {
            BuildUiIfMissing();
            if (About)
                About.text = $"{Release.Channel} {Release.Version}\n" +
                             $"{Release.Disclaimer}\nSupport: {Release.Support}";
            if (SignIn) SignIn.onClick.AddListener(() => _ = Submit());
            if (PrivacyPolicy) PrivacyPolicy.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/privacy"));
            if (AboutViewer) AboutViewer.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/viewer/about"));
            if (Password) Password.contentType = InputField.ContentType.Password;
            SetStatus("");
        }

        // The login page, laid out top to bottom in one column, sized for a phone rather than for a
        // desktop window. Everything that takes a tap is at least Theme.Touch tall, and the whole
        // form scrolls, so a short screen never loses the Sign in button.
        //
        // Three things this page must get right, because each one alone kills it on a phone:
        //   1. the canvas needs a GraphicRaycaster, or nothing on it can be tapped at all
        //   2. no decoration may be a raycast target, or it eats the tap meant for a field
        //   3. the form must scroll, or the button sits below the fold on a small screen
        void BuildUiIfMissing()
        {
            if (Username && Password && SignIn) return;

            var canvas = new GameObject("Login UI", typeof(Canvas), typeof(GraphicRaycaster))
                .GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            canvas.pixelPerfect = false;

            var scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;

            var bg = canvas.gameObject.AddComponent<Image>();
            bg.color = Theme.Surface;
            bg.raycastTarget = false;

            if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
                                        typeof(UnityEngine.EventSystems.StandaloneInputModule));
                es.transform.SetParent(canvas.transform, false);
            }

            Scroll(canvas.transform, out var form);

            // ---- the wordmark: SOCIAL in blush, SPLAT ! in lilac, on the brand grey -------------
            var mark = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -150), 84, TextAnchor.MiddleCenter);
            mark.text = "SOCIAL SPLAT !";
            mark.fontStyle = FontStyle.Bold;
            mark.color = Theme.Blush;
            mark.rectTransform.sizeDelta = new Vector2(960f, 110f);

            var sub = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -252), Theme.Title, TextAnchor.MiddleCenter);
            sub.text = "Mobile";
            sub.color = Theme.Lilac;
            sub.rectTransform.sizeDelta = new Vector2(600f, 56f);

            var rule = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -320), Theme.Small, TextAnchor.MiddleCenter);
            rule.text = "Sign in to Second Life";
            rule.color = Theme.Tertiary;
            rule.rectTransform.sizeDelta = new Vector2(800f, 44f);

            // ---- the form -----------------------------------------------------------------------
            Username = Field(form, new Vector2(0.5f, 1f), new Vector2(0, -430), "Firstname Lastname",
                             InputField.ContentType.Standard, false);
            Password = Field(form, new Vector2(0.5f, 1f), new Vector2(0, -560), "Password",
                             InputField.ContentType.Password, false);

            TosAccepted = Check(form, new Vector2(0.5f, 1f), new Vector2(0, -700),
                                "I accept the Terms of Service and the Policy on Third-Party Viewers");

            SignIn = Primary(form, new Vector2(0.5f, 1f), new Vector2(0, -840), "Sign in");

            BetaGrid = Toggle(form, new Vector2(0.5f, 1f), new Vector2(0, -960), "Beta grid (aditi)");

            // The server the app talks to. It is remembered on the device, so a hosted gateway can be
            // pointed at without rebuilding the app.
            var gwLabel = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -1060), Theme.Tiny, TextAnchor.MiddleLeft);
            gwLabel.text = "GATEWAY  \u00b7  leave empty to log in directly";
            gwLabel.color = Theme.Tertiary;
            gwLabel.rectTransform.sizeDelta = new Vector2(900f, 40f);
            gwLabel.rectTransform.anchoredPosition = new Vector2(0f, -1060f);

            GatewayField = Field(form, new Vector2(0.5f, 1f), new Vector2(0, -1150), "https://your-gateway", InputField.ContentType.Standard, false);
            // An empty saved value means "log in directly", which is a real choice and must survive a
            // restart. Migrate any retired viewer.socialsplat.online value (scene or PlayerPrefs) to the live Railway gateway.
            if (string.IsNullOrWhiteSpace(GatewayUrl) ||
                GatewayUrl.IndexOf("viewer.socialsplat.online", StringComparison.OrdinalIgnoreCase) >= 0)
                GatewayUrl = DefaultGateway;
            var savedGw = PlayerPrefs.GetString("splat.gateway", GatewayUrl) ?? GatewayUrl;
            if (savedGw.IndexOf("viewer.socialsplat.online", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                savedGw = DefaultGateway;
                PlayerPrefs.SetString("splat.gateway", savedGw);
            }
            GatewayField.text = savedGw;
            if (!PlayerPrefs.HasKey("splat.gateway")) PlayerPrefs.SetString("splat.gateway", GatewayUrl);
            GatewayUrl = GatewayField.text.Trim();
            GatewayField.onValueChanged.AddListener(v => { GatewayUrl = v.Trim(); PlayerPrefs.SetString("splat.gateway", GatewayUrl); });

            Status = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -1280), Theme.Small, TextAnchor.MiddleCenter);
            Status.color = Theme.Blush;
            Status.rectTransform.sizeDelta = new Vector2(940f, 120f);

            var musicLabel = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -1380), Theme.Tiny, TextAnchor.MiddleLeft);
            musicLabel.text = "MUSIC  \u00b7  Spotify or SoundCloud link (optional)";
            musicLabel.color = Theme.Tertiary;
            musicLabel.rectTransform.sizeDelta = new Vector2(900f, 40f);
            var musicField = Field(form, new Vector2(0.5f, 1f), new Vector2(0, -1470), "https://open.spotify.com/...", InputField.ContentType.Standard, false);
            musicField.text = MusicPlayer.Link;
            musicField.onValueChanged.AddListener(v => MusicPlayer.Link = v);

            About = Label(form, new Vector2(0.5f, 1f), new Vector2(0, -1610), Theme.Tiny, TextAnchor.UpperCenter);
            About.color = Theme.Tertiary;
            About.rectTransform.sizeDelta = new Vector2(940f, 200f);

            // Return on the password field signs in, the way a phone keyboard expects.
            if (Password)
                Password.onEndEdit.AddListener(v =>
                {
                    if (UnityEngine.Input.GetKeyDown(KeyCode.Return) ||
                        UnityEngine.Input.GetKeyDown(KeyCode.KeypadEnter)) _ = Submit();
                });
        }

        // A scrolling column: the content is taller than the screen, so every control stays reachable.
        void Scroll(Transform parent, out RectTransform content)
        {
            var view = new GameObject("scroll", typeof(RectTransform), typeof(ScrollRect));
            view.transform.SetParent(parent, false);
            var vrt = view.GetComponent<RectTransform>();
            vrt.anchorMin = Vector2.zero;
            vrt.anchorMax = Vector2.one;
            vrt.offsetMin = new Vector2(0f, 0f);
            vrt.offsetMax = new Vector2(0f, 0f);

            var body = new GameObject("content", typeof(RectTransform));
            body.transform.SetParent(view.transform, false);
            content = body.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(0f, 1920f);
            content.anchoredPosition = Vector2.zero;

            var sr = view.GetComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = vrt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40f;
            sr.inertia = true;
            sr.decelerationRate = 0.12f;
        }

        // Every label is decoration: it never takes a tap.
        Text Label(Transform parent, Vector2 anchor, Vector2 pos, int size, TextAnchor align)
        {
            var go = new GameObject("label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(880f, 80f);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                     ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            t.fontSize = size;
            t.color = Theme.Primary;
            t.alignment = align;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        // A field a thumb can hit: a full-width pill, a real caret, and the keyboard's own action key.
        InputField Field(Transform parent, Vector2 anchor, Vector2 pos, string hint,
                         InputField.ContentType type, bool numeric)
        {
            var go = new GameObject("field", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(900f, 112f);

            var img = go.GetComponent<Image>();
            img.color = Theme.Fill;
            img.raycastTarget = true;               // the pill is the tap target, not the text

            var textGo = new GameObject("text", typeof(RectTransform));
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(28f, 8f); trt.offsetMax = new Vector2(-28f, -8f);
            var txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                       ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            txt.fontSize = Theme.Body + 3;
            txt.color = Theme.Primary;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.supportRichText = false;
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Truncate;

            var phGo = new GameObject("hint", typeof(RectTransform));
            phGo.transform.SetParent(go.transform, false);
            var prt = phGo.GetComponent<RectTransform>();
            prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(28f, 8f); prt.offsetMax = new Vector2(-28f, -8f);
            var ph = phGo.AddComponent<Text>();
            ph.font = txt.font;
            ph.fontSize = txt.fontSize;
            ph.color = Theme.Tertiary;
            ph.alignment = TextAnchor.MiddleLeft;
            ph.raycastTarget = false;
            ph.text = hint;

            var field = go.GetComponent<InputField>();
            field.targetGraphic = img;
            field.textComponent = txt;
            field.placeholder = ph;
            return PhoneInput.Prepare(field, numeric ? TouchScreenKeyboardType.NumberPad
                                                     : TouchScreenKeyboardType.Default, type);
        }

        // The Terms row: a whole row you can hit, with a box that visibly fills.
        Toggle Check(Transform parent, Vector2 anchor, Vector2 pos, string text)
        {
            var go = new GameObject("tos", typeof(RectTransform), typeof(Image), typeof(Toggle));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(900f, 118f);
            var rowImg = go.GetComponent<Image>();
            rowImg.color = Theme.Fill;
            rowImg.raycastTarget = true;

            var toggle = go.GetComponent<Toggle>();

            var box = new GameObject("box", typeof(RectTransform), typeof(Image));
            box.transform.SetParent(go.transform, false);
            var brt = box.GetComponent<RectTransform>();
            brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.anchoredPosition = new Vector2(26f, 0f);
            brt.sizeDelta = new Vector2(52f, 52f);
            var boxImg = box.GetComponent<Image>();
            boxImg.color = Theme.SurfaceRaised;
            boxImg.raycastTarget = false;

            var tick = new GameObject("tick", typeof(RectTransform), typeof(Image));
            tick.transform.SetParent(box.transform, false);
            var krt = tick.GetComponent<RectTransform>();
            krt.anchorMin = Vector2.zero; krt.anchorMax = Vector2.one;
            krt.offsetMin = new Vector2(10f, 10f); krt.offsetMax = new Vector2(-10f, -10f);
            var tickImg = tick.GetComponent<Image>();
            tickImg.color = Theme.Blush;
            tickImg.raycastTarget = false;

            var label = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, Theme.Small, TextAnchor.MiddleLeft);
            label.text = text;
            label.color = Theme.Secondary;
            var lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = new Vector2(96f, 6f);
            lr.offsetMax = new Vector2(-20f, -6f);

            toggle.targetGraphic = rowImg;
            toggle.graphic = tickImg;
            toggle.isOn = false;
            return toggle;
        }

        Toggle Toggle(Transform parent, Vector2 anchor, Vector2 pos, string text)
            => Check(parent, anchor, pos, text);

        Button Primary(Transform parent, Vector2 anchor, Vector2 pos, string text)
        {
            var go = new GameObject("button", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(900f, 118f);

            var img = go.GetComponent<Image>();
            img.color = Theme.AccentFill;
            img.raycastTarget = true;

            var b = go.GetComponent<Button>();
            b.targetGraphic = img;

            var label = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, Theme.Title, TextAnchor.MiddleCenter);
            label.text = text;
            label.color = new Color(0.18f, 0.12f, 0.15f);
            label.fontStyle = FontStyle.Bold;
            var lr = label.rectTransform;
            lr.anchorMin = Vector2.zero;
            lr.anchorMax = Vector2.one;
            lr.offsetMin = Vector2.zero;
            lr.offsetMax = Vector2.zero;
            return b;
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
            if (SignIn) SignIn.interactable = false;
            SetStatus("Logging in\u2026");
            var grid = BetaGrid && BetaGrid.isOn ? "aditi" : "agni";
            try
            {
                var result = await LoginBridge.SignIn(parts[0], parts[1], pass, grid, GatewayUrl);
                if (result.Ok)
                {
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
            }
        }

        void SetStatus(string s) { if (Status) Status.text = s; }

        public SlSession Session => PlayerSession.Current;
    }
}
