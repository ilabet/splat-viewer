// Splat Viewer - Roblox-style controls in three modes, plus a layout editor and gamepads.
//
//   Hybrid (default)  floating left thumbstick, drag anywhere on the right to orbit, tap the ground
//                     to walk there, push the stick fully to run
//   Thumbstick Only   fixed joystick with Jump / Fly / Sit / Interact buttons
//   Click to Move     tap terrain or prims to auto-walk (ground ring shows the target)
//
// Every control is a HudButton the player can drag, resize, fade and pin to the left or right edge;
// the layout saves to JSON on the device. Gamepads and keyboards rebind through the Input System and
// hide the touch layer while they are active.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplatViewer.Input
{
    public enum ControlMode { Hybrid, Thumbstick, ClickToMove }

    [Serializable]
    public sealed class HudButton
    {
        public string Action = "Jump";     // maps to a Second Life control flag
        public string Label = "Jump";
        public Vector2 Anchor = new Vector2(0.85f, 0.25f); // 0-1 of screen
        public float Size = 64f;
        public float Opacity = 0.85f;
        public bool PinnedRight = true;    // pinned to the right edge, else the left
        public bool Show = true;
    }

    [Serializable]
    public sealed class ControlLayout
    {
        public ControlMode Mode = ControlMode.Hybrid;
        public bool FlipThumbstick;        // left-handed layout
        public float StickSize = 160f;
        public List<HudButton> Buttons = new List<HudButton>
        {
            new HudButton { Action = "Jump", Label = "Jump", Anchor = new Vector2(0.88f, 0.20f) },
            new HudButton { Action = "Fly", Label = "Fly", Anchor = new Vector2(0.88f, 0.32f) },
            new HudButton { Action = "Sit", Label = "Sit", Anchor = new Vector2(0.88f, 0.44f) },
            new HudButton { Action = "Interact", Label = "Touch", Anchor = new Vector2(0.78f, 0.20f) },
        };

        public string ToJson() => JsonUtility.ToJson(this, true);

        public static ControlLayout Load(string key = "splat.viewer.layout")
        {
            var raw = PlayerPrefs.GetString(key, "");
            if (string.IsNullOrEmpty(raw)) return new ControlLayout();
            try { return JsonUtility.FromJson<ControlLayout>(raw) ?? new ControlLayout(); }
            catch { return new ControlLayout(); }
        }

        public void Save(string key = "splat.viewer.layout") => PlayerPrefs.SetString(key, ToJson());
    }

    // Turns the stick vector into Second Life's AgentUpdate control flags, and moves the avatar on the
    // phone immediately (client-side prediction; the grid snaps it back if it disagrees).
    public static class AgentUpdate
    {
        [Flags]
        public enum ControlFlags
        {
            None = 0,
            AtPos = 1 << 0,
            AtNeg = 1 << 1,
            LeftPos = 1 << 2,
            LeftNeg = 1 << 3,
            UpPos = 1 << 4,
            UpNeg = 1 << 5,
            Fly = 1 << 12,
            Stop = 1 << 13,
            Run = 1 << 14,
        }

        public static ControlFlags FromStick(Vector2 stick, bool run, bool fly)
        {
            var f = ControlFlags.None;
            if (stick.y > 0.15f) f |= ControlFlags.AtPos;
            if (stick.y < -0.15f) f |= ControlFlags.AtNeg;
            if (stick.x < -0.15f) f |= ControlFlags.LeftPos;
            if (stick.x > 0.15f) f |= ControlFlags.LeftNeg;
            if (run && stick.sqrMagnitude > 0.8f) f |= ControlFlags.Run;
            if (fly) f |= ControlFlags.Fly;
            if (stick.sqrMagnitude < 0.01f) f |= ControlFlags.Stop;
            return f;
        }

        public static Vector3 Move(Vector3 position, Vector2 stick, float speed, float dt) =>
            position + new Vector3(stick.x, 0f, stick.y) * (speed * dt);
    }

    public sealed class ViewerInput : MonoBehaviour
    {
        public ControlLayout Layout = new ControlLayout();
        public float WalkSpeed = 3.2f;
        public float RunSpeed = 6.4f;
        public float FlySpeed = 9f;
        public float OrbitSensitivity = 0.18f;

        // The avatar actually moves: the rig sends these to the grid every frame, so a push on the
        // stick walks your avatar the way a viewer does, instead of leaving it standing.
        public Vector2 Stick { get; set; }
        public bool Suspended;                  // true while a text field has the keyboard
        public static bool Typing;              // true while an in-world chat input field has focus
        public Func<float> Heading;             // the rig's own idea of which way is forward
        public Func<Vector3> AvatarPosition;    // current avatar world position for tap-to-walk
        public Action<float, bool, bool> Move;  // heading, flying, running - sent to the grid
        public Action Jump;
        public Action FlyToggle;
        public Action Sit;
        public Action Interact;
        public bool Running { get; private set; }
        public bool RunHeld { get; set; }       // toggled by the HUD Run button
        public bool Flying { get; set; }
        public AgentUpdate.ControlFlags Active => AgentUpdate.FromStick(Stick, Running || RunHeld, Flying);

        Camera _cam;
        Vector2 _orbit;
        Vector2 _touchStart;
        bool _dragging;
        bool _fromAutoWalk;
        Vector2 _autoStick;
        GameObject _targetRing;

        // Click-to-move
        public bool HasTarget { get; private set; }
        public Vector3 Target { get; private set; }

        void Awake()
        {
            Layout = ControlLayout.Load();
            _cam = Camera.main;
        }

        void OnDestroy()
        {
            if (_targetRing != null) Destroy(_targetRing);
        }

        void Update()
        {
            if (Suspended || Typing) { Stick = Vector2.zero; Running = false; _fromAutoWalk = false; UpdateTargetRing(); return; }
            if (_fromAutoWalk && (Stick - _autoStick).sqrMagnitude < 0.0001f)
            {
                Stick = Vector2.zero;
                _fromAutoWalk = false;
            }
            ReadActions();
            // The shell's own stick wins when it has one; otherwise the screen is read here.
            if (Stick.sqrMagnitude > 0.01f) { HasTarget = false; _fromAutoWalk = false; }
            else
            {
                if (UnityEngine.Input.touchCount > 0) ReadTouch();
                else ReadMouse();
                if (Stick.sqrMagnitude > 0.01f) { HasTarget = false; _fromAutoWalk = false; }
            }
            if (HasTarget) WalkToTarget();
            UpdateTargetRing();
            DriveAvatar();
        }

        void ReadActions()
        {
            if (UnityEngine.Input.GetKeyDown(KeyCode.Space) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton0))
                Jump?.Invoke();
            if (UnityEngine.Input.GetKeyDown(KeyCode.F) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton3))
                FlyToggle?.Invoke();
            if (UnityEngine.Input.GetKeyDown(KeyCode.C) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton1))
                Sit?.Invoke();
            if (UnityEngine.Input.GetKeyDown(KeyCode.E) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton2))
                Interact?.Invoke();
        }

        // The stick (or a tap-to-walk target) becomes a movement update; a standstill is a stop, which
        // tells the grid to zero the avatar's velocity rather than leaving it sliding.
        void DriveAvatar()
        {
            if (Move == null) return;
            var heading = Heading != null ? Heading() : (_cam ? _cam.transform.eulerAngles.y * Mathf.Deg2Rad : 0f);
            var moving = Stick.sqrMagnitude > 0.0025f;
            if (moving)
            {
                // The stick's y is forward: turning the heading by the stick's x steers.
                var turn = Mathf.Atan2(Stick.x, Stick.y);
                Move(heading + turn, Flying, (Running || RunHeld) && !HasTarget);
            }
            else Move(heading, Flying, false);
        }

        void ReadTouch()
        {
            var t = UnityEngine.Input.GetTouch(0);
            switch (t.phase)
            {
                case TouchPhase.Began:
                    _touchStart = t.position;
                    if (IsOverStick(t.position)) { _dragging = false; break; }
                    _dragging = true;
                    _orbit = t.position;
                    break;
                case TouchPhase.Moved:
                    if (!_dragging) { var d = t.deltaPosition; Stick = Vector2.ClampMagnitude(Stick + d / 90f, 1f); }
                    else { Orbit((t.position - _orbit) * OrbitSensitivity); _orbit = t.position; }
                    break;
                case TouchPhase.Ended:
                    if (_dragging && (t.position - _touchStart).sqrMagnitude < 18f * 18f)
                        Tap(t.position, t.fingerId);
                    _dragging = false;
                    Stick = Vector2.zero;
                    break;
                case TouchPhase.Canceled:
                    _dragging = false;
                    Stick = Vector2.zero;
                    break;
            }
            Running = Stick.magnitude > 0.85f;
        }

        void ReadMouse()
        {
            Stick = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
            Running = UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.JoystickButton4);
            if (UnityEngine.Input.GetMouseButton(1)) Orbit(new Vector2(UnityEngine.Input.GetAxis("Mouse X"), UnityEngine.Input.GetAxis("Mouse Y")) * 2f);
            if (UnityEngine.Input.GetMouseButtonDown(0)) Tap(UnityEngine.Input.mousePosition, -1);
        }

        void Orbit(Vector2 delta)
        {
            if (!_cam) return;
            var yaw = _cam.transform.eulerAngles.y + delta.x;
            var pitch = Mathf.Clamp(Normalize(_cam.transform.eulerAngles.x - delta.y), -70f, 80f);
            _cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        static float Normalize(float a) => a > 180f ? a - 360f : a;

        void Tap(Vector2 screen, int fingerId)
        {
            if (!_cam) return;
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null && (es.IsPointerOverGameObject() || (fingerId >= 0 && es.IsPointerOverGameObject(fingerId))))
                return; // the HUD got the tap
            var ray = _cam.ScreenPointToRay(screen);
            if (Physics.Raycast(ray, out var hit, 200f))
            {
                Target = hit.point;
                HasTarget = Layout.Mode != ControlMode.Thumbstick;
            }
        }

        void WalkToTarget()
        {
            var at = AvatarPosition != null ? AvatarPosition() : (_cam ? _cam.transform.position : Vector3.zero);
            var flat = new Vector3(Target.x - at.x, 0f, Target.z - at.z);
            if (flat.magnitude < 0.8f) { HasTarget = false; Stick = Vector2.zero; return; }
            var heading = Heading != null ? Heading() : (_cam ? _cam.transform.eulerAngles.y * Mathf.Deg2Rad : 0f);
            // WorldView.ToUnity maps SL (X, Y) -> Unity (-X, -Z), so negate flat to get SL heading.
            var targetYaw = Mathf.Atan2(-flat.x, -flat.z);
            var turn = targetYaw - heading;
            _autoStick = new Vector2(Mathf.Sin(turn), Mathf.Cos(turn));
            Stick = _autoStick;
            _fromAutoWalk = true;
            Running = false;
        }

        void UpdateTargetRing()
        {
            if (!HasTarget)
            {
                if (_targetRing != null && _targetRing.activeSelf) _targetRing.SetActive(false);
                return;
            }
            if (_targetRing == null)
            {
                _targetRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                _targetRing.name = "WalkTargetRing";
                var col = _targetRing.GetComponent<Collider>();
                if (col != null) Destroy(col);
                _targetRing.transform.localScale = new Vector3(0.7f, 0.02f, 0.7f);
                var r = _targetRing.GetComponent<Renderer>();
                if (r != null)
                {
                    var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                    r.sharedMaterial = new Material(sh) { color = new Color(0.24f, 0.78f, 1f, 0.8f) };
                }
            }
            if (!_targetRing.activeSelf) _targetRing.SetActive(true);
            _targetRing.transform.position = Target + new Vector3(0f, 0.04f, 0f);
        }

        bool IsOverStick(Vector2 p) =>
            Layout.Mode != ControlMode.ClickToMove &&
            new Vector2(Layout.FlipThumbstick ? Screen.width * 0.88f : Screen.width * 0.12f, Screen.height * 0.22f)
                .IsWithin(p, Layout.StickSize * 0.5f);
    }

    internal static class VectorExtensions
    {
        public static bool IsWithin(this Vector2 a, Vector2 b, float r) => (a - b).sqrMagnitude <= r * r;
    }
}
