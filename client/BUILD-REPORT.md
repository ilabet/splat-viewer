# Splat Viewer — build report

Splat Viewer is a mobile viewer for the Second Life grid: Unity 6.5 + URP, LibreMetaverse for the
protocol, the Social Splat HUD built in. This file records what a build needs and what has been
verified, so the next person does not have to rediscover it.

## Building

```sh
sh ci/fetch-libremetaverse.sh          # the protocol stack into Assets/Plugins/libremetaverse
Unity -batchmode -quit -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.Build
```

The APK lands in `client/Build/Android/`. `SplatViewer.Editor.BuildAndroid` sets the Android player
(IL2CPP, ARM64, Vulkan + GLES3, Linear colour, no managed stripping), stamps a fresh viewer
identifier for the release, and writes the report you are reading.

## The protocol stack, and why it is shaped this way

`Net/IlSession.cs` is the only file that talks to LibreMetaverse. Everything below is what it took to
make that file compile and link in a Unity player.

- **The `net481` build of LibreMetaverse is the one used.** `netstandard2.1` references
  `Microsoft.Extensions.Logging.Abstractions` 10, which Unity's netstandard 2.1 profile (8.0) refuses
  with CS1705. The `net481` build has the same API and loads in Unity's Mono.
- **Its dependencies ship beside it, all as .NET 8 builds.** Unity's Mono has none of the
  `Microsoft.Extensions.*` stack, so the `netstandard2.0` builds of logging, DI, object pool,
  configuration, `System.Text.Json`, `System.Text.Encodings.Web`, `System.Threading.Channels`,
  `System.Threading.RateLimiting`, `System.Collections.Immutable`, `System.Memory`, `System.Buffers`,
  `System.IO.Pipelines`, `System.Diagnostics.DiagnosticSource`, `zlib.net`, `Pfim`,
  `OggVorbisEncoder`, `MessagePack`, `CoreJ2K` are in `Assets/Plugins/libremetaverse/`.
  IL2CPP compiles against Unity's 8.0-era profile, so a 10.x assembly beside it fails with
  "Missing References for System.Text.Json, Version=8.0.0.0". Versions must stay at 8.x.
- **`System.Net.Http.WinHttpHandler` is a real stand-in, not an empty one.** The protocol build
  assigns a `WinHttpHandler` to an `HttpMessageHandler`, so the type has to exist and derive from
  `HttpMessageHandler` or IL2CPP stops with `incompatible pointer types assigning to
  'HttpMessageHandler *' from 'WinHttpHandler *'`. On Android it throws
  `PlatformNotSupportedException` and is never reached. Source: `client/tools/WinHttpStub.cs`.
- **Managed stripping is off** (`ManagedStrippingLevel.Disabled`). The linker resolves assemblies by
  simple name and cannot see into the plugin folder's dependency closure; with stripping on it fails
  on `System.Numerics`, `System.Threading.RateLimiting` and then each assembly after that.
- `ci/fetch-libremetaverse.sh` reproduces the whole folder from NuGet, including the stub build.

## Verified builds

| Date | Result | APK | Notes |
| --- | --- | --- | --- |
| 2026-12-10 00:33 | `Build Finished, Result: Success.` | `SplatViewer-1.0-20261210.apk`, 43.5 MB | First build carrying the real protocol stack. `online.socialsplat.viewer`, versionCode 20, minSdk 26, targetSdk 34, debug-signed (V2). Checked with `aapt2 dump badging` and `apksigner verify`. Copy at the repo root: `SplatViewer-1.0-protocol.apk`. |
| 2026-12-15 21:48 | `Build Finished, Result: Success.` | `SplatViewer-1.0-20261215.apk`, 42 MB | Built on Unity 6000.5.1f1 (IL2CPP ARM64) with terrain heightmap, articulated avatar limbs, mobile control modes, `SplatWebView` native Android HUD (`classes.dex` verified), and `libil2cpp.so`. `online.socialsplat.viewer`, minSdk 26, targetSdk 34, debug-signed (V2). Checked with `aapt2 dump badging`, `dexdump`, and `apksigner verify`. |

The earlier 29.7 MB APK compiled and installed but could not log in: the LibreMetaverse assemblies
had been dropped in as placeholders.

## Real shapes

`World/ShapeBuilder.cs` draws what the grid actually sends instead of boxes:

- **prim shapes** — box, cylinder, prism, sphere, torus, tube, ring, through LibreMetaverse's
  `IRendering.GenerateFacetedMesh`; one Unity submesh per face, so each face keeps its own texture;
