#!/usr/bin/env bash
# Builds both plugin variants and writes one zip per Jellyfin line into artifacts/,
# plus manifest-entries.json with each zip's MD5 (Jellyfin checks this on install).
# Usage: scripts/package.sh 0.1.0
set -euo pipefail
VERSION="${1:?usage: package.sh <major.minor.patch>}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
STAMP="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
GUID="6d744501-06c0-4785-b469-f6bd4fb4781d"
rm -rf "$OUT" && mkdir -p "$OUT"
entries=()

# tfm | targetAbi | fourth version part (keeps the two builds' version numbers distinct)
for spec in "net9.0|10.11.0.0|0" "net10.0|12.0.0.0|1"; do
  IFS='|' read -r TFM ABI REV <<< "$spec"
  PV="$VERSION.$REV"
  STAGE="$OUT/stage-$TFM"
  dotnet publish "$ROOT/src/Jellyfin.Plugin.UpgradePreflight" -c Release -f "$TFM" -o "$STAGE" \
    -p:AssemblyVersion="$PV" -p:FileVersion="$PV" --nologo -v quiet
  cat > "$STAGE/meta.json" <<JSON
{"category":"General","guid":"$GUID","name":"Upgrade Preflight","overview":"See which plugins have a build for your next Jellyfin version.","description":"Read-only report of installed plugins against a target Jellyfin version.","owner":"TBD","targetAbi":"$ABI","timestamp":"$STAMP","version":"$PV","status":"Active","autoUpdate":true,"assemblies":["Jellyfin.Plugin.UpgradePreflight.dll"]}
JSON
  ZIP="upgrade-preflight_${PV}_abi-${ABI}.zip"
  (cd "$STAGE" && zip -q -X "$OUT/$ZIP" Jellyfin.Plugin.UpgradePreflight.dll meta.json)
  MD5="$(md5sum "$OUT/$ZIP" | cut -d' ' -f1)"
  entries+=("{\"version\":\"$PV\",\"changelog\":\"\",\"targetAbi\":\"$ABI\",\"sourceUrl\":\"REPLACE_WITH_RELEASE_URL/$ZIP\",\"checksum\":\"$MD5\",\"timestamp\":\"$STAMP\"}")
  rm -rf "$STAGE"
done

( IFS=,; echo "[${entries[*]}]" ) > "$OUT/manifest-entries.json"
ls -l "$OUT"
