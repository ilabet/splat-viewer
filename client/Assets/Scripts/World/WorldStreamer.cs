// Splat Viewer - what the phone draws.
//
// Two jobs: stream only what is near the avatar (SL regions are 256 m x 256 m and a club can hold
// hundreds of avatars), and keep club crowds at phone frame rates.
//
// LOD rings, measured from the camera:
//   0-32 m     full geometry, full-resolution textures, own+nearest avatars at full Bento detail
//   32-96 m    1-2 LOD steps down, 256 px textures, avatars simplified
//   96-128 m   lowest LOD / billboard impostor
//   > 128 m    unloaded (the region keeps them server-side; walk closer and they stream back)
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplatViewer.World
{
    public enum LodRing { Near = 0, Mid = 1, Far = 2, Culled = 3 }

    [System.Serializable]
    public sealed class LodSettings
    {
        public float NearDistance = 32f;
        public float MidDistance = 96f;
        public float CullDistance = 128f;
        public float UpdateInterval = 0.35f;      // seconds between re-buckets
        public int FullDetailAvatars = 8;         // the nearest few keep full Bento mesh + 1024 px skin
        public int ImpostorAfter = 32;            // beyond this many visible avatars, far ones go flat
    }

    public sealed class StreamedObject : MonoBehaviour
    {
        public string SlId;
        public int FullLod;
        public float Radius;
        public Renderer[] Renderers;
        public LodGroup Lod;                       // optional Unity LOD group for meshes we import
        public bool IsAvatar;
        public LodRing Ring = LodRing.Culled;

        public void Apply(LodRing ring)
        {
            if (Ring == ring) return;
            Ring = ring;
            var active = ring != LodRing.Culled;
            foreach (var r in Renderers)
                if (r) r.enabled = active;
            if (Lod)
            {
                Lod.enabled = active;
                // Unity picks the LOD level from the camera distance; our ring only gates it.
            }
            setShadows(ring == LodRing.Near);
        }

        void setShadows(bool on)
        {
            foreach (var r in Renderers)
                if (r) r.shadowCastingMode = on ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }
    }

    [DefaultExecutionOrder(50)]
    public sealed class WorldStreamer : MonoBehaviour
    {
        public Transform Viewer;                   // the camera rig
        public LodSettings Settings = new LodSettings();
        public int VisibleAvatars { get; private set; }
        public int CulledObjects { get; private set; }

        readonly List<StreamedObject> _objects = new List<StreamedObject>();
        float _next;

        public void Register(StreamedObject o)
        {
            if (o && !_objects.Contains(o)) _objects.Add(o);
        }

        public void Unregister(StreamedObject o) => _objects.Remove(o);

        void Update()
        {
            if (!Viewer) return;
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Settings.UpdateInterval;

            var eye = Viewer.position;
            var avatars = 0;
            var culled = 0;

            // Far-to-near so the closest avatars claim the full-detail budget first.
            _objects.Sort((a, b) =>
                (a.transform.position - eye).sqrMagnitude.CompareTo((b.transform.position - eye).sqrMagnitude));

            foreach (var o in _objects)
            {
                if (!o) continue;
                var d = Vector3.Distance(o.transform.position, eye) - o.Radius;
                LodRing ring;
                if (d <= Settings.NearDistance) ring = LodRing.Near;
                else if (d <= Settings.MidDistance) ring = LodRing.Mid;
                else if (d <= Settings.CullDistance) ring = LodRing.Far;
                else ring = LodRing.Culled;

                if (o.IsAvatar)
                {
                    if (ring != LodRing.Culled) avatars++;
                    // Only the nearest few keep full detail; the rest drop a step to hold frame rate.
                    if (ring == LodRing.Near && avatars > Settings.FullDetailAvatars) ring = LodRing.Mid;
                    if (ring != LodRing.Culled && avatars > Settings.ImpostorAfter) ring = LodRing.Far;
                }
                if (ring == LodRing.Culled) culled++;
                o.Apply(ring);
            }

            VisibleAvatars = avatars;
            CulledObjects = culled;
        }

        // Region streaming: ask the grid for the 3x3 regions around us and drop the rest.
        public static bool InStreamedRegion(Vector3 a, Vector3 b, float range) =>
            Vector3.SqrMagnitude(a - b) <= range * range;
    }
}
