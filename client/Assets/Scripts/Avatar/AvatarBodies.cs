// Social Splat Mobile - what other people look like.
//
// The grid does not send a mesh for an avatar. It sends a texture entry (one baked texture per body
// region), a list of visual parameters (height, body shape, face) and a list of attachments. This
// class turns that into something a phone can draw:
//   - a body whose proportions come from the visual parameters that matter at a distance
//   - the baked skin texture, fetched through the proxy and mapped per body region
//   - an attachment marker per worn item, placed at its attachment point
//
// Bakes are the key: an avatar's skin, clothes and shape are pre-baked into a handful of textures by
// the grid, so a viewer never needs the wearables themselves to show someone.
using System;
using System.Collections.Generic;
using LibreMetaverse;
using SplatViewer.Net;
using UnityEngine;
using UnityEngine.UI;
using SplatViewer.World;
using Vector3 = UnityEngine.Vector3;
using Vector2 = UnityEngine.Vector2;
using Material = UnityEngine.Material;
using Quaternion = UnityEngine.Quaternion;
using UUID = LibreMetaverse.UUID;
using SlVector3 = LibreMetaverse.Vector3;
using TextureEntryFace = LibreMetaverse.Primitive.TextureEntryFace;
using Attachment = LibreMetaverse.Avatar.Attachment;

namespace SplatViewer.Avatar
{
    // One avatar's look, as the sim last described it.
    public sealed class AvatarLook
    {
        public UUID Id;
        public string Name;
        public TextureEntryFace[] Faces;     // per face: the baked texture for that body region
        public TextureEntryFace DefaultFace;
        public float Height = 1.8f;
        public float BodyFat = 0.5f;
        public float Muscle = 0.5f;
        public float HeadSize = 0.5f;
        public float BreastSize = 0.5f;
        public float TorsoLength = 0.5f;
        public float LegLength = 0.5f;
        public List<Attachment> Attachments = new();
        public bool HasBody;                 // false until an appearance packet arrives

        // The body regions the viewer maps to its body parts. Each is one baked texture on a face.
        public static readonly (AvatarTextureIndex index, string part)[] Regions =
        {
            (AvatarTextureIndex.HeadBaked, "mHead"),
            (AvatarTextureIndex.UpperBaked, "mTorso"),
            (AvatarTextureIndex.LowerBaked, "mPelvis"),
            (AvatarTextureIndex.EyesBaked, "mHead"),
            (AvatarTextureIndex.SkirtBaked, "mPelvis"),
            (AvatarTextureIndex.HairBaked, "mSkull"),
        };

        public UUID TextureFor(AvatarTextureIndex index)
        {
            if (Faces == null) return UUID.Zero;
            var i = (int)index;
            if (i < 0 || i >= Faces.Length || Faces[i] == null || !Faces[i].Valid) return UUID.Zero;
            return Faces[i].TextureID;
        }
    }

    // Turns visual parameters into the few numbers the body mesh uses.
    public static class VisualShape
    {
        // Second Life visual parameter ids (avatar_lad.xml). Only the ones that read at phone distance.
        const int HeightId = 33, BodyFatId = 105, MuscleId = 106, HeadSizeId = 31,
                  BreastId = 107, TorsoId = 155, LegsId = 157;

        public static AvatarLook Apply(AvatarLook look, IReadOnlyDictionary<int, float> vp)
        {
            if (vp == null) return look;
            float Get(int id, float fallback) =>
                vp.TryGetValue(id, out var v) ? Mathf.Clamp01(v / 255f) : fallback;
            look.Height = 1.45f + Get(HeightId, 0.5f) * 0.75f;          // 1.45 m .. 2.20 m
            look.BodyFat = Get(BodyFatId, 0.5f);
            look.Muscle = Get(MuscleId, 0.5f);
            look.HeadSize = Get(HeadSizeId, 0.5f);
            look.BreastSize = Get(BreastId, 0.5f);
            look.TorsoLength = Get(TorsoId, 0.5f);
            look.LegLength = Get(LegsId, 0.5f);
            return look;
        }
    }

