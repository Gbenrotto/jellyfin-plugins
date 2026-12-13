# Jellyfin plugins by Gbenrotto

Server-side plugins for [Jellyfin](https://jellyfin.org). One repository holds the source of every plugin and the plugin catalogue (`manifest.json`) that Jellyfin reads.

## Add the catalogue to Jellyfin

Dashboard > Plugins > Repositories > add:

```
https://raw.githubusercontent.com/Gbenrotto/jellyfin-plugins/main/manifest.json
```

Then install from Dashboard > Plugins > Catalogue.

## Plugins

| Plugin | What it does | Jellyfin | Status |
| --- | --- | --- | --- |
| [Upgrade Preflight](plugins/upgrade-preflight) | Before you upgrade Jellyfin, see which installed plugins have a build for the version you are moving to. Read-only. | 10.11.x, 12.x | Early |
| [Can They Watch](plugins/can-they-watch) | Check whether one person can watch a whole playlist, collection or series, and why not. Read-only. | 10.11.x, 12.x | In development |

## Built with an AI assistant

These plugins are developed primarily with an LLM (Anthropic's Claude), under the direction of the maintainer, who reviews every change and can explain what the code does and why. This follows the [Jellyfin LLM policy](https://jellyfin.org/docs/general/contributing/llm-policies). Each plugin's README says the same.

## Principles

- Server-side only: no changes to Jellyfin's web client.
- No telemetry. Network use is limited to what each README states.
- API endpoints need an administrator.

## Layout

```
plugins/<name>/        source, unit tests, packaging script and README for each plugin
tests/integration/     tests against real Jellyfin servers in Docker
scripts/               catalogue tooling (update-manifest.py)
plugins.json           catalogue metadata for each plugin
manifest.json          the catalogue Jellyfin reads
```

## Releasing (maintainer)

1. Tag `<plugin>-v<version>` (for example `upgrade-preflight-v0.4.0`). CI builds, runs the unit and integration tests, and creates a draft GitHub release with the zips.
2. Review and publish the draft.
3. Run `scripts/update-manifest.py <plugin> manifest-entries.json` with the entries file from the release build, and commit `manifest.json`.

## Licence

GNU General Public License v3.0. See [LICENSE](LICENSE).
