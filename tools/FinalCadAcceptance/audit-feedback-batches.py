from pathlib import Path
from collections import Counter
from datetime import datetime,timezone
import json,hashlib,shutil,xml.etree.ElementTree as ET
ROOT=Path(__file__).resolve().parents[2];DEST=ROOT/'capability-evidence/diagnostics/f5-latest-feedback'
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
configs=[];names=None
for config,folder in [('Release','release7'),('Debug','debug2')]:
    path=ROOT/f'artifacts/f5-latest-feedback-1/{folder}/runtime.trx'
    root=ET.parse(path).getroot();rows=root.findall('.//t:UnitTestResult',{'t':root.tag.split('}')[0].strip('{')})
    assert len(rows)==65 and all(r.attrib['outcome']=='Passed' for r in rows)
    actual=Counter(r.attrib['testName'] for r in rows)
    if names is None:names=actual
    else:assert names==actual
    assert sum(v for n,v in actual.items() if n.startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.'))==6
    target=DEST/f'batch-{config.lower()}.trx';assert not target.exists();shutil.copyfile(path,target)
    configs.append(dict(configuration=config,passed=65,failed=0,skipped=0,newFeedbackCases=6,trx=ref(target)))
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='LATEST_FEEDBACK_AND_MULTI_CALL_PAIRING_BOTH65_PASS',
    configurations=configs,testSource=ref(ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs'),
    originalBudgetAndGuardUnchanged=True,newFullApplicationAndProviderRun=False,AFComplete=False)
target=DEST/'batch-verification.json';assert not target.exists();target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(record['state'])
