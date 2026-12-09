#!/usr/bin/env bash
# Builds both plugin variants and writes one zip per Jellyfin line into artifacts/,
# plus manifest-entries.json with each zip's MD5 (Jellyfin checks this on install).
# Reproducible: the same commit and SOURCE_DATE_EPOCH give byte-identical zips.
# Usage: scripts/package.sh 0.3.2
set -euo pipefail
VERSION="${1:?usage: package.sh <major.minor.patch>}"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "version must be major.minor.patch" >&2; exit 1; }
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/artifacts"
# Default timestamp: the last commit, so rebuilding a commit gives the same output.
EPOCH="${SOURCE_DATE_EPOCH:-$(git -C "$ROOT" log -1 --format=%ct)}"
STAMP="$(date -u -d "@$EPOCH" +%Y-%m-%dT%H:%M:%SZ)"
GUID="6d744501-06c0-4785-b469-f6bd4fb4781d"
rm -rf "$OUT" && mkdir -p "$OUT"
entries=()

# tfm | targetAbi | fourth version part (must match the csproj)
for spec in "net9.0|10.11.0.0|0" "net10.0|12.0.0.0|1"; do
  IFS='|' read -r TFM ABI REV <<< "$spec"
  PV="$VERSION.$REV"
  STAGE="$OUT/stage-$TFM"
  dotnet publish "$ROOT/src/Jellyfin.Plugin.UpgradePreflight" -c Release -f "$TFM" -o "$STAGE" \
    -p:PluginVersion="$VERSION" --nologo -v quiet
  # autoUpdate is off: a read-only tool should not replace itself without the admin choosing to.
  cat > "$STAGE/meta.json" <<JSON
{"category":"General","guid":"$GUID","name":"Upgrade Preflight","overview":"See which plugins have a build for your next Jellyfin version.","description":"Read-only report of installed plugins against a target Jellyfin version.","owner":"TBD","targetAbi":"$ABI","timestamp":"$STAMP","version":"$PV","status":"Active","autoUpdate":false,"assemblies":["Jellyfin.Plugin.UpgradePreflight.dll"]}
JSON
  ZIP="upgrade-preflight_${PV}_abi-${ABI}.zip"
  touch -d "@$EPOCH" "$STAGE/Jellyfin.Plugin.UpgradePreflight.dll" "$STAGE/meta.json"
  (cd "$STAGE" && TZ=UTC zip -q -X -D "$OUT/$ZIP" Jellyfin.Plugin.UpgradePreflight.dll meta.json)
  MD5="$(md5sum "$OUT/$ZIP" | cut -d' ' -f1)"
  entries+=("{\"version\":\"$PV\",\"changelog\":\"\",\"targetAbi\":\"$ABI\",\"sourceUrl\":\"REPLACE_WITH_RELEASE_URL/$ZIP\",\"checksum\":\"$MD5\",\"timestamp\":\"$STAMP\"}")
  rm -rf "$STAGE"
done

( IFS=,; echo "[${entries[*]}]" ) > "$OUT/manifest-entries.json"
ls -l "$OUT"
