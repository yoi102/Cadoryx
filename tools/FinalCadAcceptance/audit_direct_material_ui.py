"""Run every original material UI assertion, with independent path/process gates."""
import argparse
from pathlib import Path
import os
import re
import subprocess
import sys
import uuid

from prepare_direct_candidate import ROOT,read,reference,require,save_new,sha
from prepare_direct_hosts import ordinary_files
from prepare_direct_material_ui import compatibility_values,runtime_context,verify
from audit_direct_candidate import audit_payload

STAGES=('01','02','03','04','05','06','07','08','09','10','11','12','13','14','15','17',
        '18','19','20','21','22','23','24b','25','26','27','28','29','30','31','32','33','34','35','36','37','39b')


def preflight_markers(directory,pid):
    files=ordinary_files(directory)
    require(not (directory/'observer-failure.json').exists()
            and not any(p.name.startswith('observation-failure-') for p in files),'Read-only observer failed')
    markers=sorted(p for p in files if p.parent==directory and p.name.startswith('sky-') and p.suffix=='.json')
    seen=set()
    for prefix in STAGES:
        require(sum(p.name.startswith('sky-'+prefix+'-') for p in markers)==1,'Original material UI stage missing or duplicated: '+prefix)
    for path in markers:
        marker=read(path)
        require(isinstance(marker.get('stage'),str) and marker['stage'] and marker['stage'] not in seen,'Duplicate or missing actual UI marker identity')
        seen.add(marker['stage']);observation=Path(marker['observationPath'])
        # Prove lexical containment before an original auditor can call resolve.
        require(observation.is_absolute() and observation.parent==directory
                and re.fullmatch(r'observation-[0-9]{4,}\.json',observation.name) is not None
                and '..' not in observation.parts,'UI observation escaped owned output')
        require(read(observation)['observation']['pid']==pid,'UI observation belongs to another process')
    ready=read(directory/'observer-ready.json');closed=read(directory/'observer-closed.json')
    require(ready['pid']==closed['pid']==pid,'Original observer ready/closed process identities differ')
    return markers


