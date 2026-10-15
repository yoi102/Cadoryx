"""Keep historical4 and current6 exact sources after adding batch regressions."""
from pathlib import Path
from datetime import datetime,timezone
import json,hashlib,shutil
ROOT=Path(__file__).resolve().parents[2];DEST=ROOT/'capability-evidence/diagnostics/f5-latest-feedback'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
old=ROOT/'artifacts/f5-latest-feedback-1/old-agent-1/Tests/AgentLatestToolFeedbackRetentionTests.cs'
current=ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs'
preparation=json.loads((DEST/'counterfactual-preparation.json').read_text())
assert sha(old)==preparation['sameNewTestSha256']
text=current.read_text();before=old.read_text()
start=text.index('    [Theory,InlineData(false),InlineData(true)]\n    public void LatestFeedbackInAMultiCallBatch')
end=text.index('    [Theory,InlineData(false),InlineData(true)]\n    public void ActualRejectedContract',start)
assert text[:start]+text[end:]==before
copies=[]
for source,name in [(old,'four-case-test-source.cs'),(current,'six-case-test-source.cs')]:
    target=DEST/name;assert not target.exists();shutil.copyfile(source,target);copies.append(ref(target))
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='ORIGINAL_FOUR_CASE_SOURCE_FROZEN_CURRENT_SIX_CASE_SOURCE_PRESERVES_ALL_ORIGINAL_BODIES',
    sources=copies,counterfactual=ref(DEST/'counterfactual-verification.json'),current65=ref(DEST/'batch-verification.json'),
    sourceReferenceInEarlierCounterfactualIsHistorical=True,oldFourBodiesByteExactAfterRemovingOnlyNewBatchMethod=True,
    providerRerun=False,AFComplete=False)
target=DEST/'test-source-preservation.json';assert not target.exists();target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(record['state'])
