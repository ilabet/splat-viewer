# Policy on Third-Party Viewers — how Splat Viewer complies

Source: [Linden Lab, Policy on Third-Party Viewers](https://secondlife.com/corporate/third-party-viewers)
(read 2026-12-09) and the [Third Party Viewer Directory](https://github.com/secondlife/third-party-viewers).

The policy does **not** require a viewer to be listed in the Viewer Directory to connect; listing is
voluntary (section 6: "participation in the Viewer Directory is currently not a requirement for
connecting to Second Life"). Compliance with the policy itself is required. This table is the
compliance checklist for this build.

| Policy | Requirement | How this build meets it |
|---|---|---|
| 1.a | Protocol compatible with Linden Lab's, departures documented | LibreMetaverse (`api/`, and the client's own session) implements the documented UDP + capabilities protocol. This file lists every departure: none beyond rendering and UI. |
| 1.b, 2.c.ii | Unique viewer identifier per version; no spoofing | `Release.VersionId` is rewritten on every build by `client/Assets/Scripts/Editor/BuildAndroid.cs` (`splatviewer-android-<timestamp>`). Never a Linden Lab id. |
| 1.c | Disclosures: name, "not provided or supported by Linden Lab", support info, surprising functionality, non-General content, privacy policy link | On the login screen and in the About box (`client/Assets/Scripts/UI/LoginScreen.cs`), plus the README and this file. |
| 1.d | Installation at the user's direction, no interference, no automatic update without consent | APK/AAB installed by the user; no self-updater. |
| 1.e | Easy, complete uninstall | Standard Android uninstall; no services left running. |
| 1.f | Present and require acceptance of the Terms of Service | `TosAccepted` toggle blocks the first login (`LoginScreen.cs`). |
| 1.g | Version name and number on the login screen and in About This Viewer | Both, from `Release.Channel` / `Release.Version`. |
| 2.a | No circumventing permissions, metadata, or privacy settings | The viewer only requests what the region already sends; it does not alter creator/owner metadata and honours `DenyViewer`-style privacy the same way the simulator enforces it. |
| 2.b | No export that Linden Lab's viewers don't have, unless the content is the user's own | No export feature at all in this build. |
| 2.c.i | No IP or MAC masking | The login packet carries the device's own MAC (`SlSession.DeviceMac()`); no proxy masks the client's IP from Linden Lab. |
| 2.e | **Usernames and passwords go only to Linden Lab servers, retained only on the user's device** | The phone makes the login request itself (`client/Assets/Scripts/Net/SlSession.cs`). The gateway never receives credentials; it only hands out a `token_type`/`token` pair and records which avatar is online. The password is cleared from the field on success and never persisted. |
| 2.f | No disproportionate load | One session per device; the gateway sweeps idle sessions; no polling of the grid from the server. |
| 2.k | No altering the shared experience beyond what the latest viewer allows | The client sends standard `AgentUpdate` control flags (walk/run/fly) and standard chat/IM. |
| 3.b.iii | If based on Linden Lab's source code, obey its licence and publish source | **Not** based on Linden Lab source: LibreMetaverse is an independent C# implementation (LGPL). This repository is public with full source. |
| 4.b | Published privacy policy; no user data needed to install | `client` + gateway privacy policy at socialsplat.online/privacy (linked on the login screen). No account, email or phone number is needed to install or use the viewer. |
| 5.b | Name must not use "Second", "Life", "SL" or "Linden" | The viewer is called **Splat Viewer**. |
| 5.e | About box must not imply Linden Lab is the source | About text says the software is not provided or supported by Linden Lab. |
| 6 | Directory listing (optional) | Not listed yet. To apply: an account in good standing, payment info or age verification on file, self-certification, a public repo and contact channel — this repository is that public source, and `support@socialsplat.online` is the support channel. Submit a New Application issue at `secondlife/third-party-viewers`. |

## Why the server does not log you in

The earlier plan had the phone's password pass through the Railway server, encrypted and unstored.
Section **2.e** forbids exactly that: usernames and passwords may be transmitted **only to Linden Lab
servers** and retained **only on the user's own system**. A server-side login therefore cannot be
compliant, so this build logs in from the device and keeps the gateway for what is allowed: the
token handshake, session bookkeeping, the viewer identity, and (later) the asset proxy, which only
touches content the region already sends to the client.

## Things this build deliberately does not do

- No password storage, "remember me", or server-side credential relay.
- No viewer identifier reuse, no fake MAC, no IP masking.
- No copying, exporting or re-uploading of other people's content.
- No features that change the shared world beyond what the latest Linden Lab viewer offers.
