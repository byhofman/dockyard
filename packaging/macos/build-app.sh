#!/bin/sh
# build-app.sh <app> <version> <dist> <out>: an app bundle from the published files in <dist>, ad-hoc signed (no
# certificate needed).
#   dashboard: Dockyard.app (dockyard-dashboard and the Avalonia and Skia dylibs, dockyard-host, vm/) as
#              Dockyard-<version>-macos.zip and Dockyard-<version>-macos.dmg, assets of the dashboard's release.
#   tray:      Dockyard Tray.app (dockyard-tray and the same dylibs) as Dockyard-Tray-<version>-macos.zip, the tray's.
# The CLI is in neither: it is its own asset, and dockyard setup puts it in ~/.dockyard/cli.
set -eu
app_kind="$1"; version="$2"; dist="$3"; out="$4"
here="$(cd "$(dirname "$0")" && pwd)"; root="$here/../.."
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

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

for f in "$app"/Contents/MacOS/*; do
  [ "$(basename "$f")" = dockyard-host ] && continue
  codesign --force --sign - "$f"
done
if [ "$app_kind" = dashboard ]; then
  codesign --force --sign - --entitlements "$root/macos/DockyardVM/dockyard-host.entitlements" "$app/Contents/MacOS/dockyard-host"
fi
codesign --force --sign - "$app"
codesign --verify --strict "$app"

mkdir -p "$out"
ditto -c -k --keepParent "$app" "$out/$zip"

if [ "$app_kind" = dashboard ]; then
  codesign -d --entitlements - "$app/Contents/MacOS/dockyard-host" | grep -q com.apple.security.virtualization
  # Disk image for manual download: Dockyard.app next to an Applications link.
  mkdir -p "$work/dmg"
  cp -R "$app" "$work/dmg/"
  ln -s /Applications "$work/dmg/Applications"
  # hdiutil fails intermittently on CI runners ("Resource busy"), so it gets a few attempts.
  for attempt in 1 2 3 4 5; do
    if hdiutil create -volname Dockyard -srcfolder "$work/dmg" -format UDZO -ov "$out/Dockyard-$version-macos.dmg"; then break; fi
    [ "$attempt" -eq 5 ] && exit 1
    sleep 5
  done
fi
ls -la "$out"
