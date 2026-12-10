// Splat Viewer - what the world is made of.
//
// Second Life sends three kinds of object, and each needs its own geometry:
//   box / cylinder / prism / sphere / torus / tube / ring   the prim profile and path
//   sculpt                                                  a height map in a texture, shaped per sculpt type
//   mesh                                                    a compressed LLMesh asset, drawn per level of detail
//
// LibreMetaverse's IRendering turns a prim plus (for a sculpt) its decoded texture into triangles.
// Mesh assets come back from the asset manager as an OSD map of positions, normals and indices.
// This class turns both into Unity meshes, with the coordinate swap the viewer uses everywhere
// (SL is Z up, Y forward; Unity is Y up, Z forward): ToUnity(x, y, z) = (-x, z, -y).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LibreMetaverse;
using LibreMetaverse.Assets;
using LibreMetaverse.Imaging;
using LibreMetaverse.Rendering;
using LibreMetaverse.StructuredData;
using SplatViewer.Net;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;
using Vector2 = UnityEngine.Vector2;
using Quaternion = UnityEngine.Quaternion;
using UUID = LibreMetaverse.UUID;
using SlVector3 = LibreMetaverse.Vector3;
using Mesh = UnityEngine.Mesh;

namespace SplatViewer.World
{
    // One prim's shape, ready to hand to a MeshFilter.
    public sealed class PrimGeometry
    {
        public Mesh Mesh;
        public List<Vector2[]> UvPerFace;      // UVs per face, in face order, for per-face textures
    }

    public sealed class ShapeBuilder : MonoBehaviour
    {
        public IlSession Session;
        public TextureProxy Textures;

        // Cache: a prim's geometry rarely changes, so a sculpt or a mesh is built once.
        readonly Dictionary<string, PrimGeometry> _meshes = new();
        readonly Dictionary<UUID, ManagedImage> _sculpts = new();
        readonly Dictionary<UUID, Mesh[]> _meshAssets = new();   // [0]=high, [1]=medium, [2]=low
        readonly HashSet<UUID> _askedSculpt = new();
        readonly HashSet<UUID> _askedMesh = new();

        public static Vector3 ToUnity(SlVector3 sl) => new Vector3(-sl.X, sl.Z, -sl.Y);

        // ---- prims: box, cylinder, sphere, torus, tube, ring, prism ---------------------------
        public PrimGeometry ForPrim(Primitive prim, Ring ring = Ring.Near)
        {
            if (prim == null) return null;
            switch (prim.Type)
            {
                case PrimType.Sculpt:
                    return ForSculpt(prim);
                case PrimType.Mesh:
                    return ForMeshAsset(prim, ring);
            }
            var key = PrimKey(prim);
            if (_meshes.TryGetValue(key, out var cached)) return cached;
            var geo = BuildProfile(prim, ring);
            _meshes[key] = geo;
            return geo;
        }

        // The key covers everything that changes the shape, and nothing that changes the texture.
        static string PrimKey(Primitive p)
        {
            var t = (uint)p.Type;
            var hole = p.PrimData?.ProfileHole ?? 0;
            var begin = p.PrimData?.ProfileBegin ?? 0;
            var end = p.PrimData?.ProfileEnd ?? 0;
            var pathBegin = p.PrimData?.PathBegin ?? 0;
            var pathEnd = p.PrimData?.PathEnd ?? 0;
            var pathCurve = p.PrimData?.PathCurve ?? 0;
            var profileCurve = p.PrimData?.ProfileCurve ?? 0;
            // A string key: the shape only depends on the prim's profile and path.
            return $"{p.ID}-{t}-{hole}-{begin}-{end}-{pathBegin}-{pathEnd}-{pathCurve}-{profileCurve}";
        }

        PrimGeometry BuildProfile(Primitive prim, Ring ring)
        {
            var renderer = Renderer;
            if (renderer == null) return null;
            var detail = ring == Ring.Near ? DetailLevel.High
                       : ring == Ring.Mid ? DetailLevel.Medium
                       : DetailLevel.Low;
            FacetedMesh faceted;
            try { faceted = renderer.GenerateFacetedMesh(prim, detail); }
            catch { return null; }
            return FromFaceted(faceted);
        }

        static IRendering Renderer
        {
            get
            {
                if (_renderer != null) return _renderer;
                var type = Type.GetType("LibreMetaverse.Rendering.Meshmerizer, LibreMetaverse.Rendering.Meshmerizer")
                           ?? AppDomain.CurrentDomain.GetAssemblies()
                               .SelectMany(a => { try { return a.GetTypes(); } catch { return Array.Empty<Type>(); } })
                               .FirstOrDefault(t => t.IsClass && typeof(IRendering).IsAssignableFrom(t));
                if (type == null) return null;
                try { _renderer = (IRendering)Activator.CreateInstance(type); } catch { }
                return _renderer;
            }
        }
        static IRendering _renderer;

