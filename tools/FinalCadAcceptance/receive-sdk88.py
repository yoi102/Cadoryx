"""Independently receive final88 local artifacts after its grant-bound explicit return."""
from pathlib import Path
from datetime import datetime,timezone
from collections import Counter
import argparse,json,shutil,xml.etree.ElementTree as ET
from sdk_package_evidence import inspect_packages,sha

ROOT=Path(__file__).resolve().parents[2]
SDK=ROOT.parent/'OcctSharp'
read=lambda p:json.loads(Path(p).read_text(encoding='utf-8-sig'))
def check(row):
    path=Path(row['path'])
    if not path.is_absolute():path=SDK/path
    assert sha(path)==row['sha256'],path
    return path
def reference(path):return dict(path=str(path),sha256=sha(path))
def suite(row,count):
    path=check(row);tree=ET.parse(path).getroot()
    rows=tree.findall('.//{*}UnitTestResult');counters=tree.find('.//{*}Counters').attrib
    assert len(rows)==int(counters['total'])==int(counters['executed'])==int(counters['passed'])==count
    assert int(counters['failed'])==0 and all(r.attrib['outcome']=='Passed' for r in rows)
    # SDK theory rows can share a method testId; each actual execution remains unique.
    assert len({r.attrib['executionId'] for r in rows})==count
    return Counter(r.attrib['testName'] for r in rows)
