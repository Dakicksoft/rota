#!/usr/bin/env bash
#
# Build a signed Android App Bundle (.aab) for Rota → Google Play, and drop it in build/.
#
# Google Play uses "Play App Signing": you upload an .aab signed with your UPLOAD key and Google
# re-signs it with the app signing key it holds. So this signs with your upload keystore.
#
# ── One-time: create the upload keystore (YOU choose the passwords; keep them safe — they can't be
#    recovered, and losing them means you can't push updates) ──
#   keytool -genkeypair -v -keystore rota-upload.keystore -alias rota \
#     -keyalg RSA -keysize 2048 -validity 10000
#
# ── Before running, export the secrets (do NOT commit them; keep the keystore out of git) ──
#   export ANDROID_KEYSTORE="$HOME/keys/rota-upload.keystore"
#   export ANDROID_KEY_ALIAS="rota"
#   export ANDROID_KEYSTORE_PASS="…"     # store password
#   export ANDROID_KEY_PASS="…"          # key password (often the same as the store password)
#
# JDK: the Android build needs JDK 21, pinned for every entry point in Directory.Build.props.
set -euo pipefail
ORIG_PWD="$PWD"
cd "$(dirname "$0")/.."

PROJECT="src/Rota.Mobile/Rota.Mobile.csproj"

: "${ANDROID_KEYSTORE:?set ANDROID_KEYSTORE to your upload keystore path}"
: "${ANDROID_KEY_ALIAS:?set ANDROID_KEY_ALIAS to your key alias}"
: "${ANDROID_KEYSTORE_PASS:?set ANDROID_KEYSTORE_PASS to the store password}"
ANDROID_KEY_PASS="${ANDROID_KEY_PASS:-$ANDROID_KEYSTORE_PASS}"

# Resolve a relative keystore path against the directory the script was invoked from (we cd'd to the
# repo root above, so a bare filename like "rota-upload.keystore" would otherwise be looked up here).
case "$ANDROID_KEYSTORE" in
  /*) ;;                                        # already absolute
  *)  ANDROID_KEYSTORE="$ORIG_PWD/$ANDROID_KEYSTORE" ;;
esac

if [ ! -f "$ANDROID_KEYSTORE" ]; then
  echo "✗ Keystore not found: $ANDROID_KEYSTORE"
  echo "  Create it with the keytool command in the header of this script."
  exit 1
fi

# Play rejects an upload whose versionCode it has seen before, and the failure comes hours later in the
# console rather than here. Show what is about to be stamped so a forgotten bump is caught now.
VERSION_CODE="$(grep -o '<ApplicationVersion>[^<]*' "$PROJECT" | sed 's/.*>//')"
VERSION_NAME="$(grep -o '<ApplicationDisplayVersion>[^<]*' "$PROJECT" | sed 's/.*>//')"
echo "▸ Version ${VERSION_NAME} (versionCode ${VERSION_CODE})"
echo "  Play refuses a versionCode it has already seen — bump ApplicationVersion in the .csproj first."

# Clean so the version bump and assets are picked up fresh (incremental builds can ship stale metadata).
echo "▸ Cleaning previous Android Release output"
rm -rf src/Rota.Mobile/bin/Release/net10.0-android src/Rota.Mobile/obj/Release/net10.0-android

echo "▸ Publishing signed .aab (Release net10.0-android)"
dotnet publish "$PROJECT" -f net10.0-android -c Release \
  -p:AndroidPackageFormat=aab \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore="$ANDROID_KEYSTORE" \
  -p:AndroidSigningKeyAlias="$ANDROID_KEY_ALIAS" \
  -p:AndroidSigningStorePass="$ANDROID_KEYSTORE_PASS" \
  -p:AndroidSigningKeyPass="$ANDROID_KEY_PASS"

AAB="$(ls -t src/Rota.Mobile/bin/Release/net10.0-android/publish/*-Signed.aab 2>/dev/null | head -1 || true)"
[ -z "$AAB" ] && AAB="$(ls -t src/Rota.Mobile/bin/Release/net10.0-android/publish/*.aab 2>/dev/null | head -1 || true)"

if [ -n "$AAB" ]; then
  mkdir -p build
  cp "$AAB" build/
  echo "✓ .aab → build/$(basename "$AAB")"
  echo "  Upload it in Play Console → Testing (Internal) or Production → Create release."
  echo
  echo "  ── Reminder from this script, not an error ──"
  echo "  Play will ask about these when you fill in the listing:"
  echo "    USE_EXACT_ALARM        → the Play form asks why; the answer is that it is an alarm clock."
  echo "    ACTIVITY_RECOGNITION   → used only for the 'walk it off' wake proof, never uploaded."
  echo "    Data safety            → see store/privacy-labels.md before you submit."
else
  echo "✗ No .aab found — check the publish output above."
  exit 1
fi
