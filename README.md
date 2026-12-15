# Splat Viewer — mobile Second Life viewer for Social Splat

A full 3D Second Life viewer for Android, with the Social Splat HUD screen built in.
Ported from the plan: Unity + URP Forward+, LibreMetaverse, a cloud asset proxy, LOD ring
streaming, Roblox-style controls, IMVU-mobile-level polish.

**This software is not provided or supported by Linden Lab, the makers of Second Life.**

---

## What is here

| Path | What it is |
|---|---|
| `api/` | The Social Splat **viewer gateway** (.NET 8, LibreMetaverse). Issues login tokens, records which avatar is online, publishes the viewer identity. **Never receives a password.** |
| `client/` | The **Unity app** (Unity 6, URP). Login screen, world streaming, avatar detail, mobile lighting, controls, the HUD screen, the phone-skin shader, and the one-click Android build. |
| `ci/` | Batch-mode helpers: run the Unity tests, build without Unity Hub. |
| `PLAN.md` | How each part of the plan maps to its file, and what is still left. |
| `POLICY.md` | The Linden Lab third-party viewer checklist this build follows, item by item, with file references. |

## Deploy the gateway

The mobile viewer logs in to Second Life from the phone; the gateway only adds a login
token, a texture proxy and the online bookkeeping the web HUD reads. It deploys as a
container: see [DEPLOY-RAILWAY.md](DEPLOY-RAILWAY.md).

```
railway.json + Dockerfile  ->  build api/Server.csproj on .NET 8, health check /health
```

## Quick start (server)

```bash
cd api
dotnet run --urls http://0.0.0.0:8080
curl -s localhost:8080/health
```

Deploy the same way you deploy the site; point the app's **Gateway URL** at it (default
`https://viewer.socialsplat.online`).

Texture proxy: `GET /tex?url=<asset URL>&w=256&fmt=astc` returns a `SPTX` payload (RGBA8 today, the
phone picks ASTC/ETC2); only Second Life hosts are fetched, redirects are followed only within them,
and results are cached on disk. `GET /tex/formats` lists what it supports, and
`dotnet run -- --selftest` runs the proxy's tests.

## Quick start (Android build)

1. Unity 6 (`6000.x`) with **Android Build Support** (SDK, NDK, OpenJDK) and the Android module.
2. Open `client/` in Unity. It pulls URP, Input System and uGUI from `Packages/manifest.json`.
3. Drop in your phone skin: a texture with the screen area marked, and `SplatViewer/HudScreen` material
   using it as `_SkinTex` (`_ScreenRect` positions the screen; see `Assets/Shaders/HudScreen.shader`).
4. Build without the editor:
   ```bash
   "C:/Program Files/Unity/Hub/Editor/6000.5.1f1/Editor/Unity.exe" -batchmode -quit \
     -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.Build
   ```
   The APK lands in `client/Build/Android/`. Every build stamps a **new viewer identifier** and
   bumps the version code, as Linden Lab requires.

There is no prebuilt APK in this repository: it needs Unity's Android toolchain (roughly 6 GB) on the
machine that builds it, and signing keys that are yours alone.

## First run

1. Sign in with your Second Life name and password. The app asks for the grid's login token from the
   gateway, then sends **your** credentials to Linden Lab directly. The password is never stored and
   never leaves the phone.
2. Accept the Terms of Service once (Linden Lab requires it before the first login).
3. You land in world. The phone HUD in your hand shows socialsplat.online/hud-screen, the same page
   your in-world HUD media prim shows.

## Controls

- **Hybrid** (default): left thumbstick to walk, push fully to run; drag the right side to orbit;
  tap the ground to walk there.
- **Thumbstick only**: fixed stick, Jump / Fly / Sit / Touch buttons.
- **Click to move**: tap terrain or a prim, a ring shows the target.
- Drag any button in the layout editor; opacity, size, pinned side and mode save to JSON on the device.
- A paired gamepad or keyboard hides the touch layer and rebinds through the Input System.

## Rendering

- URP Forward+, Linear colour, Vulkan then GLES3, ASTC/ETC2 textures.
- LOD rings: 0–32 m full, 32–96 m simplified (256 px), 96–128 m impostor, beyond that unloaded.
- Only the nearest 8 avatars keep full Bento/BOM detail; crowds past 32 drop to flat detail.
- One directional sun/moon, 2-cascade shadows to 24 m, flat ambient at night, fog closing at 120 m.
- Textures come through the proxy at 128/256/512 px by LOD ring (`client/Assets/Scripts/World/TextureProxy.cs`).

## Unity project state (6000.5.1f1)

The project compiles clean in Unity 6.5 and builds an installable APK (see `client/BUILD-REPORT.md`).

```sh
sh ci/fetch-libremetaverse.sh                      # LibreMetaverse DLLs into Assets/Plugins
Unity -batchmode -quit -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.Build
```

- **No Input System package.** Unity 6000.5 removed the `TreeViewItem`/`InstanceID` APIs that every
  published Input System version still uses, so the package does not compile. Touch is read with
  `UnityEngine.Input` and uGUI.
- **LibreMetaverse uses its net481 build.** The netstandard2.1 build references
  `Microsoft.Extensions.Logging.Abstractions` 10, which Unity's netstandard 2.1 profile (8.0) refuses
  with CS1705; the net481 build has the same API and loads in Unity's Mono.
- **The login screen builds its own widgets** when the scene has none, so the app is usable straight
  from a fresh scene.

### What the app does today

`Login` scene: name, password, ToS, sign in (password goes only to Linden Lab). `Boot` then loads
`World`, which shows the region floor, every avatar in the sim as a name-tagged figure, every
primitive as a textured box, a chat line list, a say box and a teleport box (`Region/x/y/z`), and
streams your position to the grid at 10 Hz.

