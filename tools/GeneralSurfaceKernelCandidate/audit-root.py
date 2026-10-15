"""Audit current root lifecycle/finite regression runs against original names."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import sys
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[2]
stage = root / 'artifacts' / sys.argv[1]
assert stage.parent == root / 'artifacts'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p), sha256=sha(p))
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
rows = ET.parse(stage / 'runtime.trx').findall('.//t:UnitTestResult', ns)
assert all(r.attrib['outcome'] == 'Passed' for r in rows)
assert len({r.attrib['testId'] for r in rows}) == len(rows)
actual = Counter(r.attrib['testName'] for r in rows)
prior, = (root / 'artifacts/d8-general-related-debug-1/results').glob('*.trx')
baseline = ET.parse(prior).findall('.//t:UnitTestResult', ns)
is_general = 'general-lifecycle' in stage.name
combined = 'combined' in stage.name
expected = Counter(r.attrib['testName'] for r in baseline
    if combined or ('GeneralFiniteSurfaceProductTests.' in r.attrib['testName']) == is_general)
assert actual == expected and len(rows) == (267 if combined else 24 if is_general else 243)
policy = read(root / 'capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json')
assert not set(actual).intersection(policy['exactTestNames'])
record = dict(state='CURRENT_ROOT_SELECTED_REGRESSION_PASSED', passed=len(rows),
    failed=0, skipped=0, trx=ref(stage / 'runtime.trx'), originalNames=ref(prior),
    deferred24Executed=False, wholeApplicationVerified=False, AFComplete=False)
if is_general:
    record['lifecycleSource'] = ref(stage / 'GeneralFiniteSurfaceProductTests.cs')
    record['commandSource'] = ref(stage / 'RecomputeCommand.cs')
else:
    native = read(stage / 'loaded-native.json')['native']
    freeze = read(root / 'artifacts/af-final87-11/freeze.json')
    assert len(native) == 62
    assert {r['name']: r['sha256'] for r in native} == {r['name']: r['sha256'] for r in freeze['native62']}
    for row in native:
        p = Path(row['path'])
        configuration = 'Debug' if '-debug' in stage.name else 'Release'
        assert p.parent == root / f'Cadoryx.Tests/bin/{configuration}/net10.0/occt'
        assert sha(p) == row['sha256']
    record['actualNative62'] = ref(stage / 'loaded-native.json')
out = stage / 'verification.json'
assert not out.exists(), 'Preserve previous receipt'
out.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print(f'Current root {len(rows)} exact original case names passed.')
