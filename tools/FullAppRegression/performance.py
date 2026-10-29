"""Current55 MiniPC acceptance with the original metrics, budgets and image.

The production benchmarks create real WPF windows. Run requires a separate
desktop-authorized scope and a prior notice; source preparation permits no input.
"""
import argparse
import io
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import traceback
import run as app
from provider import require_parent

sys.path.insert(0,str(app.ROOT/'tools/FinalCadAcceptance'))
from audit_direct_performance import validate_report,MODEL_HASH,IMAGE_HASH

BASELINE=app.ROOT/'capability-evidence/diagnostics/af1080-final-ready/performance-freeze.json'
MODEL=app.STORE/'inputs/performance-original/MiniPC3.step'
BUDGET=dict(runs=2,cycles=20,targetMs=6482,directTimeoutSeconds=1800,openTimeoutSeconds=900)


def locations(run_id):
    assert re.fullmatch(r'af-performance109-[0-9]{3}',run_id)
    return app.STORE/'persistent'/run_id,app.STORE/'runs'/run_id/'build'


def require_baseline(b):
    assert tuple(b[k] for k in ('originalDirectRuns','originalLifecycleCyclesPerRun','targetMs','directTimeoutSeconds','productionOpenRuns','productionOpenTimeoutSeconds'))==(2,20,6482,1800,2,900)
    assert (b['expectedInstances'],b['expectedGeometries'],b['expectedSources'])==(4964,1185,1185)
    assert b['expectedImage']['sha256']==IMAGE_HASH and b['expectedImage']['size']==[788,411]


def require_provider(p,parent):
    assert p['state']=='ORIGINAL_PROVIDER109_ACTUAL_OUTCOMES_VERIFIED_NOT_AF_COMPLETE' and p['parent']==parent
    assert [r['scenario'] for r in p['cases']]==['drawing','workspace']
    for row in p['cases']:
        assert type(row['passed']) is bool and row['assetsAfterClose']==0 and row['requiredTurns']==8
        assert (row['completedTurns']==8 and row['failure'] is None) if row['passed'] else (0<=row['completedTurns']<=8 and bool(row['failure']))
    assert p['allPassed']==all(row['passed'] for row in p['cases'])


def require_scope(lease,run_id,preparation):
    assert lease['state']=='PERFORMANCE109_WINDOWS_GRANTED' and lease['runId']==run_id and lease['rootHeavyAllowed']
    assert lease['desktopAllowed'] and lease['startNoticeDelivered'] and not lease['sdkHeavyAllowed'] and not lease['modelAllowed']
    assert lease['preparation']==preparation


