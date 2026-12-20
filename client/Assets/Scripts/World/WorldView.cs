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

        float _nextScan, _nextTerrain;
        Material _primMat, _avatarMat, _groundMat, _waterMat;
        Transform _root, _waterPlane;
        Mesh _terrainMesh;
        MeshCollider _terrainCol;
        Texture2D _terrainTex;
        const int TerrainGrid = 32; // 32x32 quads (8 m step) across the 256 m region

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
            _groundMat.color = Color.white;
            _terrainTex = new Texture2D(TerrainGrid + 1, TerrainGrid + 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            _groundMat.mainTexture = _terrainTex;
            _waterMat = new Material(urp) { name = "SL Water" };
            _waterMat.color = new Color(0.08f, 0.36f, 0.56f, 0.72f);
            if (_waterMat.HasProperty("_Surface")) _waterMat.SetFloat("_Surface", 1f);
            if (_waterMat.HasProperty("_Blend")) _waterMat.SetFloat("_Blend", 0f);
            if (_waterMat.HasProperty("_SrcBlend")) _waterMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (_waterMat.HasProperty("_DstBlend")) _waterMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (_waterMat.HasProperty("_ZWrite")) _waterMat.SetInt("_ZWrite", 0);
            _waterMat.renderQueue = 3000;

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
            if (Time.time >= _nextTerrain)
            {
                _nextTerrain = Time.time + 2f;
                UpdateTerrain();
            }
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

        // The region floor: a 256 m heightmap mesh matching ToUnity (-X, Z, -Y) with MeshCollider
        // for click-to-move, updated as terrain patches stream in from the simulator.
        void BuildGround()
        {
            var go = new GameObject("Region terrain", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
            go.transform.SetParent(_root, false);
            _terrainMesh = new Mesh { name = "SL Terrain" };
            var verts = new Vector3[(TerrainGrid + 1) * (TerrainGrid + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[TerrainGrid * TerrainGrid * 6];
            var step = 256f / TerrainGrid;
            for (int gy = 0; gy <= TerrainGrid; gy++)
            {
                for (int gx = 0; gx <= TerrainGrid; gx++)
                {
                    var i = gy * (TerrainGrid + 1) + gx;
                    var sx = gx * step;
                    var sy = gy * step;
                    verts[i] = ToUnity(new SlVector3(sx, sy, 20f));
                    uvs[i] = new Vector2(gx / (float)TerrainGrid, gy / (float)TerrainGrid);
                }
            }
            int t = 0;
            for (int gy = 0; gy < TerrainGrid; gy++)
            {
                for (int gx = 0; gx < TerrainGrid; gx++)
                {
                    int a = gy * (TerrainGrid + 1) + gx;
                    int b = a + 1;
                    int c = a + (TerrainGrid + 1);
                    int d = c + 1;
                    tris[t++] = a; tris[t++] = d; tris[t++] = b;
                    tris[t++] = a; tris[t++] = c; tris[t++] = d;
                }
            }
            _terrainMesh.vertices = verts;
            _terrainMesh.uv = uvs;
            _terrainMesh.triangles = tris;
            _terrainMesh.RecalculateNormals();
            _terrainMesh.RecalculateBounds();
            go.GetComponent<MeshFilter>().sharedMesh = _terrainMesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = _groundMat;
            _terrainCol = go.GetComponent<MeshCollider>();
            _terrainCol.sharedMesh = _terrainMesh;
            PaintTerrain(verts, Session?.WaterHeight ?? 20f);

            var water = GameObject.CreatePrimitive(PrimitiveType.Quad);
            water.name = "Region water";
            water.transform.SetParent(_root, false);
            var col = water.GetComponent<Collider>();
            if (col) Destroy(col);
            water.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            water.transform.localScale = new Vector3(256f, 256f, 1f);
            water.transform.position = ToUnity(new SlVector3(128f, 128f, Session?.WaterHeight ?? 20f));
            water.GetComponent<Renderer>().sharedMaterial = _waterMat;
            _waterPlane = water.transform;
        }

        void PaintTerrain(Vector3[] verts, float waterH)
        {
            if (_terrainTex == null) return;
            var sand = new Color(0.66f, 0.60f, 0.44f);
            var grass = new Color(0.28f, 0.42f, 0.24f);
            var rock = new Color(0.45f, 0.43f, 0.40f);
            var snow = new Color(0.84f, 0.87f, 0.90f);
            int stride = TerrainGrid + 1;
            var cols = new Color[stride * stride];
            for (int gy = 0; gy < stride; gy++)
            {
                for (int gx = 0; gx < stride; gx++)
                {
                    int i = gy * stride + gx;
                    float rel = verts[i].y - waterH;
                    Color c;
                    if (rel < 2f) c = Color.Lerp(sand * 0.72f, sand, Mathf.Clamp01((rel + 4f) / 6f));
                    else if (rel < 16f) c = Color.Lerp(sand, grass, Mathf.Clamp01((rel - 2f) / 5f));
                    else if (rel < 34f) c = Color.Lerp(grass, rock, Mathf.Clamp01((rel - 16f) / 10f));
                    else c = Color.Lerp(rock, snow, Mathf.Clamp01((rel - 34f) / 12f));
                    cols[i] = c;
                }
            }
            _terrainTex.SetPixels(cols);
            _terrainTex.Apply(false, false);
        }

        void UpdateTerrain()
        {
            if (Session == null || _terrainMesh == null) return;
            var verts = _terrainMesh.vertices;
            var step = 256f / TerrainGrid;
            var changed = false;
            for (int gy = 0; gy <= TerrainGrid; gy++)
            {
                for (int gx = 0; gx <= TerrainGrid; gx++)
                {
                    var sx = Mathf.Clamp(Mathf.RoundToInt(gx * step), 0, 255);
                    var sy = Mathf.Clamp(Mathf.RoundToInt(gy * step), 0, 255);
                    if (!Session.TryTerrainHeight(sx, sy, out var h)) continue;
                    var i = gy * (TerrainGrid + 1) + gx;
                    if (Mathf.Abs(verts[i].y - h) > 0.05f)
                    {
                        verts[i].y = h;
                        changed = true;
                    }
                }
            }
            if (_waterPlane != null)
            {
                var wp = _waterPlane.position;
                var wh = Session.WaterHeight;
                if (Mathf.Abs(wp.y - wh) > 0.05f) _waterPlane.position = new Vector3(wp.x, wh, wp.z);
            }
            if (!changed) return;
            _terrainMesh.vertices = verts;
            _terrainMesh.RecalculateNormals();
            _terrainMesh.RecalculateBounds();
            if (_terrainCol) _terrainCol.sharedMesh = _terrainMesh;
            PaintTerrain(verts, Session.WaterHeight);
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
                    if (face != null && face.Valid)
                    {
                        tex = face.TextureID;
                        var col = new Color(face.RGBA.R, face.RGBA.G, face.RGBA.B, face.RGBA.A);
                        mats[i].color = col;
                        if (col.a < 0.99f)
                        {
                            if (mats[i].HasProperty("_Surface")) mats[i].SetFloat("_Surface", 1f);
                            if (mats[i].HasProperty("_SrcBlend")) mats[i].SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                            if (mats[i].HasProperty("_DstBlend")) mats[i].SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                            if (mats[i].HasProperty("_ZWrite")) mats[i].SetInt("_ZWrite", 0);
                            mats[i].renderQueue = 3000;
                        }
                        if (face.Shiny != LibreMetaverse.Shininess.None && mats[i].HasProperty("_Smoothness"))
                            mats[i].SetFloat("_Smoothness", (float)face.Shiny * 0.28f);
                        if (face.Glow > 0.01f || face.Fullbright)
                        {
                            mats[i].EnableKeyword("_EMISSION");
                            var strength = face.Fullbright ? Mathf.Max(0.85f, face.Glow * 2.5f) : face.Glow * 2.5f;
                            mats[i].SetColor("_EmissionColor", new Color(col.r, col.g, col.b, 1f) * strength);
                        }
                    }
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
