"""Replay source-file unit inventories and bind byte hashes; no native CAD run."""
from pathlib import Path
from datetime import datetime,timezone
import hashlib,json,subprocess,sys

ROOT=Path(__file__).resolve().parents[2]
STAGE=ROOT/'artifacts/f4-occurrence-external-1/unit-syntax-verification1'
assert not STAGE.exists();STAGE.mkdir()
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
parser=Path(__file__).with_name('step_units.py');tests=Path(__file__).with_name('test_step_units.py')
log=STAGE/'tests.log'
with log.open('w',encoding='utf-8') as stream:
    subprocess.run([sys.executable,str(tests),'-v'],stdout=stream,stderr=subprocess.STDOUT,check=True)
assert 'Ran 8 tests' in log.read_text() and 'OK' in log.read_text()
inputs=[]
for name,meters in [('mm',.001),('inch',.0254),('meter',1)]:
    source=ROOT/f'Cadoryx.Tests/Fixtures/Exchange/unit-{name}.step';out=STAGE/f'unit-{name}.json'
    subprocess.run([sys.executable,str(parser),str(source),str(out)],check=True)
    observed=json.loads(out.read_text())
    assert observed['inputSha256']==sha(source)
    units=[u for c in observed['contexts'] for u in c.get('units',[])]
    assert len(units)==1 and units[0]['status']=='ExplicitLengthDeclaration' and units[0]['metersPerUnit']==meters
    # Source is not modified and the CLI must refuse to overwrite an observation.
    before=sha(out)
    refusal=subprocess.run([sys.executable,str(parser),str(source),str(out)],capture_output=True,text=True)
    assert refusal.returncode!=0 and 'Preserve original unit observation' in refusal.stderr and sha(out)==before
    inputs.append(dict(source=ref(source),observation=ref(out),metersPerUnit=meters,existingOutputPreserved=True))
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='EXPLICIT_STEP_UNIT_SYNTAX_THREE_ORIGINAL_FILES_AND_EIGHT_TESTS_PASS',
    parser=ref(parser),testSource=ref(tests),testLog=ref(log),inputs=inputs,
    noNativeOrExternalCADExecuted=True,geometryOrPmiToUnitContextMappingProved=False,
    xcafUnitPropertyMeasured=False,allFormatsInteroperable=False,AFComplete=False)
target=STAGE/'verification.json';target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(record['state'])
