# Splat Viewer — plan, and where each piece lives

Goal: a full 3D Second Life viewer for Android, graphics at IMVU-mobile / ZEPETO level, controls as
simple as Roblox, with Social Splat built in (HUD screen, Splat Coins, shop, news). The in-world HUD is
already finished; this is the phone side.

## Done in this repository

| Plan item | Status | File |
|---|---|---|
| Unity + URP Forward+, Linear, Vulkan/GLES3, ASTC | done | `client/Packages/manifest.json`, `client/Assets/Scripts/Editor/BuildAndroid.cs` |
| LibreMetaverse login, token-type/token, unique viewer id, real MAC | done | `client/Assets/Scripts/Net/SlSession.cs`, `Release.cs` |
| Gateway that never sees credentials (policy 2.e) | done, tested | `api/Sl.cs`, `api/Program.cs` |
| Login screen with ToS, version, disclaimer, privacy link | done | `client/Assets/Scripts/UI/LoginScreen.cs` |
| LOD ring streaming (32 / 96 / 128 m), crowd caps | done | `client/Assets/Scripts/World/WorldStreamer.cs` |
| Mobile lighting: one sun/moon, 2-cascade 24 m shadows, flat ambient, fog at 120 m | done | `client/Assets/Scripts/World/MobileLighting.cs` |
| Own avatar full Bento + BOM at 512–1024 px, others halved | done | `client/Assets/Scripts/Avatar/AvatarDetail.cs` |
| Three control modes, layout editor to JSON, gamepad rebinding hooks | done | `client/Assets/Scripts/Input/ViewerInput.cs` |
| HUD screen: native Android WebView (`SplatWebView.java`) + 540×960 page in `AppShell` | done | `client/Assets/Plugins/Android/SplatWebView.java`, `client/Assets/Scripts/UI/SplatScreen.cs`, `client/Assets/Scripts/UI/AppShell.cs` |
| One-click Android APK/AAB build | done | `client/Assets/Scripts/Editor/BuildAndroid.cs`, `ci/run-tests.sh` |
| Cloud asset proxy: JPEG2000 decode (`CoreJ2K`), downscale 128/256/512/1024, real `astcenc` ASTC 4x4/6x6/8x8 block encoding, SPTX v1 cache | done, tested (`--selftest` in Docker) | `api/AssetProxy.cs`, `api/ProxyTests.cs`, `Dockerfile` |
| Phone end of the proxy: sim `GetTexture` cap URL, ASTC GPU upload with frame budget, size by LOD ring | done | `client/Assets/Scripts/World/TextureProxy.cs`, `client/Assets/Scripts/Net/IlSession.cs` |
| Region terrain heightmap + articulated avatar limbs + mobile control mode switcher | done | `client/Assets/Scripts/World/WorldView.cs`, `client/Assets/Scripts/Avatar/AvatarBodies.cs`, `client/Assets/Scripts/UI/AppShell.cs` |
| Policy checklist | done | `POLICY.md` |

## Needs a machine with Unity's Android toolchain

The APK is not in this repository. Building it needs Unity 6 with Android Build Support (SDK, NDK,
OpenJDK, ~6 GB), a keystore, and one interactive run to bind the scene and prefabs. On the planning
machine none of that is installed, so the build script is written and waiting for it:

```bash
"C:/Program Files/Unity/Hub/Editor/6000.5.1f1/Editor/Unity.exe" -batchmode -quit \
  -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.Build
```

## Still to build (next sessions, in order)

1. **Scene and prefabs.** Login scene, world scene with the camera rig, the HUD phone in hand, and a
   phone-skin material. About a session, needs the Unity editor open.
2. **Grid → Unity world mapping.** Region objects and avatars become `StreamedObject`s with Unity
   `LODGroup`s; prim meshes tessellated or fetched as mesh assets; terrain from the heightmap.
3. **Real ASTC block encoding.** The proxy currently returns RGBA8 in its container and the phone
   picks the GPU format; a true ASTC block encoder (astcenc) drops VRAM by up to 75 % on top. Needs
   the astcenc binary on the server.
4. **Chat, IM, inventory, friends UI.** Standard LibreMetaverse events into the 2D overlay.
5. **Social Splat wiring.** The HUD screen already wraps the site; next is the one-time ticket from
   `/hud-screen` and the in-app wallet/shop pages using the same endpoints the web HUD uses.
6. **Audio and voice.** Stream position audio; spatialise by distance ring.
7. **Two weeks of device tuning.** Thermal throttling, frame pacing, DPI presets, per-device quality.

## Known limits

- Second Life content is drawn through Unity materials: prims using grid shaders only look close, not
  identical. The HUD phone, avatars and terrain are the parts we fully control.
- iOS is out of scope for now (needs a Mac and an Apple developer account).
- Directory listing with Linden Lab is optional and not done; `POLICY.md` lists what an application
  needs, and this public repository satisfies the transparency items.
