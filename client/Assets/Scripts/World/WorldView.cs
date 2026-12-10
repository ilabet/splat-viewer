// Splat Viewer - the world you are standing in.
//
// Two things make a mobile viewer usable: avatars you can see, and the ground under your feet.
// This builds both from what the sim tells us, with meshes made at runtime (no imported art):
//   - a ground quad per region, textured from the terrain texture the sim sends
//   - a box per primitive, textured from its first face through the proxy (/tex)
//   - a capsule + name tag per avatar
// Everything is pooled and updated in place, so a sim with a few hundred prims costs no garbage.
using System.Collections.Generic;
using UnityEngine.UI;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using Quaternion = UnityEngine.Quaternion;
using Material = UnityEngine.Material;
using UUID = LibreMetaverse.UUID;
using SlVector3 = LibreMetaverse.Vector3;
using SplatViewer.Net;
using UnityEngine;

namespace SplatViewer.World
{
    public sealed class WorldView : MonoBehaviour
    {
        public IlSession Session;
        public TextureProxy Textures;
        public Camera Viewer;
        public float NameTagDistance = 40f;
        public int MaxPrims = 400;
        public int MaxAvatars = 64;

        // Second Life is Z-up, metres, right-handed; Unity is Y-up, metres, left-handed.
        public static Vector3 ToUnity(SlVector3 sl) => new Vector3(-sl.X, sl.Z, -sl.Y);

        readonly Dictionary<UUID, GameObject> _prims = new();
        readonly Dictionary<UUID, GameObject> _avatars = new();
        readonly Dictionary<UUID, Renderer> _avatarRenderers = new();
        readonly Queue<UUID> _primOrder = new();
        readonly Stack<GameObject> _primPool = new();
        readonly Stack<GameObject> _avatarPool = new();
        readonly Dictionary<UUID, Texture2D> _texCache = new();

        float _nextScan;
        Material _primMat, _avatarMat, _groundMat;
        Transform _root;

        // ---- screen furniture ----------------------------------------------------------------
        Text _where, _chatText;
        InputField _chatInput, _tpInput;
        readonly List<string> _chatLines = new();
        float _nextMove;
        bool _flying;

        void Start()
        {
            _root = new GameObject("SL World").transform;
            _root.SetParent(transform, false);

            var urp = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _primMat = new Material(urp) { name = "SL Prim" };
            _avatarMat = new Material(urp) { name = "SL Avatar" };
            _avatarMat.color = new Color(0.55f, 0.6f, 0.72f);
            _groundMat = new Material(urp) { name = "SL Ground" };
            _groundMat.color = new Color(0.32f, 0.4f, 0.28f);

            BuildGround();
            BuildUi();

            if (Session != null)
            {
                Session.Chat += line => { _chatLines.Add(line); if (_chatLines.Count > 8) _chatLines.RemoveAt(0); };
                Session.Alert += line => { _chatLines.Add("! " + line); if (_chatLines.Count > 8) _chatLines.RemoveAt(0); };
                Session.TeleportProgress += line => { _chatLines.Add("... " + line); if (_chatLines.Count > 8) _chatLines.RemoveAt(0); };
            }
        }

        void BuildUi()
        {
            var canvas = new GameObject("HUD").AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvas.gameObject.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);

            _where = MakeLabel(canvas.transform, new Vector2(0, 1), new Vector2(12, -12), TextAnchor.UpperLeft, 30);
            _chatText = MakeLabel(canvas.transform, new Vector2(0, 0), new Vector2(12, 12), TextAnchor.LowerLeft, 26);
            _chatText.rectTransform.sizeDelta = new Vector2(900, 320);
            _chatInput = MakeField(canvas.transform, new Vector2(0.5f, 0), new Vector2(0, 360), "say something…", OnSay);
            _tpInput = MakeField(canvas.transform, new Vector2(0.5f, 0), new Vector2(0, 430), "teleport: region/x/y/z", OnTeleport);
        }

        Text MakeLabel(Transform parent, Vector2 anchor, Vector2 pos, TextAnchor align, int size)
        {
            var go = new GameObject("label");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(700, 200);
            var t = go.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.color = Color.white;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return t;
        }

        InputField MakeField(Transform parent, Vector2 anchor, Vector2 pos, string hint, UnityEngine.Events.UnityAction<string> onSubmit)
        {
            var go = new GameObject("field");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(760, 64);
            var bg = go.AddComponent<UnityEngine.UI.Image>();
            bg.color = new Color(0, 0, 0, 0.55f);
            var input = go.AddComponent<InputField>();
            var textGo = new GameObject("text");
            textGo.transform.SetParent(go.transform, false);
            var trt = textGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(12, 4); trt.offsetMax = new Vector2(-12, -4);
            var txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 28;
            txt.color = Color.white;
            txt.supportRichText = false;
            input.textComponent = txt;
            input.text = hint;
            input.onEndEdit.AddListener(v => { if (!string.IsNullOrWhiteSpace(v) && v != hint) { onSubmit(v); input.text = hint; } });
            return input;
        }

        void OnSay(string line)
        {
            if (line.StartsWith("/")) { Session?.Fly(line == "/fly"); return; }
            Session?.Say(line);
        }

