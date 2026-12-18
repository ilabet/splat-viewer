// Splat Viewer - detail that falls off with distance.
//
// A region holds thousands of objects and a phone cannot draw them all at full detail. This is the
// viewer's LOD ring system, the same idea the desktop viewers use:
//
//   Near   (0-30 m)     high detail, 512 px textures, shadows on, mesh high_lod
//   Mid    (30-70 m)    medium detail, 256 px, shadows on, mesh medium_lod
//   Far    (70-140 m)   low detail, 128 px, no shadows, mesh low_lod
//   Beyond 140 m        not drawn at all
//
// Every object is given the ring it belongs to once a second (not every frame), and only objects
// that change ring are touched. Geometry and textures are cached per ring, so walking away and back
// costs nothing: the medium mesh is still there when you return.
using System;
using System.Collections.Generic;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.World
{
    public enum Ring { Near, Mid, Far, Culled }

    public sealed class LodRings : MonoBehaviour
    {
        public Camera Viewer;
        public float Near = 30f;
        public float Mid = 70f;
        public float Far = 140f;
        public float TickInterval = 0.5f;

        readonly Dictionary<UUID, Ring> _ring = new();

        public event Action<UUID, Ring> Changed;

        float _next;

        void Update()
        {
            if (Viewer == null || Time.time < _next) return;
            _next = Time.time + TickInterval;
            var at = Viewer.transform.position;
            foreach (var kv in WorldView.PrimObjects)
            {
                var go = kv.Value;
                if (go == null) continue;
                var d = Vector3.Distance(at, go.transform.position);
                var ring = d < Near ? Ring.Near
                         : d < Mid ? Ring.Mid
                         : d < Far ? Ring.Far
                         : Ring.Culled;
                if (_ring.TryGetValue(kv.Key, out var had) && had == ring) continue;
                _ring[kv.Key] = ring;
                Changed?.Invoke(kv.Key, ring);
            }
        }

        public Ring Of(UUID id) => _ring.TryGetValue(id, out var r) ? r : Ring.Near;

        public static int TextureSize(Ring ring) => ring switch
        {
            Ring.Near => 512,
            Ring.Mid => 256,
            Ring.Far => 128,
            _ => 0,
        };

        public static int AvatarDetail(Ring ring) => ring switch
        {
            Ring.Near => 2,
            Ring.Mid => 1,
            _ => 0,
        };
    }
}
