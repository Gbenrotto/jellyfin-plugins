"""Stages one case set: a Jellyfin config folder with the fake plugins and Upgrade Preflight
installed, plus repository manifests and zips to serve over HTTP.
Usage: stage.py <main|disabled|crash> <Upgrade Preflight 10.11 zip> <manifest base URL>
"""
import hashlib
import json
import os
import shutil
import sys
import zipfile

import cases

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.environ.get('WORK', os.path.join(HERE, '..', '.work'))
name, preflight_zip, base_url = sys.argv[1], sys.argv[2], sys.argv[3].rstrip('/')
case_set = cases.SETS[name]
dlls = os.path.join(WORK, 'dlls')
srv, cfg = os.path.join(WORK, 'srv', name), os.path.join(WORK, name, 'config')
shutil.rmtree(srv, ignore_errors=True)
shutil.rmtree(os.path.join(WORK, name), ignore_errors=True)
os.makedirs(srv)
os.makedirs(os.path.join(cfg, 'plugins'))
TS = '2025-06-01T00:00:00Z'
manifests = {'A': [], 'B': []}


def meta(guid, nm, desc, ver, abi, **extra):
    return dict(guid=guid, name=nm, description=desc, overview='', owner='integration-test', category='General',
                version=ver, targetAbi=abi, timestamp=TS, changelog='', assemblies=[], **extra)


for k, c in case_set.items():
    listed_id, listed_name = c.get('catguid', c['guid']), c.get('catname', k)
    iv, ia = c['inst']
    d = os.path.join(cfg, 'plugins', f'{k}_{iv}')
    os.makedirs(d)
    shutil.copy(os.path.join(dlls, k, f'{iv}-abi{ia}', f'{k}.dll'), d)
    json.dump(meta(c['guid'], c.get('instname', k), c['desc'], iv, ia, status=c.get('status', 'Active'), autoUpdate=c.get('autoupdate', True), imagePath=''),
              open(os.path.join(d, 'meta.json'), 'w'), indent=1)
    for repo, releases in c['repos'].items():
        versions = []
        for ver, abi in releases:
            tag = f"{ver}-abi{abi or 'none'}"
            zip_name = f'{k}_{tag}_{repo}.zip'
            zip_path = os.path.join(srv, zip_name)
            with zipfile.ZipFile(zip_path, 'w') as z:
                z.write(os.path.join(dlls, k, tag, f'{k}.dll'), f'{k}.dll')
                z.writestr('meta.json', json.dumps(meta(listed_id, listed_name, c['desc'], ver, abi, autoUpdate=True)))
            versions.append(dict(version=ver, changelog=tag, targetAbi=abi, sourceUrl=f'{base_url}/{name}/{zip_name}',
                                 checksum=hashlib.md5(open(zip_path, 'rb').read()).hexdigest(), timestamp=TS))
        manifests[repo].append(dict(guid=listed_id, name=listed_name, description=c['desc'], overview=c['desc'],
                                    owner='integration-test', category='General', imageUrl='', versions=versions))
for repo, m in manifests.items():
    json.dump(m, open(os.path.join(srv, f'manifest{repo}.json'), 'w'), indent=1)
zipfile.ZipFile(preflight_zip).extractall(os.path.join(cfg, 'plugins', 'UpgradePreflight_test'))
print(f'staged {len(case_set)} cases in {cfg}')