    // Builds and updates the figures in the world from AvatarLooks.
    public sealed class AvatarBodies : MonoBehaviour
    {
        public IlSession Session;
        public TextureProxy Textures;
        public Camera Viewer;
        public int MaxAvatars = 64;
        public float NameTagDistance = 40f;
        public SplatViewer.World.LodRings Rings;      // distance decides how much of a body is drawn

        readonly Dictionary<UUID, Look> _looks = new();
        readonly Stack<GameObject> _pool = new();
        readonly Dictionary<UUID, Material[]> _mats = new();
        Material _skin, _hair;

        sealed class Look
        {
            public AvatarLook Data = new();
            public GameObject Root;
            public readonly Dictionary<string, Renderer> Parts = new();
            public TextMesh Tag;
            public bool Textured;
            public AnimationLibrary Clips;
            public Clip Playing;
            public float ClipStart;
            public readonly Dictionary<UUID, (GameObject go, Vector3 at, Vector3 scale, UnityEngine.Quaternion rot)> Worn = new();
        }

        // The body is drawn with a skin shader: a fake subsurface term so light passes through the
        // silhouette instead of stopping dead at it, a soft fresnel rim, and a sheen that keeps the
        // baked skin from looking like plastic. This is most of why an avatar reads as a person.
        public float SkinSheen = 0.35f;
        public float SkinRim = 0.55f;
        public float SkinSoftness = 0.65f;

        void Start()
        {
            var shader = Shader.Find("SplatViewer/Skin") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _skin = new Material(shader) { name = "Avatar skin", color = new Color(0.82f, 0.68f, 0.58f) };
            _hair = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? shader)
            { name = "Avatar hair", color = new Color(0.28f, 0.2f, 0.16f) };
            SetSkin();
            if (Session != null)
            {
                Session.Appearance += OnAppearance;
                Session.Animations += OnAnimations;
                Session.AvatarGone += id => Drop(id);
            }
        }

        public void SetSkin()
        {
            if (_skin == null) return;
            if (_skin.HasProperty("_Sheen")) _skin.SetFloat("_Sheen", SkinSheen);
            if (_skin.HasProperty("_Rim")) _skin.SetFloat("_Rim", SkinRim);
            if (_skin.HasProperty("_Softness")) _skin.SetFloat("_Softness", SkinSoftness);
        }

        // ---- what the sim tells us ---------------------------------------------------------
        void OnAppearance(AvatarLook look)
        {
            if (look == null) return;
            var l = GetOrMake(look.Id);
            var hadBody = l.Data.HasBody;
            var old = l.Data;
            look.Attachments = old.Attachments;          // attachments arrive on their own
            l.Data = look;
            if (!hadBody) Rebuild(l);                    // first appearance: body parts appear
            Apply(l);
        }

        public void Attachments(UUID id, List<Attachment> list)
        {
            var l = GetOrMake(id);
            l.Data.Attachments = list ?? new List<Attachment>();
            Apply(l);
        }

        void OnAnimations(UUID id, List<LibreMetaverse.Animation> list)
        {
            var l = GetOrMake(id);
            l.Clips ??= new AnimationLibrary(Session);
            var clip = l.Clips.Resolve(list);
            if (clip == null || clip == l.Playing) return;
            l.Playing = clip;
            l.ClipStart = Time.time;
        }

        Look GetOrMake(UUID id)
        {
            if (_looks.TryGetValue(id, out var l)) return l;
            l = new Look { Data = new AvatarLook { Id = id } };
            _looks[id] = l;
            return l;
        }

        // Where a given avatar's body is in the world, or null if it is not drawn (not here yet, or
        // too far to be worth drawing). The home screen uses this to frame your own avatar.
        public Transform RootOf(UUID id)
        {
            return _looks.TryGetValue(id, out var l) && l.Root != null ? l.Root.transform : null;
        }

        void Drop(UUID id)
        {
            if (!_looks.TryGetValue(id, out var l)) return;
            if (l.Root) { l.Root.SetActive(false); _pool.Push(l.Root); }
            _looks.Remove(id);
        }

