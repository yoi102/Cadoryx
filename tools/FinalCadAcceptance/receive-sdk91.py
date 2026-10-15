"""Receive immutable local91 after independent audits and grant-bound explicit return."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import json
import shutil
import sys
from sdk_package_evidence import inspect_packages, sha

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/ArtifactRetention'))
from artifact_storage import require_artifact_storage
STORAGE = require_artifact_storage(ROOT)
SDK = ROOT.parent / 'OcctSharp'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
ref = lambda p: dict(path=str(p), sha256=sha(p))


def checked(row):
    path = Path(row['path'])
    path = path if path.is_absolute() else SDK / path
    assert sha(path) == row['sha256'], path
    return path


parser = argparse.ArgumentParser()
parser.add_argument('--return-receipt', type=Path, required=True)
parser.add_argument('--stage', type=Path, required=True)
args = parser.parse_args()
returned = read(args.return_receipt)
assert returned['explicitReturn'] and returned['rootMayResume']
assert returned['relatedJobs'] == 0
assert set(returned['jobsByKind']) == {'compile', 'native', 'window', 'fullCpu', 'model', 'performance'}
assert all(value == 0 for value in returned['jobsByKind'].values())
assert returned['candidatePackage'] == '8.0.1-preview.91'
grant = ROOT / 'artifacts/d8-cap-context-sdk-grant1/grant.json'
assert checked(returned['grant']).resolve() == grant.resolve()
assert checked(returned['sdkGrantCopy']).read_bytes() == grant.read_bytes()
qualification_path = checked(returned['qualification'])
qualification = read(qualification_path)
assert qualification['state'] == 'PASS_FINAL91_ISOLATED_CONTEXT_SDK_LOCAL_QUALIFICATION_APPLICATION_ACCEPTANCE_SEPARATE'
assert (qualification['packageVersion'], qualification['nativeAbi'], qualification['bridgeVersion']) == ('8.0.1-preview.91', '1.123', '0.138.0')
assert qualification['newManual'] == qualification['newDeclarationCredit'] == 0
assert qualification['originalManual'] == 4 and qualification['parserFailures'] == 28 and not qualification['semanticComplete']
assert checked(qualification['grant']).read_bytes() == grant.read_bytes()
refs = {key: checked(value) for key, value in qualification['refs'].items()}
base = qualification_path.parent
source = read(refs['source-final-1/freeze.json'])
assert len(source['sourceInputs']) == source['inputCount'] == 2893
assert len(source['bundledRuntimeInputs']) == 62
assert len(source['generatedOutputs']) == 426 and source['generatedIds'] == 28842
for row in source['sourceInputs'] + source['bundledRuntimeInputs']:
    assert sha(SDK / row['copy']) == sha(base / 'workspace' / row['path']) == sha(base / 'source-final-1/workspace' / row['path']) == row['sha256']
for row in source['generatedOutputs']:
    assert sha(base / 'workspace/OcctSharp' / row['path']) == sha(base / 'source-final-1/workspace/OcctSharp' / row['path']) == row['sha256']
assert sha(base / 'workspace/OcctSharp/generated/manifest.json') == source['manifestSha256']
feed_path = refs['feed-1/freeze.json']
packages = read(feed_path)
assert checked(packages['sourceFreeze']).resolve() == refs['package-source-1/freeze.json'].resolve()
payload = inspect_packages(feed_path.parent, packages['packages'], qualification['packageVersion'])
assert payload['native62'] == packages['expectedNative62'] and payload['managed13'] == packages['expectedManaged13']
snapshot = read(checked(packages['packageInputSnapshot']))
assert snapshot['state'] == 'PASS' and snapshot['packageVersion'] == qualification['packageVersion']
assert len(snapshot['sourceInputs']) == qualification['packageSnapshotInputs']
for row in snapshot['sourceInputs']:
    assert sha(base / 'package-source-1/workspace' / row['Path']) == row['Sha256']

# Root audits retain the original tests and compare real payload bytes. Do not
# rerun passing SDK consumers or replace an earlier failed receipt.
audits = {}
for name, state in [
    ('main-both', 'MAIN_LOCAL91_BOTH_GENERATOR463_RUNTIME2470_NATIVE84_ACTUAL62_INDEPENDENTLY_VERIFIED'),
    ('public', 'PUBLIC91_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED'),
    ('sample', 'EXACT91_SAMPLE_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED'),
    ('cold-release', 'COLD_LOCAL91_CONFIGURATION_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED'),
    ('cold-debug', 'COLD_LOCAL91_CONFIGURATION_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED')]:
    path = ROOT / f'artifacts/d8-context91-{name}-reception1/verification.json'
    data = read(path)
    assert data['state'] == state
    audits[name] = ref(path)
    if name in ('public', 'sample'):
        expected = refs['public-consumers-1/verification-1.json' if name == 'public' else 'sample-exact-package-1/freeze.json']
        assert checked(data['source']).resolve() == expected.resolve()
    if name.startswith('cold-'):
        assert data['configuration'].lower() == name.removeprefix('cold-')
        checked(data['actualNative'])
for name, expected_state in [
    ('source-parity', 'CONTEXT91_MAIN_COLD_SOURCE2893_RUNTIME62_GENERATED426_AND_PUBLIC_CONTRACTS_VERIFIED'),
    ('package-source', 'CONTEXT91_PACKAGE_SOURCE2893_CODE_AND426_GENERATED_EXACT_MAIN_ONLY_PROSE5_AND_RUNTIME2_DELTAS_VERIFIED'),
    ('abi', 'CONTEXT91_BOTH_GEOMETRIC_OWNED_ABI_AND46_PRIVATE_HEADERS_ORIGINAL_ASSERTIONS_VERIFIED'),
    ('inventory', 'CONTEXT91_FRESH_COMPLETE_INVENTORY_EQUAL90_ALL_CLASSIFICATIONS_AND28_FAILURES_VERIFIED')]:
    path = ROOT / f'artifacts/d8-context91-{name}-reception1/verification.json'
    audit = read(path)
    assert audit['state'] == expected_state
    audits[name] = ref(path)
    if name == 'package-source':
        assert checked(audit['sourceFreeze']).resolve() == refs['package-source-1/freeze.json'].resolve()
        assert checked(audit['originalQualifiedFreeze']).resolve() == refs['source-final-1/freeze.json'].resolve()
    if name == 'source-parity':
        assert checked(audit['sourceFreeze']).resolve() == refs['source-final-1/freeze.json'].resolve()
    if name == 'inventory':
        assert checked(audit['inventory']).read_bytes() == checked(audit['original90']).read_bytes()
    if name == 'abi':
        for row in audit['configurations'].values():
            for item in row.values():
                checked(item['terminal']); checked(item['log'])
for step in ('native-source-layout-1', 'private-headers-1'):
    terminal = refs[step + '/exit.json']
    assert read(terminal)['exitCode'] == 0
    assert read(terminal)['logSha256'] == sha(terminal.parent / 'output.log')
package_source = read(refs['package-source-1/freeze.json'])
assert package_source['inputCount'] == 2893 and len(package_source['bundledRuntimeInputs']) == 62
for row in package_source['sourceInputs'] + package_source['bundledRuntimeInputs']:
    assert sha(SDK / row['copy']) == sha(base / 'package-source-1/workspace' / row['path']) == row['sha256']
for row in package_source['generatedOutputs']:
    assert sha(base / 'package-source-1/workspace/OcctSharp' / row['path']) == row['sha256']
api = read(refs['api-compatibility-release-1/result.json'])
assert api == read(refs['api-compatibility-debug-1/result.json'])
assert api['AddedCount'] == 14 and api['RemovedCount'] == 0 and not api['HasBreakingChanges']
for label in ('release', 'debug'):
    exports = read(refs[f'export-compatibility-{label}-1/result.json'])
    assert exports['baselineCount'] == 41548 and exports['currentCount'] == 41550
    assert exports['removed'] == [] and exports['added'] == ['occtsharp_directional_boundary_context_snapshot', 'occtsharp_directional_boundary_project_in_context']
    for kind, expected in [('geometric', '97 C11 headers, thirty-four native size/offset assertions'),
                           ('owned', '250 release races / 16000 acquisitions')]:
        terminal = refs[f'{kind}-abi-{label}-{2 if kind == "owned" and label == "debug" else 1}/exit.json']
        log = terminal.parent / 'output.log'
        assert read(terminal)['exitCode'] == 0 and read(terminal)['logSha256'] == sha(log)
        assert expected in log.read_text(encoding='utf-8-sig')
inventory = read(refs['inventory-verification-1.json'])
assert checked(inventory['inventory']).read_bytes() == checked(inventory['baseline']).read_bytes()
assert inventory['states'] == {'Blocked': 38113, 'Emitted': 28842, 'Manual': 4, 'Skipped': 49407}
assert inventory['parserFailures'] == 28 and not inventory['semanticComplete']
closure = read(checked(inventory['dependencyClosure']))
assert closure['isComplete'] and closure['emittedDeclarationCount'] == 28842 and closure['generatedFileCount'] == 426
assert closure['managedProjectSplitReady'] and not closure['nativeDllSplitReady'] and not closure['issues']
gates = read(refs['releaseGates'])
expected_gates = {'main-both-full', 'cold-both-full', 'actual62-native-identities',
    'determinism-and-dependency-six-profiles', 'inventory-exact-full-classification',
    'abi-layout-lifetime', 'source-layout-private-headers', 'api-export-compatibility',
    'exact14-packages', 'fresh-public-consumers', 'exact-package-sample', 'sbom-provenance',
    'frozen90-immutability'}
assert len(gates['gates']) == len(expected_gates) and {r['id'] for r in gates['gates']} == expected_gates
assert all(r['state'] == 'PASS' for r in gates['gates']) and not gates['publicReleaseReady']
assert read(refs['packageContent'])['state'] == 'PASS' and read(refs['packageContent'])['releaseChecksums'] == 19
checksum_rows = refs['checksums'].read_text(encoding='utf-8-sig').splitlines()
assert len(checksum_rows) == 19
for line in checksum_rows:
    digest, name = line.split(None, 1)
    assert Path(name).name == name
    target = feed_path.parent / name if name.endswith('.nupkg') else refs['checksums'].parent / name
    assert sha(target) == digest
stage = ROOT / STORAGE.reference(args.stage, artifacts_only=True)
assert not stage.exists()
stage.mkdir()
feed = stage / 'feed'
feed.mkdir()
for row in payload['packages']:
    shutil.copyfile(feed_path.parent / row['name'], feed / row['name'])
    assert sha(feed / row['name']) == row['sha256']
result = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
    state='FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN',
    version=qualification['packageVersion'], nativeAbi=qualification['nativeAbi'], bridgeVersion=qualification['bridgeVersion'],
    explicitReturn=ref(args.return_receipt.resolve()), qualification=ref(qualification_path), independentAudits=audits,
    feed=str(feed), packages=[dict(name=r['name'], sha256=r['sha256']) for r in payload['packages']],
    managed13=[dict(name=n, sha256=h) for n,h in sorted(payload['managed13'].items())],
    native62=[dict(name=n, sha256=h) for n,h in sorted(payload['native62'].items())],
    originalFailuresPreserved=True, applicationAccepted=False, publicNuget=False, AFComplete=False, STEP24Retried=False)
(stage / 'sdk-reception.json').write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
print('Final91 exact14 local packages independently received; Cadoryx application still NOT RUN.')
