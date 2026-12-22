#!/usr/bin/env bash
#
# Build a distribution-signed App Store .ipa for Rota and drop it in build/.
#
#   build/ios-release.sh                 build with the version numbers as they stand in the .csproj
#   build/ios-release.sh --bump          increment <ApplicationVersion> first
#   CHECK_ONLY=1 build/ios-release.sh    answer "will this sign?" without building
#
# The trap this script exists to avoid: there are several profiles named "Rota Distribution" and more
# than one distribution certificate in the keychain, and at least one of those profiles authorizes a
# certificate you do not have. Pick the wrong pair and App Store Connect rejects the upload with
# "Missing code-signing certificate" — hours later, with no hint as to which of the identically named
# things was wrong.
#
# So nothing here is chosen by name. The profile is selected by matching, in this order:
#   1. its application-identifier equals TEAM.BUNDLE_ID
#   2. it is not expired
#   3. it authorizes the signing certificate we are actually going to use
#   4. every entitlement the app requests is granted by it
#   5. newest wins
#
# Pin CERT_SHA1 / PROFILE_UUID by hand only if you need to override that.
#
# IMPORTANT: run from a normal logged-in Terminal (a GUI session), NOT over SSH / CI, so codesign can
# read the private key. First run: approve the "codesign wants to use key …" prompt with Always Allow.
#
set -euo pipefail
cd "$(dirname "$0")/.."

BUMP=""
while [ $# -gt 0 ]; do
  case "$1" in
    --bump) BUMP=1 ;;
    *) echo "usage: $(basename "$0") [--bump]   (--bump increments <ApplicationVersion> before building)"
       exit 1 ;;
  esac
  shift
done

PROJECT="src/Rota.Mobile/Rota.Mobile.csproj"
BUNDLE_ID="${BUNDLE_ID:-com.mebasoft.rota}"
ENTITLEMENTS="src/Rota.Mobile/Platforms/iOS/Entitlements.plist"

XC_DIR="$HOME/Library/Developer/Xcode/UserData/Provisioning Profiles"   # Xcode 16+ store
LEGACY_DIR="$HOME/Library/MobileDevice/Provisioning Profiles"           # where .NET-for-iOS looks

# ── 1. The signing certificate ────────────────────────────────────────────────────────────────────
if [ -z "${CERT_SHA1:-}" ]; then
  # No mapfile: macOS still ships bash 3.2, and this script has to run on a stock Mac.
  CERTS=()
  while IFS= read -r sha; do
    [ -n "$sha" ] && CERTS+=("$sha")
  done < <(security find-identity -v -p codesigning 2>/dev/null \
           | grep "Apple Distribution" | awk '{print $2}')

  if [ "${#CERTS[@]}" -eq 0 ]; then
    echo "✗ No 'Apple Distribution' certificate in the keychain."
    echo "  Download it from developer.apple.com → Certificates and double-click it."
    exit 1
  fi
  if [ "${#CERTS[@]}" -gt 1 ]; then
    echo "▸ ${#CERTS[@]} distribution certificates found; the profile match below decides which is used."
  fi
else
  CERTS=("$CERT_SHA1")
fi

# ── 2. What the app asks for, so a profile that can't grant it is rejected here rather than by codesign
WANTED_ENTITLEMENTS=()
if [ -f "$ENTITLEMENTS" ]; then
  while IFS= read -r key; do
    [ -n "$key" ] && WANTED_ENTITLEMENTS+=("$key")
  done < <(plutil -convert xml1 -o - "$ENTITLEMENTS" 2>/dev/null \
           | grep -o '<key>[^<]*</key>' | sed 's/<[^>]*>//g')

  # A plist that exists but yields nothing means the parse broke. Saying so beats silently checking
  # nothing and blessing a profile that can't sign the app.
  if [ "${#WANTED_ENTITLEMENTS[@]}" -eq 0 ]; then
    echo "✗ $ENTITLEMENTS has no readable keys — check it with: plutil -lint $ENTITLEMENTS"
    exit 1
  fi
fi

profile_plist() { security cms -D -i "$1" 2>/dev/null; }

# ── 3. Find every candidate profile ───────────────────────────────────────────────────────────────
NOW="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
BEST=""; BEST_DATE=""; BEST_CERT=""
REJECTED=()

