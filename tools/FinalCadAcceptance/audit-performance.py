"""Audit the original MiniPC conditions on the current final87 application."""
from datetime import datetime,timezone
from pathlib import Path
import hashlib,json,math,struct,subprocess,sys
ROOT=Path(__file__).resolve().parents[2]
iteration=int(sys.argv[1]);assert 1<=iteration<=100
DRAFT=ROOT/f'artifacts/af-final87-{iteration}'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
for audit in ('audit-full.py','audit-provider.py'):
 subprocess.run([sys.executable,str(Path(__file__).with_name(audit)),str(iteration)],check=True)
parent=read(DRAFT/'freeze.json');prep=read(DRAFT/'followup-preparation.json')
assert prep['freeze']['sha256']==sha(DRAFT/'freeze.json')
freeze=prep['performance'];config=next(c for c in parent['configurations'] if c['configuration']=='Release')
candidate=Path(config['candidate'])
for row in config['appPayload']:assert sha(candidate/row['path'])==row['sha256']
expected_native={r['name']:r['sha256'] for r in parent['native62']};assert len(expected_native)==62
source=Path(freeze['input']['path'])
source_hash='F3773A7F37BD0CB8E717E4BE6F1070A72E5C6E7B2F36F26F9501183DF8C4C68E'
image_hash='2E8022953A2D1D2118E6FBC4DDC8A964D7EEC1ACA8CA6B2AF055131595E63852'
assert sha(source)==source_hash and source.stat().st_size==88258425
assert freeze['originalDirectRuns']==freeze['productionOpenRuns']==2
assert freeze['originalLifecycleCyclesPerRun']==20 and freeze['targetMs']==6482
assert freeze['directTimeoutSeconds']==1800 and freeze['productionOpenTimeoutSeconds']==900
assert sha(Path(freeze['expectedImage']['path']))==image_hash
assert sha(Path(freeze['originalInstrumentedVerifier']['path']))==freeze['originalInstrumentedVerifier']['sha256']
return_path = ROOT / ('artifacts/d8-cap-context-sdk-grant1/return.json'
    if parent['version'] == '8.0.1-preview.91'
    else 'artifacts/d8-local-values-native-grant1/return.json'
    if parent['version'] == '8.0.1-preview.90'
    else 'artifacts/d8-sdk-boundary-lane-grant1/return.json'
    if parent['version'] == '8.0.1-preview.89'
    else 'artifacts/f4-occurrence-external-1/sdk-unit-native-return1.json'
    if parent['version'] == '8.0.1-preview.88'
    else 'artifacts/af1082-f5-d7-root-integration-1/sdk-final-da-return-received1.json')
return_record=read(return_path)
returned=return_record['sdkConfirmation']
assert sha(Path(returned['path']))==returned['sha256']
confirmation=read(Path(returned['path']))
if parent['version'] == '8.0.1-preview.91':
 grant_path=ROOT/'artifacts/d8-cap-context-sdk-grant1/grant.json'
 for receipt in (return_record,confirmation):
  assert receipt['explicitReturn'] and receipt['rootMayResume'] and receipt['relatedJobs']==0
  assert receipt['candidatePackage']==parent['version']
  assert receipt['grant']['sha256']==sha(grant_path)
  assert Path(receipt['grant']['path']).resolve()==grant_path.resolve()
  assert all(receipt['jobsByKind'][kind]==0 for kind in ('compile','native','window','fullCpu','model','performance'))
 assert sha(Path(confirmation['qualification']['path']))==confirmation['qualification']['sha256']
 assert sha(Path(return_record['packageReception']['path']))==return_record['packageReception']['sha256']
elif parent['version'] in ('8.0.1-preview.89','8.0.1-preview.90'):
 grant_path=ROOT/('artifacts/d8-local-values-native-grant1/grant.json' if parent['version']=='8.0.1-preview.90' else 'artifacts/d8-sdk-boundary-lane-grant1/grant.json')
 assert return_record['sdkExplicitNativeReturnReceived'] and return_record['rootMayResume']
 assert return_record['acceptedFrozenPackageVersion']==parent['version']
 assert return_record['parentGrantSHA256']==sha(grant_path)==confirmation['grant']['sha256']
 assert Path(confirmation['grant']['path']).resolve()==grant_path.resolve()
 assert confirmation['explicitReturn'] and confirmation['rootMayResume'] and confirmation['relatedJobs']==0
 assert all(confirmation['jobsByKind'][kind]==0 for kind in ('compile','native','window','fullCpu','model','performance'))
 assert confirmation['candidatePackage']==parent['version']
 assert sha(Path(confirmation['qualification']['path']))==confirmation['qualification']['sha256']
else:
 assert confirmation['explicitlyReturned'] and confirmation['rootMayResumeNativeWindowModelPerformance']
 assert confirmation['relatedFullCpuJobs']==confirmation['relatedNativeWindowJobs']==0
 assert confirmation['finalPackageVersion']==parent['version']
lanes=[]
for label in ('direct','open'):
 p=DRAFT/f'performance-{label}-lane1.json';r=read(p)
 assert r['sdkReturnSHA256']==returned['sha256'] and r['sdkCpuJobsObserved']==0 and r['freezeSHA256']==sha(DRAFT/'freeze.json')
 lanes.append(ref(p))
def timing(value):
    assert isinstance(value, (int, float)) and math.isfinite(value) and value >= 0
    return value