- **sculpts** — `GenerateFacetedSculptMesh` with the sculpt texture fetched by UUID, shaped per
  sculpt type (sphere, torus, plane, cylinder) with invert and mirror;
- **mesh assets** — the LLMesh asset is a zlib'd OSD map; `high_lod` positions and triangles are
  decoded into a Unity mesh and cached by asset UUID.

A prim whose sculpt or mesh has not arrived yet still draws as its base prim (or a box), which is
what the sim does too. Geometry is cached by a key of the prim's profile and path, so a prim that
only changes its texture is never rebuilt.

## Conversations

`IlSession` keeps a thread per person, group or talking object, filled from the sim's `IM` event and
sent back with `InstantMessage` (a group with `InstantMessageGroup`, a session with its own session
id). The Chat sheet lists threads newest first with their unread count, opens one as message
bubbles (mine right, theirs left, timestamped), and carries the friends list — online first, with
**IM** to open a thread and **Go** to follow someone who is online. Unread IMs raise a count on the
dock button so a message is never missed while you are in the world.

## Two presets

Settings › Look switches the whole viewer between two styles, saved on the device:

| | **Preset 1** | **Preset 2** |
|---|---|---|
| Sun | warm, soft, low shadow strength | white, higher, hard contact shadows |
| Fill / rim | big cool fill, strong rim | small fill, thin rim |
| Sky | pastel gradient, bright horizon | deeper blue, natural horizon |
| Bloom | strong, low threshold | subtle, high threshold |
| Grade | warm highlights, cool shadows, +12 saturation | neutral, +18 contrast, -4 saturation |
| Cascades | 2 at 26 m | 4 at 40 m |
| Camera | 2.1 m, 10° | 2.35 m, 16° |

`World/ViewerPreset.cs` holds both as data (`Looks.One`, `Looks.Two`) and pushes them into
`ViewerLighting` and a real sky (`Assets/Shaders/SkyGradient.shader`, a three-band gradient), so
neither is a filter over the other: they are different lights.

## The avatar studio

`UI/AvatarStudio.cs` is a mode of its own, opened from the dock or the Look sheet. The world dims, a
pedestal and a two-light studio appear, and the bottom half of the screen becomes four tabs:

- **Build** — every shape slider, three quick builds (Slim / Athletic / Soft) and a rebake.
- **Create** — wearables and attachments worn straight from the studio, with a search field.
- **Photo** — orbit, height and distance sliders, a slow turn, six filters (Natural, Warm, Cool,
  Film, Bright, Mono) and **Capture**, which renders the camera's frame to a PNG in the phone's
  pictures folder (`persistentDataPath/Pictures`).
- **Studio** — key and fill light levels and four backdrops.

Avatars are drawn with `Assets/Shaders/Skin.shader`: wrapped diffuse so light scatters through the
silhouette, a fresnel rim, and a soft sheen instead of a hard specular, which is what stops a baked
body looking like painted plastic.

## Controls that actually move you

The HUD is the thing you touch all day, so it is built like a game's, not like a menu:

- **A floating stick** on the left. A drag anywhere on the lower-left grabs it, the knob follows the
  thumb, and the offset steers: forward walks, sideways turns, past 85% runs. It hides with any sheet.
- **An action pad** on the right: **Jump**, **Fly**, **Run**, **Sit** (sits on the nearest prim, or
  stands up if already sitting).
- The stick's output goes to the grid through `SendMovement(heading, flying, running)` every frame,
  and a standstill sends a stop so the avatar does not slide.
- The camera is **third person**: it chases the avatar at head height and the avatar moves underneath
  it, which is what makes walking feel like walking rather than flying a camera.

## The messaging layer

`UI/MessageCenter.cs` holds everything messaging shares between the world and the sheets:

- **`MessageCenter`** — the unread list, the typing state (cleared after six seconds), and the one
  place both the dock badge and the banner read from. Muted agents never reach it.
- **`MessageBanner`** — a toast at the top of the screen when an IM lands while you are in the world:
  who it is from, what they said, **Reply** and **Dismiss**. Reply turns the toast into an input box
  and sends without leaving the world; Dismiss files it as unread and the next queued message takes
  its place. Banners never cover an open sheet, because the sheet already shows the message.
- **Typing indicators** arrive as their own dialogs and light up the thread ("Kara is typing…")
  without ever becoming a message.

