#!/usr/bin/env bash
# Builds both plugin variants and writes one zip per Jellyfin line into
# <repo>/artifacts/upgrade-preflight/, plus manifest-entries.json with each zip's MD5
# (Jellyfin checks the MD5 on install). The entries point at the GitHub release
# tagged upgrade-preflight-v<version>; scripts/update-manifest.py merges them into
# the repository's manifest.json.
# Reproducible: the same commit and SOURCE_DATE_EPOCH give byte-identical zips.
# Usage: plugins/upgrade-preflight/scripts/package.sh 0.4.0
set -euo pipefail
VERSION="${1:?usage: package.sh <major.minor.patch>}"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "version must be major.minor.patch" >&2; exit 1; }
PLUGIN="$(cd "$(dirname "$0")/.." && pwd)"
REPO="$(cd "$PLUGIN/../.." && pwd)"
OUT="$REPO/artifacts/upgrade-preflight"
OWNER="Gbenrotto"
RELEASE_URL="https://github.com/$OWNER/jellyfin-plugins/releases/download/upgrade-preflight-v$VERSION"
# Default timestamp: the last commit, so rebuilding a commit gives the same output.
EPOCH="${SOURCE_DATE_EPOCH:-$(git -C "$REPO" log -1 --format=%ct)}"
STAMP="$(date -u -d "@$EPOCH" +%Y-%m-%dT%H:%M:%SZ)"
GUID="6d744501-06c0-4785-b469-f6bd4fb4781d"
CHANGELOG="${CHANGELOG:-}"
rm -rf "$OUT" && mkdir -p "$OUT"
entries=()

# tfm | targetAbi | fourth version part (must match the csproj)
for spec in "net9.0|10.11.0.0|0" "net10.0|12.0.0.0|1"; do
  IFS='|' read -r TFM ABI REV <<< "$spec"
  PV="$VERSION.$REV"
  STAGE="$OUT/stage-$TFM"
  dotnet publish "$PLUGIN/src/Jellyfin.Plugin.UpgradePreflight" -c Release -f "$TFM" -o "$STAGE" \
    -p:PluginVersion="$VERSION" --nologo -v quiet
  # autoUpdate is off: a read-only tool should not replace itself without the admin choosing to.
  cat > "$STAGE/meta.json" <<JSON
{"category":"General","guid":"$GUID","name":"Upgrade Preflight","overview":"See which plugins have a build for your next Jellyfin version.","description":"Read-only report of installed plugins against a target Jellyfin version.","owner":"$OWNER","targetAbi":"$ABI","timestamp":"$STAMP","version":"$PV","status":"Active","autoUpdate":false,"assemblies":["Jellyfin.Plugin.UpgradePreflight.dll"]}
JSON
  ZIP="upgrade-preflight_${PV}_abi-${ABI}.zip"
  touch -d "@$EPOCH" "$STAGE/Jellyfin.Plugin.UpgradePreflight.dll" "$STAGE/meta.json"
  (cd "$STAGE" && TZ=UTC zip -q -X -D "$OUT/$ZIP" Jellyfin.Plugin.UpgradePreflight.dll meta.json)
  MD5="$(md5sum "$OUT/$ZIP" | cut -d' ' -f1)"
  entries+=("$(python3 -c 'import json,sys; print(json.dumps(dict(version=sys.argv[1],changelog=sys.argv[2],targetAbi=sys.argv[3],sourceUrl=sys.argv[4],checksum=sys.argv[5],timestamp=sys.argv[6])))' \
    "$PV" "$CHANGELOG" "$ABI" "$RELEASE_URL/$ZIP" "$MD5" "$STAMP")")
  rm -rf "$STAGE"
done

( IFS=,; echo "[${entries[*]}]" ) > "$OUT/manifest-entries.json"
ls -l "$OUT"
