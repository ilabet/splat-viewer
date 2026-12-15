// Social Splat Mobile - your own avatar, on the home screen.
//
// The home screen has to answer one question before anything else: "what do I look like in here?"
// A card that says PEOPLE 12 here cannot. So the home screen puts your avatar in a render texture
// and draws that where the feature card used to be: it is the one thing on the screen that is
// always about you, and it is the same body the world draws, so what you see is what other people
// see.
//
// The camera is a copy of the player's own, taken off the stack: it lives on its own layer, it is
// only enabled while the home screen is up, and it never draws the world, so nothing else changes.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UUID = LibreMetaverse.UUID;

namespace SplatViewer.UI
{
    public sealed class AvatarPreview : MonoBehaviour
    {
        public Camera Viewer;                       // the player's camera, used only for its field of view
        public Transform Target;                    // the local avatar, followed every frame
        public int Layer = 30;                      // a layer of its own, so nothing but the avatar is drawn
        public int Width = 512;
        public int Height = 640;

        Camera _camera;
        RenderTexture _texture;
        RawImage _image;
        float _yaw;

        public RenderTexture Texture => _texture;

        // Build the camera and the picture of it. Safe to call twice: the second call only re-attaches
        // the picture to whatever it is asked to fill.
        public RawImage Attach(Transform parent)
        {
            if (_camera == null) Build();

            var go = new GameObject("avatar preview", typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);

            _image = go.GetComponent<RawImage>();
            _image.texture = _texture;
            _image.raycastTarget = false;
            _image.enabled = false;
            return _image;
        }

        public void Show(bool on)
        {
            if (_image != null) _image.enabled = on;
            if (_camera != null) _camera.enabled = on;
        }

        // Drag on the picture to turn the avatar, the way you turn a card in a character picker.
        public void Turn(float degrees) { _yaw = Mathf.Repeat(_yaw + degrees, 360f); }

        void Build()
        {
            var go = new GameObject("Avatar Preview Camera", typeof(Camera));
            go.transform.SetParent(transform, false);
            _camera = go.GetComponent<Camera>();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            // The brand grey, so the picture reads as a card rather than a hole in the screen.
            _camera.backgroundColor = new Color(0.18f, 0.18f, 0.19f, 1f);
            _camera.cullingMask = 1 << Layer;
            _camera.fieldOfView = 32f;
            _camera.nearClipPlane = 0.05f;
            _camera.farClipPlane = 12f;
            _camera.allowHDR = false;
            _camera.allowMSAA = true;
            _camera.depth = -10;            // drawn before the world, which never sees it
            _camera.enabled = false;

            _texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "avatar preview",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear,
            };
            _texture.Create();
            _camera.targetTexture = _texture;
        }

        void LateUpdate()
        {
            if (_camera == null || Target == null || !_camera.enabled) return;

            // Frame the avatar from the waist up, three-quarter on, so the face and the shape both
            // read at card size. The head is about 1.75 m up on a classic Second Life body.
            var at = Target.position;
            var look = at + new Vector3(0f, 1.55f, 0f);
            var q = Quaternion.Euler(0f, Target.eulerAngles.y + _yaw + 22f, 0f);
            _camera.transform.position = look + q * new Vector3(0f, 0.22f, -2.35f);
            _camera.transform.rotation = Quaternion.LookRotation(look - _camera.transform.position, Vector3.up);
            if (Viewer != null && Viewer.fieldOfView > 1f) _camera.fieldOfView = Viewer.fieldOfView * 0.55f;
        }

        // Put every renderer under the avatar on the preview layer, and give them back when asked.
        // The list is remembered so a body that is rebuilt (a rebake, a change of shape) can be
        // caught again by calling this once more.
        readonly List<Renderer> _moved = new List<Renderer>();

        public void Lend()
        {
            if (Target == null) return;
            foreach (var r in Target.GetComponentsInChildren<Renderer>(true))
            {
                if (r.gameObject.layer == Layer) continue;
                r.gameObject.layer = Layer;
                _moved.Add(r);
            }
        }

        public void Return()
        {
            foreach (var r in _moved) if (r != null) r.gameObject.layer = 0;
            _moved.Clear();
        }

        void OnDestroy()
        {
            Return();
            if (_camera != null) Destroy(_camera.gameObject);
            if (_texture != null) { _texture.Release(); Destroy(_texture); }
        }
    }
}
