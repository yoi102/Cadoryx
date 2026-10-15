"""Preserve both actual root discoveries before freezing the SDK91 candidate."""
from collections import Counter
from pathlib import Path
import argparse
import hashlib
import json

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('--attempt', type=int, choices=(1, 2), default=1)
attempt = parser.parse_args().attempt
extra = 12 if attempt == 2 else 0
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=p.relative_to(root).as_posix(), sha256=sha(p))
prior_path = root / 'artifacts/af-final87-18/freeze.json'
prior = json.loads(prior_path.read_text(encoding='utf-8-sig'))
assert prior['version'] == '8.0.1-preview.90' and prior['expectedTotal'] == 7262
discoveries, payloads, delta = [], [], None
for config in ('Release', 'Debug'):
    path = root / f'artifacts/d8-product91-discovery-{config}-{attempt}.log'
    current = Counter(line.strip() for line in path.read_text(encoding='utf-8-sig').splitlines()
                      if line.strip().startswith('Cadoryx.Tests.'))
    old = Counter(next(c for c in prior['configurations'] if c['configuration'] == config)['discoveredNames'])
    assert old <= current and sum(current.values()) == 7346 + extra
    added = current - old
    if delta is None:
        delta = added
    assert delta == added and sum(added.values()) == 84 + extra
    if attempt == 2:
        built = json.loads((root / 'artifacts/af-final87-20/freeze.json').read_text(encoding='utf-8-sig'))
        built_names = Counter(next(c for c in built['configurations'] if c['configuration'] == config)['discoveredNames'])
        assert built_names <= current and sum((current - built_names).values()) == 12
        assert all('.IncompleteLimitRejectsAtomicallyWithValidationFeedback(' in name for name in current - built_names)
    families = Counter()
    for name, count in added.items():
        families[name.split('.')[2]] += count
    assert families == dict(FiniteSurfaceFromProductTests=36 + extra, FiniteSurfaceFromCommandPreflightTests=22,
                            FiniteSurfaceFromEditorRetentionTests=19, FiniteSurfaceFromAuthoringTests=7)
    discoveries.append(ref(path))
    payloads.append(ref(root / f'Cadoryx.Tests/bin/{config}/net10.0/Cadoryx.Tests.dll'))
output = root / f'artifacts/d8-product91-additional-discovery{attempt}.json'
assert not output.exists(), 'Preserve the previous discovery receipt'
output.write_text(json.dumps(dict(priorFreeze=ref(prior_path), rootDiscovery=discoveries,
    rootTestPayload=payloads, additionalNames=dict(delta), expectedTotal=7346 + extra,
    additionalProjects=['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj'],
    preservedOriginal7262=True, expectedExecuted=7322 + extra, deferredCount=24, AFComplete=False), indent=2) + '\n')
print(output)
