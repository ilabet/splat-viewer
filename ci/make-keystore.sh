#!/bin/sh
# Create the release keystore for Google Play. Run this ON YOUR OWN MACHINE, once.
#
# The keystore is the identity of the app on Google Play: lose it and you cannot ship updates under
# the same listing (Play App Signing lets Google hold the real signing key and lets you reset an
# upload key, so enrol in it). Never commit the keystore or its passwords.
#
#   sh ci/make-keystore.sh [path]      default: ~/splat-release.keystore
set -e
KS="${1:-$HOME/splat-release.keystore}"
[ -e "$KS" ] && { echo "$KS already exists; refusing to overwrite."; exit 1; }
command -v keytool >/dev/null || { echo "keytool not found: install a JDK (17 or 21)."; exit 1; }
printf "Keystore password (min 8 chars): "; stty -echo; read -r PASS; stty echo; echo
keytool -genkeypair -v -keystore "$KS" -alias splat-upload -keyalg RSA -keysize 4096 -validity 10000 \
  -storepass "$PASS" -keypass "$PASS" -dname "CN=Social Splat, O=Social Splat, C=US"
cat <<MSG

Created $KS. Back it up somewhere safe (password manager plus an offline copy) with its password.

Build a signed bundle for Google Play:
  SPLAT_KEYSTORE="$KS" SPLAT_KEYSTORE_PASS=... SPLAT_KEY_ALIAS=splat-upload SPLAT_KEY_PASS=... \\
  Unity -batchmode -quit -projectPath client -executeMethod SplatViewer.Editor.BuildAndroid.BuildAab
MSG
