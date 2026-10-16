"""Freeze the full original material UI audit for physical-G production acceptance."""
import argparse
import ast
from pathlib import Path

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import registry, valid_id
from prepare_direct_material import verify as verify_hosts
from prepare_direct_material_run import verify as verify_renderer
from prepare_direct_material_picker import verify as verify_picker
from prepare_direct_recovery import verify as verify_recovery
from artifact_storage import require_artifact_storage

ORIGINAL='tools/FinalCadAcceptance/audit-material-desktop.py'
ORIGINAL_SHA='4164D395F9F44A23C1FEDA0DA225328ED445FB86C6E789A1FF0045A894D21565'
TOOLS=('prepare_direct_material_ui.py','direct_material_ui_context.py','run-direct-material-ui.ps1','audit_direct_material_ui.py')
THEMES=[dict(culture=c,dark=d) for c,d in ((2052,True),(2052,False),(1033,False),(1033,True),(1041,True),(1041,False))]


def assertions(text):
    return [ast.dump(n) for n in ast.walk(ast.parse(text)) if isinstance(n,ast.Assert)]


def project(original,adapter):
    import hashlib
    require(hashlib.sha256(original).hexdigest().upper()==ORIGINAL_SHA,'Original full UI auditor bytes changed')
    original_text=original.decode('utf-8-sig').replace('\r\n','\n')
    text=original_text
    pairs=[
        ('ROOT=Path(__file__).resolve().parents[2]',
         "import importlib.util\n_spec=importlib.util.spec_from_file_location('current',"+repr(str(adapter))+")\ncurrent=importlib.util.module_from_spec(_spec);_spec.loader.exec_module(current)\nROOT=current.ROOT"),
        ("STAGE=ROOT/f'artifacts/af-final87-{iteration}'",'STAGE=current.DRAFT'),
        ('subprocess.run([sys.executable,str(Path(__file__).with_name(name)),str(iteration)],check=True)',
         'current.require_original_dependencies(name)'),
        ("out=ROOT/f'capability-evidence/diagnostics/af-final87/candidate{iteration}-material-desktop-verification.json'",
         'out=Path(current.AUDIT_OUTPUT)'),
        ("priorMaterialUi=ref(ROOT/'artifacts/a5-sdk27-material-desktop-3-verification.json')",'priorMaterialUi=None'),
        ('FINAL87_ACTUAL_MATERIAL_UI_STATE_AND_FILE_WORKFLOW_VERIFIED_VISUAL_REVIEW_SEPARATE',
         'DIRECT_CURRENT_MATERIAL_UI_STATE_AND_FILE_WORKFLOW_VERIFIED_VISUAL_REVIEW_SEPARATE')]
    for before,after in pairs:
        require(text.count(before)==1 and after not in text,'Ambiguous original UI metadata adapter anchor')
        text=text.replace(before,after,1)
    restored=text
    for before,after in reversed(pairs):restored=restored.replace(after,before,1)
    require(restored==original_text and assertions(text)==assertions(restored)
            and len(assertions(text))==71,'Original71 UI assertions changed or omitted')
    return text


def source_context(root,host_run_id,renderer_run_id,picker_run_id,recovery_run_id,provider_run_id):
    for value in (host_run_id,renderer_run_id,picker_run_id,recovery_run_id,provider_run_id):valid_id(value)
    host=verify_hosts(root,host_run_id);renderer=verify_renderer(root,renderer_run_id)
    picker=verify_picker(root,picker_run_id);recovery=verify_recovery(root,recovery_run_id)
    require(renderer['hostRunId']==host_run_id and renderer['providerRunId']==provider_run_id
            and renderer['parentRunId']==host['parentRunId']==recovery['parentRunId'], 'Material UI dependencies have different actual parents')
    return host['parentRunId'],[
        reference(root/'.local/evidence'/host_run_id/'material-source-preparation.json'),
        reference(root/'.local/evidence'/renderer_run_id/'material-run-preparation.json'),
        reference(root/'.local/evidence'/picker_run_id/'picker-preparation.json'),
        reference(root/'.local/evidence'/recovery_run_id/'recovery-preparation.json')]


