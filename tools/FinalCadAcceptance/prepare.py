"""Freeze current application sources in a new final87-only workspace."""
from pathlib import Path
from datetime import datetime, timezone
import argparse, hashlib, json, shutil, subprocess, sys, xml.etree.ElementTree as ET
from collections import Counter

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/ArtifactRetention'))
from artifact_storage import require_artifact_storage
STORAGE = require_artifact_storage(ROOT)
parser=argparse.ArgumentParser();parser.add_argument('iteration',type=int,nargs='?',default=1);parser.add_argument('--additional-discovery',type=Path)
parser.add_argument('--sdk-reception',type=Path)
parser.add_argument('--raw-projection',type=Path,help='Use an independently recorded projection of the unchanged original provider workflows')
parser.add_argument('--sdk-upgrade',action='store_true',help='Preserve both actual root discoveries while consuming the next qualified exact local SDK')
parser.add_argument('--feedback-prior-freeze',type=Path)
parser.add_argument('--feedback-sdk-version',choices=('8.0.1-preview.87','8.0.1-preview.88'),default='8.0.1-preview.88')
args=parser.parse_args();iteration=args.iteration
assert 1<=iteration<=100
if args.sdk_upgrade: assert args.additional_discovery and args.sdk_reception and not args.feedback_prior_freeze
STAGE = ROOT / f'artifacts/af-final87-{iteration}'; WORK = STAGE / 'workspace'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
additional=None;expectedTotal=7192 if iteration==1 else 7194
feedbackPrior=None
if args.feedback_prior_freeze:
    assert iteration>=9 and args.sdk_reception and not args.additional_discovery
    feedbackPrior=ROOT / STORAGE.reference(args.feedback_prior_freeze, artifacts_only=True)
    priorFeedback=read(feedbackPrior)
    assert priorFeedback['expectedTotal']==7208
    expectedTotal=priorFeedback['expectedTotal']+6
if args.additional_discovery:
    additional=read(args.additional_discovery);prior=additional['priorFreeze'];assert sha(ROOT/prior['path'])==prior['sha256']
    priorFreeze=read(ROOT/prior['path']);delta=Counter(additional['additionalNames'])
    assert (delta or args.sdk_upgrade) and all(isinstance(v,int) and v>0 for v in delta.values())
    for row in additional['rootDiscovery']+additional['rootTestPayload']:assert sha(ROOT/row['path'])==row['sha256']
    for config,row in zip(('Release','Debug'),additional['rootDiscovery'],strict=True):
        actual=Counter(line.strip() for line in (ROOT/row['path']).read_text(encoding='utf-8-sig').splitlines() if line.strip().startswith('Cadoryx.Tests.'))
        before=Counter(next(c for c in priorFreeze['configurations'] if c['configuration']==config)['discoveredNames'])
        assert actual==before+delta
    expectedTotal=additional['expectedTotal'];assert expectedTotal==priorFreeze['expectedTotal']+sum(delta.values())
    if priorFreeze['version']=='8.0.1-preview.91':
        assert priorFreeze['expectedTotal']==7358 and expectedTotal==7365
        assert sum(delta.values())==7 and all(n.startswith('Cadoryx.Tests.LmStudioCompletionIntegrityTests.') for n in delta)
        recoveryProof=additional['recoveryEvidence']
        assert sha(ROOT/recoveryProof['path'])==recoveryProof['sha256']
        for row in read(ROOT/recoveryProof['path'])['sources']:assert sha(ROOT/row['path'])==row['sha256']
if iteration!=1:
    assert not STAGE.exists();STAGE.mkdir()
    shutil.copyfile(args.sdk_reception or ROOT/'artifacts/af-final87-1/sdk-reception.json',STAGE/'sdk-reception.json')
sdk = read(STAGE / 'sdk-reception.json')
expectedSdk = args.feedback_sdk_version if feedbackPrior else '8.0.1-preview.87'
if args.sdk_upgrade:
    supportedTransitions={('8.0.1-preview.88','8.0.1-preview.89'):7238,
                          ('8.0.1-preview.89','8.0.1-preview.90'):7240,
                          ('8.0.1-preview.90','8.0.1-preview.91'):7262,
                          ('8.0.1-preview.91','8.0.1-preview.92'):7358}
    transition=(priorFreeze['version'],sdk['version'])
    assert transition in supportedTransitions
    assert priorFreeze['expectedTotal']==supportedTransitions[transition]
    if sdk['version']=='8.0.1-preview.90':
        assert sdk['state']=='FINAL90_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
        assert (sdk['nativeAbi'],sdk['bridgeVersion'])==('1.122','0.137.0')
    if sdk['version']=='8.0.1-preview.91':
        assert sdk['state']=='FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
        assert (sdk['nativeAbi'],sdk['bridgeVersion'])==('1.123','0.138.0')
    if sdk['version']=='8.0.1-preview.92':
        assert sdk['state']=='FINAL92_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
        assert (sdk['nativeAbi'],sdk['bridgeVersion'])==('1.124','0.139.0')
        assert args.raw_projection, 'Local92 must record actual recovery capability discovery'
    expectedSdk = sdk['version']
