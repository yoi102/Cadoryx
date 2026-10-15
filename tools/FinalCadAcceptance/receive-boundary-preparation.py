"""Receive immutable SDK generator inputs, without treating static checks as runtime."""
from pathlib import Path
import hashlib
import json
import shutil
import sys

root = Path(__file__).resolve().parents[2]
sdk = root.parent / 'OcctSharp'
revision = int(sys.argv[1]) if len(sys.argv) == 2 else 2
assert revision in (2, 3)
stage = sdk / f'OcctSharp/artifacts/d8-directional-projection/source-preparation{revision}'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
prep = read(stage / 'preparation.json')
static = read(stage / 'static-verification-1.json')
assert prep['state'] == 'D8_ORIGINAL_GUARD_COMPLETE_BOUNDARY_GENERATOR_SOURCE_NOT_QUALIFIED'
assert static['preparation']['sha256'] == sha(stage / 'preparation.json')
assert len(prep['sourceInputs']) == static['maintainedInputs'] == 16
assert prep['newManual'] == prep['originalDeclarationCredit'] == 0
assert all(prep[k] == 'NOT RUN' for k in ('actualAst','generation','generatorTests','nativeCompile','managedCompile','runtime','packages'))
rows = []
for row in prep['sourceInputs'] + prep['maintainedTools']:
    original = sdk / row['copy']
    assert original.is_relative_to(stage) and sha(original) == row['sha256']
    rows.append((original, original.relative_to(stage), row['sha256']))
for row in prep['unchangedFrozenInputs'] + prep['sdkSources']:
    assert sha(sdk / row['path']) == row['sha256']
out = root / ('artifacts/d8-boundary-source-reception1' if revision == 2 else f'artifacts/d8-boundary-source-reception{revision}')
assert not out.exists(), 'Preserve original source reception'
out.mkdir()
for original, relative, expected in rows:
    target = out / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(original, target)
    assert sha(target) == expected
for name in ('preparation.json','static-verification-1.json'):
    shutil.copyfile(stage / name, out / name)
record = dict(state='IMMUTABLE_GENERATOR_INPUTS_STATIC_RECEIPT_HASH_VERIFIED_NOT_QUALIFIED',
    maintainedInputCount=16, maintainedToolCount=len(prep['maintainedTools']),
    originalSourcePreparation=dict(path=str(stage / 'preparation.json'), sha256=sha(stage / 'preparation.json')),
    copies=[dict(path=str(out / relative), sha256=expected) for _, relative, expected in rows],
    originalGuardAndOccurrenceDomainRuntimeVerified=False,
    generated=False, nativeCompiled=False, packagesAccepted=False, AFComplete=False)
(out / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Sixteen maintained inputs and source tools hash-bound and copied; SDK qualification not performed.')
