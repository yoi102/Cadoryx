"""Prepare the exact qualified-candidate SDK delta without changing the root checkout."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import base64
import hashlib
import json
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('candidate', type=int)
parser.add_argument('--sdk-delta-only', action='store_true',
                    help='Prepare only unchanged SDK targets; record other original-source drift without validating current product code.')
args = parser.parse_args()
assert 1 <= args.candidate <= 100
stage = ROOT / f'artifacts/af-final87-{args.candidate}'
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
ref = lambda path: dict(path=path.relative_to(ROOT).as_posix(), sha256=sha(path))
freeze = read(stage / 'freeze.json')
workspace = Path(freeze['workspace'])
original = {row['path']: row['sha256'] for row in freeze['rootSource']}
candidate = {row['path']: row['sha256'] for row in freeze['candidateSource']}
assert freeze['version'] in ('8.0.1-preview.88','8.0.1-preview.89','8.0.1-preview.90')
if freeze['version'] in ('8.0.1-preview.89','8.0.1-preview.90'):
    preparation = read(stage / 'preparation.json')
    assert preparation['sdkUpgradeFrom'] and preparation['additionalDiscovery']
root_drift = []
for name, digest in original.items():
    current = ROOT / name
    if not current.is_file() or sha(current) != digest:
        assert args.sdk_delta_only, f'Root source drift: {name}'
        root_drift.append(dict(path=name, frozenRootSha256=digest,
                               currentSha256=sha(current) if current.is_file() else None))
for name, digest in candidate.items():
    assert sha(workspace / name) == digest, f'Candidate source drift: {name}'
changes = {name for name in original if original[name] != candidate.get(name)}
settings = {'Directory.Build.props', 'NuGet.Config', 'Cadoryx.wpf/runtime-baseline.json'}
locks = changes - settings
assert settings <= changes and all(name.endswith('/packages.lock.json') for name in locks)
for name in changes:
    assert sha(ROOT / name) == original[name], f'SDK target changed since freeze: {name}'
sdk = read(stage / 'sdk-reception.json')
assert sdk['version'] == freeze['version'] and len(sdk['packages']) == 14
package_hashes = {}
for row in sdk['packages']:
    path = Path(sdk['feed']) / row['name']
    assert sha(path) == row['sha256']
    package_id = path.name.removesuffix('.' + freeze['version'] + '.nupkg')
    package_hashes[package_id] = base64.b64encode(hashlib.sha512(path.read_bytes()).digest()).decode()
old_version = read(ROOT / 'Cadoryx.wpf/runtime-baseline.json')['occtSharpPackage']
new_version = freeze['version']
sdk_entries = 0
for name in sorted(locks):
    before, after = read(ROOT / name), read(workspace / name)
    assert before['version'] == after['version']
    assert before['dependencies'].keys() == after['dependencies'].keys()
    for framework, packages in before['dependencies'].items():
        restored = after['dependencies'][framework]
        assert packages.keys() == restored.keys()
        for package_id, value in packages.items():
            actual = restored[package_id]
            if package_id.startswith('OcctSharp'):
                assert actual['resolved'] == new_version
                assert actual['contentHash'] == package_hashes[package_id]
                expected = json.loads(json.dumps(value).replace(old_version, new_version))
                expected['contentHash'] = actual['contentHash']
                assert expected == actual, (name, framework, package_id)
                sdk_entries += 1
            else:
                # Project dependency ranges may reference the SDK; unrelated data stays exact.
                expected = json.loads(json.dumps(value).replace(old_version, new_version)) if value.get('type') == 'Project' else value
                assert expected == actual, (name, framework, package_id)
before = read(ROOT / 'Cadoryx.wpf/runtime-baseline.json')
after = read(workspace / 'Cadoryx.wpf/runtime-baseline.json')
allowed = {'occtSharpPackage', 'nativeAbi', 'bridgeVersion', 'nativeSha256'}
assert {key: value for key, value in before.items() if key not in allowed} == {key: value for key, value in after.items() if key not in allowed}
config = ET.parse(workspace / 'NuGet.Config')
local = config.getroot().find("./packageSources/add[@key='final87']")
assert local is not None and Path(local.attrib['value']).resolve() == Path(sdk['feed']).resolve()
local.set('value', Path(sdk['feed']).relative_to(ROOT).as_posix())
prepared = stage / 'root-integration-preview1'
assert not prepared.exists(), 'Preserve existing preparation'
prepared.mkdir()
rows = []
for name in sorted(changes):
    target = prepared / name
    target.parent.mkdir(parents=True, exist_ok=True)
    if name == 'NuGet.Config':
        config.write(target, encoding='utf-8', xml_declaration=True)
    else:
        target.write_bytes((workspace / name).read_bytes())
    rows.append(dict(target=name, before=ref(ROOT / name), candidate=ref(workspace / name), prepared=ref(target)))
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(), state='EXACT88_ROOT_DELTA_PREPARED_APPLICATION_ACCEPTANCE_PENDING',
              freeze=ref(stage / 'freeze.json'), sdkReception=ref(stage / 'sdk-reception.json'),
              settings=sorted(settings), locks=len(locks), verifiedSdkLockEntries=sdk_entries, changes=rows,
              nonSdkDependenciesChanged=False, productCodeChanged=False, productionApplied=False,
              sdkDeltaOnly=args.sdk_delta_only, changedOriginalRootSources=root_drift,
              driftInventoryIncludesNewSources=False, currentProductAcceptanceProved=False,
              relativeLocalFeed=local.attrib['value'], publicPublication=False, AFComplete=False)
(prepared / 'preparation.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print(json.dumps(dict(preparedFiles=len(rows), sdkLocks=len(locks), sdkEntries=sdk_entries, productionApplied=False)))
