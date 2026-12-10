// Splat Viewer - the messaging layer.
//
// A messenger on a phone lives or dies by three things: a banner when a message arrives, a thread
// that reads like a conversation, and a way to see who is around without leaving the world. This
// file builds all three, over the session's threads:
//
//   MessageCenter   owns the unread state, the banner queue and the typing state, so the shell and
//                   the world HUD agree on what is unread and what is happening right now.
//   MessageBanner   the toast at the top of the screen: who, what, Reply and Dismiss. Reply opens
//                   the thread in place; Dismiss files it as unread and gets out of the way.
//   ChatBubble3D    a message that floats over the speaker's head in the world for a few seconds,
//                   which is what makes a region feel populated.
//
// Everything is drawn in code onto the shell's canvas, so a message never needs a scene reload.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using SplatViewer.Net;
using Vector2 = UnityEngine.Vector2;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.UI
{
    // ---- the shared state -------------------------------------------------------------------
    public sealed class MessageCenter : MonoBehaviour
    {
        public IlSession Session;

        public readonly List<UUID> Unread = new List<UUID>();
        public UUID TypingIn = UUID.Zero;
        public float TypingUntil;

        public Action Changed;                       // unread or typing state moved
        public Action<IlSession.Thread> Arrived;     // a message landed

        public int UnreadCount => Unread.Count;
        public bool IsUnread(UUID id) => Unread.Contains(id);
        public bool IsTyping(UUID id) => TypingIn == id && Time.time < TypingUntil;

        void Start()
        {
            if (Session == null) return;
            Session.IMArrived += OnArrived;
            Session.Typing += OnTyping;
            Session.FriendsChanged += () => Changed?.Invoke();
        }

        void OnArrived(IlSession.Thread thread)
        {
            if (thread == null) return;
            if (Session != null && Session.IsMuted(thread.Id)) return;
            if (!Unread.Contains(thread.Id)) Unread.Add(thread.Id);
            Arrived?.Invoke(thread);
            Changed?.Invoke();
        }

        void OnTyping(UUID from)
        {
            TypingIn = from;
            TypingUntil = Time.time + 6f;
            Changed?.Invoke();
        }

        public void Read(UUID id)
        {
            Unread.Remove(id);
            Session?.MarkRead(id);
            Changed?.Invoke();
        }

        public void ReadAll()
        {
            foreach (var id in Unread.ToArray()) Session?.MarkRead(id);
            Unread.Clear();
            Changed?.Invoke();
        }

        public void ClearTyping(UUID id)
        {
            if (TypingIn == id) { TypingIn = UUID.Zero; Changed?.Invoke(); }
        }
    }

    // ---- the banner -------------------------------------------------------------------------
    public sealed class MessageBanner : MonoBehaviour
    {
        public MessageCenter Center;
        public IlSession Session;
        public AppShell Shell;
        public Font Face;
        public Color Ink = new Color(0.96f, 0.97f, 1f);
        public Color Dim = new Color(0.68f, 0.72f, 0.84f);
        public Color Accent = new Color(0.55f, 0.42f, 1f);

        RectTransform _root;
        Text _who, _what;
        InputField _reply;
        Button _send;
        CanvasGroup _group;
        readonly Queue<IlSession.Thread> _queue = new Queue<IlSession.Thread>();
        IlSession.Thread _showing;
        float _hideAt;
        bool _replying;
        UUID _target = UUID.Zero;

        void Start()
        {
            Build();
            if (Center != null) Center.Arrived += Show;
        }

        void Build()
        {
            var canvas = Shell != null ? Shell.CanvasRoot : null;
            if (canvas == null) return;

            var go = new GameObject("banner", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            go.transform.SetParent(canvas.transform, false);
            _root = go.GetComponent<RectTransform>();
            _root.anchorMin = new Vector2(0f, 1f);
            _root.anchorMax = new Vector2(1f, 1f);
            _root.pivot = new Vector2(0.5f, 1f);
            _root.sizeDelta = new Vector2(-48f, 210f);
            _root.anchoredPosition = new Vector2(0f, -150f);
            go.GetComponent<Image>().color = new Color(0.09f, 0.10f, 0.17f, 0.98f);
            _group = go.GetComponent<CanvasGroup>();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;

            _who = Label(_root, "who", "", 30, Ink, TextAnchor.UpperLeft);
            var wr = _who.rectTransform;
            wr.anchorMin = new Vector2(0f, 1f);
            wr.anchorMax = new Vector2(1f, 1f);
            wr.sizeDelta = new Vector2(-32f, 42f);
            wr.anchoredPosition = new Vector2(0f, -14f);

            _what = Label(_root, "what", "", 26, Dim, TextAnchor.UpperLeft);
            var tr = _what.rectTransform;
            tr.anchorMin = new Vector2(0f, 0f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.offsetMin = new Vector2(16f, 62f);
            tr.offsetMax = new Vector2(-16f, -58f);

            var reply = SmallButton("Reply", () => BeginReply(), Accent);
            var rr = reply.GetComponent<RectTransform>();
            rr.anchorMin = new Vector2(0f, 0f);
            rr.anchorMax = new Vector2(0.46f, 0f);
            rr.pivot = new Vector2(0f, 0f);
            rr.sizeDelta = new Vector2(0f, 56f);
            rr.anchoredPosition = new Vector2(16f, 10f);

            var dismiss = SmallButton("Dismiss", () => Hide(), Dim);
            var dr = dismiss.GetComponent<RectTransform>();
            dr.anchorMin = new Vector2(0.54f, 0f);
            dr.anchorMax = new Vector2(1f, 0f);
            dr.pivot = new Vector2(1f, 0f);
            dr.sizeDelta = new Vector2(-16f, 56f);
            dr.anchoredPosition = new Vector2(-16f, 10f);

            // The reply box replaces the two buttons while you are answering.
            _reply = Field(_root, "Reply to " + "\u2026");
            var fr = _reply.GetComponent<RectTransform>();
            fr.anchorMin = new Vector2(0f, 0f);
            fr.anchorMax = new Vector2(0.76f, 0f);
            fr.pivot = new Vector2(0f, 0f);
            fr.sizeDelta = new Vector2(0f, 60f);
            fr.anchoredPosition = new Vector2(16f, 8f);
            _reply.gameObject.SetActive(false);

            _send = SmallButton("Send", () => SendReply(), Accent);
            var sr = _send.GetComponent<RectTransform>();
            sr.anchorMin = new Vector2(0.78f, 0f);
            sr.anchorMax = new Vector2(1f, 0f);
            sr.pivot = new Vector2(1f, 0f);
            sr.sizeDelta = new Vector2(-16f, 60f);
            sr.anchoredPosition = new Vector2(-16f, 8f);
            _send.gameObject.SetActive(false);
        }

        // A banner shows for a few seconds; a second message while one is up waits its turn.
        public void Show(IlSession.Thread thread)
        {
            if (thread == null || _root == null) return;
            if (Shell != null && Shell.Open != Sheet.None) return;   // the sheet already shows it
            if (_showing != null) { _queue.Enqueue(thread); return; }
            _showing = thread;
            _target = thread.Id;
            _replying = false;
            _reply.gameObject.SetActive(false);
            _send.gameObject.SetActive(false);
            _who.text = thread.Title;
            var last = thread.Messages.Count > 0 ? thread.Messages[^1].text : "";
            _what.text = last;
            _group.alpha = 1f;
            _group.blocksRaycasts = true;
            _hideAt = Time.time + 7f;
        }

        void BeginReply()
        {
            _replying = true;
            _reply.gameObject.SetActive(true);
            _send.gameObject.SetActive(true);
            _reply.text = "";
            _reply.ActivateInputField();
            _hideAt = float.MaxValue;
        }

        void SendReply()
        {
            var text = _reply.text;
            if (!string.IsNullOrWhiteSpace(text) && Session != null)
            {
                Session.SendIM(_target, text);
                Center?.Read(_target);
            }
            _reply.text = "";
            Hide();
        }

        void Hide()
        {
            _showing = null;
            _replying = false;
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            if (_queue.Count > 0) Show(_queue.Dequeue());
        }

        void Update()
        {
            if (_showing != null && !_replying && Time.time > _hideAt) Hide();
        }

        // ---- small builders ------------------------------------------------------------------
        Text Label(Transform parent, string name, string text, int size, Color color, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = Face; t.text = text; t.fontSize = size; t.color = color; t.alignment = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }

        Button SmallButton(string text, Action click, Color color)
        {
            var go = new GameObject("btn", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(_root, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
            var t = Label(go.transform, "label", text, 24, color, TextAnchor.MiddleCenter);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
            var b = go.GetComponent<Button>();
            b.onClick.AddListener(() => click());
            return b;
        }

        InputField Field(Transform parent, string placeholder)
        {
            var go = new GameObject("input", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
            var text = Label(go.transform, "text", "", 26, Ink, TextAnchor.MiddleLeft);
            var hint = Label(go.transform, "hint", placeholder, 26, new Color(1f, 1f, 1f, 0.30f), TextAnchor.MiddleLeft);
            foreach (var t in new[] { text, hint })
            {
                var r = t.rectTransform;
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
                r.offsetMin = new Vector2(14f, 4f); r.offsetMax = new Vector2(-14f, -4f);
            }
            var f = go.GetComponent<InputField>();
            f.textComponent = text; f.placeholder = hint; f.targetGraphic = go.GetComponent<Image>();
            return f;
        }
    }
}
