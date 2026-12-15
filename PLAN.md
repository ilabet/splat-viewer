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

## Building the Android APK

Build on Unity `6000.5.1f1` with Android Build Support (SDK/NDK/OpenJDK):

```bash
sh ci/fetch-libremetaverse.sh
env -u JDK_JAVA_OPTIONS Unity -batchmode -quit -nographics \
  -projectPath client -buildTarget Android \
  -executeMethod SplatViewer.Editor.BuildAndroid.Build
```

The verified ARM64 APK lands in `client/Build/Android/` (see `client/BUILD-REPORT.md`).

## Remaining future roadmap

1. **Social Splat deep wallet/shop API wiring.** The native Android WebView (`SplatWebView.java`) already renders `socialsplat.online/hud-screen`; future work can add native deep-link/ticket handoff.
2. **Spatial audio and WebRTC voice.** Stream simulator audio sources and spatialise by distance ring.
3. **Per-device thermal & GPU tuning.** Frame pacing, DPI presets, and device-tier auto-selection after field telemetry.

## Known limits

- Second Life content is drawn through Unity materials: prims using grid shaders only look close, not
  identical. The HUD phone, avatars and terrain are the parts we fully control.
- iOS is out of scope for now (needs a Mac and an Apple developer account).
- Directory listing with Linden Lab is optional and not done; `POLICY.md` lists what an application
  needs, and this public repository satisfies the transparency items.
