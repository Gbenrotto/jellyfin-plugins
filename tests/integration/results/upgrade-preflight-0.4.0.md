# Upgrade Preflight 0.4.0: integration results

Run on 10/12/2026 (AEST) from commit 1567205 plus the fixture fix in this commit, in a cloud container with Docker.

## Zips (reproducible: two builds gave the same MD5)

```
73be45100fd5948044f1aac2d1df3555  upgrade-preflight_0.4.0.0_abi-10.11.0.0.zip
a9df858825488e47c2334a6e108fd1e5  upgrade-preflight_0.4.0.1_abi-12.0.0.0.zip
```

## Load checks

```
jellyfin/jellyfin:10.11.11 (server 10.11.11), upgrade-preflight_0.4.0.0_abi-10.11.0.0.zip
  ok   plugin status (Active)
  ok   GET report as admin (200)
  ok   GET report anonymous (401)
  ok   junk target (400)
  ok   target older than server (400)
  ok   scheduled task (Completed)
  ok   dashboard page (200)
  ok   load errors in log (0)
jellyfin/jellyfin:12.4 (server 12.4.0), upgrade-preflight_0.4.0.1_abi-12.0.0.0.zip
  ok   plugin status (Active)
  ok   GET report as admin (200)
  ok   GET report anonymous (401)
  ok   junk target (400)
  ok   target older than server (400)
  ok   scheduled task (Completed)
  ok   dashboard page (200)
  ok   load errors in log (0)
jellyfin/jellyfin:12.4 (server 12.4.0), upgrade-preflight_0.4.0.0_abi-10.11.0.0.zip
  ok   plugin status (Active)
  ok   GET report as admin (200)
  ok   GET report anonymous (401)
  ok   junk target (400)
  ok   target older than server (400)
  ok   scheduled task (Completed)
  ok   dashboard page (200)
  ok   load errors in log (0)
linuxserver/jellyfin:latest (server 12.4.0), upgrade-preflight_0.4.0.1_abi-12.0.0.0.zip
  ok   plugin status (Active)
  ok   GET report as admin (200)
  ok   GET report anonymous (401)
  ok   junk target (400)
  ok   target older than server (400)
  ok   scheduled task (Completed)
  ok   dashboard page (200)
  ok   load errors in log (0)
```
(linuxserver/jellyfin:latest was 12.4ubu2604-ls62.)

## Verdicts against Jellyfin's real updater (10.11.11 upgraded to 12.4)

```
[main] Update Plugins on 12.4: Completed
ok   C01 verdict=Ready         expected=Ready         installed=2.0.0.0-abi12.0.0.0      baseline: 12.x release newer
ok   C02 verdict=ManualInstall expected=ManualInstall installed=1.0.0.0-abi10.11.0.0     same version on both lines == installed
ok   C03 verdict=Ready         expected=Ready         installed=2.0.0.0-abi12.0.0.0      same newer version on both lines, 12.x listed first
ok   C04 verdict=ManualInstall expected=ManualInstall installed=2.0.0.0-abi10.11.0.0     same newer version on both lines, 10.11 listed first
ok   C05 verdict=ManualInstall expected=ManualInstall installed=3.0.1.0-abi10.11.0.0     installed newer than 12.x release
ok   C06 verdict=ManualInstall expected=ManualInstall installed=2.1.0.0-abi10.11.0.0     old-line release has higher number
ok   C07 verdict=ManualInstall expected=ManualInstall installed=1.0.0.0-abi10.11.0.0     autoUpdate false in meta.json
ok   C09 verdict=ManualInstall expected=ManualInstall installed=3.0.0.0-abinone          empty-targetAbi release with higher number
ok   C10 verdict=Ready         expected=Ready         installed=2.0.0.0-abi12.0.0.0      release targetAbi newer than target (12.5)
ok   C11 verdict=ManualInstall expected=ManualInstall installed=2.1.0.0-abi10.11.0.0     two repos, B has higher old-line version
ok   C12 verdict=ManualInstall expected=ManualInstall installed=2.0.0.0-abi10.11.0.0     two repos same version: A (first) = 10.11, B = 12.0
ok   C13 verdict=Ready         expected=Ready         installed=2.0.0.0-abi12.0.0.0      repository lists the id under another name
ok   C14 verdict=Unknown       expected=Unknown       installed=1.0.0.0-abi10.11.0.0     same name, different id in the repository
ok   C15 verdict=Ready         expected=Ready         installed=2.2.0.0-abi12.0.0.0      two repos: A = 12.0 v2.0, B = 12.0 v2.2
14/14 matched
[disabled] Update Plugins on 12.4: Completed
ok   C08 verdict=ManualInstall expected=ManualInstall installed=1.0.0.0-abi10.11.0.0     disabled plugin
1/1 matched
[crash] Update Plugins on 12.4: Failed
ok   C20 verdict=ManualInstall expected=ManualInstall installed=1.0.0.0-abi10.11.0.0     release with targetAbi "12" (Version.Parse throws)
ok   C21 verdict=ManualInstall expected=ManualInstall installed=1.0.0.0-abi10.11.0.0     ordinary plugin next to C20
2/2 matched
```

## Extra probes on 10.11.11

- Repositories serving `[]` and `null` are readable; invalid JSON and a 404 are named as unreadable (UP-15).
- Targets: `12.4.x` accepted and shown as 12.4.x; `10.11.x`, `10.11.12.x` accepted; `12.4.x.x` refused with 400 (UP-09).