People now carries **your own presence** (Away / Busy, sent with the grid's auto-response), your
**groups** with a chat button that opens a group thread, and everyone in the region. Threads carry a
**Mute** button that also updates the grid's own mute list, so a muted resident stays muted in a
full viewer too.

## Detail that falls off with distance

`World/LodRings.cs` gives every object a ring, once every half second, and only touches objects that
changed ring:

| Ring | Distance | Prims | Mesh | Textures | Shadows |
|---|---|---|---|---|---|
| Near | 0-30 m | `DetailLevel.High` | `high_lod` | 512 px | cast |
| Mid | 30-70 m | `DetailLevel.Medium` | `medium_lod` | 256 px | cast |
| Far | 70-140 m | `DetailLevel.Low` | `low_lod` | 128 px | off |
| Culled | >140 m | not drawn | - | - | - |

Geometry is cached per prim and per level, so walking away and back costs nothing.

## Lighting: the IMVU look

`World/ViewerLighting.cs` replaces the old single-light setup with what actually makes a phone
render look like IMVU rather than a demo:

- **key, fill and rim** — a soft sun with contact shadows, a cool fill from the opposite side so
  faces are never black, and a rim light behind the subject so figures separate from walls;
- **a sky gradient** (trilight ambient: brighter overhead, warmer at the horizon, darker below)
  instead of one flat ambient colour;
- **a post grade** on the camera's URP volume: bloom on the bright parts, a warm-highlight /
  cool-shadow split, a little contrast and saturation, and a light vignette;
- **time of day**: the sun arcs with Second Life time and warms at the horizon; night is blue and
  dim rather than black.

Three levels, switchable in Settings › Graphics: **Low** (1 cascade, 16 m, no fill/rim/bloom),
**Medium** (2 cascades, 24 m, fill, rim, bloom), **High** (4 cascades, 40 m, SMAA, stronger bloom).

## The shell

The client is shaped like Aurora Viewer, rebuilt for a phone: one persistent world with sheets that
slide over it, a dock at the bottom, a top bar that shows the region and your position, and a single
notice list. `UI/AppShell.cs` builds it in code, so the scene stays two objects:

| Dock | Sheet | What it does |
|---|---|---|
| People | who is here | every avatar with its position, and **Follow** (walks toward them) |
| Places | where to go | teleport by `Region/x/y/z`, landmarks, regions you visited |
| Chat | conversations | **IM threads as bubbles** (people, groups, objects), a friends list with IM / Go, nearby chat, the notice list |
| Items | inventory | the whole tree, search, **Wear** a wearable or open a landmark |
| Look | your avatar | shape sliders (height, fat, muscle, head, torso, legs), rebake, gestures |

Settings (graphics, fly, account, about) sits behind the Look sheet's section list. Everything is
driven through `IlSession`, which now exposes the phone-sized surface: `Avatars`, `Inventory`,
`Search` (residents and places through the directory), `Gestures`, `SetShape`, `Follow`, `Wear`,
`TeleportSlurl`.

## What the app does today

`Login` scene: name, password, ToS checkbox, sign in. The password goes only to Linden Lab's login
server, from the phone; it is never stored and never sent to the gateway (Policy 2.e).

After a successful sign-in `Boot` loads the `World` scene and hands it the live session:

- the region floor, so the viewer never shows the void;
- every avatar from its own appearance packet: a body whose proportions come from the visual
  parameters (height, build, muscle, head size, torso and leg length) and the grid's **baked
  textures** for head, torso, legs, hair and skirt, fetched through the proxy, plus a marker at
  each worn item's attachment point; name tag hidden beyond 40 m;
- **animations**: the sim's per-avatar animation list is resolved by priority, the BVH skeleton is
  downloaded once and cached, and the winning clip is sampled every frame onto the figure's
  joints — so avatars stand, walk, sit and gesture;
- **worn items as real prims**: an attachment is drawn with its own size, rotation and texture,
  parented to its wearer's figure, instead of a marker;
- every primitive as a textured box, textures fetched through the gateway's `/tex` proxy;
- a chat log (local chat, alerts, teleport progress), a say box, a teleport box (`Region/x/y/z`);
- your position streamed to the grid at 10 Hz, heading from the camera.

## Not yet in this build

- Sculpted and mesh prims render as boxes; terrain height is flat.
- Figures have four body parts (pelvis, torso, head, skull), so an animation turns the whole
  torso or head rather than bending limbs; there is no hand, arm or leg joint yet.
- Child prims of a linkset are placed from the root's position; sculpt and mesh prims still
  draw as boxes.
- Chat is local only; no IM, friends, inventory or map windows.
- Textures are RGBA8 from the proxy: no ASTC, so VRAM drops with resolution only.
