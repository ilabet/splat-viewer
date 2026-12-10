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
        void OnDestroy() => PrimObjects.Clear();

        public static Vector3 ToUnity(SlVector3 sl) => new Vector3(-sl.X, sl.Z, -sl.Y);

        public ShapeBuilder Shapes;
        public LodRings Lod;

        // Every prim object in the world, so the LOD rings can walk them without a scene search.
        public static readonly Dictionary<UUID, GameObject> PrimObjects = new();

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
        int _avatarCount;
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
            canvas.sortingOrder = 1;            // the AppShell draws the real chrome above this
            canvas.gameObject.SetActive(false);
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
                          $"avatars {_avatarCount}  prims {_prims.Count}";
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

        // Avatars are drawn by AvatarBodies from their real appearance; this view only records where
        // they are, so the HUD can count them.
        void SyncAvatars()
        {
            _avatarCount = 0;
            foreach (var _ in Session.Avatars()) _avatarCount++;
        }

        void SyncPrims()
        {
            foreach (var (id, pos, scale, rot, tex) in Session.Prims())
            {
                var prim = Session.Prim(id);
                if (!_prims.ContainsKey(id))
                {
                    if (_prims.Count >= MaxPrims) break;
                    var go = _primPool.Count > 0 ? _primPool.Pop() : MakePrim();
                    go.SetActive(true);
                    go.transform.SetParent(_root, false);
                    _prims[id] = go;
                    PrimObjects[id] = go;
                    _primOrder.Enqueue(id);
                }
                var t = _prims[id].transform;
                t.position = ToUnity(pos);
                t.rotation = new Quaternion(-rot.X, rot.Z, -rot.Y, rot.W);

                // The ring decides the detail; past the far ring the object is not drawn at all.
                var ring = Lod != null ? Lod.Of(id) : Ring.Near;
                if (ring == Ring.Culled)
                {
                    if (_prims[id].activeSelf) _prims[id].SetActive(false);
                    continue;
                }
                if (!_prims[id].activeSelf) _prims[id].SetActive(true);
                var shadow = ring == Ring.Far ? UnityEngine.Rendering.ShadowCastingMode.Off
                                              : UnityEngine.Rendering.ShadowCastingMode.On;
                var mr = _prims[id].GetComponent<MeshRenderer>();
                if (mr && mr.shadowCastingMode != shadow) mr.shadowCastingMode = shadow;

                // A prim with real geometry carries its size in the vertices; a box needs a scale.
                var geo = Shapes != null ? Shapes.ForPrim(prim, ring) : null;
                var filter = _prims[id].GetComponent<MeshFilter>();
                if (geo?.Mesh != null)
                {
                    if (filter.sharedMesh != geo.Mesh)
                    {
                        filter.sharedMesh = geo.Mesh;
                        ApplyFaces(id, prim, geo, _prims[id].GetComponent<MeshRenderer>());
                    }
                    t.localScale = Vector3.one;
                }
                else
                {
                    t.localScale = new Vector3(Mathf.Max(0.05f, scale.X), Mathf.Max(0.05f, scale.Z), Mathf.Max(0.05f, scale.Y));
                    if (filter.sharedMesh != BoxMesh) filter.sharedMesh = BoxMesh;
                    if (tex != UUID.Zero) ApplyTexture(id, tex, _prims[id].GetComponent<MeshRenderer>().sharedMaterial);
                }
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

        // Every face of a real prim keeps its own texture: one material per submesh.
        void ApplyFaces(UUID primId, LibreMetaverse.Primitive prim, PrimGeometry geo, MeshRenderer r)
        {
            var faces = prim?.Textures;
            if (faces == null || geo.Mesh == null) return;
            var count = geo.Mesh.subMeshCount;
            var mats = new Material[count];
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            for (int i = 0; i < count; i++)
            {
                mats[i] = new Material(shader) { name = "prim face" };
                UUID tex = UUID.Zero;
                try
                {
                    var face = faces.GetFace((byte)i);
                    if (face != null && face.Valid) tex = face.TextureID;
                }
                catch { }
                if (tex != UUID.Zero) ApplyTexture(primId, tex, mats[i]);
            }
            r.sharedMaterials = mats;
        }

        static Mesh _boxMesh;
        static Mesh BoxMesh
        {
            get
            {
                if (_boxMesh != null) return _boxMesh;
                var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _boxMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);
                return _boxMesh;
            }
        }

        // A cached texture goes straight onto the material; a new one arrives later.
        void ApplyTexture(UUID id, UUID tex, Material mat)
        {
            if (mat == null) return;
            if (_texCache.TryGetValue(tex, out var cached) && cached)
            {
                mat.mainTexture = cached;
                return;
            }
            Textures?.Request(tex, LodRing.Near, t =>
            {
                if (!t) return;
                _texCache[tex] = t;
                if (mat != null) mat.mainTexture = t;
            });
        }
    }
}