def native(path):
    binding = read(path)
    rows = binding['files']
    assert len(rows) == len({r['name'] for r in rows}) == 62
    assert {r['name']: r['sha256'] for r in rows} == expected_native
    for row in rows:
        module = Path(row['path'])
        assert module.parent == candidate / 'occt' and sha(module) == row['sha256']
    return binding['pid']

direct_folder = DRAFT / 'performance-direct-1'
open_folder = DRAFT / 'performance-open-1'
direct_summary, open_summary = (read(f / 'summary.json') for f in (direct_folder, open_folder))
assert direct_summary['state'] == 'CORRECTNESS_PASS_PERFORMANCE_AS_RECORDED'
assert len(direct_summary['runs']) == len(open_summary['runs']) == 2
direct, opened, pids = [], [], []
for number in (1, 2):
    folder = direct_folder / f'run-{number}'
    assert (folder / 'result.txt').read_text(encoding='utf-8-sig').startswith('PASS:')
    assert (folder / 'bindings.log').stat().st_size == 0
    report_path = folder / 'user-model-1-report.json'; report = read(report_path)
    assert report['sourceSha256'].upper() == source_hash and report['sourceBytes'] == 88258425
    assert report['visibleInstances'] == 4964 and len(report['lifecycle']) == 20
    for cycle in report['lifecycle']:
        assert all(cycle[key] == 1185 for key in ('primaryGeometry', 'secondaryGeometry', 'primarySources', 'secondarySources'))
        assert cycle['primaryXdeContexts'] == cycle['secondaryXdeContexts'] == 1
    pids.append(native(folder / 'loaded-native.json'))
    submitted, first = timing(report['firstSubmitMs']), timing(report['firstVisibleSubmitMs'])
    assert first <= submitted
    row = direct_summary['runs'][number - 1]
    assert row['firstSubmitMs'] == submitted and row['targetMs'] == 6482
    assert row['targetMet'] == (submitted <= 6482)
    direct.append(dict(run=number, firstCompleteSubmitMs=submitted, firstVisibleSubmitMs=first,
        inputServiceP95Ms=timing(report['inputServiceP95Ms']), targetMs=6482, targetMet=submitted <= 6482,
        cycles=20, report=ref(report_path), actualNative62=ref(folder / 'loaded-native.json'),
        result=ref(folder / 'result.txt'), bindings=ref(folder / 'bindings.log')))
    folder = open_folder / f'run-{number}'
    assert (folder / 'result.txt').read_text(encoding='utf-8-sig').startswith('PASS:')
    report_path = folder / 'report.json'; report = read(report_path)
    assert report['sourceSha256'].upper() == source_hash
    assert report['visibleInstances'] == report['scene']['VisibleInstances'] == 4964
    assert report['bodies'] == report['nativeGeometry'] == report['nativeSources'] == 1185
    assert report['xdeContexts'] == 1
    pids.append(native(folder / 'loaded-native.json'))
    png = folder / 'full-scene.png'; data = png.read_bytes()
    assert data[:8] == b'\x89PNG\r\n\x1a\n' and struct.unpack('>II', data[16:24]) == (788, 411)
    assert sha(png) == open_summary['runs'][number - 1]['screenshotSha256'].upper() == image_hash
    opened.append(dict(run=number, firstVisibleFromClickMs=timing(report['firstVisibleFromClickMs']),
        fullSceneFromClickMs=timing(report['fullSceneFromClickMs']), sceneCompleteMs=timing(report['scene']['CompleteMs']),
        workerKernelImportMs=timing(report['import']['Worker']['KernelImportMs']), report=ref(report_path),
        actualNative62=ref(folder / 'loaded-native.json'), completeAcceptedPng=ref(png), result=ref(folder / 'result.txt')))
assert len(set(pids)) == 4, 'Four independent application processes required.'
met = all(r['targetMet'] for r in direct)
out=ROOT/f'capability-evidence/diagnostics/af-final87/candidate{iteration}-performance-verification.json'
assert not out.exists()
provider=read(ROOT/f'capability-evidence/diagnostics/af-final87/candidate{iteration}-provider-verification.json')
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='FINAL87_DIRECT_AND_PRODUCTION_CORRECTNESS_PASS_PERFORMANCE_AS_MEASURED',
 freeze=ref(DRAFT/'freeze.json'),followup=ref(DRAFT/'followup-preparation.json'),version=parent['version'],sourceCount=len(parent['rootSource']),
 directCorrectness='PASS',directTarget6482Ms='PASS' if met else 'FAIL',direct=direct,productionOpenCorrectness='PASS',productionOpen=opened,
 actualFourProcessIds=pids,directSummary=ref(direct_folder/'summary.json'),openSummary=ref(open_folder/'summary.json'),sdkCpuLaneObservations=lanes,
 wholePngReferenceUnchanged=True,cacheCondition=direct_summary['cacheCondition'],physicalDisplayFpsOrLatency='NOT_MEASURED',
 originalSTEP24='DEFERRED_NOT_EXECUTED',materialAndD6WindowAcceptance='SEPARATE_PENDING',providerAllPassed=provider['allPassed'],AFComplete=False,G='USER_DEFERRED')
out.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(json.dumps(dict(directTarget6482Ms=record['directTarget6482Ms'],direct=direct,productionOpen=opened),ensure_ascii=False))
