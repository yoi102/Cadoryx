"""Independently bind source-only directional composition to frozen SDK88."""
from pathlib import Path
import hashlib
import json
import shutil

root = Path(__file__).resolve().parents[2]
sdk = root.parent / 'OcctSharp'
review = sdk / 'OcctSharp/artifacts/d8-directional-projection/review1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
receipt = read(review / 'receipt.json')
assert receipt['state'] == 'PASS_READ_ONLY_FROZEN88_DIRECTIONAL_PROJECTOR_SOURCE_REVIEW_NOT_PRODUCT_PROOF'
assert receipt['inputSourceCount'] == len(receipt['frozenSources']) == 18
assert receipt['newGeneratedDeclarationCredit'] == receipt['newManual'] == receipt['actualJobsStarted'] == 0
assert all(receipt[k] == 'NOT RUN' for k in ('generation', 'compile', 'runtime'))
assert not receipt['wholeBoundaryDomainProven']
for key in ('sourceFreeze', 'inventory', 'sourceOnlyExample', 'generatorPlan', 'sdkSources'):
    row = receipt[key]
    assert sha(sdk / row['path']) == row['sha256']
freeze = read(sdk / receipt['sourceFreeze']['path'])
assert freeze['packageVersion'] == '8.0.1-preview.88' and freeze['inputCount'] == 2918
originals = {row['path']: row for row in freeze['sourceInputs']}
for row in receipt['frozenSources']:
    original = originals[row['freezePath']]
    assert row['sha256'] == original['sha256'] == sha(sdk / original['copy']) == sha(sdk / row['path'])
inventory = read(sdk / receipt['inventory']['path'])
declarations = {r['StableId']: r for r in inventory['FinalClassification']['Declarations']}
dependencies = receipt['existingEmittedDependencies']
assert len(dependencies) == 14 and len({r['StableId'] for r in dependencies}) == 14
for row in dependencies:
    assert row['State'] == declarations[row['StableId']]['State'] == 'Emitted'
out = root / 'artifacts/d8-directional-api-reception1'
assert not out.exists(), 'Preserve previous source receipt'
out.mkdir()
for name in ('receipt.json', 'generator-plan.json', 'existing88-source-example.cs'):
    shutil.copyfile(review / name, out / name)
record = dict(state='FROZEN88_EIGHTEEN_INPUTS_FOURTEEN_EMITTED_DEPENDENCIES_SOURCE_EXAMPLE_VERIFIED_NOT_COMPILED',
    packageVersion=freeze['packageVersion'], sourceInputCount=18, existingEmittedDependencyCount=14,
    copies=[dict(path=str(out / n), sha256=sha(out / n)) for n in ('receipt.json', 'generator-plan.json', 'existing88-source-example.cs')],
    newGeneratedCredit=0, generated=False, compiled=False, runtimeVerified=False,
    entireOriginalBoundaryOccurrencesProved=False, productFeatureAccepted=False, AFComplete=False)
(out / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('SDK88 eighteen inputs/fourteen existing emitted dependencies and source example verified; compile/runtime not run.')
