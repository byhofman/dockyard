#!/bin/sh
# Reproduction for #468: waits until the idle engine has handed its memory back to the Mac, then starts a Testcontainers-
# style burst (databases, a .NET SDK, a published port each, so one docker-proxy each), removes it and starts it again,
# and watches the VM for the OOM killer, an oops, a soft lockup or a panic. Runs against the installed engine.
#   sh scripts/mac-memory-burst.sh [rounds] [containers per round]
set -eu
rounds="${1:-5}"
per_round="${2:-12}"
docker="$HOME/.dockyard/bin/docker --context dockyard"
console="$HOME/.dockyard/logs/vm-console.log"
host_log="$HOME/.dockyard/logs/host.log"
control="$HOME/.dockyard/run/vm.sock"
label=dockyard.repro=memory-burst

status() { printf 'status\n' | nc -U -w 2 "$control" 2>/dev/null || true; }
memory() { status | sed -n 's/.*"memoryMiB":\([0-9]*\).*/\1/p'; }
problems() { tail -c +"$1" "$2" 2>/dev/null | grep -aE 'Out of memory|oom-kill|Oops|BUG:|soft lockup|Kernel panic|unhealthy|without being asked' || true; }

$docker version >/dev/null 2>&1 || { echo "the engine does not answer; start it first"; exit 1; }
$docker rm -f $($docker ps -aq --filter "label=$label") >/dev/null 2>&1 || true
for image in postgres:17-alpine redis:7-alpine mcr.microsoft.com/dotnet/sdk:9.0; do $docker pull -q "$image" >/dev/null; done

echo "== waiting for the engine to hand its memory back (it frees after the resource saver's idle minutes)"
start_mib="$(memory)"
echo "  VM has ${start_mib:-?} MiB now"
waited=0
while [ "$waited" -lt 1200 ]; do
  now_mib="$(memory)"
  if [ -n "$now_mib" ] && [ -n "$start_mib" ] && [ "$now_mib" -le $((start_mib - 1024)) ]; then break; fi
  sleep 15; waited=$((waited + 15))
done
echo "  VM has $(memory) MiB after ${waited}s idle"

console_from=$(( $(wc -c < "$console") + 1 ))
host_from=$(( $(wc -c < "$host_log") + 1 ))
round=1
while [ "$round" -le "$rounds" ]; do
  echo "== round $round: $per_round containers at once"
  i=0
  while [ "$i" -lt "$per_round" ]; do
    case $((i % 3)) in
      0) $docker run -d --label "$label" -p 0:5432 -e POSTGRES_PASSWORD=x postgres:17-alpine -c shared_buffers=256MB >/dev/null & ;;
      1) $docker run -d --label "$label" -p 0:6379 redis:7-alpine >/dev/null & ;;
      2) $docker run -d --label "$label" -p 0:8080 mcr.microsoft.com/dotnet/sdk:9.0 sh -c 'dotnet new console -o /a >/dev/null && dotnet build /a >/dev/null; sleep 600' >/dev/null & ;;
    esac
    i=$((i + 1))
  done
  wait
  sleep 30
  echo "  VM has $(memory) MiB; $($docker ps -q --filter "label=$label" | wc -l | tr -d ' ') running"
  $docker rm -f $($docker ps -aq --filter "label=$label") >/dev/null
  found="$(problems "$console_from" "$console")$(problems "$host_from" "$host_log")"
  if [ -n "$found" ]; then
    echo "FAIL in round $round:"
    echo "$found" | tail -20
    exit 1
  fi
  round=$((round + 1))
done
echo "PASS: $rounds rounds of $per_round containers after the memory was handed back, no OOM, oops, lockup or restart"
