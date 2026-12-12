#!/usr/bin/env bash
# Upgrades a throwaway 10.11.11 server to 12.4 and checks Upgrade Preflight's verdicts against
# what Jellyfin's real "Update Plugins" task installs.
# Usage: run.sh <Upgrade Preflight 10.11 zip>     (needs docker, dotnet and python3)
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd); . "$HERE/../common.sh"
ZIP=$(realpath "$1"); export WORK=${WORK:-$HERE/../.work}; mkdir -p "$WORK"
PORT_HTTP=8520; HOST_IP=${HOST_IP:-172.17.0.1}; FROM=jellyfin/jellyfin:10.11.11; TO=jellyfin/jellyfin:12.4
python3 "$HERE/build_dummies.py"
python3 -m http.server $PORT_HTTP --bind 0.0.0.0 --directory "$WORK/srv" >/dev/null 2>&1 & HTTP=$!
trap 'kill $HTTP 2>/dev/null; docker rm -f upf-upd >/dev/null 2>&1 || true' EXIT
status=0
for set_name in main disabled crash; do
  python3 "$HERE/stage.py" "$set_name" "$ZIP" "http://$HOST_IP:$PORT_HTTP"
  CFG="$WORK/$set_name/config"; B=http://127.0.0.1:8611
  docker rm -f upf-upd >/dev/null 2>&1 || true
  docker run -d --name upf-upd --user "$(id -u):$(id -g)" -p 8611:8096 -v "$CFG:/config" $FROM >/dev/null; wait_json $B; setup_wizard $B
  H="Authorization: MediaBrowser Token=$(token $B)"
  curl -s -XPOST $B/Repositories -H "$H" -H 'Content-Type: application/json' -o /dev/null \
    -d "[{\"Name\":\"A\",\"Url\":\"http://$HOST_IP:$PORT_HTTP/$set_name/manifestA.json\",\"Enabled\":true},{\"Name\":\"B\",\"Url\":\"http://$HOST_IP:$PORT_HTTP/$set_name/manifestB.json\",\"Enabled\":true}]"
  # Stop 10.11 from updating first: its updater would move everything before the upgrade.
  curl -s -XPOST "$B/ScheduledTasks/$(task_id $B "$H" PluginUpdates)/Triggers" -H "$H" -H 'Content-Type: application/json' -d '[]' -o /dev/null
  curl -s -XPOST "$B/UpgradePreflight/Report/Refresh?target=12.4" -H "$H" > "$WORK/$set_name-report.json"
  docker rm -f upf-upd >/dev/null
  docker run -d --name upf-upd --user "$(id -u):$(id -g)" -p 8611:8096 -v "$CFG:/config" $TO >/dev/null; wait_json $B
  H="Authorization: MediaBrowser Token=$(token $B)"
  echo "[$set_name] Update Plugins on 12.4: $(run_task $B "$H" "$(task_id $B "$H" PluginUpdates)")"
  docker restart upf-upd >/dev/null; wait_json $B; docker rm -f upf-upd >/dev/null
  python3 "$HERE/check.py" "$set_name" || status=1
done
exit $status