def binding(row,expected=None):
    path=check(row);data=read(path)
    assert data['state']=='PASS_ACTUALLY_OBSERVED_MODULES' and data['independentlySelectedSource']
    assert data['observed']==data['expectedPayloadDlls']==len(data['modules'])==62
    actual={Path(r['path']).name:r['sha256'] for r in data['modules']}
    assert len(actual)==62
    for r in data['modules']:assert sha(Path(r['source']))==r['sha256']
    if expected is not None:assert actual==expected
    return actual

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--return-receipt',type=Path,required=True)
    parser.add_argument('--stage',type=Path,required=True);args=parser.parse_args()
    returned=read(args.return_receipt)
    assert returned['explicitlyReturned'] and returned['rootMayResumeNativeWindowModelPerformance']
    assert returned['relatedFullCpuJobs']==returned['relatedNativeWindowJobs']==0
    assert returned['finalPackageVersion']=='8.0.1-preview.88'
    grant=ROOT/'artifacts/f4-occurrence-external-1/sdk-unit-native-grant1.json'
    assert check(returned['sourceGrant']).resolve()==grant.resolve()
    qualificationPath=check(returned['qualification']);qualified=read(qualificationPath)
    assert qualified['state']=='PASS_FINAL88_ISOLATED_SDK_LOCAL_QUALIFICATION_APPLICATION_ACCEPTANCE_SEPARATE'
    assert (qualified['packageVersion'],qualified['nativeAbi'],qualified['bridgeVersion'])==('8.0.1-preview.88','1.120','0.135.0')
    assert qualified['newManual']==qualified['newDeclarationCredit']==0
    refs={key:check(row) for key,row in qualified['refs'].items()}
    source=read(refs['source-final-2/freeze.json']);assert len(source['sourceInputs'])==2918
    for row in source['sourceInputs']:
        assert sha(SDK/row['copy'])==row['sha256']
        assert sha(Path(source['workspace'])/row['path'])==row['sha256']
    packages=read(refs['feed-1/freeze.json']);payload=inspect_packages(refs['feed-1/freeze.json'].parent,packages['packages'],qualified['packageVersion'])
    assert payload['native62']==packages['expectedNative62'] and payload['managed13']==packages['expectedManaged13']
    full=read(refs['full-both-verification-1.json']);assert len(full['configurations'])==2
    assert {c['configuration'] for c in full['configurations']}=={'Release','Debug'}
    inventories={}
    for configuration in full['configurations']:
        inventories[configuration['configuration']]=[suite(configuration['suites'][name]['trx'],count) for name,count in [('generator',450),('runtime',2427)]]
        binding(configuration['actualNative'],payload['native62'] if configuration['configuration']=='Release' else None)
    assert inventories['Release']==inventories['Debug']
    cold=read(refs['cold']);assert [suite(cold[name]['trx'],count) for name,count in [('generator',450),('runtime',2427)]]==inventories['Release']
    binding(cold['native']['actual'])
    consumers=read(refs['public-consumers-1/verification-1.json']);assert len(consumers['configurations'])==2
    assert {c['consumer'] for c in consumers['configurations']}=={'facade','modules'}
    for consumer in consumers['configurations']:
        suite(consumer['trx'],170 if consumer['consumer']=='facade' else 74)
        binding(consumer['actualNative'],payload['native62']);check(consumer['lock'])
        assert consumer['noSourceProjectReference'] and consumer['noFriend']
        assert consumer['noFacadeDll']==(consumer['consumer']=='modules')
    api=read(refs['api-final-release-1.json']);exports=read(refs['exports-final-1.json'])
    assert api['AddedCount']==9 and api['RemovedCount']==0 and not api['HasBreakingChanges']
    assert exports['currentCount']==41540 and exports['removed']==0 and exports['debugMatchesRelease']
    assert exports['added']==['occtsharp_xde_metadata_length_unit']
    content=read(refs['packageContent'])
    assert content['state']=='PASS' and content['packageVersion']==qualified['packageVersion'] and content['releaseChecksums']==19
    gates=read(refs['releaseGates'])
    assert gates['packageVersion']==qualified['packageVersion'] and gates['batchImplementationComplete']
    required={'local-release-debug','bundled-runtime','sample-smoke','generated-freshness',
        'generated-shard-dependency-closure','clean-regeneration','package-consumer','api-compatibility',
        'full-classification','bindable-emission-completeness','broad-long-tail-elimination',
        'sbom-provenance','private-headers','source-layout','abi-lifetime'}
    assert len(gates['gates'])==len(required) and {g['id'] for g in gates['gates']}==required
    assert all(g['state']=='PASS' for g in gates['gates'])
    samplePath=refs['sampleExactPackageFreeze'];sample=read(samplePath)
    check(sample['sourceCompanion']);check(sample['feed']);check(sample['sampleBinary'])
    sampleBin=samplePath.parent/'bin'
    assert {n:sha(sampleBin/n) for n in payload['managed13']}==payload['managed13']
    assert {p.name:sha(p) for p in (sampleBin/'occt').glob('*.dll')}==payload['native62']
    assert read(refs['sampleExactPackageExit'])['exitCode']==0
    assert 'ABI 1.120, bridge 0.135.0, OCCT 8.0.1, 62 DLLs, box faces 6, mesh triangles 12' in refs['sampleExactPackageSmoke'].read_text(encoding='utf-8-sig')
    stage=args.stage.resolve();assert stage.is_relative_to(ROOT/'artifacts') and not stage.exists()
    stage.mkdir();feed=stage/'feed';feed.mkdir()
    for row in payload['packages']:
        shutil.copyfile(refs['feed-1/freeze.json'].parent/row['name'],feed/row['name']);assert sha(feed/row['name'])==row['sha256']
    result=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='FINAL88_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN',
        version=qualified['packageVersion'],nativeAbi=qualified['nativeAbi'],bridgeVersion=qualified['bridgeVersion'],
        explicitReturn=reference(args.return_receipt.resolve()),qualification=reference(qualificationPath),feed=str(feed),
        packages=[dict(name=r['name'],sha256=r['sha256']) for r in payload['packages']],
        managed13=[dict(name=n,sha256=h) for n,h in sorted(payload['managed13'].items())],
        native62=[dict(name=n,sha256=h) for n,h in sorted(payload['native62'].items())],
        originalFailuresPreserved=True,coldRuntimeComparedToOwnPayload=True,
        applicationAccepted=False,publicNuget=False,AFComplete=False,STEP24Retried=False)
    (stage/'sdk-reception.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf-8')
    print('Final88 exact14 local packages independently received; application runtime still NOT RUN.')

if __name__=='__main__':main()
