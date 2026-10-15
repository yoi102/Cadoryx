"""Bind both actual root discoveries to candidate21 and the executed recovery cases."""
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path
import argparse
import hashlib
import json
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
import sys
sys.path.insert(0, str(ROOT / 'tools/ArtifactRetention'))
from artifact_storage import require_artifact_storage
STORAGE = require_artifact_storage(ROOT)
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=p.relative_to(ROOT).as_posix(), sha256=sha(p))
parser = argparse.ArgumentParser()
parser.add_argument('--stage', type=Path, required=True,
                    help='Existing stage with discovery-Release.log and discovery-Debug.log')
args = parser.parse_args()
stage = ROOT / STORAGE.reference(args.stage, artifacts_only=True)
assert stage.is_dir()
output = stage / 'additional-discovery.json'
assert not output.exists(), 'Preserve every prior discovery receipt'
prior_path = ROOT / 'artifacts/af-final87-21/freeze.json'
prior = read(prior_path)
assert prior['version'] == '8.0.1-preview.91' and prior['expectedTotal'] == 7358
proof_path = ROOT / 'capability-evidence/diagnostics/f5-reasoning-recovery/verification.json'
proof = read(proof_path)
for row in proof['sources']:
    assert sha(ROOT / row['path']) == row['sha256'], row['path']

discoveries, payloads, delta, cases = [], [], None, []
family = 'Cadoryx.Tests.LmStudioCompletionIntegrityTests.'
for config in ('Release', 'Debug'):
    evidence = next(c for c in proof['configurations'] if c['configuration'].lower() == config.lower())
    assert evidence['passed'] == 47 and evidence['failed'] == evidence['skipped'] == 0
    trx = ROOT / evidence['trx']['path']
    assert sha(trx) == evidence['trx']['sha256']
    tree = ET.parse(trx)
    ns = {'t': tree.getroot().tag.split('}')[0].strip('{')}
    rows = tree.findall('.//t:UnitTestResult', ns)
    assert len(rows) == 47 and all(r.attrib['outcome'] == 'Passed' for r in rows)
    executed = Counter(r.attrib['testName'] for r in rows)
    assert all(name.startswith(family) for name in executed)
    before = Counter(next(c for c in prior['configurations'] if c['configuration'] == config)['discoveredNames'])
    old_family = Counter({name: count for name, count in before.items() if name.startswith(family)})
    assert sum(old_family.values()) == 40 and old_family <= executed
    expected_delta = executed - old_family
    assert sum(expected_delta.values()) == 7
    path = stage / f'discovery-{config}.log'
    actual = Counter(line.strip() for line in path.read_text(encoding='utf-8-sig').splitlines()
                     if line.strip().startswith('Cadoryx.Tests.'))
    assert actual == before + expected_delta and sum(actual.values()) == 7365
    if delta is None:
        delta = expected_delta
    assert delta == expected_delta
    discoveries.append(ref(path))
    payloads.append(ref(ROOT / f'Cadoryx.Tests/bin/{config}/net10.0/Cadoryx.Tests.dll'))
    cases.append(evidence['trx'])
output.write_text(json.dumps(dict(recordedUtc=datetime.now(timezone.utc).isoformat(),
    priorFreeze=ref(prior_path), rootDiscovery=discoveries, rootTestPayload=payloads,
    additionalNames=dict(delta), expectedTotal=7365, expectedExecuted=7341, deferredCount=24,
    additionalProjects=['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj'],
    recoveryEvidence=ref(proof_path), executedRecoveryCases=cases,
    originalNamesAndMultiplicityPreserved=True, strictSTEP24Retried=False, AFComplete=False),
    indent=2) + '\n', encoding='utf-8')
print('Both actual7365 discoveries preserve original7358; exactly7 executed recovery cases added.')