        // ---- the figure ---------------------------------------------------------------------
        // How much of a body to draw: near keeps every part, mid keeps the torso and head, far is a
        // single silhouette, so a crowd stays readable and a phone stays cool.
        int DetailFor(Look l)
        {
            if (Rings == null || l.Root == null) return 2;
            return SplatViewer.World.LodRings.AvatarDetail(Rings.Of(l.Data.Id));
        }

        void Rebuild(Look l)
        {
            if (l.Root == null)
            {
                l.Root = _pool.Count > 0 ? _pool.Pop() : MakeRig(l);
                l.Root.SetActive(true);
                l.Tag = l.Root.GetComponentInChildren<TextMesh>(true);
                var tap = l.Root.GetComponentInChildren<AvatarTap>(true);
                if (tap) tap.Id = l.Data.Id;
            }
            var t = l.Root.transform;
            var height = l.Data.Height;
            var leg = height * (0.42f + 0.08f * (l.Data.LegLength - 0.5f));
            var torso = height * (0.30f + 0.06f * (l.Data.TorsoLength - 0.5f));
            var head = height * (0.13f + 0.04f * (l.Data.HeadSize - 0.5f));
            var girth = 0.85f + 0.5f * l.Data.BodyFat;
            var shoulder = 0.16f * height * girth * (1f + 0.12f * l.Data.Muscle);

            // Part names are the BVH joint names, so the animation player finds them directly.
            var hipY = leg;
            var shY = leg + torso * 0.86f;
            var armLen = torso * 0.52f;
            var limbW = shoulder * 0.42f;
            var legW = shoulder * 0.52f;

            Set(l, "mPelvis", new Vector3(shoulder * 1.4f, torso * 0.32f, shoulder * 1.0f), new Vector3(0, hipY, 0));
            Set(l, "mTorso", new Vector3(shoulder * 1.9f, torso * 0.78f, shoulder * 1.15f), new Vector3(0, leg + torso * 0.52f, 0));
            Set(l, "mHead", new Vector3(head * 0.9f, head, head * 0.9f), new Vector3(0, leg + torso + head * 0.5f, 0));
            Set(l, "mSkull", new Vector3(head * 0.95f, head * 0.55f, head * 0.95f), new Vector3(0, leg + torso + head * 0.92f, 0));

            // Articulated limbs using SL BVH joint names so walk/sit/gesture clips bend arms & legs.
            Set(l, "mShoulderLeft",  new Vector3(limbW, armLen, limbW), new Vector3(-shoulder * 1.15f, shY - armLen * 0.45f, 0));
            Set(l, "mElbowLeft",     new Vector3(limbW * 0.85f, armLen * 0.92f, limbW * 0.85f), new Vector3(-shoulder * 1.15f, shY - armLen * 1.35f, 0));
            Set(l, "mShoulderRight", new Vector3(limbW, armLen, limbW), new Vector3( shoulder * 1.15f, shY - armLen * 0.45f, 0));
            Set(l, "mElbowRight",    new Vector3(limbW * 0.85f, armLen * 0.92f, limbW * 0.85f), new Vector3( shoulder * 1.15f, shY - armLen * 1.35f, 0));
            Set(l, "mHipLeft",       new Vector3(legW, leg * 0.52f, legW), new Vector3(-shoulder * 0.48f, leg * 0.74f, 0));
            Set(l, "mKneeLeft",      new Vector3(legW * 0.85f, leg * 0.50f, legW * 0.85f), new Vector3(-shoulder * 0.48f, leg * 0.25f, 0));
            Set(l, "mHipRight",      new Vector3(legW, leg * 0.52f, legW), new Vector3( shoulder * 0.48f, leg * 0.74f, 0));
            Set(l, "mKneeRight",     new Vector3(legW * 0.85f, leg * 0.50f, legW * 0.85f), new Vector3( shoulder * 0.48f, leg * 0.25f, 0));

            if (l.Tag) l.Tag.transform.parent.localPosition = new Vector3(0, leg + torso + head + 0.32f, 0);
        }

