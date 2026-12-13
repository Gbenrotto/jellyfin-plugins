# Changelog

## Can They Watch

### 0.1.1 (13/12/2026)
- First public release.
- Fixed: with Upgrade Preflight also installed, the server's API docs page (/api-docs) failed because both plugins had an API type named `Verdict`. Renamed to `ReadinessVerdict`; the JSON is unchanged.
- End-to-end tests now install Upgrade Preflight alongside and check that the API docs page loads.

### 0.1.0 (not released)
- First build: Visible, In library, Resolution, Language and Playable checks for one user and one playlist, collection or series; dashboard page, admin-only API, weekly re-check of saved pairs.

## Upgrade Preflight

### 0.4.0 (12/12/2026)
- First public release, under GPLv3, from the single `Gbenrotto/jellyfin-plugins` repository and catalogue.
- A target such as `12.4.x` now means the newest 12.4 patch (it was read as 12.4.0).
- Release and installed versions are compared exactly as Jellyfin's updater does (`1.2` and `1.2.0.0` are different versions).
- A plugin whose installed build is already declared for the target is Ready even when auto-update is off and a newer build is listed; the report notes the newer build.
- A repository whose catalogue is a valid empty list is no longer reported as unreadable.
- Built-in plugin detection resolves links and ignores case on Windows.
- Integration tests against real Jellyfin servers (load check on 10.11.11 and 12.4; verdicts checked against Jellyfin's own updater across a 10.11.11 to 12.4 upgrade) now run in CI.

### 0.3.2
- Disabled plugins awaiting a restart no longer block the report; status and auto-update are read from `meta.json`.
- Empty target saves before refreshing; clearer errors; `v12.4` accepted; impossible 10.x targets refused.

### 0.3.1
- Auto-update read from `meta.json` for plugins awaiting a restart; unambiguous check time; repository names trimmed and quoted.

### 0.3 and earlier
- Pre-release builds, tested privately.
