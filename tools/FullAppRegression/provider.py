"""Use the original raw model workflows after the complete109 runtime gate.

No compilation, model substitution, loading/unloading, prompt rewriting, desktop
input or legacy artifact access. Loading/restoring the exact local model is a
separate explicitly scoped action; run requires it already loaded correctly.
"""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import traceback
import run as app

MODEL='prism-ml/bonsai-27b'
VARIANT=MODEL+'@q1_0'
ENDPOINT='http://127.0.0.1:15630/v1'
BUDGET=dict(context=8192,maxOutputTokens=1024,temperature=0,toolRounds=16,perTurnMinutes=4,turnsEach=8)
PROMPTS=('Program.cs','DrawingProviderProbe.cs','WorkspaceProviderProbe.cs')

def require_parent(receipt):
    assert receipt['state']=='FULL_MAIN_TESTS_VERIFIED_NOT_AF_COMPLETE'
    rows=receipt['configurations']
    assert len(rows)==2 and {r['configuration'] for r in rows}=={'Release','Debug'}
    for row in rows:
        assert row['discovered']>=7568
        assert row['passed']==row['discovered']-24 and row['failed']==row['skipped']==0
        assert row['original7568Preserved'] and row['exactDeferredNotPassed']==24
    assert rows[0]['discovered']==rows[1]['discovered']

def exact_model(loaded,server):
    selected=[row for row in loaded if row.get('identifier')==MODEL]
    assert len(selected)==1 and selected[0]['selectedVariant']==VARIANT and selected[0]['contextLength']==8192
    assert server['running'] is True and server['port']==15630
    return selected[0]

def locations(run_id):
    assert re.fullmatch(r'af-provider109-[0-9]{3}',run_id)
    return app.STORE/'persistent'/run_id,app.STORE/'runs'/run_id/'build'

