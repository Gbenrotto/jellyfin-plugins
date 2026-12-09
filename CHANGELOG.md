# Changelog

## Upgrade Preflight

### 0.4.0 (unreleased)
- First public release, under GPLv3, from the single `Gbenrotto/jellyfin-plugins` repository and catalogue.
- Integration tests against real Jellyfin servers (load check on 10.11.11 and 12.4; verdicts checked against Jellyfin's own updater across a 10.11.11 to 12.4 upgrade) now run in CI.

### 0.3.2
- Disabled plugins awaiting a restart no longer block the report; status and auto-update are read from `meta.json`.
- Empty target saves before refreshing; clearer errors; `v12.4` accepted; impossible 10.x targets refused.

### 0.3.1
- Auto-update read from `meta.json` for plugins awaiting a restart; unambiguous check time; repository names trimmed and quoted.

### 0.3 and earlier
- Pre-release builds, tested privately.