def prepare(root,run_id,host_run_id,renderer_run_id,picker_run_id,recovery_run_id,provider_run_id):
    valid_id(run_id);storage=require_artifact_storage(root,direct_physical=True)
    build,evidence=registry(root,storage,run_id)
    parent,refs=source_context(root,host_run_id,renderer_run_id,picker_run_id,recovery_run_id,provider_run_id)
    require(len({run_id,host_run_id,renderer_run_id,picker_run_id,recovery_run_id,provider_run_id,parent})==7,'Distinct material UI dependencies required')
    source=storage.cache/'inputs'/run_id/'auditors';storage.reference(source,artifacts_only=True)
    require(not source.exists(),'Preserve prior UI audit preparations')
    source.mkdir(parents=True)
    original=root/ORIGINAL;copied=source/'original-auditor.py.txt';copied.write_bytes(original.read_bytes())
    projected=source/'audit-material-ui.py';projected.write_text(project(original.read_bytes(),Path(__file__).with_name('direct_material_ui_context.py')),encoding='utf-8')
    result=dict(schema=1,state='DIRECT_ORIGINAL71_MATERIAL_UI_ASSERTIONS_PREPARED_NOT_RUNTIME',runId=run_id,parentRunId=parent,
        hostRunId=host_run_id,rendererRunId=renderer_run_id,pickerRunId=picker_run_id,recoveryRunId=recovery_run_id,providerRunId=provider_run_id,
        source=str(source),build=str(build),evidence=str(evidence),sourceReferences=refs,
        originalAuditor=reference(original),retainedOriginal=reference(copied),projectedAuditor=reference(projected),assertions=71,
        tools=[reference(Path(__file__).with_name(n)) for n in TOOLS],themes=THEMES,readinessSeconds=60,deadlineMinutes=30,
        originalMarker07='Read-only unchanged draft checkpoint; historical offscreen Apply miss is retained, not recreated',
        runtimeStarted=False,desktopInputStarted=False,oldArtifactsAccessed=False,AFComplete=False)
    save_new(evidence/'material-ui-preparation.json',result);return verify(root,run_id)


def verify(root,run_id):
    valid_id(run_id);storage=require_artifact_storage(root,direct_physical=True)
    build,evidence=registry(root,storage,run_id,require_active=False);record=read(evidence/'material-ui-preparation.json')
    keys=('hostRunId','rendererRunId','pickerRunId','recoveryRunId','providerRunId')
    parent,refs=source_context(root,*(record[k] for k in keys))
    source=storage.cache/'inputs'/run_id/'auditors'
    require(record['schema']==1 and record['runId']==run_id and record['parentRunId']==parent
            and len({run_id,parent,*(record[k] for k in keys)})==7
            and Path(record['source'])==source and Path(record['build'])==build and Path(record['evidence'])==evidence
            and record['sourceReferences']==refs,'Material UI source ownership or parents changed')
    require(record['originalAuditor']==reference(root/ORIGINAL) and record['originalAuditor']['sha256']==ORIGINAL_SHA
            and record['retainedOriginal']==reference(source/'original-auditor.py.txt')
            and record['retainedOriginal']['sha256']==ORIGINAL_SHA
            and record['projectedAuditor']==reference(source/'audit-material-ui.py')
            and (source/'audit-material-ui.py').read_text(encoding='utf-8')==project((root/ORIGINAL).read_bytes(),Path(__file__).with_name('direct_material_ui_context.py')),
            'Original full UI auditor or reversible metadata projection changed')
    require(record['tools']==[reference(Path(__file__).with_name(n)) for n in TOOLS]
            and record['themes']==THEMES and record['assertions']==71 and record['readinessSeconds']==60 and record['deadlineMinutes']==30
            and record['runtimeStarted'] is False and record['desktopInputStarted'] is False
            and record['oldArtifactsAccessed'] is False and record['AFComplete'] is False,'Original full material UI conditions changed')
    return record


