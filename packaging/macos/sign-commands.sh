#!/bin/sh
# sign-commands.sh <dockyard> <dockyard-host>: signs the CLI's two bare release assets as signing.sh says, and with
# Developer ID notarizes them in one submission. A bare binary cannot be stapled; Gatekeeper looks its ticket up online,
# and the one-liners and setup download them without a quarantine attribute anyway.
set -eu
cli="$1"; host="$2"
here="$(cd "$(dirname "$0")" && pwd)"; root="$here/../.."
work="$(mktemp -d)"
trap 'signing_cleanup; rm -rf "$work"' EXIT
. "$here/signing.sh"

# The CLI is a single-file .NET app that JIT-compiles, which the hardened runtime allows only with these entitlements.
sign "$cli" com.byhofman.dockyard.cli "$here/dotnet-jit.entitlements"
# A plain signed file runs the VM outside a bundle, for a CLI without the dashboard.
sign "$host" com.byhofman.dockyard.host "$root/macos/DockyardVM/dockyard-host.entitlements"
for f in "$cli" "$host"; do codesign --verify --strict "$f"; done
codesign -d --entitlements - "$host" | grep -q com.apple.security.virtualization

if [ "$notarizes" -eq 1 ]; then
  mkdir "$work/submit"
  cp "$cli" "$host" "$work/submit/"
  ditto -c -k "$work/submit" "$work/submit.zip"
  notarize "$work/submit.zip"
fi
signing_note