def audit(root,run_id):
    prep=verify(root,run_id);context=runtime_context(root,run_id)
    evidence=root/'.local/evidence'/run_id;output=evidence/'material-desktop1'
    require(read(evidence/'runtime-context.json')==context,'Executed UI dependencies differ')
    freeze,prepared,built=compatibility_values(context,sha(evidence/'freeze.json'))
    require(read(evidence/'freeze.json')==freeze and read(evidence/'material-preparation.json')==prepared
            and read(evidence/'material-build-verification.json')==built,'Build/picker metadata adapter changed')
    start_path=evidence/'material-desktop1-start.json';terminal_path=evidence/'material-desktop1-exit.json'
    start,terminal=read(start_path),read(terminal_path);candidate=Path(context['candidate'])
    assembly=candidate/'Cadoryx.wpf.dll';args=[str(assembly),'--a5-material-desktop-smoke',str(output)]
    for row in (start,terminal):
        require(row['runId']==run_id and row['parentRunId']==prep['parentRunId'] and row['pid']>0 and row['coordinatorPid']>0
                and row['arguments']==args and row['compiler']==context['compiler']
                and Path(row['candidate'])==candidate and Path(row['application'])==candidate
                and row['observer']==context['observer'] and row['startupHookSha256']==sha(Path(context['observer']))
                and row['executedAssemblySha256']==sha(assembly) and Path(row['output'])==output
                and row['preparationSha256']==sha(evidence/'material-ui-preparation.json')
                and row['runtimeContextSha256']==sha(evidence/'runtime-context.json')
                and row['runner']==reference(Path(__file__).with_name('run-direct-material-ui.ps1'))
                and row['originalReadySeconds']==row['readinessSeconds']==60 and row['originalDeadlineMinutes']==row['deadlineMinutes']==30
                and row['originalAssertions']==71 and row['runnerInjectsInput'] is False
                and row['physicalDisplayAcceptance'] is False and row['AFComplete'] is False,
                'Actual UI process/host/payload/deadline or input isolation differs')
    require(terminal['state']=='PROCESS_EXIT0_OBSERVATIONS_RECORDED_PENDING_INDEPENDENT_MANUAL_UI_ASSERTIONS'
            and terminal['exitCode']==0 and terminal['pid']==start['pid'] and 0<=terminal['elapsedMs']<30*60*1000,
            'Actual material UI lacks original successful terminal')
    for name,key in (('material-desktop1.log','stdoutSha256'),('material-desktop1-stderr.log','stderrSha256')):
        require(sha(evidence/name)==terminal[key],'Actual UI process log changed')
    lease_path=evidence/'sdk-return.json';lease=read(lease_path);grant=root/'.local/sdk-coordination/analytic-owner-direct-g-grant.json'
    require(sha(lease_path)==start['sdkReturnSha256']==terminal['sdkReturnSha256'] and lease['rootRunId']==run_id
            and 'MaterialUI' in lease['rootStages'] and lease['grantId']==read(grant)['id']
            and lease['originalGrantSha256']==sha(grant) and lease['state']=='EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE'
            and lease['sdkWillStartBuildNativeDesktop'] is False and lease['requireExplicitReturnBeforeSdkResume'] is True,
            'Fresh exact MaterialUI scope required')
    binding_path=evidence/'material-desktop1-loaded-native.json';binding=read(binding_path)
    require(Path(terminal['actualNative'])==binding_path and binding['processId']==binding['pid']==start['pid']
            and binding['native']==binding['modules'],'Actual native observation belongs to another UI process')
    audit_payload(candidate,context['sdk']['managed'],context['sdk']['native'],binding)
    markers=preflight_markers(output,start['pid'])
    audit_output=evidence/('original-ui-audit-'+uuid.uuid4().hex+'.json')
    environment=dict(os.environ,CADORYX_DIRECT_MATERIAL_UI_RUN_ID=run_id,
                     CADORYX_DIRECT_MATERIAL_UI_AUDIT_OUTPUT=str(audit_output),PYTHONDONTWRITEBYTECODE='1')
    process=subprocess.run([sys.executable,'-B',prep['projectedAuditor']['path'],'1'],env=environment,cwd=root,
                           text=True,encoding='utf-8',capture_output=True)
    receipt=evidence/('original-ui-auditor-'+uuid.uuid4().hex+'.json')
    save_new(receipt,dict(arguments=process.args,exitCode=process.returncode,stdout=process.stdout,stderr=process.stderr))
    require(process.returncode==0,'Original71 material UI assertions failed; preserved auditor receipt: '+str(receipt))
    result=read(audit_output)
    require(result['actualPid']==start['pid'] and len(result['themes'])==6 and result['assetCountAfterBothClosed']==0,
            'Original material UI scope incomplete')
    return dict(schema=1,state='DIRECT_ORIGINAL71_MATERIAL_UI_STATE_AND_FILE_VERIFIED_INPUT_AND_IMAGES_SEPARATE',runId=run_id,
        parentRunId=prep['parentRunId'],preparation=reference(evidence/'material-ui-preparation.json'),start=reference(start_path),
        terminal=reference(terminal_path),originalAuditor=reference(audit_output),auditorProcess=reference(receipt),
        originalAssertions=71,originalThemes=6,markers=[reference(p) for p in markers],native=reference(binding_path),
        actualInputAndWholeImageReview='PENDING_SEPARATE_ACTUAL_CUA_TRACE_AND_SCREENSHOTS',
        historicalOffscreenApplyMiss='PRESERVED_NOT_RECREATED; marker07 is an unchanged draft observation',
        physicalDisplayAcceptance=False,oldArtifactsAccessed=False,AFComplete=False)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--run-id',required=True);parser.add_argument('--save',action='store_true')
    args=parser.parse_args();result=audit(ROOT,args.run_id)
    if args.save:save_new(ROOT/'.local/evidence'/args.run_id/('material-ui-verification-'+uuid.uuid4().hex+'.json'),result)
    print(__import__('json').dumps(result))
