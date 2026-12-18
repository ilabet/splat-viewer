# iOS plan (later)

Nothing here can be done from this repository's current machines: iOS builds need a Mac with Xcode
and an Apple Developer Program membership ($99/year).

1. In Unity, install the iOS Build Support module. Switch platform to iOS. The scripts are mostly
   platform neutral; these need a look:
   - `MusicPlayer.cs`: the Android WebView branch is `#if UNITY_ANDROID`; iOS needs a WKWebView
     plugin (or open the link in Safari as a fallback).
   - `DeviceTuner.cs`: thermal state on iOS is `ProcessInfo.thermalState` through a small native
     plugin; today iOS only gets the frame-time and battery rules.
   - `BuildAndroid.cs`: add a `BuildIos` method (bundle id, Metal only, ARM64, min iOS 15).
2. Graphics: Metal only. Textures should be ASTC, which every supported iPhone decodes.
3. Apple review: a Second Life viewer shows user-generated content, so App Review requires a way to
   report and block users and filter objectionable content (guideline 1.2). Plan that UI first.
4. Sign with a distribution certificate and provisioning profile, upload through Xcode or
   Transporter, test on TestFlight, then submit.
5. Linden Lab's third-party viewer policy applies on iOS exactly as on Android.