def runtime_context(root,run_id):
    record=verify(root,run_id)
    from audit_direct_candidate import audit as audit_parent
    from audit_direct_provider import audit as audit_provider
    from audit_direct_material_hosts import audit as audit_hosts
    from audit_direct_material import audit as audit_renderer
    from audit_direct_recovery import audit_label
    full=audit_parent(root,record['parentRunId']);provider=audit_provider(root,record['providerRunId'])
    require(provider['parentRunId']==record['parentRunId'] and [r['scenario'] for r in provider['scenarios']]==['drawing','workspace'],
            'Both actual original provider terminal outcomes must belong to this parent')
    hosts=audit_hosts(root,record['hostRunId'])
    host_proof=root/'.local/evidence'/record['hostRunId']/'material-host-build-verification.json'
    require(read(host_proof)==hosts,'Independently audited material hosts required')
    renderer_proofs=[]
    for config in ('Release','Debug'):
        result=audit_renderer(root,record['rendererRunId'],config)
        path=root/'.local/evidence'/record['rendererRunId']/config/'material-verification.json'
        require(read(path)==result and result['parentRunId']==record['parentRunId'],'Both actual original82/full346 audits required')
        renderer_proofs.append(reference(path))
    recoveries=[]
    for label in ('recovery24','main-status36'):
        result=audit_label(root,record['recoveryRunId'],label)
        recoveries.append({k:v for k,v in result.items() if k!='originalAuditor'})
    full_proof=root/'.local/evidence'/record['parentRunId']/'full-verification.json'
    require(read(full_proof)==full,'Both actual full parent regressions required')
    host=verify_hosts(root,record['hostRunId']);config=next(r for r in host['configurations'] if r['configuration']=='Release')
    observer=next(r for r in hosts['hosts'] if r['configuration']=='Release' and r['label']=='material-observer')
    parent=read(root/'.local/evidence'/record['parentRunId']/'preparation.json')
    picker=verify_picker(root,record['pickerRunId'])
    return dict(runId=run_id,parentRunId=record['parentRunId'],candidate=config['app'],appPayload=config['payload'],
        observer=str(Path(observer['output'])/'MaterialDesktopObserver.dll'),observerPayload=observer['payload'],
        observerOutput=observer['output'],hostProof=reference(host_proof),fullProof=reference(full_proof),
        rendererProofs=renderer_proofs,recoveries=recoveries,sdk=parent['sdk'],
        compiler=read(root/'.local/evidence'/record['parentRunId']/'Build/summary.json')['compiler'],
        picker={k:picker[k] for k in ('image','invalidImage','width','height','rgbaPixelSha256')},
        providerOutcomes=[dict(scenario=r['scenario'],passed=r['passed'],completedTurns=r['completedTurns']) for r in provider['scenarios']],
        themes=THEMES,readinessSeconds=60,deadlineMinutes=30,observerInjectsInput=False,AFComplete=False)


def compatibility_values(context,freeze_sha):
    """Only adapt verified build/picker metadata; never invent observed UI state."""
    freeze=dict(configurations=[dict(configuration='Release',candidate=context['candidate'],
                    appPayload=[dict(path=r['name'],sha256=r['sha256']) for r in context['appPayload']])],
                native62=[dict(name=n,sha256=h) for n,h in context['sdk']['native'].items()],
                actualFullProof=context['fullProof'],actualHostProof=context['hostProof'],metadataAdapterOnly=True)
    prepared=dict(freeze=dict(sha256=freeze_sha),rgbaPixelSha256=context['picker']['rgbaPixelSha256'],
                  pickerFixtures={k:context['picker'][k] for k in ('image','invalidImage')})
    built=dict(freeze=dict(sha256=freeze_sha),builds=[dict(label='material-observer',output=context['observerOutput'],
               payload=[dict(path=r['name'],sha256=r['sha256']) for r in context['observerPayload']])])
    return freeze,prepared,built


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('mode',choices=('prepare','verify','context','materialize-context'))
    parser.add_argument('--run-id',required=True)
    for name in ('host','renderer','picker','recovery','provider'):parser.add_argument('--'+name+'-run-id')
    args=parser.parse_args();values=[getattr(args,n+'_run_id') for n in ('host','renderer','picker','recovery','provider')]
    require(all((args.mode=='prepare')==(v is not None) for v in values),'Only prepare accepts all dependency IDs')
    if args.mode in ('context','materialize-context'):
        result=runtime_context(ROOT,args.run_id)
        if args.mode=='materialize-context':
            e=ROOT/'.local/evidence'/args.run_id
            freeze,_,_=compatibility_values(result,None)
            save_new(e/'runtime-context.json',result);save_new(e/'freeze.json',freeze)
            _,prepared,built=compatibility_values(result,sha(e/'freeze.json'))
            save_new(e/'material-preparation.json',prepared);save_new(e/'material-build-verification.json',built)
    else:result=prepare(ROOT,args.run_id,*values) if args.mode=='prepare' else verify(ROOT,args.run_id)
    print(__import__('json').dumps(result))
