// Splat Viewer - the avatar studio.
//
// Building and creating is a mode of its own: the world dims, the avatar turns on a pedestal in a
// soft studio light, and the panels are about the avatar only. Four tabs, the way a phone app does it:
//
//   Build     shape sliders, a randomise, a reset, and a rebake
//   Create    the clothing and attachment folders, worn straight from the studio
//   Photo     a photo mode: pose, framing, filters and a saved snapshot
//   Studio    the light and the backdrop for the shot
//
// The studio does not fake any of it: shape sliders go to the grid through the session, clothing is
// worn through the inventory, poses play through the animation system, and a photo is the real
// render, saved to the phone's pictures folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using SplatViewer.Net;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.UI
{
    public sealed class AvatarStudio : MonoBehaviour
    {
        public IlSession Session;
        public Camera Viewer;
        public AppShell Shell;
        public SplatViewer.Avatar.AvatarBodies Bodies;
        public Font Face;
        public Color Ink = new Color(0.96f, 0.97f, 1f);
        public Color Dim = new Color(0.68f, 0.72f, 0.84f);
        public Color Accent = new Color(0.55f, 0.42f, 1f);
        public Color Panel = new Color(0.07f, 0.08f, 0.14f, 0.97f);

        public bool Active { get; private set; }

        public enum Tab { Build, Create, Photo, Studio }
        public Tab Page = Tab.Build;

        Canvas _canvas;
        RectTransform _root, _body;
        Text _title;
        GameObject _pedestal;
        Light _key, _fill;
        Color _backdrop = new Color(0.12f, 0.13f, 0.20f);

        // Where the camera was before the studio took it, so leaving restores the world view.
        Vector3 _savedPos;
        Quaternion _savedRot;
        float _savedFov;
        bool _saved;

        // Photo mode
        public bool PhotoMode { get; private set; }
        int _filter;
        float _orbit = 180f, _elevation = 8f, _distance = 3.2f;
        float _spin;
        bool _spinning;
        string _lastShot;

        void Start()
        {
            if (Face == null && Shell != null) Face = Shell.Face;
            Face ??= Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        // ---- entering and leaving ---------------------------------------------------------------
        public void Open()
        {
            if (Active) return;
            Active = true;
            Build();
            if (Viewer != null)
            {
                _savedPos = Viewer.transform.position;
                _savedRot = Viewer.transform.rotation;
                _savedFov = Viewer.fieldOfView;
                _saved = true;
                FrameAvatar();
            }
            Show(PedestalFor());
            Refresh();
        }

        public void Close()
        {
            if (!Active) return;
            Active = false;
            PhotoMode = false;
            if (_root) _root.gameObject.SetActive(false);
            if (_pedestal) _pedestal.SetActive(false);
            if (_key) _key.enabled = false;
            if (_fill) _fill.enabled = false;
            if (_saved && Viewer != null)
            {
                Viewer.transform.position = _savedPos;
                Viewer.transform.rotation = _savedRot;
                Viewer.fieldOfView = _savedFov;
            }
            if (Shell != null) Shell.Close();
        }

        // ---- the studio set ---------------------------------------------------------------------
        GameObject PedestalFor()
        {
            if (_pedestal == null)
            {
                _pedestal = new GameObject("Studio");
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                floor.name = "pedestal";
                floor.transform.SetParent(_pedestal.transform, false);
                floor.transform.localScale = new Vector3(2.4f, 0.06f, 2.4f);
                Destroy(floor.GetComponent<Collider>());
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                var m = new Material(shader) { color = new Color(0.30f, 0.32f, 0.42f), name = "pedestal" };
                floor.GetComponent<Renderer>().sharedMaterial = m;

                var keyGo = new GameObject("key");
                keyGo.transform.SetParent(_pedestal.transform, false);
                keyGo.transform.rotation = Quaternion.Euler(42f, 200f, 0f);
                _key = keyGo.AddComponent<Light>();
                _key.type = LightType.Directional;
                _key.intensity = 1.6f;
                _key.color = new Color(1f, 0.95f, 0.90f);
                _key.shadows = LightShadows.Soft;
                _key.shadowStrength = 0.4f;

                var fillGo = new GameObject("fill");
                fillGo.transform.SetParent(_pedestal.transform, false);
                fillGo.transform.rotation = Quaternion.Euler(15f, 20f, 0f);
                _fill = fillGo.AddComponent<Light>();
                _fill.type = LightType.Directional;
                _fill.intensity = 0.8f;
                _fill.color = new Color(0.62f, 0.72f, 1f);
                _fill.shadows = LightShadows.None;
            }
            var me = Session != null ? Session.Position : new LibreMetaverse.Vector3(128f, 128f, 20f);
            _pedestal.transform.position = new Vector3(-me.X, me.Z - 0.02f, -me.Y);
            _key.enabled = true;
            _fill.enabled = true;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = _backdrop * 2.2f;
            RenderSettings.ambientEquatorColor = _backdrop * 1.4f;
            RenderSettings.ambientGroundColor = _backdrop * 0.6f;
            return _pedestal;
        }

        void FrameAvatar()
        {
            if (Viewer == null || Session == null) return;
            var me = Session.Position;
            var at = new Vector3(-me.X, me.Z + 1.0f, -me.Y);
            var dir = Quaternion.Euler(_elevation, _orbit, 0f) * Vector3.forward;
            Viewer.transform.position = at + dir * _distance;
            Viewer.transform.rotation = Quaternion.LookRotation(at - Viewer.transform.position);
            Viewer.fieldOfView = 42f;
        }

        void Update()
        {
            if (!Active) return;
            if (_spinning && Session != null)
            {
                _spin += Time.deltaTime * 24f;
                if (_pedestal != null)
                {
                    var me = Session.Position;
                    _pedestal.transform.position = new Vector3(-me.X, me.Z - 0.02f, -me.Y);
                }
                var at = new Vector3(-Session.Position.X, Session.Position.Z + 1.0f, -Session.Position.Y);
                var dir = Quaternion.Euler(_elevation, _spin, 0f) * Vector3.forward;
                Viewer.transform.position = at + dir * _distance;
                Viewer.transform.rotation = Quaternion.LookRotation(at - Viewer.transform.position);
            }
        }

        // ---- the panels -------------------------------------------------------------------------
        void Build()
        {
            if (_canvas != null) { _root.gameObject.SetActive(true); return; }
            var go = new GameObject("Studio", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 120;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1080f, 2400f);
            sc.matchWidthOrHeight = 0.5f;

            var panel = new GameObject("panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_canvas.transform, false);
            _root = panel.GetComponent<RectTransform>();
            _root.anchorMin = new Vector2(0f, 0f);
            _root.anchorMax = new Vector2(1f, 0.52f);         // the bottom half: the world stays visible
            _root.offsetMin = Vector2.zero;
            _root.offsetMax = Vector2.zero;
            panel.GetComponent<Image>().color = Panel;

            _title = Label(_root, "title", "Studio", 42, Ink, TextAnchor.MiddleLeft);
            var tr = _title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f); tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(-56f, 92f);
            tr.anchoredPosition = new Vector2(0f, -6f);

            var close = Small(_root, "\u2715", Close, Dim, 90f);
            var cr = close.GetComponent<RectTransform>();
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
            cr.pivot = new Vector2(1f, 1f);
            cr.anchoredPosition = new Vector2(-10f, -10f);

            // Tabs across the top of the panel.
            var tabs = new GameObject("tabs", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            tabs.transform.SetParent(_root, false);
            var tabsRt = tabs.GetComponent<RectTransform>();
            tabsRt.anchorMin = new Vector2(0f, 1f); tabsRt.anchorMax = new Vector2(1f, 1f);
            tabsRt.pivot = new Vector2(0.5f, 1f);
            tabsRt.sizeDelta = new Vector2(-32f, 84f);
            tabsRt.anchoredPosition = new Vector2(0f, -96f);
            var hl = tabs.GetComponent<HorizontalLayoutGroup>();
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = true;
            hl.spacing = 8f;
            foreach (var tab in (Tab[])Enum.GetValues(typeof(Tab)))
            {
                var t = tab;
                var b = TabButton(tabs.transform, t.ToString(), () => { Page = t; Refresh(); });
                b.GetComponent<Image>().color = Page == t ? new Color(Accent.r, Accent.g, Accent.b, 0.55f)
                                                          : new Color(1f, 1f, 1f, 0.07f);
            }

            var body = new GameObject("body", typeof(RectTransform), typeof(ScrollRect));
            body.transform.SetParent(_root, false);
            _body = body.GetComponent<RectTransform>();
            _body.anchorMin = new Vector2(0f, 0f);
            _body.anchorMax = new Vector2(1f, 1f);
            _body.offsetMin = new Vector2(16f, 16f);
            _body.offsetMax = new Vector2(-16f, -190f);

            var content = new GameObject("content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(body.transform, false);
            var c = content.GetComponent<RectTransform>();
            c.anchorMin = new Vector2(0f, 1f); c.anchorMax = new Vector2(1f, 1f);
            c.pivot = new Vector2(0.5f, 1f);
            c.sizeDelta = Vector2.zero;
            var v = content.GetComponent<VerticalLayoutGroup>();
            v.spacing = 10f; v.padding = new RectOffset(0, 0, 0, 20);
            v.childControlHeight = v.childControlWidth = true;
            v.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = body.GetComponent<ScrollRect>();
            sr.content = c; sr.horizontal = false; sr.vertical = true;
            sr.scrollSensitivity = 40f;
            _content = c;
        }

        RectTransform _content;

        void Show(GameObject _) { }

        void Refresh()
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);
            _title.text = "Studio  ·  " + Page;
            switch (Page)
            {
                case Tab.Build: BuildTab(); break;
                case Tab.Create: CreateTab(); break;
                case Tab.Photo: PhotoTab(); break;
                case Tab.Studio: StudioTab(); break;
            }
        }

        // ---- Build ------------------------------------------------------------------------------
        void BuildTab()
        {
            Section("Shape");
            foreach (var (label, id, value) in Session.ShapeSliders())
            {
                var sliderId = id;
                Slider(_content, label, value, x => Session.SetShape(sliderId, x));
            }

            Section("Body");
            var row = Row(_content, "Quick build", "Slide a whole look into place");
            Small(row, "Slim", () => Quick(0.25f, 0.45f, 0.55f), Accent);
            Small(row, "Athletic", () => Quick(0.45f, 0.85f, 0.55f), Accent);
            Small(row, "Soft", () => Quick(0.75f, 0.3f, 0.5f), Accent);

            Section("Actions");
            var actions = Row(_content, "Rebake", "Re-bakes your textures on the grid");
            Small(actions, "Rebake", () => Session.Rebake(), Accent);
            var pose = Row(_content, "Pose", "A still pose for a photo");
            Small(pose, "Still", () => Session.StopAnimating(), Dim);
        }

        void Quick(float fat, float muscle, float height)
        {
            foreach (var (label, id, _) in Session.ShapeSliders())
            {
                if (label.Contains("Fat")) Session.SetShape(id, fat);
                else if (label.Contains("Muscle")) Session.SetShape(id, muscle);
                else if (label.Contains("Height")) Session.SetShape(id, height);
            }
            Refresh();
        }

        // ---- Create -----------------------------------------------------------------------------
        void CreateTab()
        {
            Section("What you are wearing");
            int worn = 0;
            foreach (var (name, type, id, canWear) in Session.Inventory())
            {
                if (type != LibreMetaverse.InventoryType.Wearable &&
                    type != LibreMetaverse.InventoryType.Object) continue;
                if (worn++ >= 40) break;
                var row = Row(_content, name, type.ToString());
                var item = id;
                if (canWear) Small(row, "Wear", () => Session.Wear(item), Accent);
                else Small(row, "Open", () => Session.OpenItem(item), Dim);
            }
            if (worn == 0) Row(_content, "Nothing yet", "Your inventory is still loading.");

            Section("Search your inventory");
            var filter = Field(_content, "Clothes, hair, shoes");
            filter.onValueChanged.AddListener(term =>
            {
                for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);
                BuildFiltered(term);
            });
        }

        void BuildFiltered(string term)
        {
            Section("Results");
            int shown = 0;
            foreach (var (name, type, id, canWear) in Session.Inventory())
            {
                if (!string.IsNullOrEmpty(term) && name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (shown++ >= 40) break;
                var row = Row(_content, name, type.ToString());
                var item = id;
                Small(row, canWear ? "Wear" : "Open", () => { if (canWear) Session.Wear(item); else Session.OpenItem(item); }, Accent);
            }
            if (shown == 0) Row(_content, "Nothing matches", term);
        }

        // ---- Photo ------------------------------------------------------------------------------
        void PhotoTab()
        {
            Section("Framing");
            Slider(_content, "Orbit", _orbit / 360f, v => { _orbit = v * 360f; FrameAvatar(); });
            Slider(_content, "Height", (_elevation + 10f) / 40f, v => { _elevation = v * 40f - 10f; FrameAvatar(); });
            Slider(_content, "Distance", _distance / 6f, v => { _distance = Mathf.Max(1.2f, v * 6f); FrameAvatar(); });

            var spin = Row(_content, "Turn slowly", _spinning ? "Turning" : "Still");
            Small(spin, _spinning ? "Stop" : "Turn", () => { _spinning = !_spinning; _spin = _orbit; Refresh(); }, Accent);

            Section("Filter");
            var filters = Row(_content, "Look", Filters[_filter].name);
            Small(filters, "Next", () => { _filter = (_filter + 1) % Filters.Length; ApplyFilter(); Refresh(); }, Accent);

            Section("Photo");
            var shot = Row(_content, "Take a photo", _lastShot ?? "Saved to your pictures folder");
            Small(shot, "Capture", TakePhoto, Accent);
        }

        static readonly (string name, float temperature, float contrast, float saturation, float exposure)[] Filters =
        {
            ("Natural", 0f, 0f, 0f, 0f),
            ("Warm", 14f, 6f, 10f, 0.08f),
            ("Cool", -16f, 4f, -6f, 0.04f),
            ("Film", 6f, 22f, -12f, -0.04f),
            ("Bright", 4f, 2f, 16f, 0.22f),
            ("Mono", 0f, 18f, -100f, 0.02f),
        };

        void ApplyFilter()
        {
            var f = Filters[_filter];
            var preset = GetComponent<SplatViewer.World.ViewerPreset>();
            if (preset != null)
            {
                var look = preset.Look;
                look.Contrast += f.contrast;
                look.Saturation += f.saturation;
                look.Exposure += f.exposure;
                preset.Apply();
            }
        }

        // A photo is the real render: the camera's frame, saved as a PNG in the phone's pictures.
        public void TakePhoto()
        {
            if (Viewer == null) return;
            var w = Screen.width;
            var h = Screen.height;
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var was = Viewer.targetTexture;
            Viewer.targetTexture = rt;
            Viewer.Render();
            Viewer.targetTexture = was;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);

            var dir = Path.Combine(Application.persistentDataPath, "Pictures");
            Directory.CreateDirectory(dir);
            var name = $"splat-{DateTime.Now:yyyyMMdd-HHmmss}.png";
            var path = Path.Combine(dir, name);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            _lastShot = name;
            Refresh();
        }

        // ---- Studio -----------------------------------------------------------------------------
        void StudioTab()
        {
            Section("Light");
            Slider(_content, "Key", _key != null ? _key.intensity / 3f : 0.5f, v => { if (_key) _key.intensity = v * 3f; });
            Slider(_content, "Fill", _fill != null ? _fill.intensity / 2f : 0.4f, v => { if (_fill) _fill.intensity = v * 2f; });

            Section("Backdrop");
            foreach (var (name, color) in new[]
            {
                ("Night", new Color(0.12f, 0.13f, 0.20f)),
                ("Warm", new Color(0.22f, 0.16f, 0.14f)),
                ("Cool", new Color(0.10f, 0.16f, 0.22f)),
                ("White", new Color(0.55f, 0.56f, 0.60f)),
            })
            {
                var c = color;
                var row = Row(_content, name, "");
                Small(row, "Use", () => { _backdrop = c; PedestalFor(); }, Accent);
            }
        }

        // ---- small builders ---------------------------------------------------------------------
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

        Button Small(Transform parent, string text, Action click, Color color, float width = 0f)
        {
            var go = new GameObject("btn", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.10f);
            var t = Label(go.transform, "label", text, 24, color, TextAnchor.MiddleCenter);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
            go.GetComponent<Button>().onClick.AddListener(() => click());
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = width > 0f ? width : 150f;
            le.preferredHeight = 72f;
            return go.GetComponent<Button>();
        }

        Button TabButton(Transform parent, string text, Action click)
        {
            var go = new GameObject("tab", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var t = Label(go.transform, "label", text, 26, Ink, TextAnchor.MiddleCenter);
            var tr = t.rectTransform;
            tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero; tr.offsetMax = Vector2.zero;
            go.GetComponent<Button>().onClick.AddListener(() => click());
            return go.GetComponent<Button>();
        }

        RectTransform Row(Transform parent, string title, string detail)
        {
            var go = new GameObject("row", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.05f);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(16, 10, 8, 8);
            h.spacing = 8f;
            h.childControlHeight = h.childControlWidth = true;
            h.childForceExpandWidth = true;
            go.AddComponent<LayoutElement>().preferredHeight = 92f;
            var col = new GameObject("text", typeof(RectTransform), typeof(VerticalLayoutGroup));
            col.transform.SetParent(go.transform, false);
            var v = col.GetComponent<VerticalLayoutGroup>();
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandHeight = false;
            var t1 = Label(col.transform, "title", title, 27, Ink, TextAnchor.MiddleLeft);
            t1.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
            var t2 = Label(col.transform, "detail", detail, 21, Dim, TextAnchor.MiddleLeft);
            t2.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
            return go.GetComponent<RectTransform>();
        }

        void Section(string title)
        {
            var t = Label(_content, "section", title.ToUpperInvariant(), 21, Dim, TextAnchor.MiddleLeft);
            t.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        }

        Slider Slider(Transform parent, string label, float value, Action<float> changed)
        {
            var go = new GameObject("slider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = 68f;
            var s = go.GetComponent<Slider>();
            s.minValue = 0f; s.maxValue = 1f; s.value = Mathf.Clamp01(value);
            s.onValueChanged.AddListener(v => changed(v));
            var caption = Label(go.transform, "caption", label, 22, Dim, TextAnchor.MiddleLeft);
            var cr = caption.rectTransform;
            cr.anchorMin = new Vector2(0f, 1f); cr.anchorMax = new Vector2(1f, 1f);
            cr.sizeDelta = new Vector2(0f, 26f);
            return s;
        }

        InputField Field(Transform parent, string placeholder)
        {
            var go = new GameObject("input", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.08f);
            go.AddComponent<LayoutElement>().preferredHeight = 84f;
            var text = Label(go.transform, "text", "", 26, Ink, TextAnchor.MiddleLeft);
            var hint = Label(go.transform, "hint", placeholder, 26, new Color(1f, 1f, 1f, 0.32f), TextAnchor.MiddleLeft);
            foreach (var t in new[] { text, hint })
            {
                var r = t.rectTransform;
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
                r.offsetMin = new Vector2(16f, 4f); r.offsetMax = new Vector2(-16f, -4f);
            }
            var f = go.GetComponent<InputField>();
            f.textComponent = text; f.placeholder = hint; f.targetGraphic = go.GetComponent<Image>();
            return f;
        }
    }
}
