#!/bin/sh
# build-app.sh <app> <version> <dist> <out>: an app bundle from the published files in <dist>, signed as signing.sh
# says (ad hoc without a Developer ID).
#   dashboard: Dockyard.app (dockyard-dashboard and the Avalonia and Skia dylibs, dockyard-host, vm/) as
#              Dockyard-<version>-macos.zip and Dockyard-<version>-macos.dmg, assets of the dashboard's release.
#   tray:      Dockyard Tray.app (dockyard-tray and the same dylibs) as Dockyard-Tray-<version>-macos.zip, the tray's.
# The CLI is in neither: it is its own asset, and dockyard setup puts it in ~/.dockyard/cli. Setup only ever replaces
# or removes a bundle as a whole, so its signature stays valid on users' Macs.
set -eu
app_kind="$1"; version="$2"; dist="$3"; out="$4"
here="$(cd "$(dirname "$0")" && pwd)"; root="$here/../.."
work="$(mktemp -d)"
trap 'signing_cleanup; rm -rf "$work"' EXIT
. "$here/signing.sh"

case "$app_kind" in
  dashboard) name=Dockyard; id=com.byhofman.dockyard; exe="Dockyard Dashboard"; published=dockyard-dashboard; zip="Dockyard-$version-macos.zip" ;;
  tray) name="Dockyard Tray"; id=com.byhofman.dockyard.tray; exe=dockyard-tray; published=dockyard-tray; zip="Dockyard-Tray-$version-macos.zip" ;;
  *) echo "build-app.sh: the app is dashboard or tray, not $app_kind" >&2; exit 2 ;;
esac

iconset="$work/Dockyard.iconset"; mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$root/branding/app-icon/png/icon-$size.png" "$iconset/icon_${size}x${size}.png"
  cp "$root/branding/app-icon/png/icon-$((size * 2)).png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$work/Dockyard.icns"

app="$work/bundle/$name.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
sed -e "s/@VERSION@/$version/g" -e "s/@NAME@/$name/g" -e "s/@IDENTIFIER@/$id/g" -e "s/@EXECUTABLE@/$exe/g" \
  "$here/Info.plist" > "$app/Contents/Info.plist"
cp "$dist/$published" "$app/Contents/MacOS/$exe"
cp "$dist"/*.dylib "$app/Contents/MacOS/"
cp "$work/Dockyard.icns" "$app/Contents/Resources/Dockyard.icns"
if [ "$app_kind" = dashboard ]; then
  cp "$dist/dockyard-host" "$app/Contents/MacOS/"
  cp -R "$dist/vm" "$app/Contents/Resources/vm"
fi

# Inside out and without --deep: notarization wants every nested executable signed with the hardened runtime. Both
# apps are Native AOT, so their executables need no JIT entitlements; signing the bundle signs its main executable.
for f in "$app"/Contents/MacOS/*.dylib; do
  sign "$f" "com.byhofman.dockyard.$(basename "$f" .dylib)"
done
if [ "$app_kind" = dashboard ]; then
  sign "$app/Contents/MacOS/dockyard-host" com.byhofman.dockyard.host "$root/macos/DockyardVM/dockyard-host.entitlements"
fi
sign "$app" "$id"
codesign --verify --deep --strict "$app"
if [ "$app_kind" = dashboard ]; then
  codesign -d --entitlements - "$app/Contents/MacOS/dockyard-host" | grep -q com.apple.security.virtualization
fi

if [ "$notarizes" -eq 1 ]; then
  ditto -c -k --keepParent "$app" "$work/submit.zip"
  notarize "$work/submit.zip"
  # Stapled, so Gatekeeper accepts the app offline too; the zip is made after, so it carries the ticket.
  xcrun stapler staple "$app"
fi
mkdir -p "$out"
ditto -c -k --keepParent "$app" "$out/$zip"

if [ "$app_kind" = dashboard ]; then
  # Disk image for manual download: Dockyard.app next to an Applications link.
  mkdir -p "$work/dmg"
  ditto "$app" "$work/dmg/$name.app"
  ln -s /Applications "$work/dmg/Applications"
  dmg="$out/Dockyard-$version-macos.dmg"
  # hdiutil fails intermittently on CI runners ("Resource busy"), so it gets a few attempts.
  for attempt in 1 2 3 4 5; do
    if hdiutil create -volname Dockyard -srcfolder "$work/dmg" -format UDZO -ov "$dmg"; then break; fi
    [ "$attempt" -eq 5 ] && exit 1
    sleep 5
  done
  if [ -n "$identity" ]; then
    codesign --force --timestamp --sign "$identity" "$dmg"
    if [ "$notarizes" -eq 1 ]; then
      notarize "$dmg"
      xcrun stapler staple "$dmg"
      spctl --assess --type open --context context:primary-signature "$dmg"
    fi
  fi
fi
signing_note
ls -la "$out"
