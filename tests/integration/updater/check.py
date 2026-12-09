"""Compares Upgrade Preflight's verdicts (report recorded before the upgrade) with the
builds Jellyfin's updater actually installed afterwards.
Usage: check.py <main|disabled|crash>
A case passes when its verdict is the expected one, and Ready <=> a 12.x build installed.
"""
import glob
import hashlib
import json
import os
import sys

import cases

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.environ.get('WORK', os.path.join(HERE, '..', '.work'))
name = sys.argv[1]
case_set = cases.SETS[name]
report = json.load(open(os.path.join(WORK, f'{name}-report.json')))
verdicts = {p['Id'].replace('-', ''): p['Verdict'] for p in report['Plugins']}

builds = {}
for f in glob.glob(os.path.join(WORK, 'dlls', 'C*', '*', '*.dll')):
    builds[hashlib.md5(open(f, 'rb').read()).hexdigest()] = f.split(os.sep)[-2]

# Newest active folder per case (Jellyfin leaves the superseded one until the next restart).
installed = {}
for d in sorted(glob.glob(os.path.join(WORK, name, 'config', 'plugins', '*'))):
    dll = glob.glob(os.path.join(d, 'C*.dll'))
    if not dll:
        continue
    m = json.load(open(os.path.join(d, 'meta.json')))
    if m.get('status') in ('Superseded', 'Deleted'):
        continue
    case = os.path.basename(dll[0])[:-4]
    installed[case] = builds.get(hashlib.md5(open(dll[0], 'rb').read()).hexdigest(), 'unknown build')

failures = 0
for k, c in case_set.items():
    verdict = verdicts.get(c['guid'].replace('-', ''), 'missing')
    build = installed.get(k, 'missing')
    on_12 = build.split('-abi')[-1].startswith('12.')
    ok = verdict == c['expect'] and (verdict == 'Ready') == on_12
    failures += not ok
    print(f"{'ok  ' if ok else 'FAIL'} {k} verdict={verdict:13} expected={c['expect']:13} installed={build:24} {c['desc']}")
print(f'{len(case_set) - failures}/{len(case_set)} matched')
sys.exit(1 if failures else 0)
