// Social Splat Mobile - takes the app from the login screen into the world.
//
// It is on the Login object, so the first scene has it. When the sign-in succeeds it loads the World
// scene, finds the viewer camera and wires the live session to it (WorldView, TextureProxy, camera
// rig). The session itself lives in PlayerSession, which survives the scene load.
using System.Threading.Tasks;
using SplatViewer.Net;
using SplatViewer.Input;
using SplatViewer.UI;
using SplatViewer.World;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SplatViewer
{
    public sealed class Boot : MonoBehaviour
    {
        public string WorldScene = "World";
        public int WorldBuildIndex = 1;

        LoginScreen _login;

        void Awake()
        {
            _login = GetComponent<LoginScreen>();
            if (_login == null) _login = gameObject.AddComponent<LoginScreen>();
            _login.OnLoggedIn = OnLoggedIn;
            _login.OnError = msg => Debug.LogWarning("Social Splat Mobile: " + msg);
        }

        void OnLoggedIn(LoginResult result)
        {
            Debug.Log($"Social Splat Mobile: in world as {result.Avatar} in {result.RegionName}");
            // Give the login screen a moment to show "In world as ..." before the world appears.
            _ = EnterWorld();
        }

        async Task EnterWorld()
        {
            LoadingScreen.Show("Entering " + (PlayerPrefs.GetString("splat.lastregion", "the world")));
            await Task.Delay(600);
            var load = SceneManager.LoadSceneAsync(WorldBuildIndex);
            if (load == null) { Debug.LogError($"Social Splat Mobile: {WorldScene} scene is not in the build."); return; }
            load.completed += _ => { WireWorld(); LoadingScreen.Progress(0.95f, "Rezzing your surroundings"); _ = HideWhenReady(); };
        }

        // Keep the loading screen up a few seconds so the first textures and avatars stream in behind it.
        async Task HideWhenReady() { await Task.Delay(4000); LoadingScreen.Hide(); }

        // The World scene has the camera, the sun and the HUD; this hands it the live session.
        void WireWorld()
        {
            var session = PlayerSession.Current?.Client;
            if (session == null) { Debug.LogError("Social Splat Mobile: no session to give the world."); return; }

            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
                go.transform.position = new Vector3(128, 3, 128);
            }

            var proxy = Object.FindAnyObjectByType<TextureProxy>();
            if (proxy == null) proxy = cam.gameObject.AddComponent<TextureProxy>();

            var view = Object.FindAnyObjectByType<WorldView>();
            if (view == null) view = new GameObject("WorldView").AddComponent<WorldView>();
            view.Session = session;
            view.Textures = proxy;
            view.Viewer = cam;

            // Lighting: key, fill, rim, sky gradient and a grade - the IMVU look on a phone.
            var light = Object.FindAnyObjectByType<ViewerLighting>();
            if (light == null) light = new GameObject("Lighting").AddComponent<ViewerLighting>();
            light.Level = Quality.Medium;

            // Device tuning: tier, frame rate, heat, battery, memory and data saver.
            var tuner = Object.FindAnyObjectByType<DeviceTuner>();
            if (tuner == null) tuner = new GameObject("Tuner").AddComponent<DeviceTuner>();
            tuner.Lighting = light;

            // The shape builder: real prim geometry, sculpts and mesh assets.
            var shapes = Object.FindAnyObjectByType<SplatViewer.World.ShapeBuilder>();
            if (shapes == null) shapes = new GameObject("Shapes").AddComponent<SplatViewer.World.ShapeBuilder>();
            shapes.Session = session;
            shapes.Textures = proxy;
            var worldView = Object.FindAnyObjectByType<SplatViewer.World.WorldView>();
            if (worldView != null) worldView.Shapes = shapes;

            // Detail that falls off with distance: the viewer's LOD rings.
            var lod = Object.FindAnyObjectByType<SplatViewer.World.LodRings>();
            if (lod == null) lod = new GameObject("LOD").AddComponent<SplatViewer.World.LodRings>();
            lod.Viewer = cam;
            var bodiesForLod = Object.FindAnyObjectByType<SplatViewer.Avatar.AvatarBodies>();
            if (bodiesForLod != null) bodiesForLod.Rings = lod;
            if (worldView != null) worldView.Lod = lod;

            // Avatars with their real bakes and proportions.
            var bodies = Object.FindAnyObjectByType<SplatViewer.Avatar.AvatarBodies>();
            if (bodies == null) bodies = new GameObject("AvatarBodies").AddComponent<SplatViewer.Avatar.AvatarBodies>();
            bodies.Session = session;
            bodies.Textures = proxy;
            bodies.Viewer = cam;

            // The shell: Aurora's shape on a phone - dock, top bar, sheets over the world.
            // The shell's Settings sheet changes the lighting level live.
            var shell = Object.FindAnyObjectByType<SplatViewer.UI.AppShell>();
            if (shell == null) shell = new GameObject("Shell").AddComponent<SplatViewer.UI.AppShell>();
            shell.Session = session;
            shell.Viewer = cam;
            shell.Lighting = light;
            shell.Bodies = bodies;                  // the home screen frames your own avatar

            // The two presets: the same world drawn two ways, chosen in Settings.
            var preset = Object.FindAnyObjectByType<SplatViewer.World.ViewerPreset>();
            if (preset == null) preset = new GameObject("Preset").AddComponent<SplatViewer.World.ViewerPreset>();
            preset.Lighting = light;
            preset.Cam = cam;
            preset.Current = SplatViewer.World.ViewerPreset.Load();
            preset.Apply();
            shell.Preset = preset;

            // Messaging: one centre for unread state, the banner at the top, the dock badge below.
            var center = Object.FindAnyObjectByType<SplatViewer.UI.MessageCenter>();
            if (center == null) center = shell.gameObject.AddComponent<SplatViewer.UI.MessageCenter>();
            center.Session = session;
            shell.Center = center;

            var banner = Object.FindAnyObjectByType<SplatViewer.UI.MessageBanner>();
            if (banner == null) banner = shell.gameObject.AddComponent<SplatViewer.UI.MessageBanner>();
            banner.Center = center;
            banner.Session = session;
            banner.Shell = shell;
            banner.Face = shell.Face;

            // The studio: build, create, photo and light, over the world.
            var studio = Object.FindAnyObjectByType<SplatViewer.UI.AvatarStudio>();
            if (studio == null) studio = shell.gameObject.AddComponent<SplatViewer.UI.AvatarStudio>();
            studio.Session = session;
            studio.Viewer = cam;
            studio.Shell = shell;
            studio.Bodies = bodies;
            studio.Face = shell.Face;
            shell.Studio = studio;

            // The camera rig: the stick walks the avatar and the camera follows it, third-person.
            var rig = cam.GetComponent<ViewerInput>();
            if (rig == null) rig = cam.gameObject.AddComponent<ViewerInput>();
            rig.Heading = () => cam.transform.eulerAngles.y * Mathf.Deg2Rad;
            rig.Move = (heading, flying, running) => session.SendMovement(heading, flying, running);
            rig.Jump = () => session.Jump();

            // The touch controls live in the shell so they share its canvas and its sheet state.
            shell.BuildControls(rig);
            shell.FollowTarget = cam.transform;

            // Put the camera behind the avatar, looking along the region.
            var me = session.Position;
            cam.transform.position = new Vector3(-me.X, me.Z + 2.2f, -me.Y);
            cam.transform.rotation = Quaternion.Euler(12f, 0f, 0f);
        }
    }
}
