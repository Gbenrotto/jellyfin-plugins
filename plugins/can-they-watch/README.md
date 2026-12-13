# Can They Watch

A Jellyfin server plugin that answers one question for an administrator: **can this person watch this whole playlist, collection or series, and if not, why not?**

It checks each item for one user and gives a verdict, Ready or Not ready, with a one-line reason for every problem. It changes nothing.

![The dashboard page after a check](docs/dashboard-page.png)

*Screenshot from the integration test: test films, test users.*

## Built with an AI assistant

This plugin was developed primarily with an LLM (Anthropic's Claude), under the direction of its maintainer, who reviews every change and can explain what the code does and why. This statement follows the [Jellyfin LLM policy](https://jellyfin.org/docs/general/contributing/llm-policies).

## What it checks

| Check | Passes when | Notes |
| --- | --- | --- |
| Visible | Jellyfin shows the item to this user | The verdict is Jellyfin's own (`IsVisibleStandalone`). The reason (rating above the limit, unrated item blocked, blocked tag, missing allowed tag, hidden parent, library not open to this user) is worked out afterwards by asking Jellyfin's checks one rule at a time. |
| In library | The item is in the library | Fails for a series episode Jellyfin knows of but does not have, or a playlist or collection entry whose item was deleted. Jellyfin's own "Clean up collections and playlists" task removes such entries later. |
| Resolution | Shown for every video | Fails only if you set a minimum. Widescreen films count by width, so 1920x800 is 1080p. 3% slack for small crops. |
| Language | An audio stream in the required language | The language you set, or else the person's own preferred audio language. Not checked if neither is set, or the file's audio is not tagged. |
| Playable | The file is on disk and Jellyfin has its video stream and running time | A storage that does not answer within 5 seconds is reported as not checked, not as missing; after three such timeouts the rest are skipped. |

Account problems are shown once above the list: disabled account, no permission to play media (both make the list Not ready), viewing hours, no remote access.

## What it does not do

- Change anything: no tags, ratings, policies, playlists or files. It only reads.
- Look online. Whether films are missing from a collection would need an online lookup, so it is not checked.
- Predict transcoding for a particular TV or phone, or check subtitles.
- Show anything to non-administrators. A report shows what another person can and cannot see.

## Using it

Dashboard > Plugins > Can They Watch. Pick a list and a person, then **Check now**. **Re-check this pair every week** saves the pair; the scheduled task *Can They Watch: re-check saved lists* (Sundays 04:00 by default, change it under Scheduled Tasks) rebuilds those reports.

Settings: minimum resolution (none by default), required audio language (empty: each person's own preference), include specials in series (off), most items per list (2,000).

Series reports leave out specials (season 0) unless you turn them on. A playlist is checked exactly as it is: if Jellyfin added a series' specials to it, they are checked.

## API

All endpoints need an administrator.

| Method | Path | Returns |
| --- | --- | --- |
| GET | `/CanTheyWatch/Lists` | Playlists, collections and series |
| GET | `/CanTheyWatch/Report?listId=&userId=` | `{ "Report": … }`, the last saved report; `{}` if there is none yet |
| POST | `/CanTheyWatch/Report/Run?listId=&userId=` | A fresh report (also saved) |

## Data and privacy

- Settings (ids and numbers only) are stored by Jellyfin in the plugin's XML configuration.
- The last report per list and user is kept in `reports.json` in the plugin's data folder (at most 200 reports). It holds item names and reasons, not watch history. Uninstalling deletes it.
- Logs at Information level carry ids, counts and timings only: no names, titles or paths.
- No telemetry and no network calls.

## Known limits

- If Jellyfin's own visibility rules have a bug, this plugin reports what Jellyfin does, bug included. Several such bugs have been reported against 10.11 and 12.x.
- Missing episodes are only known when Jellyfin's metadata lists them.
- The named reason for a hidden item is an explanation, not the decision. Tags are matched ignoring case, accents and punctuation, which covers how both 10.11 and 12.x compare them.

## Install

Add the catalogue (see the [repository README](../../README.md)) and install *Can They Watch* from the catalogue, or unzip the release zip for your Jellyfin line into a folder under `plugins/` and restart:

| Jellyfin | Zip |
| --- | --- |
| 10.11.x | `can-they-watch_<version>.0_abi-10.11.0.0.zip` |
| 12.x | `can-they-watch_<version>.1_abi-12.0.0.0.zip` |

## Reporting problems

Open an issue on this repository with the Jellyfin version, the plugin version, and the report JSON from `/CanTheyWatch/Report` if you can share it.

## Credits

- The idea of "readiness rules" for what is ready to watch was explored earlier by [wtw (What to Watch)](https://github.com/1-Felix/wtw), a separate dashboard. No code was taken from it.
- Built against Jellyfin's public plugin packages; behaviour checked against the Jellyfin source at v10.11.11 and v12.4.

## Licence

GNU General Public License v3.0. See [LICENSE](../../LICENSE).