        void Set(Look l, string part, Vector3 size, Vector3 at)
        {
            if (!l.Parts.TryGetValue(part, out var r) || r == null)
            {
                var go = part == "mHead" || part == "mSkull" ? GameObject.CreatePrimitive(PrimitiveType.Sphere)
                         : GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.name = part;
                go.transform.SetParent(l.Root.transform, false);
                var col = go.GetComponent<Collider>();
                if (col) Destroy(col);
                go.GetComponent<Renderer>().sharedMaterial = part == "mSkull" ? _hair : _skin;
                r = go.GetComponent<Renderer>();
                l.Parts[part] = r;
            }
            r.transform.localScale = size;
            r.transform.localPosition = at;
        }

        GameObject MakeRig(Look l)
        {
            var root = new GameObject("Avatar");
            root.transform.SetParent(transform, false);

            // The name plate: a soft dark pill behind white text, so a name reads over any world and
            // never looks like a debug label. It turns to face the camera every frame.
            var tag = new GameObject("name");
            tag.transform.SetParent(root.transform, false);
            var plate = tag.AddComponent<MeshRenderer>();
            plate.sharedMaterial = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"))
            { color = SplatViewer.UI.Theme.Plate, name = "name plate" };
            plate.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            plate.receiveShadows = false;
            var quad = tag.AddComponent<MeshFilter>();
            quad.sharedMesh = PlateMesh();
            tag.transform.localScale = new Vector3(1.6f, 0.34f, 1f);

            var text = new GameObject("text");
            text.transform.SetParent(tag.transform, false);
            text.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            l.Tag = text.AddComponent<TextMesh>();
            l.Tag.characterSize = 0.22f;
            l.Tag.fontSize = 48;
            l.Tag.anchor = TextAnchor.MiddleCenter;
            l.Tag.color = new Color(1f, 1f, 1f, 0.95f);

            // A collider on the plate means a tap on a name is a tap on that person.
            var hit = tag.AddComponent<BoxCollider>();
            hit.size = new Vector3(1f, 1f, 0.2f);
            var target = tag.AddComponent<AvatarTap>();
            target.Id = l.Data.Id;
            return root;
        }

        static Mesh _plate;
        static Mesh PlateMesh()
        {
            if (_plate != null) return _plate;
            _plate = new Mesh { name = "plate" };
            _plate.vertices = new[] { new Vector3(-0.5f,-0.5f,0), new Vector3(0.5f,-0.5f,0),
                                      new Vector3(-0.5f,0.5f,0), new Vector3(0.5f,0.5f,0) };
            _plate.uv = new[] { new Vector2(0,0), new Vector2(1,0), new Vector2(0,1), new Vector2(1,1) };
            _plate.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            _plate.RecalculateNormals();
            return _plate;
        }

        // Position, name and the baked textures.
        void Apply(Look l)
        {
            if (l.Root == null) return;
            var av = Session?.AvatarState(l.Data.Id);
            if (av.HasValue)
            {
                var (name, pos) = av.Value;
                if (!string.IsNullOrEmpty(name)) l.Data.Name = name;
                l.Root.transform.position = WorldView.ToUnity(pos);
            }
            if (l.Tag)
            {
                l.Tag.text = l.Data.Name ?? "Avatar";
                var near = !Viewer || Vector3.Distance(Viewer.transform.position, l.Root.transform.position) < NameTagDistance;
                var plate = l.Tag.transform.parent.gameObject;
                if (plate.activeSelf != near) plate.SetActive(near);
                if (near && Viewer)
                {
                    // Billboard: the plate always faces the camera, so a name is never edge-on.
                    var to = Viewer.transform.position - plate.transform.position;
                    plate.transform.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
                    var d = to.magnitude;
                    var s = Mathf.Clamp(d * 0.06f, 0.7f, 2.2f);
                    plate.transform.localScale = new Vector3(s, s * 0.21f, 1f);
                }
            }

            // Distance detail: the head and torso are always drawn, the rest only when near.
            var detail = DetailFor(l);
            foreach (var kv in l.Parts)
            {
                if (kv.Value == null) continue;
                var keep = detail >= 2 || kv.Key == "mHead" || kv.Key == "mSkull" || kv.Key == "mTorso";
                if (kv.Value.gameObject.activeSelf != keep) kv.Value.gameObject.SetActive(keep);
            }

            if (!l.Data.HasBody) return;
            if (!l.Textured)
            {
                l.Textured = true;
                FetchBakes(l);
            }
        }

