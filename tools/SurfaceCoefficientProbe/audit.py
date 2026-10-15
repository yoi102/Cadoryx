"""Audit actual finite spline fixtures; do not infer product feature acceptance."""
from pathlib import Path
import hashlib
import json
import sys
from datetime import datetime, timezone

root = Path(__file__).resolve().parents[2]
stage = root / f'artifacts/d8-coefficient-retention-probe-{int(sys.argv[1])}'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p.resolve()), sha256=sha(p))
result = read(stage / 'result.json')
freeze = read(root / 'artifacts/af-final87-11/freeze.json')
assert result['sdk'] == freeze['version'] == '8.0.1-preview.88'
modules = result['nativeModules']
assert len(modules) == 62
assert {r['name']: r['sha256'] for r in modules} == {r['name']: r['sha256'] for r in freeze['native62']}
for row in modules:
    path = Path(row['path'])
    assert path.parent == stage / 'publish/occt' and sha(path) == row['sha256']
rows = result['limitedRows']
assert len(rows) == 8
assert {(r['spline'], r['fromUntil'], r['hole']) for r in rows} == {
    (spline, mode, hole) for spline in (False, True) for mode in (False, True) for hole in (False, True)}
for row in rows:
    area = 12 if row['hole'] else 16
    expected = 500 + (area * 5 if row['fromUntil'] else area * 7 + .008 * (300 if row['hole'] else 400))
    assert row['nativeBuildCompleted'] and abs(row['volume'] - expected) <= 1e-7
    assert row['outsideVolume'] <= 1e-6 and row['capArea'] > 1e-8
    assert row['sourceUnchanged'] and row['completeNativeBoundaryCoverageChecked']
    assert row['originalFiniteStopCoversEntireNativeCaps']
    assert row['completePlanarStartCoverageChecked'] == (not row['fromUntil'])
    assert not row['productFeatureAccepted'] and not row['completeProfileCoverageProved']
    if 'originalFiniteFromCoversEntireNativeCaps' in row:
        assert row['originalFiniteFromCoversEntireNativeCaps'] == row['fromUntil']
        if row['fromUntil']:
            assert row['fromCapArea'] > 1e-8 and abs(row['fromCapArea'] - row['capArea']) <= 1e-7
    if 'historyCopiesSurvivedResultDisposal' in row:
        assert row['historyCopiesSurvivedResultDisposal'] and row['copiedHistoryCount'] > 0
assert len(result['locationRows']) == 4 and len(result['trimRows']) == 2
for row in result['locationRows']:
    assert row['poleError'] <= 1e-7 and row['sampleError'] <= 1e-7 and row['sourceUnchanged']
source = stage / 'source'
assert source.is_dir()
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
    state='EIGHT_ACTUAL_NATIVE_SPLINE_LIMITED_MATERIAL_CASES_AND_NATIVE62_VERIFIED_NOT_PRODUCT',
    result=ref(stage / 'result.json'), sources=[ref(p) for p in sorted(source.iterdir()) if p.is_file()],
    passed=8, actualNative62=True, independentIntegralTolerance=1e-7,
    originalFromCapsCovered=all(r.get('originalFiniteFromCoversEntireNativeCaps') for r in rows if r['fromUntil']),
    historyCopiesSurvivedResultDisposal=all(r.get('historyCopiesSurvivedResultDisposal') for r in rows),
    completeFromDomainCoverage=False, historyLifecycleAccepted=False,
    applicationFeatureAccepted=False, AFComplete=False)
output = stage / 'verification.json'
assert not output.exists(), 'Preserve immutable audit'
output.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Eight exact native limited material cases and actual62 verified; product and From-domain proof remain separate.')
