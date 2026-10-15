"""Receive immutable local89 only after explicit return and independent SDK evidence audits."""
from pathlib import Path
from datetime import datetime,timezone
import argparse,json,shutil,runpy
shared=runpy.run_path(str(Path(__file__).with_name('receive-sdk88.py')))
ROOT,SDK,read,check,reference,suite,binding=(shared[n] for n in ('ROOT','SDK','read','check','reference','suite','binding'))
from sdk_package_evidence import inspect_packages,sha

parser=argparse.ArgumentParser()
parser.add_argument('--return-receipt',type=Path,required=True)
parser.add_argument('--stage',type=Path,required=True)
args=parser.parse_args()
returned=read(args.return_receipt)
assert returned['explicitReturn'] and returned['rootMayResume']
assert returned['relatedJobs']==0 and set(returned['jobsByKind'])=={'compile','native','window','fullCpu','model','performance'}
assert all(value==0 for value in returned['jobsByKind'].values())
assert returned['candidatePackage']=='8.0.1-preview.89'
grant=ROOT/'artifacts/d8-sdk-boundary-lane-grant1/grant.json'
assert check(returned['grant']).resolve()==grant.resolve()
assert check(returned['sdkGrantCopy']).read_bytes()==grant.read_bytes()
qualificationPath=check(returned['qualification'])
qualified=read(qualificationPath)
assert qualified['state']=='PASS_FINAL89_ISOLATED_SDK_LOCAL_QUALIFICATION_APPLICATION_ACCEPTANCE_SEPARATE'
assert (qualified['packageVersion'],qualified['nativeAbi'],qualified['bridgeVersion'])==('8.0.1-preview.89','1.121','0.136.0')
assert qualified['newManual']==qualified['newDeclarationCredit']==0
assert qualified['originalManual']==4 and qualified['parserFailures']==28 and not qualified['semanticComplete']
refs={key:check(row) for key,row in qualified['refs'].items()}
base=qualificationPath.parent
source=read(refs['source-final-1/freeze.json'])
assert len(source['sourceInputs'])==2882 and len(source['bundledRuntimeInputs'])==62
for row in source['sourceInputs']+source['bundledRuntimeInputs']:
    assert sha(SDK/row['copy'])==sha(base/'workspace'/row['path'])==sha(base/'source-final-1/workspace'/row['path'])==row['sha256']
packages=read(refs['feed-1/freeze.json'])
payload=inspect_packages(refs['feed-1/freeze.json'].parent,packages['packages'],qualified['packageVersion'])
assert payload['native62']==packages['expectedNative62'] and payload['managed13']==packages['expectedManaged13']
snapshot=read(check(packages['packageInputSnapshot']))
assert snapshot['state']=='PASS' and len(snapshot['sourceInputs'])==2476
for row in snapshot['sourceInputs']:assert sha(base/'workspace'/row['Path'])==row['Sha256']
full=read(refs['full-both-verification-1.json'])
assert {c['configuration'] for c in full['configurations']}=={'Release','Debug'}
inventories={}
for config in full['configurations']:
    inventories[config['configuration']]=[suite(config[name]['trx'],count) for name,count in [('generator',457),('runtime',2444)]]
    binding(config['actualLoadedNative'],payload['native62'] if config['configuration']=='Release' else None)
assert inventories['Release']==inventories['Debug']
cold=read(refs['cold-full-both-verification-1.json'])
assert {c['configuration'] for c in cold['configurations']}=={'Release','Debug'}
for config in cold['configurations']:
    actual=[suite(config[name]['trx'],count) for name,count in [('generator',457),('runtime',2444)]]
    assert actual==inventories[config['configuration']]
    binding(config['actualNative'])
    assert read(check(config['build']))['exitCode']==0
for name,state in [('d8-sdk-public-reception1','PUBLIC89_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED'),('d8-sdk-sample-reception1','EXACT89_SAMPLE_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED')]:
    audited=read(ROOT/'artifacts'/name/'verification.json')
    assert audited['state']==state
    check(audited['source'])
api=read(refs['api-compatibility-release-2/result.json'])
assert api==read(refs['api-compatibility-debug-2/result.json'])
assert api['AddedCount']==58 and api['RemovedCount']==0 and not api['HasBreakingChanges']
exports=read(refs['export-compatibility-2/result.json'])
assert exports['currentCount']==41547 and exports['removed']==0 and exports['debugMatchesRelease']
assert set(exports['added'])=={'occtsharp_original_surface_representation','occtsharp_original_face_pcurve_representations',*(f'occtsharp_directional_boundary_{n}' for n in ('project','occurrence','copy_curve','copy_source_face','release'))}
content=read(refs['packageContent'])
assert content['state']=='PASS' and content['releaseChecksums']==19
gates=read(refs['releaseGates'])
assert gates['packageVersion']==qualified['packageVersion'] and gates['batchImplementationComplete']
expected={'main-release-debug','cold-release-debug','actual-native-identities','all-generated-byte-freshness','dependency-closure','full-classification-not-semantic-complete','abi-layout-and-lifetime','native-source-layout','private-headers','api-export-compatibility','exact14-packages','fresh-public-consumers','exact-package-sample','sbom-provenance'}
assert len(gates['gates'])==len(expected) and {g['id'] for g in gates['gates']}==expected
assert all(g['state']=='PASS' for g in gates['gates'])
checksumRows=refs['checksums'].read_text(encoding='utf-8-sig').splitlines()
assert len(checksumRows)==19
for line in checksumRows:
    digest,name=line.split(None,1)
    assert Path(name).name==name
    target=refs['feed-1/freeze.json'].parent/name if name.endswith('.nupkg') else refs['checksums'].parent/name
    assert sha(target)==digest
stage=args.stage.resolve()
assert stage.is_relative_to(ROOT/'artifacts') and not stage.exists()
stage.mkdir();feed=stage/'feed';feed.mkdir()
for row in payload['packages']:
    shutil.copyfile(refs['feed-1/freeze.json'].parent/row['name'],feed/row['name'])
    assert sha(feed/row['name'])==row['sha256']
result=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='FINAL89_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN',version=qualified['packageVersion'],nativeAbi=qualified['nativeAbi'],bridgeVersion=qualified['bridgeVersion'],explicitReturn=reference(args.return_receipt.resolve()),qualification=reference(qualificationPath),feed=str(feed),packages=[dict(name=r['name'],sha256=r['sha256']) for r in payload['packages']],managed13=[dict(name=n,sha256=h) for n,h in sorted(payload['managed13'].items())],native62=[dict(name=n,sha256=h) for n,h in sorted(payload['native62'].items())],originalFailuresPreserved=True,applicationAccepted=False,publicNuget=False,AFComplete=False,STEP24Retried=False)
(stage/'sdk-reception.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
print('Final89 exact14 local packages independently received; Cadoryx application still NOT RUN.')
