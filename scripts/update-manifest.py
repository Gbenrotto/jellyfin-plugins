#!/usr/bin/env python3
"""Merge one plugin's new release entries into the repository's manifest.json.

Usage: scripts/update-manifest.py <plugin-key> <manifest-entries.json>

Plugin metadata (guid, name, overview, ...) comes from plugins.json at the
repository root. New releases go first; an existing release with the same version
is replaced. Releases are kept newest first, which is the order Jellyfin expects
and the one its stable sort relies on when two entries share a version.
"""
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent


def version_key(v: str):
    return tuple(int(p) for p in v.split("."))


def main() -> int:
    if len(sys.argv) != 3:
        print(__doc__, file=sys.stderr)
        return 2
    key, entries_path = sys.argv[1], pathlib.Path(sys.argv[2])
    meta = json.loads((ROOT / "plugins.json").read_text())[key]
    new = json.loads(entries_path.read_text())
    manifest_path = ROOT / "manifest.json"
    manifest = json.loads(manifest_path.read_text()) if manifest_path.exists() else []

    plugin = next((p for p in manifest if p["guid"] == meta["guid"]), None)
    if plugin is None:
        plugin = {"versions": []}
        manifest.append(plugin)
    versions = [v for v in plugin.get("versions", []) if v["version"] not in {n["version"] for n in new}]
    versions.extend(new)
    for v in versions:
        version_key(v["version"])  # fail loudly on a version Jellyfin could not parse
        if v.get("targetAbi"):
            assert len(v["targetAbi"].split(".")) >= 2, f"targetAbi {v['targetAbi']} would break Jellyfin's updater"
    versions.sort(key=lambda v: version_key(v["version"]), reverse=True)
    plugin.clear()
    plugin.update(meta)
    plugin["versions"] = versions
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n")
    print(f"{manifest_path}: {meta['name']} now lists {len(versions)} release(s)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
