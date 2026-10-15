"""Audit actual material differences without promoting them to exchange identity."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import json
import math

ROOT = Path(__file__).resolve().parents[2]
STAGE = ROOT / 'artifacts/f4-material91-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=p.relative_to(ROOT).as_posix(), sha256=sha(p))
prep_path = STAGE / 'source-preparation.json'
prep = read(prep_path)
freeze_path = Path(prep['applicationFreeze']['path'])
assert sha(freeze_path) == prep['applicationFreeze']['sha256']
freeze = read(freeze_path)
assert freeze['version'] == '8.0.1-preview.91'
for source in prep['sources']:
    for row in (source['source'], source['copy']):
        assert sha(Path(row['path'])) == row['sha256']
native = {r['name']: r['sha256'] for r in freeze['native62']}
managed = {r['name']: r['sha256'] for r in freeze['managed13']}
assert len(native) == 62 and len(managed) == 13


def check_report(report):
    for side in ('left', 'right'):
        row = report[side]
        assert sha(Path(row['path'])) == row['sha256']
    left, right = report['left']['leaves'], report['right']['leaves']
    pairs = report['pairs']
    assert len(pairs) == left * right
    assert {(r['leftObservation'], r['rightObservation']) for r in pairs} == {
        (i, j) for i in range(left) for j in range(right)}
    edges = {i: [] for i in range(left)}
    for pair in pairs:
        if pair['status'] == 'NotComparable':
            assert pair['error'] and pair['Message']
            continue
        values = [pair['missingVolume'], pair['addedVolume']]
        assert all(isinstance(x, (float, int)) and math.isfinite(x) and x >= 0 for x in values)
        same = all(x <= 1e-7 for x in values)
        assert pair['status'] == ('WithinTolerance' if same else 'Different')
        if same:
            edges[pair['leftObservation']].append(pair['rightObservation'])
    owners = {}

    def augment(i, visited):
        for j in edges[i]:
            if j in visited:
                continue
            visited.add(j)
            if j not in owners or augment(owners[j], visited):
                owners[j] = i
                return True
        return False

    matched = sum(augment(i, set()) for i in range(left))
    assert report['matchedOccurrences'] == matched
    assert report['nativeCoordinateMaterialMultisetMatches'] is (left > 0 and left == right and matched == left)
    assert report['absoluteVolumeTolerance'] == 1e-7
    for key in ('geometryToPhysicalUnitCorrespondenceProved', 'assemblyIdentityMappingProved',
                'faceIdentityMappingProved', 'fullInteroperabilityAccepted'):
        assert report[key] is False


def observation(path, published):
    data = read(path)
    assert len(data['nativeModules']) == 62
    assert {Path(r['path']).name: r['sha256'] for r in data['nativeModules']} == native
    for row in data['nativeModules']:
        p = Path(row['path'])
        assert p.parent.resolve() == (published / 'occt').resolve() and sha(p) == row['sha256']
    return data['records']


controls_expected = dict(identical=True, **{'renamed-and-reordered': True,
    'shifted-equal-volume': False, 'changed-shape-equal-volume': False, 'duplicate-multiplicity': False})
configs = []
for config in ('release', 'debug'):
    published = STAGE / f'published-{config}-1'
    assert {p.name: sha(p) for p in published.glob('OcctSharp*.dll')} == managed
    assert {p.name: sha(p) for p in (published / 'occt').glob('*.dll')} == native
    build = STAGE / f'publish-{config}-1.exit.json'
    assert read(build)['exitCode'] == 0
    log = STAGE / f'publish-{config}-1.log'
    text = log.read_text(encoding='utf-8-sig').lower()
    assert ' -> ' in text and 'warning ' not in text and 'error ' not in text
    path = STAGE / f'controls-{config}-1.json'
    assert read(STAGE / f'controls-{config}-1.exit.json')['exitCode'] == 0
    controls = observation(path, published)
    assert len(controls) == 5 and {r['name']: r['expected'] for r in controls} == controls_expected
    for row in controls:
        check_report(row['report'])
        assert row['report']['nativeCoordinateMaterialMultisetMatches'] is controls_expected[row['name']]
    reports = []
    for leg in ('native-written', 'written-returned', 'native-returned'):
        result = STAGE / f'{leg}-{config}-1.json'
        assert read(STAGE / f'{leg}-{config}-1.exit.json')['exitCode'] == 0
        report = observation(result, published)
        check_report(report)
        reports.append(dict(leg=leg, result=ref(result), leftOccurrences=report['left']['leaves'],
                            rightOccurrences=report['right']['leaves'], matched=report['matchedOccurrences'],
                            rawCoordinateMaterialMatches=report['nativeCoordinateMaterialMultisetMatches']))
    configs.append(dict(configuration=config, build=ref(build), controls=ref(path), controlsPassed=5,
                        actualNative62Verified=True, exactManaged13Verified=True, reports=reports))
out = ROOT / 'capability-evidence/diagnostics/f4-material91/verification.json'
assert not out.exists(), 'Preserve the previous independent audit'
out.parent.mkdir(parents=True, exist_ok=True)
out.write_text(json.dumps(dict(recordedUtc=datetime.now(timezone.utc).isoformat(),
    state='BOTH_MATERIAL_CONTROLS_AND_THREE_ACTUAL_ROUNDTRIP_LEGS_AUDITED',
    sourcePreparation=ref(prep_path), applicationFreeze=ref(freeze_path), configurations=configs,
    originalExternalObservation=ref(ROOT / 'artifacts/f4-occurrence-external91-1/external-verification1.json'),
    physicalUnitsProved=False, persistentIdentityProved=False, fullInteroperabilityAccepted=False,
    AFComplete=False), indent=2) + '\n', encoding='utf-8')
print('Both5 controls and actual3 legs audited; native62/managed13 exact; physical units/identity/PMI not certified.')
