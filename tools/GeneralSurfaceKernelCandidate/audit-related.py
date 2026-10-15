"""Verify the completed isolated original finite-surface regression receipt."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[2]
stage = root / 'artifacts/d8-general-related-debug-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
trx, = list((stage / 'results').glob('*.trx'))
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
tree = ET.parse(trx)
rows = tree.findall('.//t:UnitTestResult', ns)
assert len(rows) == 267 and all(r.attrib['outcome'] == 'Passed' for r in rows)
assert len({r.attrib['testId'] for r in rows}) == 267
names = Counter(r.attrib['testName'] for r in rows)
assert all(v == 1 for v in names.values())
general = [n for n in names if 'GeneralFiniteSurfaceProductTests.' in n]
assert len(general) == 24
assert all('FiniteSurface' in n for n in names)
policy = read(root / 'capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json')
assert not set(names).intersection(policy['exactTestNames'])
freeze = read(root / 'artifacts/af-final87-11/freeze.json')
loaded = read(stage / 'actual-loaded-native.json')
assert loaded['processId'] == 776
modules = loaded['native']
assert len(modules) == 62
assert {r['name']: r['sha256'] for r in modules} == {r['name']: r['sha256'] for r in freeze['native62']}
for row in modules:
    p = Path(row['path'])
    assert p.parent == root / 'tools/GeneralSurfaceKernelCandidate/bin/Debug/net10.0/occt'
    assert sha(p) == row['sha256']
observed = read(stage / 'runtime-payload-observation1.json')
assert observed['processId'] == loaded['processId']
record = dict(state='ISOLATED_DEBUG_ORIGINAL_FINITE243_GENERAL24_PASSED',
    passed=267, failed=0, skipped=0, originalFinite=243, general=24,
    trx=dict(path=str(trx), sha256=sha(trx)),
    actualNative62=dict(path=str(stage / 'actual-loaded-native.json'), sha256=sha(stage / 'actual-loaded-native.json')),
    observedPayload=dict(path=str(stage / 'runtime-payload-observation1.json'), sha256=sha(stage / 'runtime-payload-observation1.json')),
    sourceArchive=[dict(path=str(p), sha256=sha(p)) for p in sorted((stage / 'source').glob('*')) if p.is_file()],
    deferred24Executed=False, laterLifecycleAssertionsVerified=False,
    laterUnknownViewModelVerified=False, wholeApplicationVerified=False, AFComplete=False)
out = stage / 'verification.json'
assert not out.exists(), 'Preserve previous receipt'
out.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Debug original finite243 + general24 passed; actual native62 verified.')