def prepare(run_id):
    dest,build=locations(run_id)
    sys.path.insert(0,str(app.ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage
    storage=require_artifact_storage(app.ROOT,direct_physical=True)
    registry=app.read(app.ROOT/'.local/artifact-retention/runs'/f'{run_id}.json')
    assert registry['state']=='Active' and Path(registry['build'])==build and Path(registry['root'])==app.ROOT
    assert not dest.exists()
    parent_file=app.DEST/'independent-runtime-reception.json';parent=app.read(parent_file);require_parent(parent)
    terminal=app.read(app.pin(parent['terminal']))
    assert terminal['state']=='PASS_FULL_MAIN_TESTS_NOT_AF_COMPLETE' and terminal['failure'] is None
    p=app.read(app.pin(parent['preparation']));reception=app.read(app.pin(p['reception']))
    original=app.read(app.ROOT/'capability-evidence/diagnostics/af1080-drawing-terminal-result/preparation.json')['payload']
    prompt_inputs=[]
    for leaf in PROMPTS:
        name='tools/CadAgentWorkflowProbe/'+leaf
        row=next(r for r in original if r['path']==name)
        assert app.sha(app.ROOT/name)==row['sha256'],'Original prompt/assertion file changed'
        prompt_inputs.append(app.ref(app.ROOT/name))
    for cfg in parent['configurations']:
        folder=app.DEST/cfg['configuration'];discovery=app.read(folder/'discovery.json')
        expected=app.expected_cases(discovery['names'],app.read(app.pin(p['policy']))['exactTestNames'],p['originalNames'])
        assert app.audit_results(app.pin(cfg['trx']),expected)==cfg['passed']
    metadata=app.read(app.pin(p['configurations']['Release']['sourceMetadata']))
    provider_row=next(r for r in metadata['assemblies'] if 'CadAgentWorkflowProbeRawTransport' in Path(r['file']).parts)
    assert app.sha(provider_row['file'])==provider_row['sha256']
    provider=Path(provider_row['file']).parent
    main=Path(next(r['file'] for r in metadata['assemblies'] if r['assembly']=='Cadoryx.wpf')).parent
    shared=[f for f in main.glob('Cadoryx*.dll') if (provider/f.name).is_file()]
    assert len(shared)>=16 and all(app.sha(f)==app.sha(provider/f.name) for f in shared)
    for name,h in reception['managed13'].items():assert app.sha(provider/name)==h
    for name,h in reception['native62'].items():assert app.sha(provider/'occt'/name)==h
    storage.reference(dest,artifacts_only=True);storage.reference(build,artifacts_only=True)
    target=build/'provider';shutil.copytree(provider,target)
    payload=[dict(name=f.relative_to(target).as_posix(),sha256=app.sha(f)) for f in target.rglob('*') if f.is_file()]
    dest.mkdir()
    app.write(dest/'preparation.json',dict(state='ORIGINAL_PROVIDER109_PREPARED_NOT_RUN',runId=run_id,parent=app.ref(parent_file),
        parentPreparation=parent['preparation'],provider=str(target),providerAssembly=app.ref(target/'CadAgentWorkflowProbe.dll'),
        payload=payload,promptInputs=prompt_inputs,reception=p['reception'],budget=BUDGET,
        model=MODEL,variant=VARIANT,endpoint=ENDPOINT,source=app.ref(Path(__file__)),AFComplete=False))
    print('Prepared exact original8+8 provider runtime after both complete parent regressions;model NOT RUN',flush=True)

def run(run_id,lease_path,lease_sha):
    dest,_=locations(run_id);p=app.read(dest/'preparation.json')
    app.pin(p['source']);assert p['budget']==BUDGET and p['model']==MODEL and p['variant']==VARIANT and p['endpoint']==ENDPOINT
    lease=app.read(app.pin(dict(path=str(lease_path),sha256=lease_sha)))
    assert lease['runId']==run_id and lease['rootHeavyAllowed'] and lease['modelAllowed'] and not lease['sdkHeavyAllowed'] and not lease['desktopAllowed']
    assert lease['preparation']==app.ref(dest/'preparation.json');app.pin(lease['sdkReturn'])
    parent=app.read(app.pin(p['parent']));require_parent(parent)
    for row in p['promptInputs']:app.pin(row)
    parent_p=app.read(app.pin(p['parentPreparation']))
    for row in parent_p['observer']:app.pin(row)
    sys.path.insert(0,str(app.DEST/'observer'))
    from processes import processes,heavy_consumers,selected_modules
    assert not heavy_consumers(processes()),'Another build/native consumer remains active'
    assert app.sha(app.DOTNET)==app.DOTNET_SHA
    provider=Path(p['provider']);reception=app.read(app.pin(p['reception']))
    for row in p['payload']:assert app.sha(provider/row['name'])==row['sha256']
    lms=Path(os.environ['USERPROFILE'])/'.lmstudio/bin/lms.exe'
    def metadata(label,args):
        r=subprocess.run([str(lms),*args],capture_output=True,check=False)
        (dest/(label+'.stdout.json')).write_bytes(r.stdout);(dest/(label+'.stderr.log')).write_bytes(r.stderr)
        assert r.returncode==0,'Local model metadata command failed'
        return json.loads(r.stdout)
    loaded=metadata('before-models',['ps','--json']);server=metadata('server',['server','status','--json'])
    selected=exact_model(loaded,server)
    app.write(dest/'start.json',dict(model=selected,budget=BUDGET,lease=app.ref(lease_path),parent=p['parent'],pid=os.getpid()))
    cases=[];failure=None
    try:
        for scenario in ('drawing','workspace'):
            app.pin(p['source']);app.pin(lease['sdkReturn'])
            for row in p['payload']:assert app.sha(provider/row['name'])==row['sha256']
            output=dest/scenario;assert not output.exists()
            args=[str(provider/'CadAgentWorkflowProbe.dll'),'--provider','lmstudio','--endpoint',ENDPOINT,'--model',MODEL,'--scenario',scenario,'--output',str(output)]
            env=os.environ.copy();tmp=dest/'temp'/scenario;tmp.mkdir(parents=True)
            env.update(TEMP=str(tmp),TMP=str(tmp),DOTNET_ROOT=str(app.DOTNET.parent))
            observed=None
            with (dest/(scenario+'.stdout.log')).open('xb') as stdout,(dest/(scenario+'.stderr.log')).open('xb') as stderr:
                proc=subprocess.Popen([str(app.DOTNET),*args],cwd=provider,env=env,stdout=stdout,stderr=stderr)
                app.write(dest/(scenario+'-start.json'),dict(pid=proc.pid,args=args))
                print('START provider',scenario,proc.pid,flush=True)
                while proc.poll() is None:
                    if observed is None:
                        try: candidate=selected_modules(proc.pid,reception['native62'])
                        except (OSError,ValueError):candidate=None
                        if candidate and len(candidate['native'])==62:
                            observed=candidate;app.write(dest/(scenario+'-native.json'),candidate)
                    time.sleep(.1 if observed is None else .5)
                code=proc.wait()
            result=output/'result.json'
            row=dict(scenario=scenario,exitCode=code,result=app.ref(result) if result.is_file() else None,
                native=app.ref(dest/(scenario+'-native.json')) if observed else None,budget=BUDGET)
            cases.append(row);app.write(dest/(scenario+'-exit.json'),row)
            print('END provider',scenario,code,flush=True)
    except BaseException:failure=traceback.format_exc();raise
    finally:
        # This entry never changes the loaded model or server configuration.
        app.write(dest/'terminal.json',dict(state='ACTUAL_PROVIDER_OUTCOMES_NOT_YET_AUDITED',cases=cases,failure=failure,
            preparation=app.ref(dest/'preparation.json'),modelLoadOrUnloadIssued=False,AFComplete=False))

def audit(run_id):
    dest,_=locations(run_id);p=app.read(dest/'preparation.json');t=app.read(dest/'terminal.json')
    assert t['preparation']==app.ref(dest/'preparation.json') and t['failure'] is None
    assert [r['scenario'] for r in t['cases']]==['drawing','workspace']
    app.pin(p['source']);require_parent(app.read(app.pin(p['parent'])))
    for row in p['promptInputs']:app.pin(row)
    provider=Path(p['provider']);reception=app.read(app.pin(p['reception']))
    for row in p['payload']:assert app.sha(provider/row['name'])==row['sha256']
    sys.path.insert(0,str(app.ROOT/'tools/FinalCadAcceptance'))
    from audit_direct_provider import audit_outcome,audit_captures
    from audit_direct_candidate import audit_payload
    cases=[]
    for row in t['cases']:
        scenario=row['scenario'];folder=dest/scenario
        assert row['budget']==BUDGET and row['result']==app.ref(folder/'result.json')
        result=app.read(app.pin(row['result']))
        audit_outcome(result,dict(**row,**BUDGET),scenario)
        assert row['native']==app.ref(dest/(scenario+'-native.json'))
        native=app.read(app.pin(row['native']));start=app.read(dest/(scenario+'-start.json'))
        assert start['pid']==native['pid'] and start['args']==[str(provider/'CadAgentWorkflowProbe.dll'),'--provider','lmstudio','--endpoint',ENDPOINT,'--model',MODEL,'--scenario',scenario,'--output',str(folder)]
        audit_payload(provider,reception['managed13'],reception['native62'],dict(observed=62,modules=native['native']))
        captures,capabilities=audit_captures(folder)
        calls=app.read(folder/'tool-calls.json');assert calls
        outputs=[]
        for output in result.get('outputs',[]):
            file=Path(output['path'])
            assert file.parent==folder and file.stat().st_size==output['bytes'] and app.sha(file)==output['sha256'].upper()
            outputs.append(app.ref(file))
        cases.append(dict(scenario=scenario,passed=result['passed'],completedTurns=len(result['turns']),requiredTurns=8,
            assetsAfterClose=result['assetsAfterClose'],failure=result['failure'],result=row['result'],native=row['native'],
            captures=captures,reasoningCapabilities=capabilities,toolCalls=app.ref(folder/'tool-calls.json'),outputs=outputs))
    app.write(dest/'provider-verification.json',dict(state='ORIGINAL_PROVIDER109_ACTUAL_OUTCOMES_VERIFIED_NOT_AF_COMPLETE',
        allPassed=all(r['passed'] for r in cases),cases=cases,parent=p['parent'],originalPromptsAssertionsBudgetsChanged=False,
        modelLoadingAndRestoration='Separate loader/orchestrator records required; this runner issues neither load nor unload',AFComplete=False))
    print('Audited actual original model workflows:',[(r['scenario'],r['passed'],r['completedTurns']) for r in cases],flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['prepare','run','audit']);parser.add_argument('--run-id',required=True)
    parser.add_argument('--lease',type=Path);parser.add_argument('--lease-sha')
    parser.add_argument('--parent-run-id',default='af-fullapp109-001');args=parser.parse_args()
    app.configure(args.parent_run_id)
    if args.mode=='prepare':prepare(args.run_id)
    elif args.mode=='run':run(args.run_id,args.lease,args.lease_sha)
    else:audit(args.run_id)
