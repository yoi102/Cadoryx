"""Receive schema2 generator sources while keeping the invalid draft fixture explicitly unresolved."""
from pathlib import Path
import json,hashlib,re,shutil,argparse
parser=argparse.ArgumentParser();parser.add_argument('--revision',type=int,choices=(6,7),default=6);revision=parser.parse_args().revision
root=Path(__file__).resolve().parents[2];sdk=root.parent/'OcctSharp'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def check(row):
    p=Path(row['path']);p=p if p.is_absolute() else sdk/p
    assert sha(p)==row['sha256'],p
    return p
path=sdk/f'OcctSharp/artifacts/d8-exact-line/source-preparation{revision}/preparation.json'
data=read(path);staticPath=path.with_name('static-verification-1.json');static=read(staticPath)
assert data['state']=={6:'SOURCE6_SCHEMA2_RAW_COMBINED_TRANSFORM_GENERATOR_INPUTS_NOT_GENERATED_OR_RUNTIME',7:'SOURCE7_SCHEMA2_RAW_TRANSFORM_CORRECTED_UNRUN_NATIVE_FIXTURE_SOURCE_ONLY'}[revision]
assert check(static['preparation'])==path
assert data['exactDependencyCount']==51 and len(data['sourceInputs'])==11
assert data['newStockCredit']==data['newManual']==data['actualCompiledExportDeltaFrom89']==0
assert data['maintainedExportDeclarationDeltaFrom89']==data['maintainedExportDeclarationDeltaFromSource2']==1
assert not data['frozen89Changed'] and data['newCaptureGeometryCopies']==0
assert data['proposedPackageVersion'] is data['proposedAbiVersion'] is None
if revision==6:assert 'UNRESOLVED' in data['nativeFalseRationalFixture']
else:
    assert 'No frozen89 test relaxed' in data['nativeFixtureCorrection']
    check(data['previousSource6Draft'])
    preservationPath=path.with_name('preservation-verification1.json')
    preservation=read(preservationPath)
    assert preservation['newDraftNativeFixtureCorrectedNotFrozen89TestRelaxation']
    for row in preservation['sourceStages']:check(row)
    check(preservation['frozen89Qualification'])
assert all(data[k]=='NOT RUN' for k in ('generation','actualAst','generatorTests','nativeCompile','managedCompile','runtime','nativeHost','packages'))
old=read(check(data['previousSource2']));oldInputs={r['path']:sdk/r['copy'] for r in old['sourceInputs']}
baseline=read(check(data['sourceFreeze']));known={r['path']:r['sha256'] for r in baseline['sourceInputs']}
workspace=sdk/'OcctSharp/artifacts/d8-unit-1/workspace'
inputs={}
for row in data['sourceInputs']:
    p=sdk/row['copy'];assert sha(p)==row['sha256']
    if row['baselineSha256'] is not None:assert sha(workspace/row['path'])==known[row['path']]==row['baselineSha256']
    inputs[row['path']]=p
prefix='OcctSharp/src/OcctSharp.Generator/Emission/'
contract=read(inputs[prefix+'directional-boundary-contract.json'])
prior=read(oldInputs[prefix+'directional-boundary-contract.json'])
assert contract['dependencies'][:23]==prior['dependencies'] and len(contract['dependencies'])==51
assert len({r['StableId'] for r in contract['dependencies']})==51
inventory={r['StableId']:r for r in read(check(data['inventory']))['FinalClassification']['Declarations']}
for row in contract['dependencies']:assert row==inventory[row['StableId']] and row['State']=='Emitted'
for name,digest in contract['resources'].items():assert sha(inputs[prefix+name])==digest
for name in ('original-surface-guard-native.txt','original-surface-guard-managed.txt'):
    assert inputs[prefix+name].read_bytes()==oldInputs[prefix+name].read_bytes()
for name in ('GeneratedDirectionalBoundaryTests.cs','GeneratedDirectionalExactLineTests.cs'):
    p='OcctSharp/tests/OcctSharp.Runtime.Tests/'+name
    assert inputs[p].read_bytes()==oldInputs[p].read_bytes()
before=oldInputs[prefix+'directional-boundary-native.txt'].read_text(encoding='utf-8-sig')
after=inputs[prefix+'directional-boundary-native.txt'].read_text(encoding='utf-8-sig')
pattern=r'\b(?:OcctSharp_Status|void)\s+OCCTSHARP_CALL\s+(occtsharp_\w+)\s*(\([^{}]*?\))\s*\{'
signatures=lambda text:{name:re.sub(r'\s+','',args) for name,args in re.findall(pattern,text)}
a,b=signatures(before),signatures(after)
assert len(a)==5 and len(b)==6 and a.items()<=b.items()
assert set(b)-set(a)=={'occtsharp_directional_boundary_original_local_coefficients'}
toolDrift=[]
for row in data['maintainedTools']:
    frozen=check(row['frozen'])
    assert row['maintained']['sha256']==row['frozen']['sha256']
    active=Path(row['maintained']['path']);active=active if active.is_absolute() else sdk/active
    current=sha(active)
    if current!=row['maintained']['sha256']:
        toolDrift.append(dict(path=str(active),source6Sha256=row['maintained']['sha256'],currentSha256=current,frozenCopy=dict(path=str(frozen),sha256=sha(frozen))))
for key in ('design','locationExecutionReview','originalAdaptorEvaluationReview','grant','amendment','source5StaticDefect'):check(data[key])
out=root/f'artifacts/d8-local-values-source{revision}-reception1';assert not out.exists();out.mkdir()
for name,p in inputs.items():
    target=out/'inputs'/name;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,target)
for p in (path,staticPath):shutil.copyfile(p,out/p.name)
if revision==7:shutil.copyfile(preservationPath,out/preservationPath.name)
(out/'verification.json').write_text(json.dumps(dict(state=f'SOURCE{revision}_SCHEMA2_ELEVEN_INPUTS_AND_51_EXISTING_DEPENDENCIES_RECEIVED_'+('DRAFT_NATIVE_FIXTURE_UNRESOLVED' if revision==6 else 'INCORRECT_DRAFT_FIXTURE_REPLACED_BY_REAL_STATE_CASES_NOT_RUN'),preparation=dict(path=str(path),sha256=sha(path)),staticSourceReport=dict(path=str(staticPath),sha256=sha(staticPath)),maintainedInputs=11,exactExistingEmittedDependencies=51,oldSource2DependenciesRetained=23,originalGuardResourcesByteIdentical=True,originalTwoRuntimeFilesByteIdentical=True,unchangedCAbiSignatures=5,newSourceExportDeclarations=1,actualNewCompiledExports=0,sourceOnly=True,frozenToolCopiesVerified=True,activeMaintainedToolDrift=toolDrift,nativeFixtureUnresolved=revision==6,draftFixtureSourceAssumptionCorrected=revision==7,nativeConstructibilityActuallyVerified=False,nativeQualificationReady=False,generationRun=False,compiled=False,packageAccepted=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print(f'ReceivedSource{revision}:11 inputs/51 exact Emitted deps,old guards/two Runtime files/CABI5 preserved;one new source export only,native constructibility and runtime NOT RUN.')