for dir in "$XC_DIR" "$LEGACY_DIR"; do
  [ -d "$dir" ] || continue
  for f in "$dir"/*.mobileprovision; do
    [ -f "$f" ] || continue
    plist="$(profile_plist "$f")" || continue

    appid="$(printf '%s' "$plist" | plutil -extract Entitlements.application-identifier raw - 2>/dev/null || true)"
    [ "${appid#*.}" = "$BUNDLE_ID" ] || continue

    name="$(printf '%s' "$plist" | plutil -extract Name raw - 2>/dev/null || echo '?')"
    uuid="$(basename "$f" .mobileprovision)"

    expiry="$(printf '%s' "$plist" | plutil -extract ExpirationDate raw - 2>/dev/null || true)"
    if [ -n "$expiry" ] && [[ "$expiry" < "$NOW" ]]; then
      REJECTED+=("$uuid ($name): expired $expiry"); continue
    fi

    # Which of our certificates does it authorize?
    match=""
    for i in 0 1 2 3 4 5; do
      der="$(printf '%s' "$plist" | plutil -extract "DeveloperCertificates.$i" raw - 2>/dev/null || true)"
      [ -n "$der" ] || break
      sha="$(printf '%s' "$der" | base64 -d 2>/dev/null \
             | openssl x509 -inform DER -noout -fingerprint -sha1 2>/dev/null \
             | sed 's/.*=//; s/://g')"
      for c in "${CERTS[@]}"; do
        [ "$sha" = "$c" ] && match="$c"
      done
    done
    if [ -z "$match" ]; then
      REJECTED+=("$uuid ($name): authorizes no certificate you hold"); continue
    fi

    # Does it grant everything the app asks for?
    #
    # The dots have to be escaped. plutil reads a keypath, so an unescaped
    # "Entitlements.com.apple.developer.usernotifications.time-sensitive" is five levels of nesting
    # that no profile has — every profile then looks like it is missing the entitlement it actually
    # grants, and the script sends you off to regenerate provisioning that was fine all along.
    missing=""
    for want in "${WANTED_ENTITLEMENTS[@]:-}"; do
      [ -n "$want" ] || continue
      escaped="$(printf '%s' "$want" | sed 's/\./\\./g')"
      printf '%s' "$plist" | plutil -extract "Entitlements.$escaped" raw - >/dev/null 2>&1 \
        || missing="$missing $want"
    done
    if [ -n "$missing" ]; then
      REJECTED+=("$uuid ($name): missing entitlement(s):$missing"); continue
    fi

    created="$(printf '%s' "$plist" | plutil -extract CreationDate raw - 2>/dev/null || echo '')"
    if [ -z "$BEST" ] || [[ "$created" > "$BEST_DATE" ]]; then
      BEST="$uuid"; BEST_DATE="$created"; BEST_CERT="$match"
    fi
  done
done

PROFILE_UUID="${PROFILE_UUID:-$BEST}"
CERT_SHA1="${CERT_SHA1:-$BEST_CERT}"

if [ -z "$PROFILE_UUID" ]; then
  echo "✗ No usable provisioning profile for $BUNDLE_ID."
  [ "${#REJECTED[@]}" -gt 0 ] && printf '  rejected: %s\n' "${REJECTED[@]}"
  echo
  echo "  Rota's Entitlements.plist asks for:"
  printf '    %s\n' "${WANTED_ENTITLEMENTS[@]:-（none）}"
  echo "  Enable the matching capability on the App ID (Certificates, Identifiers & Profiles),"
  echo "  regenerate the distribution profile, download it, then re-run."
  exit 1
fi

echo "▸ Profile ${PROFILE_UUID}  (created ${BEST_DATE:-pinned})"
echo "▸ Cert    ${CERT_SHA1}"
[ "${#REJECTED[@]}" -gt 0 ] && printf '  skipped: %s\n' "${REJECTED[@]}"

# `CHECK_ONLY=1 build/ios-release.sh` answers "will this sign?" in a second, instead of finding out
# ten minutes into a Release build.
if [ -n "${CHECK_ONLY:-}" ]; then
  echo "✓ Signing setup is usable (CHECK_ONLY set; nothing was built)."
  exit 0
fi

# ── 4. The version this build will be stamped with ────────────────────────────────────────────────
#
# App Store Connect refuses a build number it has already accepted for this display version, and it
# says so long after the upload finishes rather than here. So --bump increments it; without the flag
# the number is only printed, which catches a forgotten bump before the ten-minute build rather than
# after it.
#
# ApplicationVersion is the build number (CFBundleVersion) and has to move on every upload.
# ApplicationDisplayVersion is the marketing version (CFBundleShortVersionString) and only moves on a
# user-facing release — several TestFlight builds sharing one display version is the normal case, so
# --bump deliberately leaves it alone.
read_prop() { grep -o "<$1>[^<]*" "$PROJECT" | sed 's/.*>//'; }

DISPLAY_VERSION="$(read_prop ApplicationDisplayVersion)"
BUILD_NUMBER="$(read_prop ApplicationVersion)"

if [ -n "$BUMP" ]; then
  # Rewriting the wrong thing here is silent, so refuse anything that isn't a single plain integer.
  if [ "$(grep -c '<ApplicationVersion>' "$PROJECT")" != "1" ]; then
    echo "✗ Expected exactly one <ApplicationVersion> in $PROJECT — bump it by hand."
    exit 1
  fi
  case "$BUILD_NUMBER" in
    ''|*[!0-9]*)
      echo "✗ ApplicationVersion is '${BUILD_NUMBER}', which is not a whole number — bump it by hand."
      exit 1 ;;
  esac

  NEXT="$((10#$BUILD_NUMBER + 1))"   # 10# so a leading zero isn't read as octal
  # `sed -i` is not portable (BSD wants an argument, GNU refuses one), and writing the temp file back
  # with cat rather than mv keeps the .csproj's own permissions.
  tmp="$(mktemp)"
  sed "s|<ApplicationVersion>${BUILD_NUMBER}</ApplicationVersion>|<ApplicationVersion>${NEXT}</ApplicationVersion>|" \
    "$PROJECT" > "$tmp"
  cat "$tmp" > "$PROJECT"
  rm -f "$tmp"

  echo "▸ Bumped ApplicationVersion ${BUILD_NUMBER} → ${NEXT} in $PROJECT"
  BUILD_NUMBER="$NEXT"
fi

echo "▸ Version ${DISPLAY_VERSION} (${BUILD_NUMBER})"
[ -z "$BUMP" ] && echo "  TestFlight rejects a build number it has already seen — re-run with --bump if this one is used."

# ── 5. macOS clears the legacy dir; stage the chosen profile where .NET-for-iOS looks ─────────────
mkdir -p "$LEGACY_DIR"
for dir in "$XC_DIR" "$LEGACY_DIR"; do
  [ -f "$dir/$PROFILE_UUID.mobileprovision" ] && cp "$dir/$PROFILE_UUID.mobileprovision" "$LEGACY_DIR/" && break
done

# ── 6. Clean. Incremental builds can ship a STALE merged Info.plist, so a newly added usage string is
#      silently dropped — which is how an app ends up crashing on a permission it declared. It also
#      makes sure a --bump above is actually picked up rather than read from stale obj/ metadata. ───
echo "▸ Cleaning previous iOS Release output (so Info.plist is regenerated fresh)"
rm -rf src/Rota.Mobile/bin/Release/net10.0-ios src/Rota.Mobile/obj/Release/net10.0-ios

echo "▸ Publishing Release net10.0-ios (ios-arm64)"
dotnet publish "$PROJECT" -f net10.0-ios -c Release \
  -p:RuntimeIdentifier=ios-arm64 \
  -p:ArchiveOnBuild=true \
  -p:CodesignKey="$CERT_SHA1" \
  -p:CodesignProvision="$PROFILE_UUID"

# ── 7. Collect the .ipa ───────────────────────────────────────────────────────────────────────────
IPA="$(ls -t src/Rota.Mobile/bin/Release/net10.0-ios/ios-arm64/publish/*.ipa 2>/dev/null | head -1 || true)"
if [ -n "$IPA" ]; then
  mkdir -p build
  cp "$IPA" build/
  echo "✓ .ipa → build/$(basename "$IPA")   ${DISPLAY_VERSION} (${BUILD_NUMBER})"
  echo "  Upload with Transporter, or:"
  echo "    xcrun altool --upload-app -f \"$IPA\" -t ios --apiKey <KEY_ID> --apiIssuer <ISSUER_ID>"
else
  echo "✗ No .ipa found — check the publish output above."
  exit 1
fi
