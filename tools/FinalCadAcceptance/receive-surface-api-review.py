"""Independently verify the source-only surface API audit against the received SDK88."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import json
import shutil

ROOT = Path(__file__).resolve().parents[2]
SDK_ROOT = ROOT.parent / 'OcctSharp'
source = SDK_ROOT / 'OcctSharp/artifacts/migration-plan-20261013-cr-da/finite-surface-api-review-final88-1/receipt.json'
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
ref = lambda path: dict(path=str(path.resolve()), sha256=sha(path))
review = read(source)
assert review['state'] == 'READ_ONLY_FINAL88_API_SOURCE_FEASIBILITY_NOT_APPLICATION_OR_RUNTIME_QUALIFICATION'
received = read(ROOT / 'artifacts/af-sdk88-received-1/sdk-reception.json')
assert received['version'] == '8.0.1-preview.88'
baseline_path = SDK_ROOT / review['baseline']['path']
assert sha(baseline_path) == review['baseline']['sha256'] == received['qualification']['sha256']
freeze_path = SDK_ROOT / review['freeze']['path']
assert sha(freeze_path) == review['freeze']['sha256']
freeze = read(freeze_path)
assert freeze['packageVersion'] == received['version'] and len(freeze['sourceInputs']) == 2918
frozen = {row['path']: row for row in freeze['sourceInputs']}
assert len(review['verifiedExactSources']) == 23
sources = []
for row in review['verifiedExactSources']:
    captured = frozen[row['sourceFreezePath']]
    actual, copied = SDK_ROOT / row['path'], SDK_ROOT / captured['copy']
    current = SDK_ROOT / row['sourceFreezePath']
    assert sha(actual) == sha(copied) == sha(current) == row['sha256'] == captured['sha256']
    sources.append(dict(actual=ref(actual), frozen=ref(copied), current=ref(current)))
assert review['newManual'] == review['newDeclarationCredit'] == 0
assert not review['sdkSourceModified'] and not review['frozenPackagesModified']
assert all(review[key] == 'NOT RUN' for key in ('generation', 'compile', 'runtime'))
assert not review['wholeFiniteSurfaceDComplete']
app = Path(review['appSource']['path'])
assert app == ROOT / 'Cadoryx.Kernel.Occt/OcctFiniteSurfaceExtrusion.cs'
assert sha(app) == review['appSource']['sha256']
target = ROOT / 'artifacts/d8-general-surface-1'
assert not target.exists(), 'Preserve original reception'
target.mkdir()
copied_review = target / 'sdk-api-review.json'
shutil.copyfile(source, copied_review)
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
              state='SDK88_SURFACE_API_SOURCE_REVIEW_INDEPENDENTLY_RECEIVED_NOT_APPLICATION_PROOF',
              review=ref(copied_review), originalReview=ref(source), qualification=ref(baseline_path),
              sourceFreeze=ref(freeze_path), sourceCount=23, sources=sources, appSource=ref(app),
              existingOwnedEntryPoints=review['api'], sourceConfirmedGaps=review['sourceConfirmedGaps'],
              generatorPlanConditionalOnly=review['conditionalGeneratorPlan'],
              packageVersion=received['version'], newSdkApiOrPackageRequiredYet=False,
              finiteTrimmedDomainOrBranchProved=False, runtimeOrDesktopAccepted=False, AFComplete=False)
(target / 'sdk-api-reception.json').write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Exact23 sources match SDK88 frozen2918 and qualified received package; existing APIs received; application domain/branch proof pending.')