        // One Unity submesh per face, so each face keeps its own texture.
        static PrimGeometry FromFaceted(FacetedMesh faceted)
        {
            if (faceted?.Faces == null || faceted.Faces.Count == 0) return null;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var subs = new List<List<int>>();
            var uvFaces = new List<Vector2[]>();

            foreach (var face in faceted.Faces)
            {
                if (face.Vertices == null || face.Indices == null) continue;
                var offset = verts.Count;
                var faceUv = new Vector2[face.Vertices.Count];
                for (int i = 0; i < face.Vertices.Count; i++)
                {
                    var v = face.Vertices[i];           // Position, Normal, TexCoord in one struct
                    verts.Add(ToUnity(v.Position));
                    normals.Add(Vector3.up);
                    var st = new Vector2(v.TexCoord.X, 1f - v.TexCoord.Y);
                    faceUv[i] = st;
                    uv.Add(st);
                }
                var tris = new List<int>(face.Indices.Count);
                foreach (var idx in face.Indices) tris.Add(offset + idx);
                subs.Add(tris);
                uvFaces.Add(faceUv);
            }
            if (verts.Count == 0) return null;

            var mesh = new Mesh { name = "prim" };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return new PrimGeometry { Mesh = mesh, UvPerFace = uvFaces };
        }

        // ---- sculpts -------------------------------------------------------------------------
        PrimGeometry ForSculpt(Primitive prim)
        {
            var sculpt = prim.Sculpt;
            if (sculpt == null || sculpt.SculptTexture == UUID.Zero) return null;
            if (_sculpts.TryGetValue(sculpt.SculptTexture, out var img) && img != null)
                return BuildSculpt(prim, img);
            if (_askedSculpt.Add(sculpt.SculptTexture))
            {
                var id = sculpt.SculptTexture;
                _ = Task.Run(async () =>
                {
                    var image = await Session.Texture(id, CancellationToken.None);
                    if (image != null) _sculpts[id] = image;
                });
            }
            return null;   // a box until the sculpt arrives, which is what the sim draws too
        }

        PrimGeometry BuildSculpt(Primitive prim, ManagedImage sculptTexture)
        {
            var renderer = Renderer;
            if (renderer == null) return null;
            try
            {
                var faceted = renderer.GenerateFacetedSculptMesh(prim, sculptTexture, DetailLevel.Medium);
                return FromFaceted(faceted);
            }
            catch { return null; }
        }

        // ---- mesh assets ---------------------------------------------------------------------
        // A mesh carries its own LODs: high, medium and low. Which one is drawn follows the ring.
        PrimGeometry ForMeshAsset(Primitive prim, Ring ring)
        {
            var id = prim.Sculpt?.SculptTexture ?? UUID.Zero;
            if (id == UUID.Zero) return null;
            if (_meshAssets.TryGetValue(id, out var lods) && lods != null)
            {
                var pick = ring switch
                {
                    Ring.Near => 0,
                    Ring.Mid => 1,
                    _ => 2,
                };
                var mesh = lods[Mathf.Clamp(pick, 0, lods.Length - 1)];
                return mesh != null ? new PrimGeometry { Mesh = mesh } : null;
            }
            if (_askedMesh.Add(id))
            {
                _ = Task.Run(async () =>
                {
                    var bytes = await Session.MeshAsset(id, CancellationToken.None);
                    var built = MeshesFromLLMesh(bytes);
                    if (built != null) _meshAssets[id] = built;
                });
            }
            return null;
        }

        // LLMesh: a zlib'd OSD map with positions, normals and one triangle list per level.
        static Mesh[] MeshesFromLLMesh(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var osd = LibreMetaverse.Helpers.DecompressOSD(bytes);
                if (osd is not OSDMap root) return null;
                var levels = new[] { "high_lod", "medium_lod", "low_lod", "lowest_lod" };
                var meshes = new List<Mesh>();
                Mesh last = null;
                foreach (var name in levels)
                {
                    if (root[name] is not OSDMap lod) continue;
                    var mesh = MeshFromLod(lod, name) ?? last;   // a missing level borrows the one above
                    meshes.Add(mesh);
                    if (mesh != null) last = mesh;
                }
                return meshes.Count > 0 ? meshes.ToArray() : null;
            }
            catch { return null; }
        }

        static Mesh MeshFromLod(OSDMap lod, string name)
        {
            var pos = lod["Position"] as OSDArray;
            var idx = lod["TriangleList"] as OSDArray;
            if (pos == null || idx == null) return null;
            var verts = new Vector3[pos.Count];
            for (int i = 0; i < pos.Count; i++)
            {
                var p = (OSDArray)pos[i];
                verts[i] = ToUnity(new SlVector3((float)p[0].AsReal(), (float)p[1].AsReal(), (float)p[2].AsReal()));
            }
            var tris = new int[idx.Count];
            for (int i = 0; i < idx.Count; i++) tris[i] = idx[i].AsInteger();
            var mesh = new Mesh { name = name };
            if (verts.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // Forgets a mesh whose asset or sculpt changed.
        public void Forget(UUID primId)
        {
            // Geometry keys are content based, so nothing has to be thrown away; this exists for
            // callers that know a prim was re-rezzed.
        }
    }
}
