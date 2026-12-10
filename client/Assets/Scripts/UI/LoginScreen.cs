// Splat Viewer - login screen.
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

        public string GatewayUrl = "https://viewer.socialsplat.online";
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

        // A scene made in a hurry has no widgets on it; this builds the whole login form so the app
        // always has something to type into. Wired references win: nothing is built when they exist.
        void BuildUiIfMissing()
        {
            if (Username && Password && SignIn) return;

            var canvas = new GameObject("Login UI").AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);

            var bg = canvas.gameObject.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.07f, 0.1f, 1f);

            var title = Label(canvas.transform, new Vector2(0.5f, 1f), new Vector2(0, -260), 56, TextAnchor.MiddleCenter);
            title.text = "Splat Viewer";
            title.rectTransform.sizeDelta = new Vector2(900, 120);

            Username = Field(canvas.transform, new Vector2(0.5f, 1f), new Vector2(0, -420), "Firstname Lastname");
            Password = Field(canvas.transform, new Vector2(0.5f, 1f), new Vector2(0, -520), "password");
            Password.contentType = InputField.ContentType.Password;

            TosAccepted = Check(canvas.transform, new Vector2(0.5f, 1f), new Vector2(0, -620),
                                "I accept the Terms of Service and the Policy on Third-Party Viewers");

            SignIn = Button(canvas.transform, new Vector2(0.5f, 1f), new Vector2(0, -760), "Sign in");

            Status = Label(canvas.transform, new Vector2(0.5f, 0.5f), new Vector2(0, -120), 28, TextAnchor.MiddleCenter);
            About = Label(canvas.transform, new Vector2(0.5f, 0f), new Vector2(0, 140), 24, TextAnchor.MiddleCenter);
            About.rectTransform.sizeDelta = new Vector2(980, 220);
        }

        Text Label(Transform parent, Vector2 anchor, Vector2 pos, int size, TextAnchor align)
        {
            var go = new GameObject("label");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(760, 90);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.color = Color.white;
            t.alignment = align;
            return t;
        }

        InputField Field(Transform parent, Vector2 anchor, Vector2 pos, string hint)
        {
            var go = new GameObject("field");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(760, 80);
            var img = go.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.12f);
            var input = go.AddComponent<InputField>();
            var textGo = new GameObject("text");
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(16, 6); trt.offsetMax = new Vector2(-16, -6);
            var txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 30;
            txt.color = Color.white;
            txt.supportRichText = false;
            input.textComponent = txt;
            input.placeholder = null;
            input.text = "";
            var ph = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, 30, TextAnchor.MiddleLeft);
            ph.text = hint;
            ph.color = new Color(1f, 1f, 1f, 0.35f);
            ph.rectTransform.sizeDelta = new Vector2(720, 60);
            input.text = "";
            return input;
        }

        Toggle Check(Transform parent, Vector2 anchor, Vector2 pos, string text)
        {
            var go = new GameObject("tos");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(880, 110);
            var toggle = go.AddComponent<Toggle>();
            var label = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, 24, TextAnchor.MiddleLeft);
            label.text = text;
            label.rectTransform.sizeDelta = new Vector2(840, 100);
            return toggle;
        }

        Button Button(Transform parent, Vector2 anchor, Vector2 pos, string text)
        {
            var go = new GameObject("button");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, anchor.y);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(760, 96);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.32f, 0.55f, 1f, 1f);
            var b = go.AddComponent<Button>();
            var label = Label(go.transform, new Vector2(0.5f, 0.5f), Vector2.zero, 34, TextAnchor.MiddleCenter);
            label.text = text;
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
            SetStatus("Logging in…");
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
                SetStatus("Couldn't reach the login service: " + e.Message);
                OnError?.Invoke(e.Message);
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
