# Sourced by build-app.sh and sign-commands.sh, after they set $work, a temporary folder they remove on exit.
# Three ways to sign, by what the environment has:
# - APPLE_CERTIFICATE_P12 (a release): Developer ID from a throwaway keychain, with the hardened runtime, and notarized.
# - only APPLE_SIGNING_IDENTITY: that identity from this Mac's keychain, notarized only when APPLE_ID, APPLE_TEAM_ID
#   and APPLE_APP_PASSWORD are set too, to try the signing locally.
# - neither (a run by hand or for the install tests): ad hoc, as before.
# A Developer ID signature is what keeps macOS's privacy permissions across updates; an ad-hoc one changes every build.
signing_keychain=""
identity=${APPLE_SIGNING_IDENTITY:-}
notarizes=0

signing_cleanup() {
  if [ -n "$signing_keychain" ]; then security delete-keychain "$signing_keychain" >/dev/null 2>&1 || true; fi
}

if [ -n "${APPLE_CERTIFICATE_P12:-}" ]; then
  : "${APPLE_CERTIFICATE_PASSWORD:?}" "${APPLE_SIGNING_IDENTITY:?}" "${APPLE_ID:?}" "${APPLE_TEAM_ID:?}" "${APPLE_APP_PASSWORD:?}"
  # A throwaway keychain, so the certificate never lands in a login keychain.
  signing_keychain="$work/signing.keychain-db"
  keychain_password="$(uuidgen)"
  security create-keychain -p "$keychain_password" "$signing_keychain"
  security set-keychain-settings -lut 3600 "$signing_keychain"
  security unlock-keychain -p "$keychain_password" "$signing_keychain"
  printf '%s' "$APPLE_CERTIFICATE_P12" | base64 --decode > "$work/cert.p12"
  security import "$work/cert.p12" -k "$signing_keychain" -P "$APPLE_CERTIFICATE_PASSWORD" -T /usr/bin/codesign >/dev/null
  rm -f "$work/cert.p12"
  security set-key-partition-list -S apple-tool:,apple: -s -k "$keychain_password" "$signing_keychain" >/dev/null
  security list-keychains -d user -s "$signing_keychain" $(security list-keychains -d user | tr -d '"')
fi
if [ -n "$identity" ] && [ -n "${APPLE_ID:-}" ] && [ -n "${APPLE_TEAM_ID:-}" ] && [ -n "${APPLE_APP_PASSWORD:-}" ]; then
  notarizes=1
fi

# sign <file> <identifier> [entitlements]. The identifier is explicit because a bare binary otherwise takes its file
# name, which differs between the release asset and the installed copy, and macOS keys permissions on it.
sign() {
  set -- --identifier "$2" ${3:+"--entitlements=$3"} "$1"
  if [ -z "$identity" ]; then codesign --force --sign - "$@"
  else codesign --force --timestamp --options runtime --sign "$identity" "$@"
  fi
}

notarize() {
  # notarytool can finish without an error for a submission Apple rejected; a bare binary has no staple step to catch that.
  result="$(xcrun notarytool submit "$1" --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD" --wait --timeout 30m --output-format json)"
  echo "$result"
  echo "$result" | grep -q '"status" *: *"Accepted"'
}

signing_note() {
  if [ -z "$identity" ]; then echo "note: no APPLE_SIGNING_IDENTITY, so this is ad-hoc signed"
  elif [ "$notarizes" -eq 0 ]; then echo "note: signed with $identity but not notarized (no APPLE_ID, APPLE_TEAM_ID, APPLE_APP_PASSWORD)"
  fi
}