elif additional is not None and priorFreeze['version'] == '8.0.1-preview.88':
    assert args.sdk_reception and priorFreeze['expectedTotal'] == 7214
    assert sum(delta.values()) == 24
    assert all(n.startswith('Cadoryx.Tests.GeneralFiniteSurfaceProductTests.') for n in delta)
    assert priorFreeze['native62'] == sdk['native62']
    assert priorFreeze['nativeAbi'] == sdk['nativeAbi'] and priorFreeze['bridgeVersion'] == sdk['bridgeVersion']
    expectedSdk = priorFreeze['version']
elif additional is not None and priorFreeze['version'] == '8.0.1-preview.91':
    assert args.sdk_reception and args.raw_projection and priorFreeze['expectedTotal']==7358
    assert sum(delta.values())==7 and all(n.startswith('Cadoryx.Tests.LmStudioCompletionIntegrityTests.') for n in delta)
    assert priorFreeze['native62']==sdk['native62'] and priorFreeze['managed13']==sdk['managed13']
    assert priorFreeze['nativeAbi']==sdk['nativeAbi'] and priorFreeze['bridgeVersion']==sdk['bridgeVersion']
    expectedSdk=priorFreeze['version']
assert sdk['version'] == expectedSdk and not sdk['applicationAccepted']
for row in sdk['packages']: assert sha(Path(sdk['feed']) / row['name']) == row['sha256']
assert not WORK.exists(); WORK.mkdir()
tracked = subprocess.check_output(['git','ls-files'],cwd=ROOT,text=True).splitlines()
if feedbackPrior or additional is not None:
    tracked=sorted(set(tracked+subprocess.check_output(['git','ls-files','--others','--exclude-standard'],cwd=ROOT,text=True).splitlines()))
paths = [p for p in tracked if not p.startswith(('docs/','capability-evidence/')) and (not p.endswith('.md') or p.startswith('licenses/'))]
for p in ('Directory.Build.props','NuGet.Config','global.json','Cadoryx.slnx'): assert p in paths
source = []
for name in paths:
    original = ROOT / name; target = WORK / name
    target.parent.mkdir(parents=True,exist_ok=True); shutil.copyfile(original,target)
    source.append(dict(path=name,sha256=sha(original)))
props = WORK / 'Directory.Build.props'
text = props.read_text(encoding='utf-8-sig')
sourceSdkVersion=ET.parse(ROOT/'Directory.Build.props').findtext('.//OcctSharpVersion')
if args.sdk_upgrade:
    assert sourceSdkVersion in (priorFreeze['version'],sdk['version'])
    oldElement=f'<OcctSharpVersion>{sourceSdkVersion}</OcctSharpVersion>'
    assert text.count(oldElement)==1
    props.write_text(text.replace(oldElement,f'<OcctSharpVersion>{sdk["version"]}</OcctSharpVersion>'),encoding='utf-8')
elif additional is not None and expectedSdk == priorFreeze['version']:
    assert text.count(f'<OcctSharpVersion>{expectedSdk}</OcctSharpVersion>') == 1
    assert '8.0.1-preview.87.cu1' not in text
else:
    assert text.count('8.0.1-preview.87.cu1') == 1
    props.write_text(text.replace('8.0.1-preview.87.cu1',sdk['version']),encoding='utf-8')
(WORK / 'NuGet.Config').write_text(f'''<?xml version="1.0" encoding="utf-8"?>
<configuration>
 <packageSources><clear/><add key="final87" value="{sdk['feed']}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
 <packageSourceMapping><packageSource key="final87"><package pattern="OcctSharp*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping>
</configuration>
''',encoding='utf-8')
baseline = read(WORK / 'Cadoryx.wpf/runtime-baseline.json')
baseline.update(occtSharpPackage=sdk['version'],nativeAbi=sdk['nativeAbi'],bridgeVersion=sdk['bridgeVersion'],
    nativeSha256=next(r['sha256'].lower() for r in sdk['native62'] if r['name']=='OcctSharp.Native.dll'))
(WORK / 'Cadoryx.wpf/runtime-baseline.json').write_text(json.dumps(baseline,indent=2)+'\n',encoding='utf-8')
previous = read(ROOT / 'artifacts/af1082-f5-d7-local87cu1-1/preparation.json')
projects = previous['projects'] + ['tools/LmStudioTransportTests/LmStudioTransportTests.csproj',
    'tools/AgentSelectionContextTests/AgentSelectionContextTests.csproj',
    'tools/CadAgentWorkflowProbeRawTransport/CadAgentWorkflowProbeRawTransport.csproj']
