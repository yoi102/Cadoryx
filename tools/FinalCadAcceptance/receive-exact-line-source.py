"""Independently receive generator-maintained exact-Line sources, never generate or qualify a package."""
from pathlib import Path
import json,hashlib,re,shutil
root=Path(__file__).resolve().parents[2];sdk=root.parent/'OcctSharp'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def checked(row):
    p=Path(row['path']);p=p if p.is_absolute() else sdk/p
    assert sha(p)==row['sha256'],p
    return p
prepPath=sdk/'OcctSharp/artifacts/d8-exact-line/source-preparation2/preparation.json'
staticPath=prepPath.with_name('static-verification-1.json')
assert sha(prepPath)=='5713EE5A7DC9C6CAC43E8E9A0F350A6738A250A3A189E0CCE5149A56DF0EF91A'
assert sha(staticPath)=='A1513DF6315F42527175FB37737466CC79E28A3A77DB119ED175C61D30C26A9C'
prep=read(prepPath);static=read(staticPath)
assert prep['state']=='EXACT_LINE_GENERATOR_SOURCE_PREPARATION_NOT_GENERATION_OR_NATIVE'
assert static['state']=='PASS_EXACT_LINE_SOURCE_AND_RATIONAL_AFFINE_IDENTITIES_NOT_NATIVE_OR_INTERVAL'
assert checked(static['preparation'])==prepPath
assert all(prep[k]=='NOT RUN' for k in ('generation','generatorTests','nativeCompile','managedCompile','runtime','nativeHost','packages'))
assert prep['nativeExportDeltaFrom89']==prep['newStockDeclarationCredit']==prep['newManual']==0
assert not prep['frozen89Changed']
freeze=read(checked(prep['sourceFreeze']));baseline={r['path']:r['sha256'] for r in freeze['sourceInputs']}
workspace=sdk/'OcctSharp/artifacts/d8-unit-1/workspace'
review=read(checked(prep['review']))
assert len(review['frozenSources'])==5
for row in review['frozenSources']:
    p=checked(row);assert baseline[row['freezePath']]==sha(p)
assert len(prep['sourceInputs'])==10
inputs={}
for row in prep['sourceInputs']:
    path=Path(row['path']);assert not path.is_absolute() and '..' not in path.parts
    copied=sdk/row['copy'];assert sha(copied)==row['sha256']
    if row['baselineSha256'] is not None:assert sha(workspace/path)==baseline[row['path']]==row['baselineSha256']
    inputs[row['path']]=copied
prefix='OcctSharp/src/OcctSharp.Generator/Emission/'
oldContract=read(workspace/(prefix+'directional-boundary-contract.json'))
contract=read(inputs[prefix+'directional-boundary-contract.json'])
assert len(oldContract['dependencies'])==19 and len(contract['dependencies'])==23
assert contract['dependencies'][:19]==oldContract['dependencies']
inventory=read(checked(prep['inventory']))['FinalClassification']['Declarations']
known={r['StableId']:r for r in inventory}
assert len({r['StableId'] for r in contract['dependencies']})==23
for row in contract['dependencies']:assert row==known[row['StableId']] and row['State']=='Emitted'
for name,digest in contract['resources'].items():assert sha(inputs[prefix+name])==digest
for name in ('original-surface-guard-native.txt','original-surface-guard-managed.txt'):
    assert inputs[prefix+name].read_bytes()==(workspace/(prefix+name)).read_bytes()
before=(workspace/(prefix+'directional-boundary-native.txt')).read_text(encoding='utf-8-sig')
after=inputs[prefix+'directional-boundary-native.txt'].read_text(encoding='utf-8-sig')
start=before.index('    ProjLib_ProjectOnPlane projector(plane,direction);')
end=before.index('    Require(entry.maxPoleError<=coefficientTolerance,',start)
dispatch=before[start:end]
assert hashlib.sha256(dispatch.encode()).hexdigest().upper()==prep['originalSplineDispatchSha256']
assert dispatch in after
pattern=r'\b(?:OcctSharp_Status|void)\s+OCCTSHARP_CALL\s+(occtsharp_\w+)\s*(\([^{}]*?\))\s*\{'
signatures=lambda text:[(name,re.sub(r'\s+','',args)) for name,args in re.findall(pattern,text)]
assert len(signatures(before))==5 and signatures(before)==signatures(after)
line=contract['lineProjection']
assert (line['originalType'],line['projectedType'],line['parameterLocationScale'])==(0,6,1)
assert line['method']=='degree1-original-interval' and not line['customSubclass'] and not line['sampledFit']
for row in prep['maintainedTools']:assert checked(row['maintained']).read_bytes()==checked(row['frozen']).read_bytes()
precision=checked(prep['precisionHeader']);assert sha(Path(prep['precisionHeader']['installedPath']))==sha(precision)
out=root/'artifacts/d8-exact-line-source-reception1';assert not out.exists();out.mkdir()
for name,path in inputs.items():
    target=out/'inputs'/name;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(path,target)
for p in (prepPath,staticPath):shutil.copyfile(p,out/p.name)
(out/'verification.json').write_text(json.dumps(dict(state='EXACT_LINE_TEN_GENERATOR_INPUTS_INDEPENDENTLY_RECEIVED_SOURCE_ONLY',preparation=dict(path=str(prepPath),sha256=sha(prepPath)),staticSourceReport=dict(path=str(staticPath),sha256=sha(staticPath)),maintainedInputs=10,frozen89SourcesChecked=5,exactEmittedDependencies=23,originalDependenciesRetained=19,guardsByteIdentical=True,oldSplineDispatchByteIdentical=True,unchangedCAbiSignatures=5,originalType=0,projectedType=6,generationRun=False,nativeOrManagedCompiled=False,runtimeVerified=False,packageAccepted=False,wholeDomainProved=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Received exactLine10 source inputs:19+4 existing Emitted deps, old guards/spline dispatch/CABI unchanged; no generation/native/package/application claim.')
