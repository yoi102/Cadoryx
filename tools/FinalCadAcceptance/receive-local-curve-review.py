"""Receive exact frozen-source local-curve access evidence; no runtime/API completion claim."""
from pathlib import Path
import json,hashlib,shutil
root=Path(__file__).resolve().parents[2];sdk=root.parent/'OcctSharp'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def checked(row):
    p=Path(row['path']);p=p if p.is_absolute() else sdk/p
    assert sha(p)==row['sha256'],p
    return p
path=sdk/'OcctSharp/artifacts/d8-exact-line/local-curve-access-review1/receipt.json'
data=read(path)
assert data['state']=='PASS_READ_ONLY89_LOCAL_CURVE_INGRESS_AND_PROVENANCE_GAP_REVIEW_NOT_RUNTIME'
assert data['noSafeCastInvented'] and not data['newApiImplemented'] and not data['frozen89Changed']
assert data['newStockCredit']==data['newManual']==0
assert all(data[k]=='NOT RUN' for k in ('generation','compile','runtime','packages'))
source=read(checked(data['sourceFreeze']));known={r['path']:r['sha256'] for r in source['sourceInputs']}
assert len(data['frozenInputs'])==13
for row in data['frozenInputs']:assert sha(checked(row))==known[row['freezePath']]
sdkPaths=checked(data['sdkSources']);sdkSources=read(sdkPaths)
assert len(sdkSources['files'])==7
headers=0
for row in sdkSources['files']:
    p=checked(row)
    if row.get('installedByteExact'):
        assert sha(Path(row['installedPath']))==sha(p);headers+=1
assert headers==4
assert len(data['sourceEvidence'])==32
for row in data['sourceEvidence']:
    p=checked(row);line=p.read_text(encoding='utf-8-sig').splitlines()[row['line']-1]
    assert row['anchor'] in line,(p,row['line'])
inventory={r['StableId']:r for r in read(checked(data['inventory']))['FinalClassification']['Declarations']}
assert len(data['exactInventoryRows'])==14
for row in data['exactInventoryRows']:assert inventory[row['StableId']]==row
scanPath=checked(data['managedSourceScan']);scan=read(scanPath)
assert len(scan['files'])==359 and not scan['directBRepToolReturnGroupHits']
base=sdk/'OcctSharp/artifacts/d8-unit-1/workspace'
for row in scan['files']:
    assert row['sha256']==known[row['path']]==sha(base/row['path'])
for row in scan['baseTypeIdentifierHits']:
    assert row['text'] in (base/row['path']).read_text(encoding='utf-8-sig').splitlines()[row['line']-1]
assert checked(data['tool']).read_bytes()==checked(data['frozenTool']).read_bytes()
out=root/'artifacts/d8-local-curve-gap-reception1';assert not out.exists();out.mkdir()
for p in (path,scanPath,sdkPaths):shutil.copyfile(p,out/p.name)
(out/'verification.json').write_text(json.dumps(dict(state='FROZEN89_LOCAL_CURVE_EDGE_INGRESS_GAP_SOURCE_EVIDENCE_INDEPENDENTLY_RECEIVED',review=dict(path=str(path),sha256=sha(path)),frozen89InputsChecked=13,pinnedSdkFilesChecked=7,installedHeadersByteExact=4,sourceAnchorsChecked=32,selectedManagedFilesChecked=359,exactInventoryRowsChecked=14,existingRetainedLocalCurveGetter=True,existingCopiedTransformGetter=True,publicOriginalEdgeIngressLocated=False,noSafeCastInvented=True,scope=scan['scope'],newApiImplemented=False,nativeOrRuntimeVerified=False,sourceOnly=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Received local-curve ingress review:13 frozen sources,7 pinned SDK files/4 installed headers,32 anchors,359-file source scan; missing edge ingress remains a source finding, not a native result.')
