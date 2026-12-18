# web/ — Social Splat Mobile, web and Capacitor build
> The Unity client (`client/`) is the main viewer. This folder is a lightweight web fallback that can build a test APK without Unity.


A lightweight companion to the Unity client: a phone web app (wrapped as an Android APK with Capacitor)
with a Sims-style loading screen, Spotify/SoundCloud music, Second Life login, live local chat,
nearby avatars, and a Social Splat tab that embeds the site.

- `server.js`: Node gateway. Real Second Life XML-RPC login, then a WebSocket bridge to the sim's
  UDP circuit (`sl.js`: handshake, keepalive, chat, nearby avatars). Unlike the .NET `api/`, this
  gateway sees the password in transit to Linden Lab, so deploy it on a host you control, over HTTPS.
- `public/`: the app UI. Set `SOCIAL_SPLAT_URL` to preload the Social Splat tab.
- `build-apk.sh`: builds the APK (`SERVER_URL=https://... ./build-apk.sh`).

Run: `npm ci && npm start` (port 8080). The root Dockerfile still builds only `api/`.
Status: the UDP circuit was written from memory of the protocol and is untested against a live grid;
no region geometry is rendered (the Unity client does that).