def prepare(run_id,provider_run):
    dest,build=locations(run_id)
    assert re.fullmatch(r'af-provider109-[0-9]{3}',provider_run)
    sys.path.insert(0,str(app.ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage
    storage=require_artifact_storage(app.ROOT,direct_physical=True)
    registry=app.read(app.ROOT/'.local/artifact-retention/runs'/f'{run_id}.json')
    assert registry['state']=='Active' and Path(registry['build'])==build and Path(registry['root'])==app.ROOT
    for path in (dest,build):storage.reference(path,artifacts_only=True)
    assert not dest.exists()
    parent_file=app.DEST/'independent-runtime-reception.json';parent=app.read(parent_file);require_parent(parent)
    p=app.read(app.pin(parent['preparation']));reception=app.read(app.pin(p['reception']))
    for row in parent['configurations']:
        names=app.read(app.DEST/row['configuration']/'discovery.json')['names']
        expected=app.expected_cases(names,app.read(app.pin(p['policy']))['exactTestNames'],p['originalNames'])
        assert app.audit_results(app.pin(row['trx']),expected)==row['passed']
    provider_file=app.STORE/'persistent'/provider_run/'provider-verification.json'
    provider=app.read(provider_file);require_provider(provider,app.ref(parent_file))
    for case in provider['cases']:app.pin(case['result']);app.pin(case['native'])
    require_baseline(app.read(BASELINE));assert app.sha(MODEL)==MODEL_HASH and MODEL.stat().st_size==88258425
    metadata=app.read(app.pin(p['configurations']['Release']['sourceMetadata']))
    main_row=next(r for r in metadata['assemblies'] if r['assembly']=='Cadoryx.wpf')
    assert app.sha(main_row['file'])==main_row['sha256'];candidate=Path(main_row['file']).parent
    for name,h in reception['managed13'].items():assert app.sha(candidate/name)==h
    for name,h in reception['native62'].items():assert app.sha(candidate/'occt'/name)==h
    target=build/'application';shutil.copytree(candidate,target)
    payload=[]
    for path in sorted(target.rglob('*')):
        assert not path.is_symlink()
        if path.is_file():payload.append(dict(name=path.relative_to(target).as_posix(),sha256=app.sha(path)))
    assert (target/'Cadoryx.wpf.exe').is_file()
    dest.mkdir()
    app.write(dest/'preparation.json',dict(state='CURRENT109_PERFORMANCE_PREPARED_NOT_RUN',runId=run_id,parent=app.ref(parent_file),
        parentPreparation=parent['preparation'],provider=app.ref(provider_file),providerAllPassed=provider['allPassed'],baseline=app.ref(BASELINE),
        input=app.ref(MODEL),application=str(target),payload=payload,reception=p['reception'],budget=BUDGET,
        runner=app.ref(Path(__file__)),metricValidator=app.ref(app.ROOT/'tools/FinalCadAcceptance/audit_direct_performance.py'),
        requiresRealWpfWindows=True,desktopInputStarted=False,AFComplete=False))


def validate_one(dest,build,p,route,number):
    folder=dest/route/str(number);start=app.read(folder/'start.json');end=app.read(folder/'exit.json')
    args=(['--m6-benchmark',p['input']['path'],str(folder),'20'] if route=='direct' else ['--m14-open-benchmark',p['input']['path'],str(folder)])
    assert start['args']==args and start['pid']==end['pid'] and end['exitCode']==0 and end['naturalTerminal'] and not end['timedOut']
    for key in ('stdout','stderr'):app.pin(end[key])
    assert (folder/'result.txt').read_text('utf-8-sig').startswith('PASS:')
    report=folder/('user-model-1-report.json' if route=='direct' else 'report.json')
    metrics=validate_report(app.read(report),route)
    native=app.read(folder/'actual-native.json');reception=app.read(app.pin(p['reception']))
    assert native['pid']==start['pid'] and len(native['native'])==62
    assert {row['name'] for row in native['native']}==set(reception['native62'])
    assert not any('windhawk' in name.lower() for name in native['allModulePaths'])
    for row in native['native']:
        assert Path(row['path'])==build/'application/occt'/row['name'] and app.sha(app.pin(row))==reception['native62'][row['name']]
    if route=='direct':assert (folder/'bindings.log').stat().st_size==0
    else:
        from PIL import Image
        png=folder/'full-scene.png';assert app.sha(png)==IMAGE_HASH
        with Image.open(io.BytesIO(png.read_bytes())) as im:
            im.load();assert im.size==(788,411)
        metrics['completePng']=app.ref(png)
    return dict(route=route,number=number,pid=start['pid'],report=app.ref(report),native=app.ref(folder/'actual-native.json'),**metrics)


def stop_owned(proc,folder,reason):
    if proc.poll() is not None:return
    killed=subprocess.run([str(Path(os.environ['SystemRoot'])/'System32/taskkill.exe'),'/PID',str(proc.pid),'/T','/F'],capture_output=True)
    (folder/(reason+'-kill.stdout.log')).write_bytes(killed.stdout)
    (folder/(reason+'-kill.stderr.log')).write_bytes(killed.stderr)
    assert killed.returncode==0 or proc.poll() is not None,'Owned process termination failed;do not assume consumers are idle'
    proc.wait(timeout=30)


def run(run_id,lease_path,lease_sha):
    dest,build=locations(run_id);p=app.read(dest/'preparation.json');lease=app.read(app.pin(dict(path=str(lease_path),sha256=lease_sha)))
    require_scope(lease,run_id,app.ref(dest/'preparation.json'));assert p['budget']==BUDGET
    app.pin(lease['sdkReturn']);require_parent(app.read(app.pin(p['parent'])))
    require_provider(app.read(app.pin(p['provider'])),p['parent']);require_baseline(app.read(app.pin(p['baseline'])))
    parent_p=app.read(app.pin(p['parentPreparation']))
    for row in parent_p['observer']:app.pin(row)
    sys.path.insert(0,str(app.DEST/'observer'));import processes
    assert not processes.heavy_consumers(processes.processes()),'Performance requires actual idle consumers'
    for row in (p['input'],p['runner'],p['metricValidator']):app.pin(row)
    application=Path(p['application']);reception=app.read(app.pin(p['reception']))
    env=os.environ.copy();tmp=dest/'temp';tmp.mkdir()
    env.update(TEMP=str(tmp),TMP=str(tmp),DOTNET_ROOT=str(app.DOTNET.parent),DOTNET_ROOT_X64=str(app.DOTNET.parent))
    assert app.sha(app.DOTNET)==app.DOTNET_SHA
    pwsh=Path('C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/native/powershell/pwsh.exe')
    hardware=subprocess.run([str(pwsh),'-NoProfile','-Command',
        '@{cpu=@(Get-CimInstance Win32_Processor|Select-Object Name,NumberOfCores,NumberOfLogicalProcessors);gpu=@(Get-CimInstance Win32_VideoController|Select-Object Name,DriverVersion);physicalMemoryBytes=(Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory}|ConvertTo-Json -Depth 4'],capture_output=True,env=env)
    (dest/'hardware.stdout.json').write_bytes(hardware.stdout);(dest/'hardware.stderr.log').write_bytes(hardware.stderr)
    assert hardware.returncode==0,'Hardware environment observation failed before benchmark'
    app.write(dest/'environment.json',dict(hardware=app.ref(dest/'hardware.stdout.json'),
        cacheCondition='Fresh application processes; OS file cache, antivirus and background load not controlled',
        runtime=app.ref(app.DOTNET),physicalDisplayLatency='NOT MEASURED'))
    completed=[];failure=None
    try:
        for route in ('direct','open'):
            for number in (1,2):
                assert not processes.heavy_consumers(processes.processes())
                for row in p['payload']:assert app.sha(application/row['name'])==row['sha256']
                for row in (p['input'],p['runner'],p['metricValidator']):app.pin(row)
                folder=dest/route/str(number);folder.mkdir(parents=True)
                args=(['--m6-benchmark',p['input']['path'],str(folder),'20'] if route=='direct' else ['--m14-open-benchmark',p['input']['path'],str(folder)])
                native=None;timed_out=False
                with (folder/'stdout.log').open('xb') as stdout,(folder/'stderr.log').open('xb') as stderr:
                    proc=subprocess.Popen([str(application/'Cadoryx.wpf.exe'),*args],cwd=application,env=env,stdout=stdout,stderr=stderr)
                    app.write(folder/'start.json',dict(pid=proc.pid,parent=os.getpid(),args=args,lease=app.ref(lease_path)))
                    deadline=time.monotonic()+BUDGET[route+'TimeoutSeconds'];print('START',route,number,proc.pid,flush=True)
                    try:
                        while proc.poll() is None:
                            if native is None:
                                try:observed=processes.selected_modules(proc.pid,reception['native62'])
                                except (OSError,ValueError):observed=None
                                if observed and len(observed['native'])==62:native=observed;app.write(folder/'actual-native.json',native)
                            if time.monotonic()>deadline:
                                timed_out=True;break
                            time.sleep(.1 if native is None else .5)
                    finally:
                        if proc.poll() is None:stop_owned(proc,folder,'timeout' if timed_out else 'exception')
                    code=proc.wait()
                app.write(folder/'exit.json',dict(pid=proc.pid,exitCode=code,naturalTerminal=not timed_out,timedOut=timed_out,
                    stdout=app.ref(folder/'stdout.log'),stderr=app.ref(folder/'stderr.log')))
                assert not timed_out,'Original deadline exceeded;owned process terminated;failure preserved'
                completed.append(validate_one(dest,build,p,route,number));print('END',route,number,code,flush=True)
    except BaseException:failure=traceback.format_exc();raise
    finally:app.write(dest/'terminal.json',dict(completed=completed,failure=failure,preparation=app.ref(dest/'preparation.json'),lease=app.ref(lease_path),AFComplete=False))


def audit(run_id):
    dest,build=locations(run_id);p=app.read(dest/'preparation.json');t=app.read(dest/'terminal.json')
    assert t['failure'] is None and t['preparation']==app.ref(dest/'preparation.json')
    require_parent(app.read(app.pin(p['parent'])));require_provider(app.read(app.pin(p['provider'])),p['parent'])
    require_baseline(app.read(app.pin(p['baseline'])))
    for row in (p['input'],p['runner'],p['metricValidator']):app.pin(row)
    for row in p['payload']:assert app.sha(Path(p['application'])/row['name'])==row['sha256']
    rows=[validate_one(dest,build,p,route,n) for route in ('direct','open') for n in (1,2)]
    assert rows==t['completed'] and len({r['pid'] for r in rows})==4
    app.write(dest/'performance-verification.json',dict(state='CURRENT109_ORIGINAL_PERFORMANCE_OUTCOMES_VERIFIED_NOT_AF_COMPLETE',
        correctnessPassed=True,directTarget6482Ms=all(r['targetMet'] for r in rows if r['route']=='direct'),runs=rows,
        parent=p['parent'],provider=p['provider'],providerAllPassed=p['providerAllPassed'],budget=BUDGET,
        environment=app.ref(dest/'environment.json'),originalExpectedPngBytesRecovered=False,
        desktopInputStarted=False,physicalDisplayLatency='NOT MEASURED',AFComplete=False))


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['prepare','run','audit']);parser.add_argument('--run-id',required=True)
    parser.add_argument('--parent-run-id',default='af-context-full109-001');parser.add_argument('--provider-run-id')
    parser.add_argument('--lease',type=Path);parser.add_argument('--lease-sha');args=parser.parse_args();app.configure(args.parent_run_id)
    if args.mode=='prepare':prepare(args.run_id,args.provider_run_id)
    elif args.mode=='run':run(args.run_id,args.lease,args.lease_sha)
    else:audit(args.run_id)