        // One proxy request per body region; the same texture usually serves several parts.
        void FetchBakes(Look l)
        {
            foreach (var (index, part) in AvatarLook.Regions)
            {
                var tex = l.Data.TextureFor(index);
                if (tex == UUID.Zero) continue;
                var target = part;
                Textures?.Request(tex, LodRing.Mid, t =>
                {
                    if (!t || !l.Parts.TryGetValue(target, out var r) || r == null) return;
                    var m = new Material(r.sharedMaterial) { mainTexture = t };
                    r.sharedMaterial = m;
                });
            }
        }

        // ---- attachments --------------------------------------------------------------------
        // A worn item is a prim the sim sends like any other, but its position is the wearer's own
        // space, so it is parented to the wearer's figure and drawn with the item's real size and
        // texture. Items without a prim yet show nothing; the marker is gone.
        void SyncWorn()
        {
            if (Session == null) return;
            var live = new HashSet<UUID>();
            foreach (var (id, wearer, point, offset, scale, rot, tex) in Session.Worn())
            {
                if (!_looks.TryGetValue(wearer, out var l) || l.Root == null) continue;
                live.Add(id);
                if (!l.Worn.TryGetValue(id, out var item) || item.go == null)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "worn";
                    Destroy(go.GetComponent<Collider>());
                    go.transform.SetParent(l.Root.transform, false);
                    var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    go.GetComponent<Renderer>().sharedMaterial = new Material(shader);
                    if (tex != UUID.Zero)
                    {
                        var target = go;
                        Textures?.Request(tex, LodRing.Mid, t =>
                        {
                            if (!t || !target) return;
                            target.GetComponent<Renderer>().sharedMaterial.mainTexture = t;
                        });
                    }
                }
                // The sim's offset is in the wearer's frame, in SL's axes; the figure is upright in
                // Unity's, so it is converted the same way the body parts are.
                item = (item.go, WorldView.ToUnity(offset) - WorldView.ToUnity(SlVector3.Zero),
                        new Vector3(Mathf.Max(0.02f, scale.X), Mathf.Max(0.02f, scale.Z), Mathf.Max(0.02f, scale.Y)),
                        new Quaternion(-rot.X, rot.Z, -rot.Y, rot.W));
                l.Worn[id] = item;
            }
            // Anything no longer worn is returned to the pool of nothing.
            foreach (var l in _looks.Values)
            {
                List<UUID> gone = null;
                foreach (var kv in l.Worn)
                    if (!live.Contains(kv.Key)) (gone ??= new List<UUID>()).Add(kv.Key);
                if (gone == null) continue;
                foreach (var id in gone)
                {
                    if (l.Worn[id].go) Destroy(l.Worn[id].go);
                    l.Worn.Remove(id);
                }
            }
        }

        // The twelve attachment points, in the figure's own space.
        static Vector3 AttachmentPointFor(byte point, float height) => point switch
        {
            1 => new Vector3(0, height * 0.92f, 0),                       // chest
            2 => new Vector3(-0.16f, height * 0.80f, 0),                  // skull
            3 => new Vector3(0.16f, height * 0.80f, 0),                   // left shoulder
            4 => new Vector3(-0.16f, height * 0.80f, 0),                  // right shoulder
            5 => new Vector3(0.25f, height * 0.52f, 0),                   // left hand
            6 => new Vector3(-0.25f, height * 0.52f, 0),                  // right hand
            7 => new Vector3(0.22f, height * 0.42f, 0),                   // left hip
            8 => new Vector3(-0.22f, height * 0.42f, 0),                  // right hip
            9 => new Vector3(0, height * 0.45f, 0),                       // pelvis
            10 => new Vector3(0, height * 0.30f, 0),                      // spine
            11 => new Vector3(0, height * 0.70f, 0),                      // neck
            12 => new Vector3(0, height * 0.35f, 0),                      // groin
            _ => new Vector3(0, height * 0.5f, 0),
        };
    }
}
