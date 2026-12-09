"""Builds one fake plugin DLL per (case, version, targetAbi) into WORK/dlls."""
import concurrent.futures as cf
import os
import shutil
import subprocess
import sys

import cases

HERE = os.path.dirname(os.path.abspath(__file__))
WORK = os.environ.get('WORK', os.path.join(HERE, '..', '.work'))
DUMMY = os.path.join(HERE, '..', 'dummy')
root = os.path.join(WORK, 'dlls')


def build(job):
    k, guid, ver, abi = job
    tag = f"{ver}-abi{abi or 'none'}"
    src, out = os.path.join(root, 'src', f'{k}_{tag}'), os.path.join(root, k, tag)
    if os.path.exists(os.path.join(out, f'{k}.dll')):
        return job, 0
    os.makedirs(src, exist_ok=True)
    shutil.copy(os.path.join(DUMMY, 'Dummy.csproj'), os.path.join(src, f'{k}.csproj'))
    text = open(os.path.join(DUMMY, 'Plugin.cs.tpl')).read().replace('NAME', k).replace('GUID', guid).replace('DummyNS', k + 'NS')
    open(os.path.join(src, 'Plugin.cs'), 'w').write(text)
    r = subprocess.run(['dotnet', 'build', src, '-c', 'Release', '-o', out, f'-p:AssemblyName={k}',
                        f'-p:AssemblyVersion={ver}', f'-p:FileVersion={ver}', f'-p:InformationalVersion={tag}',
                        '-p:IncludeSourceRevisionInInformationalVersion=false', '-nologo', '-v', 'q'],
                       capture_output=True, text=True)
    return job, (0 if r.returncode == 0 else r.stdout[-800:])


jobs = []
for case_set in cases.SETS.values():
    for k, c in case_set.items():
        versions = {c['inst']} | {rel for rels in c['repos'].values() for rel in rels}
        jobs += [(k, c['guid'], ver, abi) for ver, abi in versions]

failed = False
with cf.ThreadPoolExecutor(3) as ex:
    for job, rc in ex.map(build, jobs):
        if rc:
            failed = True
            print('FAILED', job, rc)
print(f'{len(jobs)} fixtures ready in {root}')
sys.exit(1 if failed else 0)
