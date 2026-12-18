#!/bin/sh
# Build the Capacitor debug APK. Needs JDK 21 and the Android SDK (ANDROID_HOME).
# SERVER_URL is where web/ is deployed; the app loads its UI and gateway from there.
set -e
: "${SERVER_URL:?set SERVER_URL=https://your-web-deploy}"
cat > capacitor.config.json <<JSON
{"appId":"app.socialsplat.mobile","appName":"Social Splat Mobile","webDir":"public",
 "server":{"url":"$SERVER_URL","cleartext":false,"allowNavigation":["*"]}}
JSON
npm ci && npx cap sync android
echo "sdk.dir=$ANDROID_HOME" > android/local.properties
(cd android && ./gradlew assembleDebug)
echo "APK: web/android/app/build/outputs/apk/debug/app-debug.apk"
