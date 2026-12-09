# Upgrade Preflight for Jellyfin

Before you upgrade Jellyfin, see which of your installed plugins have a build for the version you are moving to.

> **Status:** early (0.4.0). Supports Jellyfin 10.11.x and 12.x. Load-tested in containers on 10.11.0, 10.11.6, 10.11.11, 12.0, 12.1, 12.2, 12.3 and 12.4 (official image) and 12.4 (linuxserver image). Jellyfin 10.10 and older are not supported: the server refuses to load the plugin.

## Built with an AI assistant

This plugin was developed primarily with an LLM (Anthropic's Claude), under the direction of its maintainer, who reviews every change and can explain what the code does and why. This statement follows the [Jellyfin LLM policy](https://jellyfin.org/docs/general/contributing/llm-policies).

## What it does

You choose a target: a version line such as `13` (meaning the newest 13.x) an exact version such as `12.4`, or `12.4.x` for the newest 12.4 patch. Left empty, it checks the next line after your server. A target older than your server, or an exact version you are already on, is refused. For every installed plugin the report gives one verdict:

| Verdict | Meaning | Blocks the upgrade? |
| --- | --- | --- |
| Ready | A repository lists a release declared for the target's line, and Jellyfin's updater will pick it after the upgrade. | No |
| Install by hand | A release for the target's line exists, but Jellyfin's updater will not install it by itself: the plugin is disabled or has auto-update off, the updater would pick a different build (for example the same version number is published for both lines, or an old-line release has a higher number), the release is not newer than the installed one, or another repository's listing will make the updater fail. Install it by hand after upgrading. | No |
| Not yet | Listed, but no release is declared for the target's line. It may still load; nothing confirms it. | Yes, unless the target is on the line the server already runs and the plugin loads now |
| Unknown | Not listed in any repository that could be read (usually installed by hand). | Yes, unless the target is on the line the server already runs and the plugin loads now |
| Built in | Ships inside the server (TMDb, OMDb and so on) and upgrades with it. | No |

Disabled plugins are reported but never block. Upgrade Preflight does not report on itself. A plugin that is already on a release declared for the target is **Ready**. If the repository lists the plugin under a different name from the installed one, the report adds a note (some authors reuse an ID).

If any repository lists a release whose `targetAbi` Jellyfin cannot read (for example `"12"`), the report warns that Jellyfin's "Update Plugins" task will fail outright, so no plugin will update by itself.

It then says whether the upgrade is clear or blocked, names the blocking plugins, and lists what to back up first.

You get the report three ways:

- **Dashboard page:** Dashboard > Plugins > Upgrade Preflight.
- **API (admin only):** `GET /UpgradePreflight/Report` returns the report for the saved target (rebuilt automatically if the target, the server version or the installed plugins changed). `POST /UpgradePreflight/Report/Refresh?target=12.4` builds a fresh one; a target that is not a Jellyfin version, or is older than or equal to the server, returns 400. Checks for a target other than the saved one are not cached.
- **Scheduled task:** "Upgrade preflight check", weekly by default, refreshes the report for the saved target.

## How it decides

Jellyfin loads a plugin when the server's version is at least the plugin's `targetAbi`. It sets no upper limit, so a build for an older line passes that check and then fails to load. Upgrade Preflight adds the missing limit:

> A release is **declared for** target T when its `targetAbi` is on T's line and no newer than T.

A line is the major version from 12 onward (12.x, 13.x) and major.minor before that (10.10.x, 10.11.x). Upgrade Preflight then imitates Jellyfin's updater on the new server to decide between **Ready** and **Install by hand**. The updater:

- skips disabled plugins and plugins with auto-update off;
- merges repositories in the order you configured them, matching plugins by ID only;
- drops releases whose `targetAbi` is newer than the server, and keeps releases with no `targetAbi`;
- takes the highest version newer than the one installed, with no line check; when two releases share a version number, the one listed first wins;
- never downgrades.

These predictions were checked against Jellyfin's real "Update Plugins" task (10.11.11 upgraded to 12.4) on 17 crafted cases, and all 17 matched.

This is a rule of thumb. A build for an older line can still load on a newer server: Upgrade Preflight's own 10.11 build ran on 12.4 in testing. So **Not yet** means "unverified", not "will break", and **Ready** means the author built for that line, not that the plugin works. Always back up before a major upgrade.

## What it does not do

- It never installs, updates, removes, enables or disables plugins.
- It does not change repository settings or any server setting.
- It does not take backups.
- It does not send telemetry.

## Data and network

- Reads: installed plugins, your configured plugin repositories, the server version.
- Network: downloads the manifests of **the repositories you have already configured**, using Jellyfin's own downloader. No other outbound calls.
- Writes: its own settings, and one cached report file (`last-report.json`) in its data folder (`plugins/Jellyfin.Plugin.UpgradePreflight/`). Uninstalling deletes the cached report; Jellyfin keeps the settings file (`plugins/configurations/Jellyfin.Plugin.UpgradePreflight.xml`).
- Each repository gets 30 seconds. One that times out, or that Jellyfin cannot parse, is named as unreadable and the rest of the report still runs.
- Auto-update is off in its own package: a new version installs only when you choose.

## Known limits

- Plugins installed by hand are always **Unknown**. If their `meta.json` declares a different line, the report says so; if they were installed without one, it says their target is unknown.
- A repository that cannot be read is named in the summary. Plugins that only it lists show as Unknown.
- The report does not know what a repository will publish later; re-run it before you upgrade.
- If Jellyfin ever breaks plugin compatibility inside a line, the rule will be wrong until it is updated.

## Install

Add this repository URL under Dashboard > Plugins > Repositories, then install Upgrade Preflight from the catalogue:

```
https://raw.githubusercontent.com/Gbenrotto/jellyfin-plugins/main/manifest.json
```

The zips are also attached to each [GitHub release](https://github.com/Gbenrotto/jellyfin-plugins/releases) (tags `upgrade-preflight-v<version>`) if you prefer to install by hand.

Builds: `10.11.x` (version `x.y.z.0`, targetAbi 10.11.0.0, .NET 9, built against Jellyfin 10.11.0 packages) and `12.x` (version `x.y.z.1`, targetAbi 12.0.0.0, .NET 10, built against 12.0.0 packages). Each is built against the oldest release of its line, so it loads on every release of that line. On 10.11 the catalogue offers only the 10.11 build. On 12.x it lists both; pick the higher (`.1`) version. (The 10.11 build also loaded on 12.4 in testing.)

Installed from the catalogue, the plugin's folder is `plugins/Upgrade Preflight_<version>/`. Installed by hand, use any folder name, e.g. `plugins/UpgradePreflight_<version>/`.

## Build from source

From `plugins/upgrade-preflight/`:

```bash
dotnet build src/Jellyfin.Plugin.UpgradePreflight -c Release   # both builds
dotnet test tests/Jellyfin.Plugin.UpgradePreflight.Tests          # runs on both .NET 9 and .NET 10
scripts/package.sh 0.4.0                                         # reproducible zips + manifest entries, in <repo>/artifacts/upgrade-preflight/
```

Integration tests against real Jellyfin servers in Docker are in [`tests/integration`](../../tests/integration) at the repository root; CI runs them on every push.

## Reporting problems

Open an issue on this repository with your Jellyfin version, the target you checked, and the JSON from `GET /UpgradePreflight/Report` (it contains plugin names and versions only).

## Credits

- Project layout and the dashboard-page pattern follow the [Jellyfin plugin template](https://github.com/jellyfin/jellyfin-plugin-template) (GPLv3).
- The compatibility rule is based on reading Jellyfin's `PluginManager` and `InstallationManager` source (10.11.11 and 12.4).

## Licence

GNU General Public License v3.0. See [LICENSE](../../LICENSE).
