"""Observe STEP unit declarations in a fresh registered physical-G run."""
from pathlib import Path
from datetime import datetime, timezone
import argparse, hashlib, json, os, re, subprocess, sys

ROOT=Path(__file__).resolve().parents[2]
INPUTS=('tools/ExchangeOccurrenceProbe/step_units.py',
        'tools/ExchangeOccurrenceProbe/test_step_units.py',
        *(f'Cadoryx.Tests/Fixtures/Exchange/unit-{n}.step' for n in ('mm','inch','meter')))
def sha(p):return hashlib.sha256(Path(p).read_bytes()).hexdigest().upper()
def ref(p):return dict(path=str(p),sha256=sha(p))
def save(p,value):
    with p.open('x',encoding='utf-8') as stream:json.dump(value,stream,indent=2)

def execute(run_id,mode):
    if not re.fullmatch(r'[a-z0-9][a-z0-9-]{0,79}',run_id) or re.fullmatch(r'(con|prn|aux|nul|com[0-9]|lpt[0-9])',run_id,re.I):
        raise ValueError('Valid owned run ID required')
    sys.path.insert(0,str(ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage,_ordinary_ancestors
    storage=require_artifact_storage(ROOT,direct_physical=True)
    registry=ROOT/'.local/artifact-retention/runs'/(run_id+'.json');_ordinary_ancestors(registry)
    row=json.loads(registry.read_text(encoding='utf-8-sig'))
    inputs=storage.cache/'inputs'/run_id;output=storage.cache/'persistent'/run_id/'unit-declarations';evidence=ROOT/'.local/evidence'/run_id
    if row['id']!=run_id or row['state']!='Active' or Path(row['root'])!=ROOT or Path(row['build'])!=storage.cache/'runs'/run_id/'build' or Path(row['evidence'])!=evidence:
        raise ValueError('Register a fresh active DirectPhysical run before Plan/Run')
    for path in (inputs,output):storage.reference(path,artifacts_only=True)
    if mode=='Plan':
        return dict(state='STEP_UNIT_SYNTAX_REGISTERED_G_PLAN_NOT_EXECUTED',runId=run_id,inputs=str(inputs),output=str(output),sourceFiles=5,expectedTests=10,originalDeclaredFiles=3,nativeOrCompilerStarted=False,oldArtifactsAccessed=False,AFComplete=False)
    preparation=evidence/'unit-syntax-preparation.json'
    if inputs.exists() or output.exists() or preparation.exists():raise FileExistsError('Preserve prior attempts; register a fresh run')
    source=inputs/'source';copies=[]
    for name in INPUTS:
        original=ROOT/name;target=source/name;_ordinary_ancestors(original);storage.reference(target,artifacts_only=True)
        data=original.read_bytes();target.parent.mkdir(parents=True,exist_ok=True)
        with target.open('xb') as stream:stream.write(data)
        if target.read_bytes()!=data:raise ValueError('Frozen input differs')
        copies.append(dict(name=name,original=ref(original),frozen=ref(target)))
    save(preparation,dict(schema=1,state='STEP_UNIT_SYNTAX_FIVE_INPUTS_FROZEN_BEFORE_EXECUTION',runId=run_id,tool=ref(Path(__file__)),source=str(source),output=str(output),copies=copies,oldArtifactsAccessed=False,AFComplete=False))
    output.mkdir(parents=True)
    temporary=storage.cache/'persistent'/run_id/'python-temp';storage.reference(temporary,artifacts_only=True);temporary.mkdir(parents=True,exist_ok=True)
    env=dict(os.environ,TEMP=str(temporary),TMP=str(temporary),PYTHONDONTWRITEBYTECODE='1');commands=[]
    def invoke(label,arguments):
        command=[sys.executable,'-B',*arguments];started=datetime.now(timezone.utc).isoformat()
        result=subprocess.run(command,cwd=source,env=env,capture_output=True,text=True,encoding='utf-8')
        stdout=evidence/(label+'.stdout.log');stderr=evidence/(label+'.stderr.log')
        for path,text in ((stdout,result.stdout),(stderr,result.stderr)):
            with path.open('x',encoding='utf-8') as stream:stream.write(text)
        terminal=dict(label=label,command=command,cwd=str(source),startedUtc=started,finishedUtc=datetime.now(timezone.utc).isoformat(),actualExitCode=result.returncode,stdout=ref(stdout),stderr=ref(stderr))
        save(evidence/(label+'-terminal.json'),terminal);commands.append(terminal)
        return result
    result=invoke('unit-tests',['-m','unittest','discover','-s','tools/ExchangeOccurrenceProbe','-p','test_step_units.py','-v']);text=result.stdout+result.stderr
    if result.returncode or 'Ran 10 tests' not in text or '\nOK\n' not in text or 'skipped=' in text:raise RuntimeError('All ten regressions must pass; logs retained')
    observations=[];parser=source/'tools/ExchangeOccurrenceProbe/step_units.py'
    for name,meters in (('mm',.001),('inch',.0254),('meter',1)):
        model=source/f'Cadoryx.Tests/Fixtures/Exchange/unit-{name}.step';target=output/f'unit-{name}.json';storage.reference(target,artifacts_only=True)
        if invoke('observe-'+name,[str(parser),str(model),str(target)]).returncode:raise RuntimeError('Unit declaration CLI failed')
        observed=json.loads(target.read_text(encoding='utf-8'));units=[u for c in observed['contexts'] for u in c.get('units',[])]
        if observed['inputSha256']!=sha(model) or len(units)!=1 or units[0]['status']!='ExplicitLengthDeclaration' or units[0]['metersPerUnit']!=meters:raise ValueError('Original explicit unit differs')
        before=sha(target);refusal=invoke('overwrite-refusal-'+name,[str(parser),str(model),str(target)])
        if refusal.returncode==0 or 'Preserve original unit observation' not in refusal.stderr or sha(target)!=before:raise ValueError('Existing observation changed or refusal differs')
        observations.append(dict(source=ref(model),observation=ref(target),metersPerUnit=meters,existingOutputPreserved=True))
    for item in copies:
        if sha(Path(item['frozen']['path']))!=item['frozen']['sha256']:raise ValueError('Input changed during execution')
    record=dict(schema=1,state='REGISTERED_G_STEP_UNIT_SYNTAX_THREE_FILES_TEN_TESTS_AND_THREE_OVERWRITE_REFUSALS_VERIFIED',runId=run_id,preparation=ref(preparation),commands=commands,inputs=observations,sourceFiles=5,testsPassed=10,noNativeOrExternalCadOrCompilerExecuted=True,geometryOrPmiToUnitContextMappingProved=False,xcafUnitPropertyMeasured=False,allFormatsInteroperable=False,oldArtifactsAccessed=False,AFComplete=False)
    save(evidence/'unit-syntax-verification.json',record)
    return dict(state=record['state'],runId=run_id,testsPassed=10,observedOriginalFiles=3,verifiedOverwriteRefusals=3,verification=ref(evidence/'unit-syntax-verification.json'),AFComplete=False)

def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--run-id',required=True);parser.add_argument('--mode',choices=('Plan','Run'),default='Plan')
    args=parser.parse_args();print(json.dumps(execute(args.run_id,args.mode)))

if __name__=='__main__':main()
