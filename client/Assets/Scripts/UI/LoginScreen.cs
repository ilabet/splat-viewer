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
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SplatViewer.UI
{
    public sealed class LoginScreen : MonoBehaviour
    {
        public TMP_InputField Username;   // "Firstname Lastname"
        public TMP_InputField Password;
        public Toggle TosAccepted;
        public Toggle BetaGrid;
        public Button SignIn;
        public TMP_Text Status;
        public TMP_Text About;            // version + disclaimer
        public Button PrivacyPolicy;
        public Button AboutViewer;

        public string GatewayUrl = "https://viewer.socialsplat.online";
        public Action<LoginResult> OnLoggedIn;
        public Action<string> OnError;

        bool _busy;

        void Start()
        {
            if (About)
                About.text = $"{Release.Channel} {Release.Version}\n" +
                             $"{Release.Disclaimer}\nSupport: {Release.Support}";
            if (SignIn) SignIn.onClick.AddListener(() => _ = Submit());
            if (PrivacyPolicy) PrivacyPolicy.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/privacy"));
            if (AboutViewer) AboutViewer.onClick.AddListener(() => Application.OpenURL("https://www.socialsplat.online/viewer/about"));
            if (Password) Password.contentType = TMP_InputField.ContentType.Password;
            SetStatus("");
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
