"""Bind two actual root discoveries to prior7214 plus exactly General24."""
from pathlib import Path
from collections import Counter
import hashlib
import json

root = Path(__file__).resolve().parents[2]
stage = root / 'artifacts/d8-root-next-candidate1'
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=p.relative_to(root).as_posix(), sha256=sha(p))
prior_path = root / 'artifacts/af-final87-11/freeze.json'
prior = json.loads(prior_path.read_text(encoding='utf-8-sig'))
assert prior['expectedTotal'] == 7214 and prior['version'] == '8.0.1-preview.88'
discoveries, payloads = [], []
delta = None
for configuration in ('Release', 'Debug'):
    log = stage / f'discovery-{configuration.lower()}.log'
    actual = Counter(line.strip() for line in log.read_text(encoding='utf-8-sig').splitlines()
        if line.strip().startswith('Cadoryx.Tests.'))
    before = Counter(next(c for c in prior['configurations'] if c['configuration'] == configuration)['discoveredNames'])
    added = actual - before
    assert actual == before + added and sum(added.values()) == 24
    assert all(n.startswith('Cadoryx.Tests.GeneralFiniteSurfaceProductTests.') and v == 1 for n, v in added.items())
    assert delta is None or delta == added
    delta = added
    discoveries.append(ref(log))
    payloads.append(ref(root / f'Cadoryx.Tests/bin/{configuration}/net10.0/Cadoryx.Tests.dll'))
out = stage / 'additional-discovery.json'
assert not out.exists(), 'Preserve prior manifest'
record = dict(priorFreeze=ref(prior_path), additionalNames=list(delta.elements()),
    rootDiscovery=discoveries, rootTestPayload=payloads, expectedTotal=7238,
    additionalProjects=['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj'],
    AFComplete=False)
out.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Both actual root discoveries retain prior7214 and exactly General24.')
