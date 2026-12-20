// Social Splat Mobile - the app shell.
//
// Aurora Viewer's shape, rebuilt for a phone: one persistent world view with sheets that slide over
// it, a dock at the bottom instead of a menu bar, a top bar that shows where you are, and a single
// notification centre that collects everything the grid tells you. Nothing here blocks the world:
// every sheet can be swiped away, and the world keeps streaming and animating underneath.
//
// The sheets are the Aurora windows, trimmed to what a phone can use:
//   People        who is here, their profile, follow / go to
//   Places        landmarks, regions you visited, teleport by region and coordinates
//   Inventory     folders and items, wear and attach straight from the list
//   Conversations nearby chat and IMs, as a messenger thread
//   Search        residents, places and events in one field
//   Look          your appearance: shape sliders, rebake, gestures
//   Settings      graphics, controls, account, about the viewer
//
// It is built in code so the scene stays two objects and the layout follows the device.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using SplatViewer.Net;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.UI
{
    public enum Sheet { None, People, Places, Inventory, Conversations, Search, Look, Settings, Splat }

    public sealed class AppShell : MonoBehaviour
    {
        public IlSession Session;
        public Camera Viewer;
        public SplatViewer.World.ViewerLighting Lighting;
        public Transform FollowTarget;      // the camera, which the view chases
        public SplatViewer.World.ViewerPreset Preset;
        public AvatarStudio Studio;

        public Font Face;                       // one font for the whole shell
        // The interface has no colour of its own: see UI/Theme.cs.
        public Color Ink => Theme.Primary;
        public Color Dim => Theme.Secondary;
        public Color Accent => Theme.Accent;
        public Color SheetTint => Theme.Surface;
        public Color BarTint => Theme.Scrim;

        public Sheet Open { get; private set; }
        public readonly List<string> Notices = new List<string>();

        public MessageCenter Center;
        public SplatViewer.Avatar.AvatarBodies Bodies;   // the home screen frames your own body
        AvatarPreview _preview;
        GameObject _strip;
        float _stripOffset, _stripTarget;

        Canvas _canvas;
        RectTransform _safeRoot;
        Rect _lastSafeArea;
        public Canvas CanvasRoot => _canvas;
        RectTransform _sheet, _sheetBody;
        Text _title, _where, _status;
        GameObject _dock;
        float _nextRefresh;
        int _badge;

        static readonly (Sheet sheet, string label, string glyph)[] Dock =
        {
            (Sheet.People,        "People",  "\u263A"),
            (Sheet.Places,        "Places",  "\u25C9"),
            (Sheet.Conversations, "Chat",    "\u2709"),
            (Sheet.Inventory,     "Items",   "\u25A4"),
            (Sheet.Splat,         "Splat",   "\u2726"),
            (Sheet.Look,          "Studio",  "\u2699"),
        };

        void Start()
        {
            Face ??= Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                     ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            BuildCanvas();
            BuildTopBar();
            BuildDock();
            BuildSheet();
            BuildHome();
            if (Session != null)
            {
                Session.Chat += OnChat;
                Session.Alert += OnAlert;
                Session.TeleportProgress += OnTeleport;
                Session.IMArrived += OnImArrived;
                SplatViewer.Avatar.AvatarTap.Tapped += OpenPerson;
            }
        }

        void OnDestroy()
        {
            SplatViewer.Avatar.AvatarTap.Tapped -= OpenPerson;
            if (Session != null)
            {
                Session.Chat -= OnChat;
                Session.Alert -= OnAlert;
                Session.TeleportProgress -= OnTeleport;
                Session.IMArrived -= OnImArrived;
            }
        }

        // ---- the frame ------------------------------------------------------------------------
        void BuildCanvas()
        {
            if (_canvas != null && _safeRoot != null) return;
            var go = new GameObject("Shell", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 2400f);
            scaler.matchWidthOrHeight = 0.5f;
            if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem),
                                        typeof(UnityEngine.EventSystems.StandaloneInputModule));
                es.transform.SetParent(transform, false);
            }

            var safe = new GameObject("SafeArea", typeof(RectTransform));
            safe.transform.SetParent(_canvas.transform, false);
            _safeRoot = safe.GetComponent<RectTransform>();
            _safeRoot.offsetMin = Vector2.zero;
            _safeRoot.offsetMax = Vector2.zero;
            ApplySafeArea();
        }

        void ApplySafeArea()
        {
            if (_safeRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
            var sa = Screen.safeArea;
            if (sa == _lastSafeArea) return;
            _lastSafeArea = sa;
            _safeRoot.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
            _safeRoot.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);
            _safeRoot.offsetMin = Vector2.zero;
            _safeRoot.offsetMax = Vector2.zero;
        }

        // The wordmark: SOCIAL in blush, SPLAT ! in lilac, on the brand grey. It is the app's one
        // piece of decoration and it is the same mark the web uses.
        Text Wordmark(Transform parent)
        {
            var go = new GameObject("wordmark", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(Theme.Gutter, -14f);
            rt.sizeDelta = new Vector2(560f, 60f);
            var t = go.AddComponent<Text>();
            t.font = Face;
            t.fontSize = Theme.Title - 2;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleLeft;
            t.supportRichText = true;
            t.raycastTarget = false;
            t.color = Theme.Blush;
            t.text = $"<color=#FFB8CC>SOCIAL</color> <color=#CCB3F2>SPLAT !</color>";
            return t;
        }

        void BuildTopBar()
        {
            var bar = Panel(_safeRoot, "Top bar", BarTint);
            var rt = bar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, 132f);
            rt.anchoredPosition = Vector2.zero;

            _where = Label(bar.transform, "where", "", Theme.Small, Ink, TextAnchor.MiddleLeft);
            var wr = _where.rectTransform;
            wr.anchorMin = new Vector2(0f, 0f);
            wr.anchorMax = new Vector2(0.62f, 1f);
            wr.offsetMin = new Vector2(28f, 0f);
            wr.offsetMax = Vector2.zero;

            _status = Label(bar.transform, "status", "", Theme.Tiny, Dim, TextAnchor.MiddleRight);
            var sr = _status.rectTransform;
            sr.anchorMin = new Vector2(0.50f, 0f);
            sr.anchorMax = new Vector2(1f, 1f);
            sr.offsetMin = Vector2.zero;
            sr.offsetMax = new Vector2(-232f, 0f);

            var snap = TextButton(bar.transform, "Photo", () =>
            {
                var saved = PhotoGallery.Capture(Session?.RegionName);
                if (!string.IsNullOrEmpty(saved))
                {
                    OnAlert("Photo saved to Gallery");
                    if (_status) _status.text = "Photo saved";
                }
            }, Accent, 22, 96f);
            var pr = snap.GetComponent<RectTransform>();
            pr.anchorMin = pr.anchorMax = new Vector2(1f, 0.5f);
            pr.pivot = new Vector2(1f, 0.5f);
            pr.sizeDelta = new Vector2(96f, 84f);
            pr.anchoredPosition = new Vector2(-126f, 0f);

            var gear = TextButton(bar.transform, "\u2699", () => Toggle(Sheet.Settings), Ink, 36, 96f);
            var gr = gear.GetComponent<RectTransform>();
            gr.anchorMin = gr.anchorMax = new Vector2(1f, 0.5f);
            gr.pivot = new Vector2(1f, 0.5f);
            gr.sizeDelta = new Vector2(96f, 96f);
            gr.anchoredPosition = new Vector2(-20f, 0f);

            // The bell: one place for everything the grid says.
            var bell = TextButton(bar.transform, "\u25CF Notices", () => Toggle(Sheet.Conversations), Accent);
            var br = bell.GetComponent<RectTransform>();
            br.anchorMin = new Vector2(0.62f, 0.5f);
            br.anchorMax = new Vector2(0.62f, 0.5f);
            br.pivot = new Vector2(1f, 0.5f);
            br.sizeDelta = new Vector2(0f, 0f);
            br.anchoredPosition = new Vector2(-28f, 0f);
            br.gameObject.SetActive(false);
        }

        // ---- the touch controls ---------------------------------------------------------------
        // A floating stick on the left and an action pad on the right, drawn over the world but
        // under the sheets. A drag anywhere on the left half grabs the stick; the pad sends Jump,
        // Fly, Run and Sit through the session.
        RectTransform _stickBase, _stickKnob;
        Vector2 _stickHome;
        int _stickFinger = -1;
        bool _run, _fly;

        public void BuildControls(SplatViewer.Input.ViewerInput rig)
        {
            Face ??= Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                     ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            BuildCanvas();
            _rig = rig;
            if (_rig != null) _rig.Layout = SplatViewer.Input.ControlLayout.Load();
            var baseGo = new GameObject("Stick", typeof(RectTransform), typeof(Image));
            baseGo.transform.SetParent(_safeRoot, false);
            _stickBase = baseGo.GetComponent<RectTransform>();
            _stickBase.anchorMin = _stickBase.anchorMax = new Vector2(0f, 0f);
            _stickBase.sizeDelta = new Vector2(320f, 320f);
            _stickBase.anchoredPosition = new Vector2(230f, 400f);
            baseGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
            baseGo.GetComponent<Image>().raycastTarget = false;

            var knob = new GameObject("knob", typeof(RectTransform), typeof(Image));
            knob.transform.SetParent(baseGo.transform, false);
            _stickKnob = knob.GetComponent<RectTransform>();
            _stickKnob.anchorMin = _stickKnob.anchorMax = new Vector2(0.5f, 0.5f);
            _stickKnob.sizeDelta = new Vector2(140f, 140f);
            knob.GetComponent<Image>().color = new Color(Accent.r, Accent.g, Accent.b, 0.55f);
            knob.GetComponent<Image>().raycastTarget = false;
            _stickHome = _stickBase.anchoredPosition;
            _controls.Add(baseGo);

            BuildChatBar();

            // Jump on the pad's centre, Fly and Run above and below it.
            PadButton("Jump", new Vector2(-230f, 430f), () => { _rig?.Jump?.Invoke(); }, 150f);
            PadButton("Fly", new Vector2(-230f, 600f), () =>
            {
                if (_rig?.FlyToggle != null) _rig.FlyToggle();
                else
                {
                    _fly = !_fly;
                    Session?.Fly(_fly);
                    if (_rig != null) _rig.Flying = _fly;
                }
            }, 120f);
            PadButton("Run", new Vector2(-390f, 300f), () =>
            {
                _run = !_run;
                if (_rig != null) _rig.RunHeld = _run;      // the toggle holds, the stick does not have to be pegged
            }, 110f);
            PadButton("Sit", new Vector2(-230f, 260f), () => Session?.SitOrStand(), 110f);
            PadButton("Touch", new Vector2(-390f, 430f), () => Session?.TouchNearest(), 110f);
            ApplyControlLayout();
            SetControlsVisible(true);
        }

        void SetControlMode(SplatViewer.Input.ControlMode mode)
        {
            if (_rig == null) return;
            _rig.Layout.Mode = mode;
            _rig.Layout.Save();
            ApplyControlLayout();
            Refresh(true);
        }

        void ApplyControlLayout()
        {
            if (_rig == null || _stickBase == null) return;
            var flip = _rig.Layout.FlipThumbstick;
            var size = Mathf.Clamp(_rig.Layout.StickSize, 120f, 280f);
            _stickBase.sizeDelta = new Vector2(size, size);
            _stickBase.anchorMin = _stickBase.anchorMax = new Vector2(flip ? 1f : 0f, 0f);
            _stickBase.anchoredPosition = new Vector2(flip ? -230f : 230f, 400f);
            _stickHome = _stickBase.anchoredPosition;
            _stickBase.gameObject.SetActive(
                _homeDismissed && _home == null && Open == Sheet.None &&
                _rig.Layout.Mode != SplatViewer.Input.ControlMode.ClickToMove);
        }

        SplatViewer.Input.ViewerInput _rig;

        // ---- typing without leaving the world ----------------------------------------------
        // The bar at the bottom of the world: tap it and the phone keyboard comes up, type, send.
        // It is not a sheet, so the stick and the pad keep working while you talk.
        InputField _sayField;
        GameObject _chatBar;

        void BuildChatBar()
        {
            _chatBar = Panel(_safeRoot, "say", new Color(0f, 0f, 0f, 0.42f));
            var rt = _chatBar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(0f, 100f);
            rt.anchoredPosition = new Vector2(0f, 182f);

            var holder = Panel(_chatBar.transform, "field", Theme.Fill);
            var hr = holder.GetComponent<RectTransform>();
            hr.anchorMin = new Vector2(0f, 0f);
            hr.anchorMax = new Vector2(1f, 1f);
            hr.offsetMin = new Vector2(Theme.Gutter, 10f);
            hr.offsetMax = new Vector2(-Theme.Gutter - 130f, -10f);

            _sayField = Input(holder.transform, "Say something\u2026", "");
            var ir = _sayField.GetComponent<RectTransform>();
            ir.anchorMin = Vector2.zero;
            ir.anchorMax = Vector2.one;
            ir.offsetMin = ir.offsetMax = Vector2.zero;
            _sayField.GetComponent<LayoutElement>().preferredHeight = -1f;
            PhoneInput.Prepare(_sayField);
            _sayField.onEndEdit.AddListener(_ => SendSay());
            _sayField.onSubmit.AddListener(_ => SendSay());

            var send = TextButton(_chatBar.transform, "Send", SendSay, Accent, Theme.Body);
            var sr = send.GetComponent<RectTransform>();
            sr.anchorMin = new Vector2(1f, 0f);
            sr.anchorMax = new Vector2(1f, 1f);
            sr.pivot = new Vector2(1f, 0.5f);
            sr.sizeDelta = new Vector2(130f, 0f);
            sr.anchoredPosition = new Vector2(-Theme.Gutter, 0f);

            _controls.Add(_chatBar);
            SetControlsVisible(true);
        }

        void SendSay()
        {
            if (_sayField == null) return;
            var text = (_sayField.text ?? "").Trim();
            if (text.Length == 0) return;
            Session?.Say(text);
            _sayField.text = "";
            _sayField.DeactivateInputField();
        }

        // A second finger on the pad while the stick is held is a jump: you keep moving while you
        // hop, which is how a phone game feels. The stick finger is never stolen by the pad.
        void JumpWhileMoving()
        {
            if (_rig == null) return;
            if (_stickFinger >= 0) _rig.Jump?.Invoke();
        }

        void PadButton(string label, Vector2 at, Action click, float size)
        {
            var go = new GameObject("pad " + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(_safeRoot, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(size, size);
            rt.anchoredPosition = at;
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.14f);
            var t = Label(go.transform, "label", label, 30, Ink, TextAnchor.MiddleCenter);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
            go.GetComponent<Button>().onClick.AddListener(() => click());
            _controls.Add(go);
        }

        // Touches are read here rather than by an EventSystem so a drag on the world never fights the
        // sheets: the stick only listens on the left half and only while no sheet is open.
        void UpdateStick()
        {
            if (_stickBase == null || _rig == null) return;
            if (Open != Sheet.None || !_homeDismissed || _home != null ||
                _rig.Layout.Mode == SplatViewer.Input.ControlMode.ClickToMove)
            {
                _stickFinger = -1;
                SetStick(Vector2.zero);
                return;
            }

            var flip = _rig.Layout.FlipThumbstick;
            if (UnityEngine.Input.touchCount == 0) { _stickFinger = -1; SetStick(Vector2.zero); return; }
            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                var t = UnityEngine.Input.GetTouch(i);
                var inZone = (flip ? t.position.x > Screen.width * 0.55f : t.position.x < Screen.width * 0.45f)
                             && t.position.y < Screen.height * 0.55f;
                if (t.phase == TouchPhase.Began && _stickFinger < 0 && inZone)
                {
                    _stickFinger = t.fingerId;
                    var sa = Screen.safeArea;
                    var local = new Vector2(
                        sa.width > 0f ? Mathf.Clamp01((t.position.x - sa.x) / sa.width) : t.position.x / Screen.width,
                        sa.height > 0f ? Mathf.Clamp01((t.position.y - sa.y) / sa.height) : t.position.y / Screen.height);
                    _stickBase.anchorMin = _stickBase.anchorMax = local;
                    _stickBase.anchoredPosition = Vector2.zero;
                    var size = Mathf.Clamp(_rig.Layout.StickSize, 120f, 280f);
                    _stickBase.sizeDelta = new Vector2(size, size);
                }
                if (t.fingerId != _stickFinger) continue;
                var delta = t.position - new Vector2(_stickBase.position.x, _stickBase.position.y);
                var r = 120f * (_canvas != null ? _canvas.scaleFactor : 1f);
                var v = Vector2.ClampMagnitude(delta / r, 1f);
                SetStick(v);
                if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    _stickFinger = -1;
                    SetStick(Vector2.zero);
                    _stickBase.anchorMin = _stickBase.anchorMax = new Vector2(flip ? 1f : 0f, 0f);
                    _stickBase.anchoredPosition = _stickHome;
                }
            }
        }

        // The stick and the action pad belong to the world, not to a sheet.
        readonly List<GameObject> _controls = new List<GameObject>();

        void SetControlsVisible(bool on)
        {
            var show = on && _homeDismissed && _home == null && Open == Sheet.None;
            var hideStick = _rig != null && _rig.Layout.Mode == SplatViewer.Input.ControlMode.ClickToMove;
            foreach (var g in _controls)
            {
                if (!g) continue;
                g.SetActive(show && !(hideStick && _stickBase != null && g == _stickBase.gameObject));
            }
            if (!show) SetStick(Vector2.zero);
        }

        void SetStick(Vector2 v)
        {
            if (_rig != null) _rig.Stick = v;   // the rig sends it; see ViewerInput.Stick
            if (_stickKnob != null) _stickKnob.anchoredPosition = v * 90f;
        }

        void BuildDock()
        {
            _dock = Panel(_safeRoot, "Dock", new Color(0f, 0f, 0f, 0.34f));
            var rt = _dock.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(0f, 176f);
            rt.anchoredPosition = Vector2.zero;

            var n = Dock.Length;
            for (int i = 0; i < n; i++)
            {
                var (sheet, label, glyph) = Dock[i];
                var shown = sheet == Sheet.Conversations && _badge > 0 ? $"{glyph}\n{label} ({_badge})" : $"{glyph}\n{label}";
                var b = Button(_dock.transform, shown, () => Toggle(sheet), Dim, Theme.Small);
                var br = b.GetComponent<RectTransform>();
                br.anchorMin = new Vector2((float)i / n, 0f);
                br.anchorMax = new Vector2((float)(i + 1) / n, 1f);
                br.offsetMin = new Vector2(6f, 14f);
                br.offsetMax = new Vector2(-6f, -14f);
            }
        }

        void BuildSheet()
        {
            var go = Panel(_safeRoot, "Sheet", SheetTint);
            _sheet = go.GetComponent<RectTransform>();
            _sheet.anchorMin = new Vector2(0f, 0f);
            _sheet.anchorMax = new Vector2(1f, 1f);
            _sheet.offsetMin = new Vector2(0f, 176f);
            _sheet.offsetMax = new Vector2(0f, -132f);

            _title = Label(_sheet, "title", "", Theme.Title, Ink, TextAnchor.MiddleLeft);
            var tr = _title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(-56f, 96f);
            tr.anchoredPosition = new Vector2(0f, -8f);

            var close = TextButton(_sheet, "\u2715", () => Toggle(Sheet.None), Dim);
            var cr = close.GetComponent<RectTransform>();
            cr.anchorMin = new Vector2(1f, 1f);
            cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.sizeDelta = new Vector2(96f, 96f);
            cr.anchoredPosition = new Vector2(-8f, -8f);

            var body = new GameObject("body", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D));
            body.transform.SetParent(_sheet, false);
            var bodyRt = body.GetComponent<RectTransform>();
            bodyRt.anchorMin = new Vector2(0f, 0f);
            bodyRt.anchorMax = new Vector2(1f, 1f);
            bodyRt.offsetMin = new Vector2(24f, 24f);
            bodyRt.offsetMax = new Vector2(-24f, -108f);

            var content = new GameObject("content", typeof(RectTransform), typeof(VerticalLayoutGroup),
                                         typeof(ContentSizeFitter));
            content.transform.SetParent(body.transform, false);
            var c = content.GetComponent<RectTransform>();
            _sheetBody = c;
            c.anchorMin = new Vector2(0f, 1f);
            c.anchorMax = new Vector2(1f, 1f);
            c.pivot = new Vector2(0.5f, 1f);
            c.sizeDelta = Vector2.zero;
            var v = content.GetComponent<VerticalLayoutGroup>();
            v.spacing = 12f;
            v.padding = new RectOffset(0, 0, 0, 24);
            v.childForceExpandHeight = false;
            v.childControlHeight = true;
            v.childControlWidth = true;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = body.GetComponent<ScrollRect>();
            scroll.viewport = bodyRt;
            scroll.content = c;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.scrollSensitivity = 40f;

            go.SetActive(false);
        }

        // ---- opening and closing ----------------------------------------------------------------
        public void Toggle(Sheet sheet)
        {
            if (Open == sheet) { Close(); return; }
            if (sheet != Sheet.Splat) SplatScreen.HideOverlay();
            Open = sheet;
            if (sheet == Sheet.Conversations) _badge = 0;
            if (sheet == Sheet.None) { Close(); return; }
            _sheet.gameObject.SetActive(true);
            _dock.SetActive(false);
            SetControlsVisible(false);
            _stickFinger = -1;                       // a sheet opening cancels any stick drag
            _title.text = sheet.ToString();
            Refresh(true);
        }

        public void Close()
        {
            Open = Sheet.None;
            SplatScreen.HideOverlay();
            _sheet.gameObject.SetActive(false);
            _dock.SetActive(true);
            SetControlsVisible(true);
            SetStick(Vector2.zero);
            Clear();
        }

        void Clear()
        {
            for (int i = _sheetBody.childCount - 1; i >= 0; i--) Destroy(_sheetBody.GetChild(i).gameObject);
        }

        void Update()
        {
            ApplySafeArea();
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                if (Open != Sheet.None) Close();
                else if (_home == null) { _homeDismissed = false; BuildHome(); }
            }
            UpdateStick();
            LookDrag();
            KeepAboveKeyboard();
            if (Session == null) return;
            var p = Session.Position;
            _where.text = $"{Session.RegionName}\n{p.X:0}, {p.Y:0}, {p.Z:0}";
            FollowCamera();
            if (Time.time >= _nextRefresh)
            {
                _nextRefresh = Time.time + 2f;
                _status.text = $"{Session.Avatars().Count()} here";
                if (Open != Sheet.None) Refresh(false);
            }
        }

        // Looking around: drag anywhere on the world and the camera orbits the avatar. This is the
        // one gesture a phone user tries first, so it works without a tutorial.
        public float OrbitYaw = 180f;
        public float OrbitPitch = 18f;
        public float OrbitDistance = 3.4f;
        Vector2 _lastTouch;
        bool _looking;
        int _lookFinger = -1;

        void LookDrag()
        {
            if (Open != Sheet.None || _home != null) { _looking = false; _lookFinger = -1; return; }
            if (SplatViewer.Input.ViewerInput.Typing) { _looking = false; _lookFinger = -1; return; }

            var es = UnityEngine.EventSystems.EventSystem.current;
            if (UnityEngine.Input.touchCount > 0)
            {
                // Track an independent look finger so left-thumb movement and right-thumb orbit work together.
                Touch active = default;
                bool found = false;
                for (int i = 0; i < UnityEngine.Input.touchCount; i++)
                {
                    var t = UnityEngine.Input.GetTouch(i);
                    if (t.fingerId == _stickFinger) continue;
                    if (_lookFinger >= 0 && t.fingerId == _lookFinger)
                    {
                        active = t;
                        found = true;
                        break;
                    }
                    if (_lookFinger < 0 && t.phase == TouchPhase.Began && (es == null || !es.IsPointerOverGameObject(t.fingerId)))
                    {
                        _lookFinger = t.fingerId;
                        _lastTouch = t.position;
                        _looking = true;
                        return;
                    }
                }
                if (!found || active.phase == TouchPhase.Ended || active.phase == TouchPhase.Canceled)
                {
                    _looking = false;
                    _lookFinger = -1;
                    return;
                }
                var d = active.position - _lastTouch;
                _lastTouch = active.position;
                OrbitYaw += d.x * 0.28f;
                OrbitPitch = Mathf.Clamp(OrbitPitch - d.y * 0.22f, -12f, 62f);
                return;
            }

            _lookFinger = -1;
            if (!UnityEngine.Input.GetMouseButton(0)) { _looking = false; return; }
            if (es != null && es.IsPointerOverGameObject()) return;
            var pos = (Vector2)UnityEngine.Input.mousePosition;
            if (!_looking) { _looking = true; _lastTouch = pos; return; }
            var md = pos - _lastTouch;
            _lastTouch = pos;
            OrbitYaw += md.x * 0.28f;
            OrbitPitch = Mathf.Clamp(OrbitPitch - md.y * 0.22f, -12f, 62f);
        }

        // Third person: the camera keeps its distance and angle, pulling in when a wall or terrain is in the way.
        void FollowCamera()
        {
            if (FollowTarget == null) return;
            var me = Session.Position;
            var feet = new Vector3(-me.X, me.Z, -me.Y);
            var yaw = OrbitYaw * Mathf.Deg2Rad;
            var pitch = OrbitPitch * Mathf.Deg2Rad;
            var back = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
            var focus = feet + Vector3.up * 1.35f;
            var dist = OrbitDistance;
            if (Physics.SphereCast(focus, 0.25f, back.normalized, out var hit, OrbitDistance, ~0, QueryTriggerInteraction.Ignore))
                dist = Mathf.Clamp(hit.distance - 0.15f, 0.6f, OrbitDistance);
            var want = focus + back * dist;
            FollowTarget.position = Vector3.Lerp(FollowTarget.position, want, 8f * Time.deltaTime);
            FollowTarget.rotation = Quaternion.LookRotation((feet + Vector3.up * 1.25f) - FollowTarget.position, Vector3.up);
        }

        // The home screen follows the reference layout: one wide feature card that is the world
        // itself, then a row of narrower cards for what is new. Nothing floats over the world until
        // you ask for it, so the world is the picture.
        GameObject _home;
        bool _homeDismissed;

        void BuildHome()
        {
            if (_homeDismissed) return;
            SetControlsVisible(false);
            _home = Panel(_safeRoot, "Home", new Color(0f, 0f, 0f, 0f));
            var rt = _home.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.offsetMin = new Vector2(0f, 176f);
            rt.offsetMax = new Vector2(0f, -96f);
            _home.transform.SetAsFirstSibling();

            // A scrim that is almost nothing: the world shows through, the cards sit on it.
            var dim = Panel(_home.transform, "dim", new Color(0f, 0f, 0f, 0.22f));
            var dr = dim.GetComponent<RectTransform>();
            dr.anchorMin = Vector2.zero; dr.anchorMax = Vector2.one;
            dr.offsetMin = dr.offsetMax = Vector2.zero;

            // The feature card: the play button that drops you into the world.
            var play = Panel(_home.transform, "play", Theme.Card);
            var pr = play.GetComponent<RectTransform>();
            pr.anchorMin = new Vector2(0.5f, 1f);
            pr.anchorMax = new Vector2(0.5f, 1f);
            pr.pivot = new Vector2(0.5f, 1f);
            pr.anchoredPosition = new Vector2(0f, -Theme.Gutter);
            pr.sizeDelta = new Vector2(1000f, 560f);

            // The picture: your own avatar, drawn by its own camera, filling the card. This is the
            // first thing the app answers - what do I look like in here - and it is the same body the
            // world draws, so it is what everyone else sees too.
            _preview = GetComponent<AvatarPreview>();
            if (_preview == null) _preview = gameObject.AddComponent<AvatarPreview>();
            _preview.Viewer = Viewer;
            var self = Session != null ? Session.AgentId : UUID.Zero;
            _preview.Target = Bodies != null && self != UUID.Zero ? Bodies.RootOf(self) : null;
            if (_preview.Target != null) _preview.Lend();
            _preview.Attach(play.transform);
            _preview.Show(true);

            var head = Label(play.transform, "head", Session?.AgentName ?? "You", Theme.Title, Theme.Primary, TextAnchor.UpperLeft);
            head.fontStyle = FontStyle.Bold;
            var hr = head.rectTransform;
            hr.anchorMin = new Vector2(0f, 1f); hr.anchorMax = new Vector2(1f, 1f);
            hr.pivot = new Vector2(0.5f, 1f);
            hr.offsetMin = new Vector2(30f, -86f);
            hr.offsetMax = new Vector2(-30f, -26f);

            var sub = Label(play.transform, "sub", Session?.RegionName ?? "Second Life", Theme.Small, Theme.Secondary, TextAnchor.UpperLeft);
            var sr = sub.rectTransform;
            sr.anchorMin = new Vector2(0f, 1f); sr.anchorMax = new Vector2(1f, 1f);
            sr.pivot = new Vector2(0.5f, 1f);
            sr.offsetMin = new Vector2(30f, -128f);
            sr.offsetMax = new Vector2(-30f, -88f);

            // Under the name, the state the grid knows you by. Second Life has presence and it is not
            // decoration: it is what your friends' lists show, so the home screen offers it directly
            // rather than hiding it in a menu.
            var state = Panel(play.transform, "state", Theme.Fill);
            var stt = state.GetComponent<RectTransform>();
            stt.anchorMin = new Vector2(0f, 1f); stt.anchorMax = new Vector2(0f, 1f);
            stt.pivot = new Vector2(0f, 1f);
            stt.anchoredPosition = new Vector2(30f, -140f);
            stt.sizeDelta = new Vector2(230f, 60f);
            _presenceLabel = Label(state.transform, "t", PresenceWord(), Theme.Tiny, Theme.Primary, TextAnchor.MiddleCenter);
            var prl = _presenceLabel.rectTransform;
            prl.anchorMin = Vector2.zero; prl.anchorMax = Vector2.one;
            prl.offsetMin = prl.offsetMax = Vector2.zero;
            var presenceButton = state.AddComponent<Button>();
            presenceButton.targetGraphic = state.GetComponent<Image>();
            presenceButton.onClick.AddListener(CyclePresence);

            // The caption band across the bottom, in the brand's pink: the one filled control on the
            // screen, so there is no doubt where to press.
            var enter = Panel(play.transform, "enter", Theme.AccentFill);
            var er = enter.GetComponent<RectTransform>();
            er.anchorMin = new Vector2(0f, 0f); er.anchorMax = new Vector2(1f, 0f);
            er.pivot = new Vector2(0.5f, 0f);
            er.offsetMin = new Vector2(18f, 18f);
            er.offsetMax = new Vector2(-18f, 96f);
            var el = Label(enter.transform, "t", "Enter " + (Session?.RegionName ?? "the world"), Theme.Body, new Color(0.11f, 0.11f, 0.12f, 1f), TextAnchor.MiddleCenter);
            el.fontStyle = FontStyle.Bold;
            var elr = el.rectTransform;
            elr.anchorMin = Vector2.zero; elr.anchorMax = Vector2.one;
            elr.offsetMin = elr.offsetMax = Vector2.zero;

            var enterButton = play.AddComponent<Button>();
            enterButton.targetGraphic = play.GetComponent<Image>();
            enterButton.onClick.AddListener(DismissHome);

            // The strip of cards underneath, in the reference's proportions: wide, narrow, wide.
            var strip = Panel(_home.transform, "strip", new Color(0f, 0f, 0f, 0f));
            _strip = strip;
            _stripOffset = _stripTarget = 0f;
            var st = strip.GetComponent<RectTransform>();
            st.anchorMin = new Vector2(0.5f, 0f);
            st.anchorMax = new Vector2(0.5f, 0f);
            st.pivot = new Vector2(0.5f, 0f);
            st.anchoredPosition = new Vector2(0f, Theme.Gutter + 8f);
            st.sizeDelta = new Vector2(1000f, 320f);
            var hl = strip.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = Theme.Gap;
            hl.childForceExpandWidth = true;
            hl.childForceExpandHeight = true;
            hl.childControlWidth = true;
            hl.childControlHeight = true;

            // The cards count what the grid actually reports: who is in the region with you, how many
            // landmarks you have, and what is unread. A card with nothing to say says so.
            Card(strip.transform, "PEOPLE", PeopleCaption(), 1.4f, Sheet.People);
            Card(strip.transform, "PLACES", LandmarkCaption(), 1f, Sheet.Places);
            Card(strip.transform, "CHAT", Center != null && Center.UnreadCount > 0 ? $"{Center.UnreadCount} new" : "Messages", 1.4f, Sheet.Conversations);
            Card(strip.transform, "SPLAT", "HUD & Coins", 1.2f, Sheet.Splat);
        }

        // One card: a tag ribbon on its corner, a picture area, a caption band. Tapping it opens the
        // sheet it stands for, and the home screen goes away so the world is unobstructed.
        void Card(Transform parent, string tag, string caption, float weight, Sheet sheet)
        {
            var card = Panel(parent, tag, Theme.Card);
            card.AddComponent<LayoutElement>().flexibleWidth = weight;

            // The picture area, above the caption band: a tint that says what the card is about, so a
            // card is never an empty grey box. Blush for the people you are with, lilac for the places,
            // neither for the chat, which has its own badge.
            var art = Panel(card.transform, "art", ArtFor(tag));
            var ar = art.GetComponent<RectTransform>();
            ar.anchorMin = new Vector2(0f, 0f); ar.anchorMax = new Vector2(1f, 1f);
            ar.offsetMin = new Vector2(0f, 74f);
            ar.offsetMax = new Vector2(0f, -70f);
            var glyph = Label(art.transform, "g", GlyphFor(tag), 74, new Color(1f, 1f, 1f, 0.30f), TextAnchor.MiddleCenter);
            var gr2 = glyph.rectTransform;
            gr2.anchorMin = Vector2.zero; gr2.anchorMax = Vector2.one;
            gr2.offsetMin = gr2.offsetMax = Vector2.zero;

            var ribbon = Panel(card.transform, "ribbon", Theme.Band);
            var rr = ribbon.GetComponent<RectTransform>();
            rr.anchorMin = new Vector2(0f, 1f); rr.anchorMax = new Vector2(0f, 1f);
            rr.pivot = new Vector2(0f, 1f);
            rr.anchoredPosition = new Vector2(14f, -14f);
            rr.sizeDelta = new Vector2(210f, 46f);
            var rl = Label(ribbon.transform, "t", tag, Theme.Ribbon, Theme.Blush, TextAnchor.MiddleCenter);
            var rlr = rl.rectTransform;
            rlr.anchorMin = Vector2.zero; rlr.anchorMax = Vector2.one;
            rlr.offsetMin = rlr.offsetMax = Vector2.zero;
            rl.fontStyle = FontStyle.Bold;

            var band = Panel(card.transform, "band", Theme.Band);
            var br = band.GetComponent<RectTransform>();
            br.anchorMin = new Vector2(0f, 0f); br.anchorMax = new Vector2(1f, 0f);
            br.pivot = new Vector2(0.5f, 0f);
            br.anchoredPosition = Vector2.zero;
            br.sizeDelta = new Vector2(0f, 74f);
            var cl = Label(band.transform, "c", caption, Theme.Small, Theme.Primary, TextAnchor.MiddleLeft);
            var clr = cl.rectTransform;
            clr.anchorMin = Vector2.zero; clr.anchorMax = Vector2.one;
            clr.offsetMin = new Vector2(18f, 0f);
            clr.offsetMax = new Vector2(-18f, 0f);

            // The picture area answers a thumb the way a shelf of cards does: drag it to bring the
            // card you want to the middle, tap it to open. Nothing is hidden - every card is on the
            // screen - the drag only lets the row slide a little so the gesture feels like something.
            var drag = art.AddComponent<SplatViewer.UI.CardDrag>();
            drag.OnTap = () => { DismissHome(); Toggle(sheet); };
            drag.Moved = dx => _stripTarget += dx;

            var b = card.AddComponent<Button>();
            b.targetGraphic = card.GetComponent<Image>();
            b.onClick.AddListener(() => { DismissHome(); Toggle(sheet); });
        }

        // How many places are remembered on this device: the landmarks sheet is a list of regions you
        // have been to, so the card counts them the same way.
        // Who is here, and how many of your friends are online: the two numbers a Second Life resident
        // actually looks at. Both come from the grid's own lists, never from a guess.
        string PeopleCaption()
        {
            if (Session == null) return "Who is around";
            var here = Session.Avatars().Count();
            var online = Session.Friends().Count(f => f.online);
            if (online > 0) return $"{here} here \u00b7 {online} online";
            return here == 1 ? "1 here" : $"{here} here";
        }

        string LandmarkCaption()
        {
            if (Session == null) return "Landmarks";
            var n = Session.Landmarks().Count();
            if (n > 0) return n == 1 ? "1 landmark" : $"{n} landmarks";
            var been = Session.Visited().Count();
            return been > 0 ? (been == 1 ? "1 place visited" : $"{been} places visited") : "Landmarks";
        }

        // A card's picture area: the brand's two colours, at the strength a card can carry.
        static Color ArtFor(string tag)
        {
            switch (tag)
            {
                case "PEOPLE": return new Color(Theme.Blush.r, Theme.Blush.g, Theme.Blush.b, 0.22f);
                case "PLACES": return new Color(Theme.Lilac.r, Theme.Lilac.g, Theme.Lilac.b, 0.22f);
                default:       return new Color(1f, 1f, 1f, 0.07f);
            }
        }

        static string GlyphFor(string tag)
        {
            switch (tag)
            {
                case "PEOPLE": return "\u263A";
                case "PLACES": return "\u25C8";
                default:       return "\u2709";
            }
        }

        // The phone keyboard covers the bottom of the screen; the chat bar rides above it so you can
        // see what you type while you type it.
        float _keyboard;

        void KeepAboveKeyboard()
        {
            if (_chatBar == null) return;
            var kb = UnityEngine.TouchScreenKeyboard.visible ? UnityEngine.TouchScreenKeyboard.area.height : 0f;
            if (Mathf.Abs(kb - _keyboard) < 1f) return;
            _keyboard = kb;
            var rt = _chatBar.GetComponent<RectTransform>();
            var scale = _canvas != null && _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            rt.anchoredPosition = new Vector2(0f, 186f + _keyboard / scale);
            if (_stickBase != null) _stickHome = new Vector2(230f, 400f + _keyboard / scale);
        }

        // ---- presence ---------------------------------------------------------------------------
        // The three states Second Life itself has: online, away, busy. Cycling them writes straight to
        // the grid, so a friend's list changes the moment you tap.
        Text _presenceLabel;

        string PresenceWord()
        {
            if (Session == null) return "Offline";
            if (Session.Busy) return "\u25CF Busy";
            if (Session.Away) return "\u25CB Away";
            return "\u25CF Online";
        }

        void CyclePresence()
        {
            if (Session == null) return;
            // online -> away -> busy -> online
            if (!Session.Away && !Session.Busy) Session.SetPresence(true, false);
            else if (Session.Away) Session.SetPresence(false, true);
            else Session.SetPresence(false, false);
            if (_presenceLabel != null) _presenceLabel.text = PresenceWord();
            if (_status != null) _status.text = "Presence: " + PresenceWord();
        }

        void DismissHome()
        {
            _homeDismissed = true;
            // The preview camera goes quiet and the avatar goes back on the layer the world draws it on,
            // so the body is still there when the home screen comes back.
            if (_preview != null) { _preview.Show(false); _preview.Return(); }
            if (_home) Destroy(_home);
            _home = null;
            SetControlsVisible(true);
        }

        // The home screen is a card you can turn: drag across it and your avatar turns, which is the
        // whole point of a character card. A tap still means "go in", and so does the caption band.
        float _homeDrag;
        bool _homeTurned;

        void UpdateHome()
        {
            if (_home == null) return;

            // Your body can appear a moment after the screen does: catch it as soon as it is there.
            if (_preview != null && _preview.Target == null && Bodies != null && Session != null && Session.AgentId != UUID.Zero)
            {
                var root = Bodies.RootOf(Session.AgentId);
                if (root != null) { _preview.Target = root; _preview.Lend(); }
            }

            // The strip slides under the thumb and settles where it was let go.
            _stripTarget = Mathf.Clamp(_stripTarget, -60f, 60f);
            if (Mathf.Abs(_stripOffset - _stripTarget) > 0.5f)
            {
                _stripOffset = Mathf.Lerp(_stripOffset, _stripTarget, Time.deltaTime * 14f);
                if (_strip != null) _strip.GetComponent<RectTransform>().anchoredPosition = new Vector2(_stripOffset, Theme.Gutter + 8f);
            }
        }

        void LateUpdate()
        {
            UpdateHome();
        }

        // A sheet that is open refreshes in place; the list of rows is rebuilt only when it is stale.
        void Refresh(bool fresh)
        {
            if (!fresh) return;                  // live data sheets redraw on their own cadence
            Clear();
            switch (Open)
            {
                case Sheet.People: BuildPeople(); break;
                case Sheet.Places: BuildPlaces(); break;
                case Sheet.Inventory: BuildInventory(); break;
                case Sheet.Conversations: BuildConversations(); break;
                case Sheet.Search: BuildSearch(); break;
                case Sheet.Look: Studio?.Open(); Close(); break;
                case Sheet.Settings: BuildSettings(); break;
                case Sheet.Splat: BuildSplat(); break;
            }
        }

        void BuildSplat()
        {
            var nav = Row("Social Splat HUD", "Coins, wallet, shop, news & life HUD");
            TextButton(nav, "Back", () => SplatScreen.GoBackOverlay(), Dim, 24, 110f);
            TextButton(nav, "HUD", () => OpenSplatPage("/hud-screen"), Accent, 24, 110f);
            TextButton(nav, "Wallet", () => OpenSplatPage("/wallet"), Dim, 24, 130f);
            TextButton(nav, "Shop", () => OpenSplatPage("/shop"), Dim, 24, 110f);
            TextButton(nav, "News", () => OpenSplatPage("/news"), Dim, 24, 110f);
            OpenSplatPage("/hud-screen");
        }

        void OpenSplatPage(string path)
        {
            var baseUrl = SplatScreen.DefaultSite + (path.StartsWith("/") ? path : "/" + path);
            var url = baseUrl;
            if (Session != null && Session.AgentId != UUID.Zero)
            {
                var sep = baseUrl.Contains("?") ? "&" : "?";
                var name = System.Uri.EscapeDataString(Session.AgentName ?? "");
                url = $"{baseUrl}{sep}sl_uuid={Session.AgentId}&sl_avatar={name}";
            }
            // Position native Android WebView inside the safe area below the sheet header & nav bar.
            var sa = Screen.safeArea;
            var safeTop = Screen.height - (sa.y + sa.height);
            var top = Mathf.RoundToInt(safeTop + sa.height * 0.24f);
            var h = Mathf.Max(200f, Screen.height - top - sa.y);
            var rect = new Rect(sa.x, top, Mathf.Max(200f, sa.width), h);
            SplatScreen.ShowOverlay(url, rect);
        }

        // ---- the sheets -------------------------------------------------------------------------
        void BuildPeople()
        {
            foreach (var (id, name, pos) in Session.Avatars())
            {
                var row = Row($"{name}", $"{Session.RegionName}  Â·  {pos.X:0}, {pos.Y:0}, {pos.Z:0}");
                var go = id;
                TextButton(row, "Follow", () => { Session.Follow(go); Close(); }, Accent, 28, 220f);
            }
            if (Session.Avatars().Count() == 0) Row("Nobody else here", "The region is quiet.");
        }

        void BuildPlaces()
        {
            var pos = Session.Position;
            var nearby = Session.Avatars().Count();
            Row($"Map  ·  {Session.RegionName}", $"Position {pos.X:0}, {pos.Y:0}, {pos.Z:0}  ·  {nearby} nearby  ·  Water {Session.WaterHeight:0} m");
            var field = Input(_sheetBody, "Region / x / y / z", "");
            TextButton(_sheetBody, "Teleport", () =>
            {
                if (Session.TeleportTo(field.text)) Close();
            }, Accent, 30, 0f);

            Section("Landmarks");
            foreach (var (name, slurl) in Session.Landmarks())
            {
                var row = Row(name, slurl);
                TextButton(row, "Go", () => { Session.TeleportSlurl(slurl); Close(); }, Accent, 26, 180f);
            }
            Section("Where you have been");
            foreach (var region in Session.Visited()) Row(region, "");
        }

        void BuildInventory()
        {
            var filter = Input(_sheetBody, "Search your inventory", "");
            filter.onValueChanged.AddListener(_ => { Clear(); BuildInventory(filter.text); });
            BuildInventory("");
        }

        void BuildInventory(string filter)
        {
            int shown = 0;
            foreach (var (name, type, id, canWear) in Session.Inventory())
            {
                if (!string.IsNullOrEmpty(filter) &&
                    name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (shown++ >= 60) break;
                var row = Row(name, type.ToString());
                if (canWear) TextButton(row, "Wear", () => Session.Wear(id), Accent, 26, 160f);
                else TextButton(row, "Open", () => Session.OpenItem(id), Dim, 26, 160f);
            }
            if (shown == 0) Row("Nothing here", "Your inventory is still loading, or nothing matches.");
        }

        UUID _openThread = UUID.Zero;

        void BuildConversations()
        {
            if (_openThread != UUID.Zero) { BuildThread(_openThread); return; }

            var unread = Session.Threads.Count(t => t.Unread > 0);
            Section(unread > 0 ? $"Conversations  ·  {unread} unread" : "Conversations");
            var threads = Session.Threads
                .Where(t => !Session.IsMuted(t.Id))
                .OrderByDescending(t => t.Last).ToList();
            foreach (var t in threads)
            {
                var id = t.Id;
                var last = t.Messages.Count > 0 ? t.Messages[^1].text : "";
                var row = Row(t.Unread > 0 ? $"{t.Title}  ({t.Unread})" : t.Title,
                              t.Group ? "Group  ·  " + last : last);
                TextButton(row, "Open", () => { _openThread = id; Session.MarkRead(id); Refresh(true); }, Accent, 26, 150f);
            }
            if (threads.Count == 0) Row("No conversations yet", "Your IMs and group chats land here.");

            Section("Friends");
            int friends = 0;
            foreach (var (fid, name, online) in Session.Friends())
            {
                friends++;
                var row = Row(name, online ? "Online" : "Offline");
                var target = fid;
                TextButton(row, "IM", () => { Session.GetThread(target, name); _openThread = target; Refresh(true); }, Accent, 26, 130f);
                if (online) TextButton(row, "Go", () => { Session.Follow(target); Close(); }, Dim, 26, 130f);
            }
            if (friends == 0) Row("No friends yet", "Find people in Search and add them.");

            Section("Nearby chat");
            foreach (var line in Session.ChatLog) Row(line, "");
            var say = Input(_sheetBody, "Say something", "");
            TextButton(_sheetBody, "Send", () => { Session.Say(say.text); say.text = ""; }, Accent, 30, 0f);

            Section("Notices");
            foreach (var n in Notices) Row(n, "");
            if (Notices.Count == 0) Row("No notices", "");
        }

        // One conversation: its messages as bubbles, and a box to reply in.
        void BuildThread(UUID id)
        {
            var thread = Session.ThreadFor(id);
            var title = thread?.Title ?? "Conversation";
            TextButton(_sheetBody, "\u2190 All conversations", () => { _openThread = UUID.Zero; Refresh(true); }, Dim, 26, 0f);
            Section(title);

            if (thread != null)
                foreach (var (mine, text, at) in thread.Messages.TakeLast(60))
                    Bubble(mine, text, at);

            if (Center != null && Center.IsTyping(id))
                Row($"{title} is typing\u2026", "");

            var reply = Input(_sheetBody, "Message", "");
            TextButton(_sheetBody, "Send", () =>
            {
                Session.SendIM(id, reply.text);
                reply.text = "";
                Center?.ClearTyping(id);
                Refresh(true);
            }, Accent, 30, 0f);

            var muted = Session.IsMuted(id);
            TextButton(_sheetBody, muted ? "Unmute" : "Mute", () =>
            {
                Session.SetMuted(id, !muted);
                Refresh(true);
            }, Dim, 26, 0f);
        }

        // A message bubble: mine on the right, theirs on the left.
        void Bubble(bool mine, string text, DateTime at)
        {
            var row = new GameObject("bubble", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(_sheetBody, false);
            var h = row.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(8, 8, 2, 2);
            h.childAlignment = mine ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            h.childForceExpandWidth = false;

            var bubble = new GameObject("text", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            bubble.transform.SetParent(row.transform, false);
            bubble.GetComponent<Image>().color = mine ? new Color(Accent.r, Accent.g, Accent.b, 0.85f)
                                                      : new Color(1f, 1f, 1f, 0.10f);
            var v = bubble.GetComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(18, 18, 10, 10);
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = false;
            var le = bubble.AddComponent<LayoutElement>();
            le.preferredWidth = 720f;

            var body = Label(bubble.transform, "body", text, Theme.Body, Ink, TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            var time = Label(bubble.transform, "at", at.ToLocalTime().ToString("HH:mm"), Theme.Tiny, Theme.Tertiary, TextAnchor.UpperRight);
            time.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
        }

        void BuildSearch()
        {
            var field = Input(_sheetBody, "Residents, places, events", "");
            TextButton(_sheetBody, "Search", () => { Clear(); BuildSearch(field.text); }, Accent, 30, 0f);
            Section("Try");
            Row("Search residents", "Everyone on the grid, by name.");
            Row("Search places", "Regions and parcels, by keyword.");
        }

        void BuildSearch(string term)
        {
            if (string.IsNullOrWhiteSpace(term)) { BuildSearch(); return; }
            Section($"Results for \"{term}\"");
            foreach (var (name, detail, slurl) in Session.Search(term))
            {
                var row = Row(name, detail);
                if (!string.IsNullOrEmpty(slurl))
                {
                    var url = slurl;
                    TextButton(row, "Go", () => { Session.TeleportSlurl(url); Close(); }, Accent, 26, 160f);
                }
            }
        }

        void BuildLook()
        {
            Section("Your avatar");
            Row(Session.AgentName ?? "You", Session.RegionName);
            TextButton(_sheetBody, "Open the studio", () => Studio?.Open(), Accent, 32, 0f);
            TextButton(_sheetBody, "Rebake my textures", () => Session.Rebake(), Dim, 28, 0f);

            Section("Shape");
            foreach (var (label, id, current) in Session.ShapeSliders())
            {
                var v = Slider(_sheetBody, label, current, x => Session.SetShape(id, x));
                if (v == null) break;
            }

            Section("Gestures");
            foreach (var (name, id) in Session.Gestures())
            {
                var g = id;
                var row = Row(name, "");
                TextButton(row, "Play", () => Session.PlayGesture(g), Accent, 26, 160f);
            }
        }

        void BuildSettings()
        {
            Section("Look");
            var look = Row("Viewer style", Preset != null ? Preset.Current.ToString().Replace("One", "1").Replace("Two", "2") : "Preset 1");
            TextButton(look, "Preset 1", () => { Preset?.Set(SplatViewer.World.Preset.One); Refresh(true); }, Accent, 26, 180f);
            TextButton(look, "Preset 2", () => { Preset?.Set(SplatViewer.World.Preset.Two); Refresh(true); }, Dim, 26, 180f);

            Section("Graphics");
            Row("Quality", Lighting != null ? Lighting.Level.ToString() : "Medium");
            TextButton(_sheetBody, "Low", () => Lighting?.SetQuality(SplatViewer.World.Quality.Low), Dim, 28, 0f);
            TextButton(_sheetBody, "Medium", () => Lighting?.SetQuality(SplatViewer.World.Quality.Medium), Accent, 28, 0f);
            TextButton(_sheetBody, "High", () => Lighting?.SetQuality(SplatViewer.World.Quality.High), Dim, 28, 0f);
            Toggle("High quality textures", Session.HighQualityTextures, on => Session.HighQualityTextures = on);

            Section("Controls");
            var mode = _rig != null ? _rig.Layout.Mode : SplatViewer.Input.ControlMode.Hybrid;
            var modeRow = Row("Movement mode", mode.ToString());
            TextButton(modeRow, "Hybrid", () => SetControlMode(SplatViewer.Input.ControlMode.Hybrid),
                mode == SplatViewer.Input.ControlMode.Hybrid ? Accent : Dim, 24, 150f);
            TextButton(modeRow, "Stick", () => SetControlMode(SplatViewer.Input.ControlMode.Thumbstick),
                mode == SplatViewer.Input.ControlMode.Thumbstick ? Accent : Dim, 24, 140f);
            TextButton(modeRow, "Tap", () => SetControlMode(SplatViewer.Input.ControlMode.ClickToMove),
                mode == SplatViewer.Input.ControlMode.ClickToMove ? Accent : Dim, 24, 120f);
            if (_rig != null)
            {
                Toggle("Left-handed stick", _rig.Layout.FlipThumbstick, on =>
                {
                    _rig.Layout.FlipThumbstick = on;
                    _rig.Layout.Save();
                    ApplyControlLayout();
                });
                Slider(_sheetBody, "Stick size", Mathf.InverseLerp(120f, 280f, _rig.Layout.StickSize), v =>
                {
                    _rig.Layout.StickSize = Mathf.Lerp(120f, 280f, v);
                    _rig.Layout.Save();
                    ApplyControlLayout();
                });
            }
            Toggle("Fly", _rig != null ? _rig.Flying : _fly, on =>
            {
                _fly = on;
                if (_rig != null) _rig.Flying = on;
                Session.Fly(on);
            });
            TextButton(_sheetBody, "Stand up / stop animating", () => Session.StopAnimating(), Dim, 28, 0f);

            Section("Performance & Audio");
            var fps = PlayerPrefs.GetInt("splat.fps", 60);
            var fpsRow = Row("Frame rate", fps == 30 ? "30 fps (battery saver)" : "60 fps (smooth)");
            TextButton(fpsRow, "30", () => { PlayerPrefs.SetInt("splat.fps", 30); Application.targetFrameRate = 30; Refresh(true); }, fps == 30 ? Accent : Dim, 24, 100f);
            TextButton(fpsRow, "60", () => { PlayerPrefs.SetInt("splat.fps", 60); Application.targetFrameRate = 60; Refresh(true); }, fps != 30 ? Accent : Dim, 24, 100f);
            Toggle("Data saver (256 px textures)", SplatViewer.World.TextureProxy.DataSaver, on =>
            {
                SplatViewer.World.TextureProxy.DataSaver = on;
            });
            Toggle("Mute in-world audio", SplatViewer.World.WorldAudio.Muted, on =>
            {
                SplatViewer.World.WorldAudio.Muted = on;
            });
            if (!string.IsNullOrEmpty(Session.ParcelMusicUrl))
                Row("Parcel music", Session.ParcelMusicUrl);
            if (!string.IsNullOrEmpty(MusicPlayer.Link))
            {
                var musicRow = Row("Music player", "");
                TextButton(musicRow, "Play", () => MusicPlayer.Play(), Accent, 24, 120f);
                TextButton(musicRow, "Stop", () => MusicPlayer.Stop(), Dim, 24, 120f);
            }

            Section("Account");
            Row(Session.AgentName ?? "Not signed in", Session.Gateway);
            TextButton(_sheetBody, "Sign out / Reconnect", () =>
            {
                SplatScreen.HideOverlay();
                MusicPlayer.Stop();
                Session.Shutdown();
                UnityEngine.SceneManagement.SceneManager.LoadScene(0);
            }, Dim, 28, 0f);

            Section("About");
            Row("Social Splat Mobile", "A mobile client for Second Life.");
            Row("Not provided or supported by Linden Lab", "");
        }

        // ---- small builders ---------------------------------------------------------------------
        void OnChat(string line) { /* the conversation sheet reads Session.ChatLog */ }

        // An IM lights the dock badge; the banner does the telling.
        void OnImArrived(IlSession.Thread t)
        {
            if (Open != Sheet.Conversations) _badge = Center != null ? Center.UnreadCount : _badge + 1;
            RefreshDock();
        }

        // Tapping a name in the world opens that person: message, follow, mute.
        public void OpenPerson(UUID id)
        {
            SplatScreen.HideOverlay();
            _person = id;
            Open = Sheet.People;
            _sheet.gameObject.SetActive(true);
            _dock.SetActive(false);
            SetControlsVisible(false);
            _stickFinger = -1;                       // a sheet opening cancels any stick drag
            _title.text = Session.NameOf(id);
            Refresh(true);
        }

        UUID _person = UUID.Zero;

        void BuildPerson(UUID id)
        {
            TextButton(_sheetBody, "\u2190 Everyone", () => { _person = UUID.Zero; Refresh(true); }, Dim, Theme.Small, 0f);
            var state = Session.AvatarState(id);
            Section(state?.name ?? Session.NameOf(id));
            if (state.HasValue) Row("Position", $"{Session.RegionName}  \u00b7  {state.Value.pos.X:0}, {state.Value.pos.Y:0}");
            TextButton(_sheetBody, "Message", () =>
            {
                Session.GetThread(id, Session.NameOf(id));
                _openThread = id;
                Open = Sheet.Conversations;
                _person = UUID.Zero;
                Refresh(true);
            }, Accent, Theme.Title, 0f);
            TextButton(_sheetBody, "Follow", () => { Session.Follow(id); Close(); }, Dim, Theme.Title, 0f);
            TextButton(_sheetBody, Session.IsMuted(id) ? "Unmute" : "Mute", () => { Session.SetMuted(id, !Session.IsMuted(id)); Refresh(true); }, Dim, Theme.Title, 0f);
        }

        // The dock labels are rebuilt when the unread count changes.
        void RefreshDock()
        {
            if (_dock == null) return;
            var n = Dock.Length;
            for (int i = 0; i < n; i++)
            {
                var (sheet, label, glyph) = Dock[i];
                var child = _dock.transform.GetChild(i);
                if (child == null) continue;
                var t = child.GetComponentInChildren<Text>();
                if (t == null) continue;
                t.text = sheet == Sheet.Conversations && _badge > 0 ? $"{glyph}\n{label} ({_badge})" : $"{glyph}\n{label}";
            }
        }
        void OnAlert(string line) { Notices.Insert(0, line); if (Notices.Count > 50) Notices.RemoveAt(50); }
        void OnTeleport(string line) { _status.text = line; }

        GameObject Panel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;
            return go;
        }

        Text Label(Transform parent, string name, string text, int size, Color color, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = Face;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }

        Button Button(Transform parent, string text, Action onClick, Color color, int size)
        {
            var go = new GameObject("button", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = Theme.Fill;
            var t = Label(go.transform, "label", text, size, color, TextAnchor.MiddleCenter);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(12f, 8f);
            tr.offsetMax = new Vector2(-12f, -8f);
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
            return go.GetComponent<Button>();
        }

        Button TextButton(Transform parent, string text, Action onClick, Color color, int size = 28, float width = 0f)
        {
            var b = Button(parent, text, onClick, color, size);
            var rt = b.GetComponent<RectTransform>();
            if (parent == _sheetBody || parent == _sheet)
            {
                var le = b.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 96f;
                if (width > 0f) le.preferredWidth = width;
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
            }
            return b;
        }

        // A row: two lines of text, and a place on the right for an action button.
        RectTransform Row(string title, string detail)
        {
            var go = new GameObject("row", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(_sheetBody, false);
            go.GetComponent<Image>().color = Theme.Fill;
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(20, 12, 12, 12);
            h.spacing = 12f;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = true;
            h.childAlignment = TextAnchor.MiddleLeft;
            go.AddComponent<LayoutElement>().preferredHeight = 104f;

            var col = new GameObject("text", typeof(RectTransform), typeof(VerticalLayoutGroup));
            col.transform.SetParent(go.transform, false);
            var v = col.GetComponent<VerticalLayoutGroup>();
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandHeight = false;
            v.spacing = 2f;

            var t1 = Label(col.transform, "title", title, Theme.Body, Ink, TextAnchor.MiddleLeft);
            t1.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
            var t2 = Label(col.transform, "detail", detail, Theme.Small, Dim, TextAnchor.MiddleLeft);
            t2.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            return go.GetComponent<RectTransform>();
        }

        void Section(string title)
        {
            var t = Label(_sheetBody, "section", title.ToUpperInvariant(), Theme.Tiny, Theme.Tertiary, TextAnchor.MiddleLeft);
            t.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
        }

        InputField Input(Transform parent, string placeholder, string value)
        {
            var go = new GameObject("input", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
            go.AddComponent<LayoutElement>().preferredHeight = 108f;

            var text = Label(go.transform, "text", value, Theme.Body, Ink, TextAnchor.MiddleLeft);
            var tr = text.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(18f, 6f);
            tr.offsetMax = new Vector2(-18f, -6f);

            var hint = Label(go.transform, "hint", placeholder, Theme.Body, Theme.Tertiary, TextAnchor.MiddleLeft);
            var hr = hint.rectTransform;
            hr.anchorMin = Vector2.zero;
            hr.anchorMax = Vector2.one;
            hr.offsetMin = new Vector2(18f, 6f);
            hr.offsetMax = new Vector2(-18f, -6f);

            var field = go.GetComponent<InputField>();
            field.textComponent = text;
            field.placeholder = hint;
            field.targetGraphic = go.GetComponent<Image>();
            return PhoneInput.Prepare(field);
        }

        void Toggle(string label, bool on, Action<bool> changed)
        {
            var row = Row(label, on ? "On" : "Off");
            var b = Button(row, on ? "On" : "Off", null, on ? Accent : Dim, 26);
            var state = on;
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() =>
            {
                state = !state;
                changed(state);
                b.GetComponentInChildren<Text>().text = state ? "On" : "Off";
            });
            var le = b.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = 150f;
        }

        Slider Slider(Transform parent, string label, float value, Action<float> changed)
        {
            var go = new GameObject("slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 76f;

            var track = Panel(go.transform, "track", new Color(1f, 1f, 1f, 0.16f));
            track.GetComponent<Image>().raycastTarget = false;
            var tr = track.GetComponent<RectTransform>();
            tr.anchorMin = new Vector2(0f, 0.25f);
            tr.anchorMax = new Vector2(1f, 0.25f);
            tr.sizeDelta = new Vector2(0f, 12f);
            tr.anchoredPosition = Vector2.zero;

            var fillArea = new GameObject("fillArea", typeof(RectTransform));
            fillArea.transform.SetParent(track.transform, false);
            var far = fillArea.GetComponent<RectTransform>();
            far.anchorMin = Vector2.zero; far.anchorMax = Vector2.one;
            far.offsetMin = Vector2.zero; far.offsetMax = Vector2.zero;
            var fill = Panel(fillArea.transform, "fill", Accent);
            fill.GetComponent<Image>().raycastTarget = false;
            var fr = fill.GetComponent<RectTransform>();
            fr.anchorMin = Vector2.zero; fr.anchorMax = Vector2.one;
            fr.offsetMin = Vector2.zero; fr.offsetMax = Vector2.zero;

            var handleArea = new GameObject("handleArea", typeof(RectTransform));
            handleArea.transform.SetParent(track.transform, false);
            var har = handleArea.GetComponent<RectTransform>();
            har.anchorMin = Vector2.zero; har.anchorMax = Vector2.one;
            har.offsetMin = new Vector2(24f, 0f); har.offsetMax = new Vector2(-24f, 0f);
            var handle = Panel(handleArea.transform, "handle", Ink);
            var hr = handle.GetComponent<RectTransform>();
            hr.sizeDelta = new Vector2(48f, 48f);

            var s = go.GetComponent<Slider>();
            s.fillRect = fr;
            s.handleRect = hr;
            s.targetGraphic = handle.GetComponent<Image>();
            s.minValue = 0f; s.maxValue = 1f; s.value = value;
            s.onValueChanged.AddListener(v => changed(v));
            var caption = Label(go.transform, "caption", label, 24, Dim, TextAnchor.MiddleLeft);
            var cr = caption.rectTransform;
            cr.anchorMin = new Vector2(0f, 1f);
            cr.anchorMax = new Vector2(1f, 1f);
            cr.sizeDelta = new Vector2(0f, 28f);
            cr.anchoredPosition = Vector2.zero;
            return s;
        }
    }
}
