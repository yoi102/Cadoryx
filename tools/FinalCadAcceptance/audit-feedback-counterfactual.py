from pathlib import Path
from collections import Counter
from datetime import datetime,timezone
import hashlib,json,shutil,xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[2]
STAGE=ROOT/'artifacts/f5-latest-feedback-1/old-agent-1'
DEST=ROOT/'capability-evidence/diagnostics/f5-latest-feedback'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
def rows(path):
    root=ET.parse(path).getroot()
    return root.findall('.//t:UnitTestResult',{'t':root.tag.split('}')[0].strip('{')})
old=rows(STAGE/'results/runtime.trx');assert len(old)==4 and Counter(r.attrib['outcome'] for r in old)=={'Passed':2,'Failed':2}
new=[r for r in rows(DEST/'release.trx') if r.attrib['testName'].startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.')]
assert Counter(r.attrib['testName'] for r in old)==Counter(r.attrib['testName'] for r in new)
assert all(r.attrib['outcome']=='Passed' for r in new)
assert sha(STAGE/'Tests/AgentLatestToolFeedbackRetentionTests.cs')==sha(ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs')
for name,source in [('old-builder.trx',STAGE/'results/runtime.trx'),('counterfactual-preparation.json',STAGE/'preparation.json')]:
    target=DEST/name;assert not target.exists();shutil.copyfile(source,target)
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='SAME_FOUR_TESTS_OLD_BUILDER_TWO_FAILURES_CURRENT_ALL_PASS',
    oldTrx=ref(DEST/'old-builder.trx'),preparation=ref(DEST/'counterfactual-preparation.json'),current=ref(DEST/'release.trx'),
    oldPassed=2,oldFailed=2,currentPassed=4,sourceTest=ref(ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs'),
    modelNotRerun=True,newFullApplicationNotRun=True,AFComplete=False)
target=DEST/'counterfactual-verification.json';assert not target.exists()
target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(record['state'])
