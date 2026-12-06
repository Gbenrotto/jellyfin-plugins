# Upgrade Preflight for Jellyfin

Before you upgrade Jellyfin, see which of your installed plugins have a build for the version you are moving to.

> **Status:** early (0.1). Tested on Jellyfin 10.11.11 and 12.4 in containers.

## Built with an AI assistant

This plugin was developed primarily with an LLM (Anthropic's Claude), under the direction of its maintainer, who reviews every change and can explain what the code does and why. This statement follows the [Jellyfin LLM policy](https://jellyfin.org/docs/general/contributing/llm-policies).

## What it does

You choose a target version (for example `12.4` or `13`). For every installed plugin the report gives one verdict:

| Verdict | Meaning |
| --- | --- |
| Ready | A configured repository lists a release built for the target's line. |
| Not yet | The plugin is listed, but no release targets that line yet. The newest release and its date are shown. |
| Unknown | No configured repository lists it (usually installed by hand), so it cannot be checked. Counts as a blocker. |
| Built in | Ships inside the server (TMDb, OMDb and so on) and upgrades with it. |

It then says whether the upgrade is clear or blocked, names the blocking plugins, and lists what to back up first.

You get the report three ways:

- **Dashboard page:** Dashboard > Plugins > Upgrade Preflight.
- **API (admin only):** `GET /UpgradePreflight/Report` returns the last report; `POST /UpgradePreflight/Report/Refresh?target=12.4` builds a new one.
- **Scheduled task:** "Upgrade preflight check", weekly by default, keeps the report current.

## How it decides

Jellyfin loads a plugin when the server's version is at least the plugin's `targetAbi`. It sets no upper limit, so a build for an older line passes that check and then fails to load. Upgrade Preflight adds the missing limit:

> A release counts as **Ready** for target T when its `targetAbi` is on T's line and no newer than T.

A line is the major version from 12 onward (12.x, 13.x) and major.minor before that (10.10.x, 10.11.x). This is a rule of thumb that matches how Jellyfin has broken plugins so far. **Ready means the author built for that line. It does not prove the plugin works.** Always back up before a major upgrade.

## What it does not do

- It never installs, updates, removes, enables or disables plugins.
- It does not change repository settings or any server setting.
- It does not take backups.
- It does not send telemetry.

## Data and network

- Reads: installed plugins, your configured plugin repositories, the server version.
- Network: downloads the manifests of **the repositories you have already configured**, using Jellyfin's own downloader. No other outbound calls.
- Writes: its own settings, and one cached report file (`last-report.json`) in its data folder.

## Known limits

- Plugins installed by hand are always **Unknown**. If their `meta.json` says they were built for an older line, the report says a rebuild will almost certainly be needed.
- A repository that cannot be reached is named in the summary. Plugins that only it lists show as Unknown.
- If Jellyfin ever breaks plugin compatibility inside a line, the rule will be wrong until it is updated.

## Install

Add the repository URL under Dashboard > Plugins > Repositories, then install Upgrade Preflight from the catalogue. *(Repository URL to come with the first public release.)*

Builds: `10.11.x` (targetAbi 10.11.0.0, .NET 9) and `12.x` (targetAbi 12.0.0.0, .NET 10). Jellyfin offers the right one automatically.

## Build from source

```bash
dotnet build src/Jellyfin.Plugin.UpgradePreflight -c Release   # both builds
dotnet test tests/Jellyfin.Plugin.UpgradePreflight.Tests
scripts/package.sh 0.1.0                                         # zips + manifest entries with MD5s
```

## Reporting problems

Open an issue on this repository with your Jellyfin version, the target you checked, and the JSON from `GET /UpgradePreflight/Report` (it contains plugin names and versions only).

## Credits

- Project layout and the dashboard-page pattern follow the [Jellyfin plugin template](https://github.com/jellyfin/jellyfin-plugin-template) (GPLv3).
- The compatibility rule is based on reading Jellyfin's `PluginManager` and `InstallationManager` source (10.11.11 and 12.4).

## Licence

To be decided before the first release (GPLv3 or a GPLv3-compatible permissive licence).
