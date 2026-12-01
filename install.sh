#!/bin/sh
# Dockyard for Linux (x86_64) and macOS (Apple silicon, macOS 14+). This only fetches the dockyard command, checks it and
# runs dockyard setup:
#   curl -fsSL https://raw.githubusercontent.com/byhofman/dockyard/main/install.sh | sh
# Arguments go to setup: ... | sh -s -- --silent --without dashboard
# install-mac.sh is this same file, kept for the address the macOS instructions give.
# On macOS curl sets no quarantine attribute, so Gatekeeper does not check the command, which is signed and notarized all the same.
set -eu
repo=byhofman/dockyard

case "$(uname -s)/$(uname -m)" in
  Linux/x86_64) asset=dockyard-linux-x64 ;;
  Darwin/arm64) asset=dockyard-macos-arm64 ;;
  Linux/*) echo "Dockyard for Linux is built for x86_64" >&2; exit 1 ;;
  Darwin/*) echo "Dockyard for macOS needs an Apple-silicon Mac" >&2; exit 1 ;;
  *) echo "Dockyard runs on Linux (x86_64) and macOS (Apple silicon); on Windows use install.ps1" >&2; exit 1 ;;
esac

# The cli entry's own "tag", as install.ps1 reads .cli.tag: never the tag of its prerelease or of another component.
cli_tag() {
  awk '
    { text = text $0 "\n" }
    END {
      n = length(text); depth = 0; previous = ""
      for (i = 1; i <= n; i++) {
        c = substr(text, i, 1)
        if (c == "\"") {
          s = ""
          for (i++; i <= n && (d = substr(text, i, 1)) != "\""; i++) {
            if (d == "\\") { i++; d = substr(text, i, 1) }
            s = s d
          }
          if (previous == ":" && depth == 2 && key[1] == "cli" && key[2] == "tag") { print s; exit }
          last = s; previous = "string"
        } else if (c == ":") { key[depth] = last; previous = ":" }
        else if (c == "{" || c == "[") { depth++; key[depth] = ""; previous = c }
        else if (c == "}" || c == "]") { depth--; previous = c }
        else if (c == ",") { previous = c }
        else if (c !~ /[ \t\r\n]/) { previous = "value" }
      }
    }'
}

if [ -n "${DOCKYARD_VERSION:-}" ]; then
  tag="cli/v${DOCKYARD_VERSION#v}"
else
  # components.json names each component's latest release, from github.com, which has no API rate limit.
  tag="$(curl -fsSL "https://github.com/$repo/releases/download/index/components.json" | cli_tag)" || tag=""
fi
case "$tag" in
  cli/[0-9]*|cli/v[0-9]*) ;;
  *) echo "No Dockyard release found" >&2; exit 1 ;;
esac

dir="$(mktemp -d)"
trap 'rm -rf "$dir"' EXIT
echo "Downloading the dockyard command ($tag)"
curl -fsSL -o "$dir/$asset" "https://github.com/$repo/releases/download/$tag/$asset"
curl -fsSL -o "$dir/SHA256SUMS" "https://github.com/$repo/releases/download/$tag/SHA256SUMS"
if [ "$(uname -s)" = Darwin ]; then check() { shasum -a 256 -c -; }; else check() { sha256sum -c -; }; fi
(cd "$dir" && grep " $asset\$" SHA256SUMS | check >/dev/null) || { echo "Checksum mismatch for $asset, not running it" >&2; exit 1; }

chmod +x "$dir/$asset"
# Piped into sh, stdin is this script: setup asks on the terminal instead, when there is one.
if [ -t 1 ] && (exec </dev/tty) 2>/dev/null; then
  "$dir/$asset" setup "$@" </dev/tty
else
  "$dir/$asset" setup "$@"
fi
