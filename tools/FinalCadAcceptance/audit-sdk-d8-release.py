"""Audit the actual new-pcurve SDK Release scope; package/application acceptance stays separate."""
from pathlib import Path
from collections import Counter
import json
import xml.etree.ElementTree as ET
import hashlib
import argparse

root = Path(__file__).resolve().parents[2]
sdk = root.parent / 'OcctSharp'
parser=argparse.ArgumentParser()
parser.add_argument('--configuration',choices=('Release','Debug'),default='Release')
parser.add_argument('--cold',action='store_true')
args=parser.parse_args()
stage = sdk / (f'OcctSharp/artifacts/d8-unit-1/runtime-cold-{args.configuration.lower()}-1' if args.cold else 'OcctSharp/artifacts/d8-unit-1/runtime-full-release-2' if args.configuration=='Release' else 'OcctSharp/artifacts/d8-unit-1/runtime-full-debug-1')
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p), sha256=sha(p))
trx, = (stage / 'results').glob('*.trx')
tree = ET.parse(trx)
rows = tree.findall('.//{*}UnitTestResult')
counters = tree.find('.//{*}Counters').attrib
assert all(int(counters[key]) == 2444 for key in ('total','executed','passed'))
assert all(int(counters[key]) == 0 for key in ('failed','error','timeout','aborted','notExecuted'))
assert len(rows) == 2444 and all(r.attrib['outcome'] == 'Passed' for r in rows)
assert len({r.attrib['executionId'] for r in rows}) == 2444
prior_path, = (stage.parent / 'runtime-full-release-1/results').glob('*.trx')
prior = ET.parse(prior_path).findall('.//{*}UnitTestResult')
before = Counter(r.attrib['testName'] for r in prior)
actual = Counter(r.attrib['testName'] for r in rows)
assert len(prior) == 2441 and before <= actual
added = actual - before
assert sum(added.values()) == 3
binding_path = stage / 'actual-loaded-native.json'
binding = read(binding_path)
assert binding['state'] == 'PASS_ACTUALLY_OBSERVED_MODULES' and binding['independentlySelectedSource']
assert binding['observed'] == binding['expectedPayloadDlls'] == len(binding['modules']) == 62
assert len({Path(r['path']).name for r in binding['modules']}) == 62
for row in binding['modules']:
    assert sha(Path(row['source'])) == row['sha256']
if args.configuration=='Debug' or args.cold:
    release_path,=(stage.parent/'runtime-full-release-2/results').glob('*.trx')
    assert actual==Counter(r.attrib['testName'] for r in ET.parse(release_path).findall('.//{*}UnitTestResult'))
label=('cold-' if args.cold else '')+args.configuration.lower()
out = root / f'artifacts/d8-sdk-full-{label}-reception1'
assert not out.exists(), 'Preserve prior full-scope receipt'
out.mkdir()
record = dict(state=f'SDK_D8_NEW_PCURVE_{label.upper()}2444_ALL_PASS_ORIGINAL2441_RETAINED_ACTUAL62_VERIFIED',
    trx=ref(trx), originalFull=ref(prior_path), actualNative62=ref(binding_path),
    passed=2444, failed=0, skipped=0, additionalNames=list(added.elements()),
    priorFullFailuresPreserved=True, debugVerified=args.configuration=='Debug', coldVerified=args.cold,
    packageAccepted=False, CadoryxApplicationAccepted=False, nativeLaneReturned=False, AFComplete=False)
(out / 'verification.json').write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print(f'SDK actual {label}2444 pass, original2441 names retained plus3, actual62 source hashes matched; package not accepted.')