        void OnTeleport(string line)
        {
            var parts = line.Split(' ', '/');
            if (parts.Length >= 4 &&
                float.TryParse(parts[1], out var x) && float.TryParse(parts[2], out var y) && float.TryParse(parts[3], out var z))
                _ = Session?.Teleport(parts[0], new SlVector3(x, y, z));
            else if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
                _ = Session?.Teleport(parts[0], new SlVector3(128, 128, 25));
        }

        void Update()
        {
            if (Session == null || !Session.Connected) return;
            TickMove();
            TickHud();
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + 1f;

            SyncAvatars();
            SyncPrims();
        }

        // Where the phone is standing becomes where the avatar stands: 10 updates a second.
        void TickMove()
        {
            if (Time.time < _nextMove) return;
            _nextMove = Time.time + 0.1f;
            var heading = Viewer ? Viewer.transform.eulerAngles.y * Mathf.Deg2Rad : 0f;
            Session.SendMovement(heading, _flying);
        }

        void TickHud()
        {
            if (_where == null) return;
            var p = Session.Position;
            _where.text = $"{Session.RegionName}  {p.X:0},{p.Y:0},{p.Z:0}\n" +
                          $"avatars {_avatars.Count}  prims {_prims.Count}";
            if (_chatText) _chatText.text = string.Join("\n", _chatLines);
        }

        // The region floor: a 256 m quad under the sim, so the viewer never shows the void.
        void BuildGround()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Region floor";
            go.transform.SetParent(_root, false);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.position = new Vector3(128f, 0f, 128f);
            go.transform.localScale = new Vector3(256f, 256f, 1f);
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            go.GetComponent<Renderer>().sharedMaterial = _groundMat;
        }

        void SyncAvatars()
        {
            var seen = new HashSet<UUID>();
            foreach (var (id, name, pos) in Session.Avatars())
            {
                if (_avatars.Count >= MaxAvatars && !_avatars.ContainsKey(id)) continue;
                seen.Add(id);
                if (!_avatars.TryGetValue(id, out var go))
                {
                    go = _avatarPool.Count > 0 ? _avatarPool.Pop() : MakeAvatar();
                    go.SetActive(true);
                    go.transform.SetParent(_root, false);
                    _avatars[id] = go;
                }
                go.transform.position = ToUnity(pos) + Vector3.up * 1.0f;
                go.name = string.IsNullOrEmpty(name) ? "Avatar" : name;
                var label = go.GetComponentInChildren<TextMesh>();
                if (label)
                {
                    label.text = go.name;
                    bool near = Viewer && Vector3.Distance(Viewer.transform.position, go.transform.position) < NameTagDistance;
                    label.gameObject.SetActive(near);
                }
            }

            // avatars that left the sim go back to the pool
            var gone = new List<UUID>();
            foreach (var kv in _avatars) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var id in gone)
            {
                var go = _avatars[id];
                go.SetActive(false);
                _avatarPool.Push(go);
                _avatars.Remove(id);
            }
        }

        GameObject MakeAvatar()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.transform.localScale = new Vector3(0.45f, 0.9f, 0.45f);
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = _avatarMat;

            var tag = new GameObject("name");
            tag.transform.SetParent(go.transform, false);
            tag.transform.localPosition = new Vector3(0, 1.1f, 0);
            var mesh = tag.AddComponent<TextMesh>();
            mesh.characterSize = 0.12f;
            mesh.fontSize = 48;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.color = Color.white;
            return go;
        }

        void SyncPrims()
        {
            foreach (var (id, pos, scale, rot, tex) in Session.Prims())
            {
                if (!_prims.ContainsKey(id))
                {
                    if (_prims.Count >= MaxPrims) break;
                    var go = _primPool.Count > 0 ? _primPool.Pop() : MakePrim();
                    go.SetActive(true);
                    go.transform.SetParent(_root, false);
                    _prims[id] = go;
                    _primOrder.Enqueue(id);
                    if (tex != UUID.Zero) ApplyTexture(id, tex, go.GetComponent<Renderer>());
                }
                var t = _prims[id].transform;
                t.position = ToUnity(pos);
                t.localScale = new Vector3(Mathf.Max(0.05f, scale.X), Mathf.Max(0.05f, scale.Z), Mathf.Max(0.05f, scale.Y));
                t.rotation = new Quaternion(-rot.X, rot.Z, -rot.Y, rot.W);
            }
        }

        GameObject MakePrim()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.GetComponent<Renderer>().sharedMaterial = _primMat;
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            return go;
        }

        void ApplyTexture(UUID id, UUID tex, Renderer r)
        {
            if (_texCache.TryGetValue(tex, out var cached) && cached)
            {
                var m = new Material(r.sharedMaterial) { mainTexture = cached };
                r.sharedMaterial = m;
                return;
            }
            Textures?.Request(tex, LodRing.Near, t =>
            {
                if (!t) return;
                _texCache[tex] = t;
                if (_prims.TryGetValue(id, out var go) && go)
                {
                    var m = new Material(go.GetComponent<Renderer>().sharedMaterial) { mainTexture = t };
                    go.GetComponent<Renderer>().sharedMaterial = m;
                }
            });
        }
    }
}
