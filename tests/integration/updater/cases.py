"""Test cases for comparing Upgrade Preflight's verdicts with Jellyfin's real updater.

Each case is one fake plugin installed on 10.11.11, with releases listed in repository A
(and sometimes B). After the server is upgraded to 12.4 and "Update Plugins" runs, a case
whose verdict is Ready must end up on a 12.x build, and every other case must not.
"""
import uuid

A, B = 'A', 'B'


def guid(n):
    return str(uuid.UUID(int=0x10a0000000000000000000000000000 + n))


# id -> desc, installed (version, targetAbi), releases per repository, expected verdict.
# Optional: status, autoupdate, catname (listed name), catguid (listed id).
CASES = {
    'C01': dict(desc='baseline: 12.x release newer', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '12.0.0.0'), ('1.0.0.0', '10.11.0.0')]}, expect='Ready'),
    'C02': dict(desc='same version on both lines == installed', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('1.0.0.0', '10.11.0.0'), ('1.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C03': dict(desc='same newer version on both lines, 12.x listed first', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '12.0.0.0'), ('2.0.0.0', '10.11.0.0')]}, expect='Ready'),
    'C04': dict(desc='same newer version on both lines, 10.11 listed first', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '10.11.0.0'), ('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C05': dict(desc='installed newer than 12.x release', inst=('3.0.1.0', '10.11.0.0'), repos={A: [('3.0.1.0', '10.11.0.0'), ('3.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C06': dict(desc='old-line release has higher number', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.1.0.0', '10.11.0.0'), ('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C07': dict(desc='autoUpdate false in meta.json', inst=('1.0.0.0', '10.11.0.0'), autoupdate=False, repos={A: [('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C09': dict(desc='empty-targetAbi release with higher number', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('3.0.0.0', ''), ('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C10': dict(desc='release targetAbi newer than target (12.5)', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('3.0.0.0', '12.5.0.0'), ('2.0.0.0', '12.0.0.0')]}, expect='Ready'),
    'C11': dict(desc='two repos, B has higher old-line version', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '12.0.0.0')], B: [('2.1.0.0', '10.11.0.0')]}, expect='ManualInstall'),
    'C12': dict(desc='two repos same version: A (first) = 10.11, B = 12.0', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '10.11.0.0')], B: [('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C13': dict(desc='repository lists the id under another name', inst=('1.0.0.0', '10.11.0.0'), catname='C13 Renamed', repos={A: [('2.0.0.0', '12.0.0.0')]}, expect='Ready'),
    'C14': dict(desc='same name, different id in the repository', inst=('1.0.0.0', '10.11.0.0'), catguid=guid(999), repos={A: [('2.0.0.0', '12.0.0.0')]}, expect='Unknown'),
    'C15': dict(desc='two repos: A = 12.0 v2.0, B = 12.0 v2.2', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '12.0.0.0')], B: [('2.2.0.0', '12.0.0.0')]}, expect='Ready'),
}

# A disabled plugin runs alone: with other plugins present, 10.11.11 may delete its folder at startup.
DISABLED = {
    # Jellyfin 10.11 (PluginManager.DiscoverPlugins) deletes a Disabled plugin's folder at startup
    # when an enabled plugin's NAME sorts after it, so this one is named to sort last.
    'C08': dict(desc='disabled plugin', instname='Zulu disabled C08', inst=('1.0.0.0', '10.11.0.0'), status='Disabled', repos={A: [('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
}

# One unreadable targetAbi makes the whole "Update Plugins" task fail on 12.4.
CRASH = {
    'C20': dict(desc='release with targetAbi "12" (Version.Parse throws)', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('3.0.0.0', '12'), ('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
    'C21': dict(desc='ordinary plugin next to C20', inst=('1.0.0.0', '10.11.0.0'), repos={A: [('2.0.0.0', '12.0.0.0')]}, expect='ManualInstall'),
}

SETS = {'main': CASES, 'disabled': DISABLED, 'crash': CRASH}

for _set in SETS.values():
    for _k, _v in _set.items():
        _v['guid'] = guid(int(_k[1:]))
