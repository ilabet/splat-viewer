# Google Play listing: Social Splat Mobile

Paste these into Play Console. Fields marked TODO need a decision or an asset only you can supply.

- **App name** (30 max): Social Splat Mobile
- **Package:** online.socialsplat.viewer
- **Category:** Social (alternative: Entertainment). Free, no ads, no in-app purchases in this build.
- **Short description** (80 max): Explore Second Life on your phone, with Social Splat built in.
- **Full description** (4000 max):

  Social Splat Mobile is a viewer for Second Life, built for phones. Sign in with your Second Life
  account, walk, fly and chat in the world, and open Social Splat from the dock without leaving the
  app.

  - A full 3D view of Second Life regions, avatars and objects, tuned for phones
  - Local chat, instant messages, friends and inventory
  - Touch controls: thumbstick, tap to walk, fly, sit, touch
  - Play your own Spotify or SoundCloud link as background music
  - Battery saver and data saver modes, and automatic quality changes when the phone gets hot

  Social Splat Mobile is a third-party viewer. It is not provided or supported by Linden Lab, the
  makers of Second Life. Your Second Life password goes directly to Linden Lab and is never stored.

- **Privacy policy URL:** https://www.socialsplat.online/privacy (the login screen already links it)
- **Contact email:** TODO (a support address you read)
- **Website:** https://www.socialsplat.online

## Data safety form (answer to match the code)

| Question | Answer |
|---|---|
| Collects personal data | Yes: Second Life avatar name and user ID (account management, app functionality) |
| Passwords | Sent to Linden Lab only, not collected by the developer. Declare "not collected" |
| Messages | Chat and IMs are shown to the user; the app does not store them off-device |
| Data shared with third parties | Linden Lab (Second Life grid); Spotify/SoundCloud only if the user adds a music link |
| Encrypted in transit | Yes (HTTPS to the gateway and login servers) |
| User can request deletion | TODO: state your process for Social Splat account data |

Re-check this table whenever the gateway starts logging more than the online status.

## Content rating (IARC questionnaire)

Second Life has user-generated content, chat between strangers, and adult regions. Answer "yes" to
user-generated content and user interaction. Second Life's own adult-content rules are enforced by
Linden Lab, but expect a Teen or Mature 17+ rating. Be honest: a wrong answer gets the app removed.

## Assets you must supply (Play will not accept the listing without them)

- App icon 512x512 PNG, no transparency: TODO
- Feature graphic 1024x500: TODO
- At least 2 phone screenshots (16:9 or 9:16, 320 to 3840 px): TODO, take them from a real device run
- Optional: promo video (YouTube link)

## Release steps

1. Create a Play developer account ($25 one-time) and verify the identity it asks for.
2. `sh ci/make-keystore.sh` on your machine, back the keystore up, enrol in Play App Signing.
3. Build the AAB (command printed by the script), upload to Internal testing first.
4. New personal developer accounts must run a closed test with at least 12 testers for 14 days before
   Production access. Plan for that.
5. Fill in the listing above, Data safety, Content rating, and Target audience (18+ recommended).
