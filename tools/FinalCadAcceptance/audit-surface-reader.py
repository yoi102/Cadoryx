"""Independently check original13 reader results, compiled inputs and actual native modules."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import hashlib
import json
import math

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('iteration', type=int)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p.resolve()), sha256=sha(p))
stage = ROOT / f'artifacts/d8-general-surface-1/native-reader-{args.iteration}'
terminal_path = stage / 'terminal.json'
terminal = read(terminal_path)
assert terminal['state'] == 'BOTH13_NATIVE_READER_PASS_PENDING_INDEPENDENT_AUDIT_NOT_FEATURE_ACCEPTANCE'
freeze_path = Path(terminal['applicationFreeze']['path'])
assert sha(freeze_path) == terminal['applicationFreeze']['sha256']
freeze = read(freeze_path)
assert freeze['version'] == '8.0.1-preview.88'
assert {row['configuration'] for row in terminal['configurations']} == {'Release', 'Debug'}
assert len(terminal['configurations']) == 2
for row in terminal['inputs']:
    assert sha(Path(row['path'])) == row['sha256']
assert sha(Path(terminal['compiler']['path'])) == terminal['compiler']['sha256']
native = {row['name']: row['sha256'] for row in freeze['native62']}
assert len(native) == 62
records = []
for config in terminal['configurations']:
    assert config['exitCode'] == 0
    for row in config['payload']:
        assert sha(Path(row['path'])) == row['sha256']
    binding_path = Path(config['binding'])
    binding = read(binding_path)
    assert binding['processId'] == config['pid']
    assert {row['name']: row['sha256'] for row in binding['native']} == native
    assert len(binding['native']) == 62
    for row in binding['native']:
        assert sha(Path(row['path'])) == row['sha256']
        assert Path(row['path']).parent == stage / config['configuration'] / 'occt'
    result_path = Path(config['result']) / 'result.json'
    result = read(result_path)
    assert result['passed'] == result['expected'] == len(result['cases']) == 13
    assert result['nativeReaderExecuted']
    for flag in ['actualPlanDirectionBound', 'originalDocumentMemberBound', 'finiteTrimCoverageProved',
                 'nativeUntilOrFromUntilConstructed', 'applicationFeatureAccepted', 'AFComplete']:
        assert result[flag] is False
    assert sum(bool(row.get('folded')) for row in result['cases']) == 1
    graphs = [row for row in result['cases'] if not row.get('folded')]
    assert {(row['spline'], row['rational'], row['axis']) for row in graphs} == {
        (spline, rational, axis) for spline in (False, True) for rational in (False, True) for axis in range(3)}
    for row in graphs:
        assert row['sourceDisposed'] and row['EveryBoundaryDefinitionExact']
        assert not row['HasAmbiguousUvArea'] and not row['finiteTrimCoverageProved']
        assert row['ProjectionCertificate']['IsProved']
        assert len(row['evaluations']) == 2
        for evaluation in row['evaluations']:
            expected, observed = evaluation['expected'], evaluation['Point']
            assert math.dist([expected[k] for k in ('X', 'Y', 'Z')],
                             [observed[k] for k in ('X', 'Y', 'Z')]) <= 1e-7
    folded = next(row for row in result['cases'] if row.get('folded'))
    assert not folded['ProjectionCertificate']['IsProved']
    a, b = folded['actualFirstPoint'], folded['actualSecondPoint']
    assert abs(a['X'] - b['X']) <= 1e-7 and abs(a['Y'] - b['Y']) <= 1e-7 and abs(a['Z'] - b['Z']) > .5
    records.append(dict(configuration=config['configuration'], result=ref(result_path), actualNative62=ref(binding_path)))
assert len({row['pid'] for row in terminal['configurations']}) == 2
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
    state='BOTH_ORIGINAL13_NATIVE_READER_RESULTS_AND_ACTUAL62_VERIFIED_NOT_PRODUCT_FEATURE',
    terminal=ref(terminal_path), configurations=records,
    finiteTrimCoverageProved=False, actualPlanDirectionBound=False,
    nativeUntilOrFromUntilConstructed=False, applicationFeatureAccepted=False, AFComplete=False)
assert not args.output.exists(), 'Preserve immutable audit'
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Both original13 native reader results and actual62 verified; trim/feature/history still unproved.')
