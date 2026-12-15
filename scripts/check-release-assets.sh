#!/bin/sh
# check-release-assets.sh <component> <version> <asset names, whitespace separated>: fails when something the one-liners
# or dockyard setup and update download is missing from a component's release.
# <component> is cli, tray, dashboard or engine; all checks a build of everything (a run by hand, or a v tag).
# check-release-assets.sh --list <component> <version>: the names and patterns of what that release carries.
set -euf
list=0
if [ "$1" = --list ]; then list=1; shift; fi
component="$1"; version="$2"; assets="${3:-}"

# Each app's release carries what holds it on every OS: its packages and tarball on Linux, its bundle on macOS (the
# dashboard's also as a disk image). The CLI also carries the plain VM helper a Mac without the dashboard runs the engine
# with.
cli() {
  echo SHA256SUMS dockyard-windows-x64.exe dockyard-linux-x64 dockyard-macos-arm64 dockyard-host-macos-arm64 \
    "Dockyard-$1-linux-x64.tar.gz" "dockyard_$1_amd64.deb" "dockyard-$1-1.x86_64.rpm"
}
tray() {
  echo SHA256SUMS Dockyard.Tray.zip "dockyard-tray-$1-linux-x64.tar.gz" "dockyard-tray_$1_amd64.deb" \
    "dockyard-tray-$1-1.x86_64.rpm" "Dockyard-Tray-$1-macos.zip"
}
dashboard() {
  echo SHA256SUMS Dockyard.Dashboard.zip "dockyard-dashboard-$1-linux-x64.tar.gz" "dockyard-dashboard_$1_amd64.deb" \
    "dockyard-dashboard-$1-1.x86_64.rpm" "Dockyard-$1-macos.zip" "Dockyard-$1-macos.dmg"
}
# The engine's own: the image a new Windows install imports, the guest bundle an update lays over a WSL distro and that
# a Linux host takes its agent from, and the Mac's VM files.
engine() { echo SHA256SUMS "dockyard-linux-$1-x86_64.tar.gz" "dockyard-guest-$1-x86_64.tar.gz" "dockyard-vm-$1-aarch64.tar.gz"; }

case "$component" in
  cli) wanted="$(cli "$version")" ;;
  tray) wanted="$(tray "$version")" ;;
  dashboard) wanted="$(dashboard "$version")" ;;
  engine) wanted="$(engine "$version")" ;;
  all) wanted="$(cli "$version") $(tray "$version") $(dashboard "$version") $(engine "$version")" ;;
  *) echo "Unknown component: $component" >&2; exit 2 ;;
esac
if [ "$list" -eq 1 ]; then echo "$wanted" | tr ' ' '\n' | sort -u; exit 0; fi

listed=" $(echo "$assets" | tr '\n' ' ') "
missing=0
for name in $(echo "$wanted" | tr ' ' '\n' | sort -u); do
  found=0
  for asset in $listed; do
    # shellcheck disable=SC2254
    case "$asset" in $name) found=1; break ;; esac
  done
  [ "$found" -eq 1 ] || { echo "Missing release asset: $name" >&2; missing=1; }
done
[ "$missing" -eq 0 ] && echo "All $component release assets are there for $version"
exit "$missing"
