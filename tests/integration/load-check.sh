#!/usr/bin/env bash
# Installs one plugin zip by hand on a throwaway Jellyfin container and checks it loads and works.
# Usage: load-check.sh <image> <plugin zip> [port]
#   e.g. load-check.sh jellyfin/jellyfin:12.4 artifacts/upgrade-preflight_0.4.0.1_abi-12.0.0.0.zip
# Exit status 0 only if every check passes.
set -uo pipefail
IMG=$1; ZIP=$(realpath "$2"); PORT=${3:-8701}
HERE=$(cd "$(dirname "$0")" && pwd); . "$HERE/common.sh"
NAME="upf-load-$PORT"; WORK=$(mktemp -d); B="http://127.0.0.1:$PORT"
PLUGINS="$WORK/plugins"; EXTRA=()
if [[ $IMG == *linuxserver* ]]; then PLUGINS="$WORK/data/plugins"; EXTRA=(-e PUID=0 -e PGID=0); fi
mkdir -p "$PLUGINS/UpgradePreflight_test" && unzip -q "$ZIP" -d "$PLUGINS/UpgradePreflight_test"
cleanup() { docker rm -f "$NAME" >/dev/null 2>&1; rm -rf "$WORK" 2>/dev/null || true; }
trap cleanup EXIT
docker run -d --name "$NAME" -p "$PORT:8096" -v "$WORK:/config" "${EXTRA[@]}" "$IMG" >/dev/null
wait_json "$B" || exit 1
setup_wizard "$B"; H="Authorization: MediaBrowser Token=$(token "$B")"
fail=0; check() { if [ "$2" = "$3" ]; then echo "  ok   $1 ($2)"; else echo "  FAIL $1 (got $2, want $3)"; fail=1; fi; }
VER=$(curl -s "$B/System/Info/Public" | python3 -c 'import sys,json;print(json.load(sys.stdin)["Version"])')
echo "$IMG (server $VER), $(basename "$ZIP")"
check "plugin status" "$(curl -s "$B/Plugins" -H "$H" | python3 -c 'import sys,json;print(next((p["Status"] for p in json.load(sys.stdin) if p["Name"]=="Upgrade Preflight"),"missing"))')" Active
check "GET report as admin" "$(curl -s -o /dev/null -w '%{http_code}' "$B/UpgradePreflight/Report" -H "$H")" 200
check "GET report anonymous" "$(curl -s -o /dev/null -w '%{http_code}' "$B/UpgradePreflight/Report")" 401
check "junk target" "$(curl -s -o /dev/null -w '%{http_code}' -XPOST "$B/UpgradePreflight/Report/Refresh?target=twelve" -H "$H")" 400
check "target older than server" "$(curl -s -o /dev/null -w '%{http_code}' -XPOST "$B/UpgradePreflight/Report/Refresh?target=10.10" -H "$H")" 400
check "scheduled task" "$(run_task "$B" "$H" "$(task_id "$B" "$H" UpgradePreflightCheck)")" Completed
check "dashboard page" "$(curl -s -o /dev/null -w '%{http_code}' "$B/web/ConfigurationPage?name=Upgrade%20Preflight")" 200
check "load errors in log" "$(docker logs "$NAME" 2>&1 | grep -E 'TypeLoad|MissingMethod|Could not load file|ReflectionTypeLoad' | grep -ci preflight)" 0
exit $fail
