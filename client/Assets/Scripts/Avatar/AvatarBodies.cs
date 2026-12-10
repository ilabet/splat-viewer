// Splat Viewer - what other people look like.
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
            (AvatarTextureIndex.HeadBaked, "head"),
            (AvatarTextureIndex.UpperBaked, "torso"),
            (AvatarTextureIndex.LowerBaked, "legs"),
            (AvatarTextureIndex.EyesBaked, "eyes"),
            (AvatarTextureIndex.SkirtBaked, "skirt"),
            (AvatarTextureIndex.HairBaked, "hair"),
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
        }

        void Start()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _skin = new Material(shader) { name = "Avatar skin", color = new Color(0.82f, 0.68f, 0.58f) };
            _hair = new Material(shader) { name = "Avatar hair", color = new Color(0.28f, 0.2f, 0.16f) };
            if (Session != null)
            {
                Session.Appearance += OnAppearance;
                Session.AvatarGone += id => Drop(id);
            }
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

        Look GetOrMake(UUID id)
        {
            if (_looks.TryGetValue(id, out var l)) return l;
            l = new Look { Data = new AvatarLook { Id = id } };
            _looks[id] = l;
            return l;
        }

        void Drop(UUID id)
        {
            if (!_looks.TryGetValue(id, out var l)) return;
            if (l.Root) { l.Root.SetActive(false); _pool.Push(l.Root); }
            _looks.Remove(id);
        }

        // ---- the figure ---------------------------------------------------------------------
        void Rebuild(Look l)
        {
            if (l.Root == null)
            {
                l.Root = _pool.Count > 0 ? _pool.Pop() : MakeRig(l);
                l.Root.SetActive(true);
            }
            var t = l.Root.transform;
            var height = l.Data.Height;
            var leg = height * (0.42f + 0.08f * (l.Data.LegLength - 0.5f));
            var torso = height * (0.30f + 0.06f * (l.Data.TorsoLength - 0.5f));
            var head = height * (0.13f + 0.04f * (l.Data.HeadSize - 0.5f));
            var girth = 0.85f + 0.5f * l.Data.BodyFat;
            var shoulder = 0.16f * height * girth * (1f + 0.12f * l.Data.Muscle);

            Set(l, "legs", new Vector3(shoulder * 1.5f, leg, shoulder * 1.1f), new Vector3(0, leg * 0.5f, 0));
            Set(l, "torso", new Vector3(shoulder * 2f, torso, shoulder * 1.2f), new Vector3(0, leg + torso * 0.5f, 0));
            Set(l, "head", new Vector3(head * 0.9f, head, head * 0.9f), new Vector3(0, leg + torso + head * 0.5f, 0));
            Set(l, "hair", new Vector3(head * 0.95f, head * 0.55f, head * 0.95f), new Vector3(0, leg + torso + head * 0.92f, 0));
            if (l.Tag) l.Tag.transform.localPosition = new Vector3(0, leg + torso + head + 0.35f, 0);
        }

        void Set(Look l, string part, Vector3 size, Vector3 at)
        {
            if (!l.Parts.TryGetValue(part, out var r) || r == null)
            {
                var go = part == "head" ? GameObject.CreatePrimitive(PrimitiveType.Sphere)
                         : part == "hair" ? GameObject.CreatePrimitive(PrimitiveType.Sphere)
                         : GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.name = part;
                go.transform.SetParent(l.Root.transform, false);
                var col = go.GetComponent<Collider>();
                if (col) Destroy(col);
                go.GetComponent<Renderer>().sharedMaterial = part == "hair" ? _hair : _skin;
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
            var tag = new GameObject("name");
            tag.transform.SetParent(root.transform, false);
            l.Tag = tag.AddComponent<TextMesh>();
            l.Tag.characterSize = 0.12f;
            l.Tag.fontSize = 48;
            l.Tag.anchor = TextAnchor.MiddleCenter;
            l.Tag.color = Color.white;
            return root;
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
                l.Tag.gameObject.SetActive(near);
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
        // A worn item is a prim; the sim sends its own object update once it is worn. Until the
        // viewer draws prims itself, an attachment is shown as a marker at its attachment point.
        readonly Dictionary<UUID, GameObject> _markers = new();
        Material _markerMat;

        void LateUpdate()
        {
            if (Session == null) return;
            if (!_markerMat)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                _markerMat = new Material(shader) { name = "Attachment", color = new Color(0.85f, 0.72f, 0.3f) };
            }
            foreach (var l in _looks.Values)
            {
                if (l.Root == null || !l.Root.activeInHierarchy) continue;
                foreach (var att in l.Data.Attachments)
                {
                    if (_markers.ContainsKey(att.AttachmentID)) continue;
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "attachment";
                    Destroy(go.GetComponent<Collider>());
                    go.transform.SetParent(l.Root.transform, false);
                    go.transform.localScale = new Vector3(0.12f, 0.12f, 0.12f);
                    go.transform.localPosition = AttachmentPointFor(att.AttachmentPoint, l.Data.Height);
                    go.GetComponent<Renderer>().sharedMaterial = _markerMat;
                    _markers[att.AttachmentID] = go;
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
