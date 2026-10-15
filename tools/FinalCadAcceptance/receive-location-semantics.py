"""Check pinned stored-transform source evidence without claiming native numerical qualification."""
from pathlib import Path
import json,hashlib,shutil
root=Path(__file__).resolve().parents[2];sdk=root.parent/'OcctSharp'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def check(row):
    p=Path(row['path']);p=p if p.is_absolute() else sdk/p
    assert sha(p)==row['sha256'],p
    return p
path=sdk/'OcctSharp/artifacts/d8-exact-line/location-semantics-review1/receipt.json'
data=read(path)
assert data['state']=='PASS_PINNED_STORED_LOCATION_SEMANTICS_SOURCE_REVIEW_NOT_NATIVE_PROOF'
assert data['pinnedFiles']==16 and not data['canProveAllOldAcceptedSplineLocationsHaveUnitScale']
assert data['doNotAddUnitScaleGate'] and data['newStockCredit']==data['newManual']==0
assert all(data[k]=='NOT RUN' for k in ('generation','compile','native','runtime','packages'))
identityPath=check(data['sdkSourceIdentity']);identity=read(identityPath)
assert len(identity['files'])==16
sources=[check(row) for row in identity['files']]
assert len(data['installedByteExactHeaders'])==9
for row in data['installedByteExactHeaders']:
    p=check(row['source']);assert sha(Path(row['installedPath']))==sha(p)==row['sha256']
assert len(data['sourceAnchors'])==28
for row in data['sourceAnchors']:
    p=check(row);assert row['anchor'] in p.read_text(encoding='utf-8-sig').splitlines()[row['line']-1]
projection=check(data['frozenTransformValueProjection']);source4=check(data['source4Preserved'])
assert check(data['tool']).read_bytes()==check(data['frozenTool']).read_bytes()
out=root/'artifacts/d8-stored-location-source-reception1';assert not out.exists();out.mkdir()
for p in (path,identityPath):shutil.copyfile(p,out/p.name)
for p in sources:
    target=out/'pinned-sdk'/p.relative_to(sdk)
    target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,target);assert sha(target)==sha(p)
(out/'verification.json').write_text(json.dumps(dict(state='STORED_SCALE_H_TRANSLATION_FORM_SOURCE_EVIDENCE_INDEPENDENTLY_RECEIVED_NOT_NATIVE',review=dict(path=str(path),sha256=sha(path)),pinnedSdkFiles=16,installedHeadersByteExact=9,anchorsChecked=28,frozenValue12Projection=dict(path=str(projection),sha256=sha(projection)),source4Preserved=dict(path=str(source4),sha256=sha(source4)),unitScaleForAllOldInputsProved=False,noNewUnitScaleGate=True,requiredTransformData=data['minimalNecessaryOriginalCombinedTransformData'],schemaProposalOnly=data['proposedSchemaRevisionOnly'],actualSdkOrFmaOrIntervalVerified=False,source5Implemented=False,packageAccepted=False,wholeMaterialProved=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Received16 pinned transform sources/9 installed headers/28 anchors:raw Form+scale+H+translation needed; no native/FMA/material or unit-scale assertion.')
