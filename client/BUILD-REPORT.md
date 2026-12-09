# Splat Viewer — build report

Unity 6 drives this project now: I ran the installed editor in batch mode, it compiled the
project, generated the URP settings, and finished clean. **0 compiler errors.**

```
Unity 6000.5.1f1  →  exit 0
Splat Viewer: project ready. Build with Splat Viewer > Build Android APK.
```

## What was wrong, and what I changed

| Problem | Cause | Fix |
|---|---|---|
| 36 errors in `com.unity.inputsystem` | Input System 1.11/1.14/1.15 all use `TreeViewItem`, `GetInstanceID`, `InstanceIDToObject`, which Unity **6.5 (6000.5)** removed | Dropped the Input System package; touch input is read with `UnityEngine.Input` and uGUI instead |
| `TMPro` not found | TextMeshPro is not a dependency in this project | `LoginScreen.cs` uses uGUI `Text` / `InputField` |
| `LodGroup` not found | Typo — the Unity type is `LODGroup` | Fixed in `WorldStreamer.cs` |
| `UnityWebRequest` not found | Built-in module not enabled | Added `com.unity.modules.unitywebrequest` |
| `ShadowResolution` ambiguous | URP has one of the same name | Qualified as `UnityEngine.ShadowResolution` |
| `activeColorSpace` read-only | Wrong API | `PlayerSettings.colorSpace` |
| `NamedBuildTarget` / `BuildTarget.Editor` | Missing `using UnityEditor.Build`; no `Editor` member | Fixed both editor scripts |
| **LibreMetaverse `CS1705`** | The NuGet DLL is built for **.NET 8**; Unity's Mono is .NET Standard 2.1 and cannot reference it | Rebuilt it as a netstandard2.1 assembly (`LibreMetaverseUnity.dll`) and hid the protocol behind `Net/IlSession.cs` |

## The new structure

```
client/Assets/Scripts/
  Net/SlSession.cs        login flow; compiles with or without the protocol library
  Net/IlSession.cs        the only file that touches LibreMetaverse, behind #if SPLAT_LIBREMETAVERSE
  Net/GatewayClient.cs    token handshake with the gateway
  World/TextureProxy.cs   SPTX textures from /tex, 4 uploads per frame
  World/WorldStreamer.cs  LOD rings 0–32 / 32–96 / 96–128 m
  World/MobileLighting.cs one sun, 2-cascade 24 m shadows, fog at 120 m
  UI/LoginScreen.cs       ToS gate, version, disclaimer, password never stored
  UI/SplatScreen.cs       540×960 page on the HUD's phone skin
  Editor/ProjectSetup.cs  URP asset, quality, build settings — runs itself on first open
  Editor/BuildAndroid.cs  IL2CPP / ARM64, Vulkan+GLES3, fresh viewer id per build
Assets/Scenes/Login.unity  wired: LoginScreen on a Login object
Assets/Scenes/World.unity  wired: camera+ViewerInput, Sun+MobileLighting, World, HudScreen
```

## Still open

- **The protocol library is stubbed out.** `LibreMetaverseUnity.dll` is in `Assets/Plugins/libremetaverse`
  but Unity did not expose it to the assembly, so `IlSession` compiled its stub. Login runs the gateway
  handshake and then reports "no protocol library in this build". Next step is getting the plugin
  imported correctly (or moving the protocol client to a native plugin).
- **No APK yet.** Android Build Support is installed; the build needs the plugin fix above plus a keystore.
- Proxy ships RGBA8, not ASTC — VRAM scales with resolution only.
