"""Bind the feedback fix to actual candidate8 failure and original receipts."""
from pathlib import Path
from collections import Counter
from datetime import datetime, timezone
import hashlib,json,shutil,xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
source=ROOT/'artifacts/af-final87-8/provider-drawing-1'
fixtures=ROOT/'Cadoryx.Tests/Fixtures/AgentContext/LatestToolFeedback'
assert sha(source/'request-017.json')==sha(fixtures/'request-before-rejection.json')
assert sha(source/'response-017.json')==sha(fixtures/'response-rejected-call.json')
response=read(source/'response-017.json');call=response['ToolCalls'][0]
calls=read(source/'tool-calls.json')
receipt=(fixtures/'rejected-receipt.json').read_text(encoding='utf-8')
assert any(c['Name']==call['Name'] and c['ArgumentsJson']==call['ArgumentsJson'] and c['result']==receipt for c in calls)
native=(fixtures/'original-native-receipt.json').read_text(encoding='utf-8')
assert any(c['result']==native for c in calls)
assert 'contextPage' not in read(fixtures/'original-native-receipt.json')
failure=read(source/'result.json')
assert not failure['passed'] and len(failure['turns'])==2 and 'maximum number' in failure['failure']
output=ROOT/'capability-evidence/diagnostics/f5-latest-feedback';output.mkdir(parents=True,exist_ok=True)
configs=[]
for config,folder in [('Release','release5'),('Debug','debug1')]:
    original=ROOT/f'artifacts/f5-latest-feedback-1/{folder}/runtime.trx'
    target=output/f'{config.lower()}.trx';assert not target.exists();shutil.copyfile(original,target)
    root=ET.parse(target).getroot();rows=root.findall('.//t:UnitTestResult',{'t':root.tag.split('}')[0].strip('{')})
    assert len(rows)==63 and all(r.attrib['outcome']=='Passed' for r in rows)
    new=[r for r in rows if r.attrib['testName'].startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.')]
    assert len(new)==4
    configs.append(dict(configuration=config,passed=63,failed=0,skipped=0,newFeedbackCases=4,trx=ref(target)))
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='LATEST_FEEDBACK_ACTUAL_REPLAY_BOTH63_PASS_FULL_APPLICATION_AND_PROVIDER_NOT_RUN',
    configurations=configs,originalModelFailure=ref(source/'result.json'),originalToolCalls=ref(source/'tool-calls.json'),
    fixtures=[ref(p) for p in sorted(fixtures.iterdir()) if p.is_file()],
    safetyOutputAndResultCharacterBudgetsChanged=False,callerArgumentsOrReceiptsRewritten=False,
    originalModelRerun=False,fullNewApplicationRun=False,sdkChanged=False,AFComplete=False)
target=output/'verification.json';assert not target.exists()
target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print('Both63 pure managed pass; actual failed request and original tool receipts exact; new app/provider pending.')