assert len(projects) == len(set(projects)) == 53 and all((WORK / p).exists() for p in projects)
additionalProjects=['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj'] if feedbackPrior else ([] if additional is None else additional.get('additionalProjects',[]))
if iteration>=6:
    assert additionalProjects==['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj']
else:
    assert not additionalProjects
projects+=additionalProjects
assert len(projects)==len(set(projects))==53+len(additionalProjects)
assert all((WORK/p).exists() for p in projects)
for name in projects:
    for ref in ET.parse(WORK / name).findall('.//ProjectReference'):
        assert 'OcctSharp' not in ref.attrib['Include'], name
(WORK / 'CandidateAllProjects.slnx').write_text('<Solution>\n'+''.join(f' <Project Path="{p}"/>\n' for p in projects)+'</Solution>\n',encoding='utf-8')
projectionInput = args.raw_projection if args.raw_projection else ROOT / 'artifacts/f5-lmstudio-completion-integrity-1/raw-source1/projection-verification.json'
projectionPath = ROOT / STORAGE.reference(projectionInput, artifacts_only=True)
projection = read(projectionPath)
assert projection['state']=='ORIGINAL_PROVIDER_WORKFLOWS_RAW_RESPONSE_RECORDING_PROJECTION_NOT_RUNTIME'
assert projection['originalProgramRecoveredByteExactlyByReversingOnlyTwoRecordingReplacements'] is True
assert projection['originalPromptsAssertionsModel8192Context16Rounds4MinutesUnchanged'] is True
assert projection['originalTransportRequestBytesNotModified'] is True and projection['headersRecorded'] is False
assert [row['path'] for row in projection['originals']]==[
    'tools/CadAgentWorkflowProbe/Program.cs','tools/CadAgentWorkflowProbe/DrawingProviderProbe.cs',
    'tools/CadAgentWorkflowProbe/WorkspaceProviderProbe.cs']
if args.raw_projection:
    assert projection['nativeReasoningCapabilityResponseCapture'] is True
    assert projection['capabilityCaptureIssuesNoRequests'] is True
for row in projection['originals']+[projection['projected']]: assert sha(ROOT / row['path']) == row['sha256']
raw = WORK / 'tools/CadAgentWorkflowProbeRawTransport/RecordedProgram.cs'
shutil.copyfile(ROOT / projection['projected']['path'],raw)
mutations = ['Directory.Build.props','NuGet.Config','Cadoryx.wpf/runtime-baseline.json']
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='CURRENT_APPLICATION_FINAL87_ISOLATED_SOURCE_FROZEN_NOT_BUILT',
    baseHead=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip(), workspace=str(WORK),
    sdkReception=dict(path=str(STAGE/'sdk-reception.json'),sha256=sha(STAGE/'sdk-reception.json')),
    rootSource=source, candidateChanges=mutations, projects=projects, rawProgramSource=str(raw),
    rawProjection=projection, rawProjectionManifest=dict(path=projectionPath.relative_to(ROOT).as_posix(),sha256=sha(projectionPath)),
    expectedTotal=expectedTotal, deferredCount=24, expectedExecuted=expectedTotal-24,
    originalTestsModified=False, originalPromptsAssertionsAndBudgetsModified=False,
    productionApplied=False, publicNuget=False, AFComplete=False)
if additional is not None:record['additionalDiscovery']=dict(path=str(args.additional_discovery.resolve()),sha256=sha(args.additional_discovery));record['additionalNames']=additional['additionalNames'];record['priorFreeze']=additional['priorFreeze']
if additional is not None and priorFreeze['version']=='8.0.1-preview.91':record['additionalRecoveryCaseCount']=7
if args.sdk_upgrade:
    record['sdkUpgradeFrom']=additional['priorFreeze']
    record['sourceSdkVersion']=sourceSdkVersion
    inheritedFeedback=sum(n.startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.') for n in priorFreeze['configurations'][0]['discoveredNames'])
    assert inheritedFeedback==6
    record['additionalFeedbackCaseCount']=inheritedFeedback
elif additional is not None and expectedSdk=='8.0.1-preview.91':
    record['recoveryPriorFreeze']=additional['priorFreeze']
    record['additionalRecoveryCaseCount']=7
    record['sourceSdkVersion']=sourceSdkVersion
    inheritedFeedback=sum(n.startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.') for n in priorFreeze['configurations'][0]['discoveredNames'])
    assert inheritedFeedback==6
    record['additionalFeedbackCaseCount']=inheritedFeedback
if feedbackPrior:
    record['feedbackPriorFreeze']=dict(path=feedbackPrior.relative_to(ROOT).as_posix(),sha256=sha(feedbackPrior))
    record['additionalFeedbackCaseCount']=6
    record['expectedTotalIsEstimateUntilBothDiscoveries']=True
(STAGE/'preparation.json').write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(f'Frozen {len(source)} sources and{len(projects)} projects; exact {sdk['version']}; current{record['expectedTotal']} pending discovery, exact24 deferred.')
