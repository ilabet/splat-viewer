// Splat Viewer - what people are doing.
//
// The sim never sends a rendered pose. It sends a list of animation UUIDs per avatar, and each
// animation is a BVH skeleton: per joint, keys over time for rotation and position, in the
// animation's own space, with the length of the animation and whether it loops. This class
// downloads those once, caches them, and plays the top-priority animation on a joint hierarchy so
// figures actually walk, stand, sit and gesture.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LibreMetaverse;
using SplatViewer.Net;
using UnityEngine;
using Quaternion = UnityEngine.Quaternion;
using Vector3 = UnityEngine.Vector3;
using UUID = LibreMetaverse.UUID;
using SlAnimation = LibreMetaverse.Animation;

namespace SplatViewer.Avatar
{
    // One decoded animation: joints, key times and length.
    public sealed class Clip
    {
        public UUID Id;
        public float Length = 1f;
        public bool Loop = true;
        public int Priority;
        public Joint[] Joints = Array.Empty<Joint>();

        public struct Joint
        {
            public string Name;
            public float[] RotationTimes;      // seconds
            public Quaternion[] Rotations;     // in the animation's own space
            public float[] PositionTimes;
            public Vector3[] Positions;
        }

        // The BVH decoder gives per-joint keys already sorted by time; this turns them into arrays
        // the player can index.
        public static Clip From(UUID id, BinBVHAnimationReader bvh)
        {
            if (bvh?.joints == null) return null;
            var clip = new Clip
            {
                Id = id,
                Length = Mathf.Max(0.1f, bvh.Length),
                Loop = bvh.Loop,
                Priority = bvh.Priority,
            };
            var list = new List<Joint>(bvh.joints.Length);
            foreach (var j in bvh.joints)
            {
                if (j == null) continue;
                var joint = new Joint { Name = j.Name };
                if (j.rotationkeys != null && j.rotationkeys.Length > 0)
                {
                    joint.RotationTimes = new float[j.rotationkeys.Length];
                    joint.Rotations = new Quaternion[j.rotationkeys.Length];
                    for (int i = 0; i < j.rotationkeys.Length; i++)
                    {
                        var k = j.rotationkeys[i];
                        joint.RotationTimes[i] = k.time;
                        // BVH writes X, Y, Z as Euler degrees in radians-per-axis order
                        var e = k.key_element;
                        joint.Rotations[i] = Quaternion.Euler(e.X * Mathf.Rad2Deg, e.Y * Mathf.Rad2Deg, e.Z * Mathf.Rad2Deg);
                    }
                }
                if (j.positionkeys != null && j.positionkeys.Length > 0)
                {
                    joint.PositionTimes = new float[j.positionkeys.Length];
                    joint.Positions = new Vector3[j.positionkeys.Length];
                    for (int i = 0; i < j.positionkeys.Length; i++)
                    {
                        var k = j.positionkeys[i];
                        joint.PositionTimes[i] = k.time;
                        joint.Positions[i] = new Vector3(k.key_element.X, k.key_element.Y, k.key_element.Z);
                    }
                }
                list.Add(joint);
            }
            clip.Joints = list.ToArray();
            return clip;
        }

        // Interpolated rotation of one joint at a time, or identity when it has no keys.
        public Quaternion RotationAt(int joint, float t)
        {
            var j = Joints[joint];
            if (j.RotationTimes == null || j.RotationTimes.Length == 0) return Quaternion.identity;
            return Sample(j.RotationTimes, j.Rotations, t, Quaternion.Slerp);
        }

        public Vector3 PositionAt(int joint, float t)
        {
            var j = Joints[joint];
            if (j.PositionTimes == null || j.PositionTimes.Length == 0) return Vector3.zero;
            return Sample(j.PositionTimes, j.Positions, t, Vector3.Lerp);
        }

        static T Sample<T>(float[] times, T[] values, float t, Func<T, T, float, T> lerp)
        {
            if (times.Length == 1 || t <= times[0]) return values[0];
            if (t >= times[times.Length - 1]) return values[values.Length - 1];
            int i = 1;
            while (i < times.Length && times[i] < t) i++;
            var span = times[i] - times[i - 1];
            var f = span <= 0f ? 0f : (t - times[i - 1]) / span;
            return lerp(values[i - 1], values[i], f);
        }
    }

    // Downloads and caches animation assets, and decides which one an avatar is playing.
    public sealed class AnimationLibrary
    {
        readonly Dictionary<UUID, Clip> _clips = new();
        readonly HashSet<UUID> _asked = new();
        IlSession _session;

        public AnimationLibrary(IlSession session) => _session = session;

        // The animation that wins: the highest priority in the avatar's list, which is how the
        // sim itself picks when several are playing.
        public Clip Resolve(IEnumerable<SlAnimation> playing)
        {
            if (playing == null) return null;
            Clip best = null;
            foreach (var a in playing)
            {
                if (a.AnimationID == UUID.Zero) continue;
                if (!_clips.TryGetValue(a.AnimationID, out var clip))
                {
                    Ask(a.AnimationID);
                    continue;
                }
                if (best == null || clip.Priority > best.Priority) best = clip;
            }
            return best;
        }

        void Ask(UUID id)
        {
            if (id == UUID.Zero || !_asked.Add(id)) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    var bytes = await _session.AnimationAsset(id, CancellationToken.None);
                    if (bytes == null || bytes.Length < 4) return;
                    var bvh = new BinBVHAnimationReader(bytes);
                    var clip = Clip.From(id, bvh);
                    if (clip != null) lock (_clips) _clips[id] = clip;
                }
                catch { /* an animation that will not decode is skipped */ }
            });
        }

        public bool Known(UUID id) { lock (_clips) return _clips.ContainsKey(id); }
    }
}
