// Splat Viewer - avatar detail.
//
// Your own avatar keeps desktop-level detail on the phone: Bento skeleton, fitted-mesh sliders and
// Bakes-on-Mesh at 512-1024 px. Everyone else is drawn at whatever the LOD ring allows, because a
// club with 40 avatars at desktop detail melts a phone.
//
// Bakes on Mesh: the grid composites skin, tattoos, layers and clothing into one 1024 px bake per
// avatar. We take that bake as-is for yourself and half-size it for other people.
using System.Collections.Generic;
using UnityEngine;

namespace SplatViewer.Avatar
{
    public sealed class AvatarDetail : MonoBehaviour
    {
        public bool IsSelf;
        public int BakeSize = 1024;            // own avatar
        public int OtherBakeSize = 512;        // everyone else
        public SkinnedMeshRenderer[] Skinned;
        public MaterialPropertyBlock Block;

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

        void Awake() => Block ??= new MaterialPropertyBlock();

        public void ApplySelf()
        {
            IsSelf = true;
            foreach (var r in Skinned)
            {
                if (!r) continue;
                r.updateWhenOffscreen = false;         // stops per-frame bounds work in crowds
                r.skinnedMotionVectors = false;
                r.quality = SkinQuality.Bone4;         // Bone4: the cheap route, still fitted
            }
            SetBakeResolution(BakeSize);
            setShadows(true);
        }

        public void ApplyOther()
        {
            IsSelf = false;
            foreach (var r in Skinned)
            {
                if (!r) continue;
                r.updateWhenOffscreen = false;
                r.skinnedMotionVectors = false;
                r.quality = SkinQuality.Bone2;
            }
            SetBakeResolution(OtherBakeSize);
            setShadows(false);                          // other people never cast real-time shadows
        }

        public void SetBakeResolution(int px)
        {
            foreach (var r in Skinned)
            {
                if (!r || !r.sharedMaterial) continue;
                var tex = r.sharedMaterial.GetTexture(BaseMap);
                if (tex && tex.width > px) tex.filterMode = FilterMode.Bilinear; // the proxy already downscaled it
                r.GetPropertyBlock(Block);
                Block.SetFloat("_BakeSize", px);
                r.SetPropertyBlock(Block);
            }
        }

        void setShadows(bool on)
        {
            foreach (var r in Skinned)
                if (r) r.shadowCastingMode = on
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // Fitted mesh: Second Life sends the bone sliders; we pass them to the skinned rig as it is.
        public void ApplyFittedMeshSkeleton(Transform bentoRoot, IReadOnlyDictionary<string, float> sliders)
        {
            if (!bentoRoot || sliders == null) return;
            foreach (var kv in sliders)
            {
                var bone = bentoRoot.Find(kv.Key);
                if (!bone) continue;
                bone.localScale = Vector3.one * Mathf.Lerp(0.5f, 1.5f, Mathf.InverseLerp(-1f, 1f, kv.Value));
            }
        }
    }
}
