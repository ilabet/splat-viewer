// Splat Viewer - the app shell.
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
    public enum Sheet { None, People, Places, Inventory, Conversations, Search, Look, Settings }

    public sealed class AppShell : MonoBehaviour
    {
        public IlSession Session;
        public Camera Viewer;
        public SplatViewer.World.ViewerLighting Lighting;
        public Transform FollowTarget;      // the camera, which the view chases
        public SplatViewer.World.ViewerPreset Preset;
        public AvatarStudio Studio;

        public Font Face;                       // one font for the whole shell
        public Color Ink = new Color(0.96f, 0.97f, 1f);
        public Color Dim = new Color(0.68f, 0.72f, 0.84f);
        public Color Accent = new Color(0.55f, 0.42f, 1f);
        public Color SheetTint = new Color(0.06f, 0.07f, 0.12f, 0.96f);
        public Color BarTint = new Color(0.04f, 0.05f, 0.09f, 0.78f);

        public Sheet Open { get; private set; }
        public readonly List<string> Notices = new List<string>();

        public MessageCenter Center;

        Canvas _canvas;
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
            if (Session != null)
            {
                Session.Chat += OnChat;
                Session.Alert += OnAlert;
                Session.TeleportProgress += OnTeleport;
                Session.IMArrived += OnImArrived;
            }
        }

        // ---- the frame ------------------------------------------------------------------------
        void BuildCanvas()
        {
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
        }

        void BuildTopBar()
        {
            var bar = Panel(_canvas.transform, "Top bar", BarTint);
            var rt = bar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, 132f);
            rt.anchoredPosition = Vector2.zero;

            _where = Label(bar.transform, "where", "", 34, Ink, TextAnchor.MiddleLeft);
            var wr = _where.rectTransform;
            wr.anchorMin = new Vector2(0f, 0f);
            wr.anchorMax = new Vector2(0.62f, 1f);
            wr.offsetMin = new Vector2(28f, 0f);
            wr.offsetMax = Vector2.zero;

            _status = Label(bar.transform, "status", "", 26, Dim, TextAnchor.MiddleRight);
            var sr = _status.rectTransform;
            sr.anchorMin = new Vector2(0.62f, 0f);
            sr.anchorMax = new Vector2(1f, 1f);
            sr.offsetMin = Vector2.zero;
            sr.offsetMax = new Vector2(-28f, 0f);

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
            _rig = rig;
            var baseGo = new GameObject("Stick", typeof(RectTransform), typeof(Image));
            baseGo.transform.SetParent(_canvas.transform, false);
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

            // Jump on the pad's centre, Fly and Run above and below it.
            PadButton("Jump", new Vector2(-230f, 430f), () => _rig?.Jump?.Invoke(), 150f);
            PadButton("Fly", new Vector2(-230f, 600f), () =>
            {
                _fly = !_fly;
                Session?.Fly(_fly);
                if (_rig != null) _rig.Flying = _fly;
            }, 120f);
            PadButton("Run", new Vector2(-390f, 300f), () => _run = !_run, 110f);
            PadButton("Sit", new Vector2(-230f, 260f), () => Session?.SitOrStand(), 110f);
        }

        SplatViewer.Input.ViewerInput _rig;

        void PadButton(string label, Vector2 at, Action click, float size)
        {
            var go = new GameObject("pad " + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(_canvas.transform, false);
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
            if (Open != Sheet.None) { SetStick(Vector2.zero); return; }

            if (UnityEngine.Input.touchCount == 0) { _stickFinger = -1; SetStick(Vector2.zero); return; }
            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                var t = UnityEngine.Input.GetTouch(i);
                var leftHalf = t.position.x < Screen.width * 0.45f && t.position.y < Screen.height * 0.55f;
                if (t.phase == TouchPhase.Began && _stickFinger < 0 && leftHalf)
                {
                    _stickFinger = t.fingerId;
                    var local = new Vector2(t.position.x / Screen.width, t.position.y / Screen.height);
                    _stickBase.anchorMin = _stickBase.anchorMax = local;
                    _stickBase.anchoredPosition = Vector2.zero;
                    _stickBase.sizeDelta = new Vector2(320f, 320f);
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
                    _stickBase.anchorMin = _stickBase.anchorMax = new Vector2(0f, 0f);
                    _stickBase.anchoredPosition = _stickHome;
                }
            }
        }

        // The stick and the action pad belong to the world, not to a sheet.
        readonly List<GameObject> _controls = new List<GameObject>();

        void SetControlsVisible(bool on)
        {
            foreach (var g in _controls) if (g) g.SetActive(on);
            if (!on) SetStick(Vector2.zero);
        }

        void SetStick(Vector2 v)
        {
            if (_rig != null) _rig.Stick = v;   // the rig sends it; see ViewerInput.Stick
            if (_stickKnob != null) _stickKnob.anchoredPosition = v * 90f;
        }

        void BuildDock()
        {
            _dock = Panel(_canvas.transform, "Dock", BarTint);
            var rt = _dock.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(0f, 168f);
            rt.anchoredPosition = Vector2.zero;

            var n = Dock.Length;
            for (int i = 0; i < n; i++)
            {
                var (sheet, label, glyph) = Dock[i];
                var shown = sheet == Sheet.Conversations && _badge > 0 ? $"{glyph}\n{label} ({_badge})" : $"{glyph}\n{label}";
                var b = Button(_dock.transform, shown, () => Toggle(sheet), Dim, 26);
                var br = b.GetComponent<RectTransform>();
                br.anchorMin = new Vector2((float)i / n, 0f);
                br.anchorMax = new Vector2((float)(i + 1) / n, 1f);
                br.offsetMin = new Vector2(6f, 10f);
                br.offsetMax = new Vector2(-6f, -10f);
            }
        }

        void BuildSheet()
        {
            var go = Panel(_canvas.transform, "Sheet", SheetTint);
            _sheet = go.GetComponent<RectTransform>();
            _sheet.anchorMin = new Vector2(0f, 0f);
            _sheet.anchorMax = new Vector2(1f, 1f);
            _sheet.offsetMin = new Vector2(0f, 168f);
            _sheet.offsetMax = new Vector2(0f, -132f);

            _title = Label(_sheet, "title", "", 44, Ink, TextAnchor.MiddleLeft);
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

            var body = new GameObject("body", typeof(RectTransform), typeof(ScrollRect));
            body.transform.SetParent(_sheet, false);
            _sheetBody = body.GetComponent<RectTransform>();
            _sheetBody.anchorMin = new Vector2(0f, 0f);
            _sheetBody.anchorMax = new Vector2(1f, 1f);
            _sheetBody.offsetMin = new Vector2(24f, 24f);
            _sheetBody.offsetMax = new Vector2(-24f, -108f);

            var content = new GameObject("content", typeof(RectTransform), typeof(VerticalLayoutGroup),
                                         typeof(ContentSizeFitter));
            content.transform.SetParent(body.transform, false);
            var c = content.GetComponent<RectTransform>();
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
            Open = sheet;
            if (sheet == Sheet.Conversations) _badge = 0;
            if (sheet == Sheet.None) { Close(); return; }
            _sheet.gameObject.SetActive(true);
            _dock.SetActive(false);
            SetControlsVisible(false);
            _title.text = sheet.ToString();
            Refresh(true);
        }

        public void Close()
        {
            Open = Sheet.None;
            _sheet.gameObject.SetActive(false);
            _dock.SetActive(true);
            SetControlsVisible(true);
            Clear();
        }

        void Clear()
        {
            for (int i = _sheetBody.childCount - 1; i >= 0; i--) Destroy(_sheetBody.GetChild(i).gameObject);
        }

        void Update()
        {
            UpdateStick();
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

        // Third person: the camera keeps its distance and angle, the avatar moves underneath it.
        void FollowCamera()
        {
            if (FollowTarget == null) return;
            var me = Session.Position;
            var feet = new Vector3(-me.X, me.Z, -me.Y);
            var want = feet + Vector3.up * 2.2f;
            FollowTarget.position = Vector3.Lerp(FollowTarget.position, want, 8f * Time.deltaTime);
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
            }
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

            var body = Label(bubble.transform, "body", text, 28, Ink, TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            var time = Label(bubble.transform, "at", at.ToLocalTime().ToString("HH:mm"), 20, Dim, TextAnchor.UpperRight);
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
            Toggle("Fly", false, on => Session.Fly(on));
            TextButton(_sheetBody, "Stand up / stop animating", () => Session.StopAnimating(), Dim, 28, 0f);

            Section("Account");
            Row(Session.AgentName ?? "Not signed in", Session.Gateway);
            TextButton(_sheetBody, "Sign out", () => Session.Shutdown(), Dim, 28, 0f);

            Section("About");
            Row("Splat Viewer", "A mobile client for Second Life.");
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
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.06f);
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
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.04f);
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

            var t1 = Label(col.transform, "title", title, 30, Ink, TextAnchor.MiddleLeft);
            t1.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
            var t2 = Label(col.transform, "detail", detail, 24, Dim, TextAnchor.MiddleLeft);
            t2.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;
            return go.GetComponent<RectTransform>();
        }

        void Section(string title)
        {
            var t = Label(_sheetBody, "section", title.ToUpperInvariant(), 24, Dim, TextAnchor.MiddleLeft);
            t.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
        }

        InputField Input(Transform parent, string placeholder, string value)
        {
            var go = new GameObject("input", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
            go.AddComponent<LayoutElement>().preferredHeight = 92f;

            var text = Label(go.transform, "text", value, 28, Ink, TextAnchor.MiddleLeft);
            var tr = text.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(18f, 6f);
            tr.offsetMax = new Vector2(-18f, -6f);

            var hint = Label(go.transform, "hint", placeholder, 28, new Color(1f, 1f, 1f, 0.32f), TextAnchor.MiddleLeft);
            var hr = hint.rectTransform;
            hr.anchorMin = Vector2.zero;
            hr.anchorMax = Vector2.one;
            hr.offsetMin = new Vector2(18f, 6f);
            hr.offsetMax = new Vector2(-18f, -6f);

            var field = go.GetComponent<InputField>();
            field.textComponent = text;
            field.placeholder = hint;
            field.targetGraphic = go.GetComponent<Image>();
            return field;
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
            var s = go.GetComponent<Slider>();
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
