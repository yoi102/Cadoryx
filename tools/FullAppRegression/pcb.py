"""Replay the byte-identical PCB probe against a fully accepted current app.

Source-only until prepare/run are explicitly invoked in a separate headless
scope. Does not access legacy artifacts or operate a desktop window.
"""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import traceback
import run as app
from provider import require_parent

INPUT_SHA='965ACC5EF9A62F02E392FB6C053E1351725EA0E06384A627B50FCB5608CFB381'
ORIGINAL_PREP=app.ROOT/'.local/evidence/af-pcb4-headless97-001/preparation.json'
ORIGINAL_PREP_SHA='FDF638D9D31FFBBC5AE441837B34091E3E68AE1C2887B47D3AEEB5639B5AC1D2'
SOURCE_HASHES={'Program.cs':'6FD39E04296E6F5FEB9C36BD1C903DC4C85D3492306C4B9DB86548ABA086D320',
 'Directory.Build.props':'1F2F5889B3730AF1C1C6108471B41DF714FAB6C4DC3E356BAAC5484BB3BAE3B1',
 'PcbRoundTripProbe.csproj':'95A9257EE57F07A84CB57ED9C7C2357FE11132BF7CEC5FCBE2F7330E86B93E56'}


def locations(run_id):
    assert re.fullmatch(r'af-pcb109-[0-9]{3}',run_id)
    return app.STORE/'persistent'/run_id,app.STORE/'runs'/run_id/'build',app.STORE/'inputs'/run_id/'source'


def validate_counts(result,census,imported,reopened):
    assert result['state']=='ORIGINAL4_HEADLESS_APP_IMPORT_NATIVE_SAVE_REOPEN_VERIFIED'
    assert result['inputSha256']==INPUT_SHA and result['allSceneValuesPreserved'] is True
    assert (result['definitions'],result['bodies'],result['visibleInstances'],result['assetsAfterClose'])==(144,30,95,0)
    assert not any(result[k] for k in ('desktopAccepted','fullFidelity','AFComplete'))
    assert tuple(census[k] for k in ('definitions','components','partDefinitions','assemblyDefinitions','expandedLeafInstances'))==(143,142,30,113,95)
    assert len(census['parts'])==30 and len(census['leaves'])==95
    assert [imported[k] for k in ('definitions','bodies','visible')]==[144,30,95]
    assert [reopened[k] for k in ('definitions','bodies','visible')]==[144,30,95]
    assert imported['values']==reopened['values'] and len(imported['values'])==95


def prepare(run_id):
    dest,build,source=locations(run_id)
    sys_path=app.ROOT/'tools/ArtifactRetention'
    import sys
    sys.path.insert(0,str(sys_path))
    from artifact_storage import require_artifact_storage
    storage=require_artifact_storage(app.ROOT,direct_physical=True)
    registry=app.read(app.ROOT/'.local/artifact-retention/runs'/f'{run_id}.json')
    assert registry['state']=='Active' and Path(registry['build'])==build and Path(registry['root'])==app.ROOT
    for path in (dest,build,source):storage.reference(path,artifacts_only=True)
    assert not dest.exists() and not source.exists()
    parent_file=app.DEST/'independent-runtime-reception.json';parent=app.read(parent_file);require_parent(parent)
    p=app.read(app.pin(parent['preparation']));reception=app.read(app.pin(p['reception']))
    for cfg in parent['configurations']:
        discovery=app.read(app.DEST/cfg['configuration']/'discovery.json')
        expected=app.expected_cases(discovery['names'],app.read(app.pin(p['policy']))['exactTestNames'],p['originalNames'])
        assert app.audit_results(app.pin(cfg['trx']),expected)==cfg['passed']
    original=app.read(app.pin(dict(path=str(ORIGINAL_PREP),sha256=ORIGINAL_PREP_SHA)))
    assert original['input']['sha256']==INPUT_SHA;app.pin(original['input'])
    assert {Path(r['path']).name:r['sha256'] for r in original['sourceFiles']}==SOURCE_HASHES
    for row in original['sourceFiles']:app.pin(row)
    metadata=app.read(app.pin(p['configurations']['Release']['sourceMetadata']))
    payload=Path(next(r['file'] for r in metadata['assemblies'] if r['assembly']=='Cadoryx.Cli')).parent
    main=Path(next(r['file'] for r in metadata['assemblies'] if r['assembly']=='Cadoryx.wpf')).parent
    shared=[f for f in payload.glob('Cadoryx*.dll') if (main/f.name).is_file()]
    assert len(shared)>=9 and all(app.sha(f)==app.sha(main/f.name) for f in shared)
    for name,h in reception['managed13'].items():assert app.sha(payload/name)==h
    for name,h in reception['native62'].items():assert app.sha(payload/'occt'/name)==h
    dest.mkdir();source.mkdir(parents=True)
    for row in original['sourceFiles']:shutil.copyfile(app.pin(row),source/Path(row['path']).name)
    nuget=app.DEST/'source/NuGet.Config';shutil.copyfile(nuget,source/'NuGet.Config')
    pins=dest/'sdk-pins.json';app.write(pins,dict(sdk=dict(managed=reception['managed13'],native=reception['native62'])))
    app.write(dest/'preparation.json',dict(state='EXACT_ORIGINAL4_PROBE_WITH_CURRENT_ACCEPTED_APP_NOT_RUN',runId=run_id,
        parent=app.ref(parent_file),parentPreparation=parent['preparation'],input=original['input'],originalPreparation=app.ref(ORIGINAL_PREP),
        source=str(source),sourceFiles=[app.ref(f) for f in source.iterdir()],payload=str(payload),
        payloadFiles=[app.ref(f) for f in payload.rglob('*') if f.is_file()],reception=p['reception'],sdkPins=app.ref(pins),
        runner=app.ref(Path(__file__)),originalAssertionsChanged=False,desktopAccepted=False,AFComplete=False))


def run(run_id,lease_path,lease_sha):
    dest,build,source=locations(run_id);p=app.read(dest/'preparation.json')
    lease=app.read(app.pin(dict(path=str(lease_path),sha256=lease_sha)))
    assert lease['state']=='PCB109_HEADLESS_GRANTED' and lease['runId']==run_id and lease['rootHeavyAllowed'] and lease['compileAllowed']
    assert not any(lease[k] for k in ('sdkHeavyAllowed','modelAllowed','desktopAllowed'))
    assert lease['preparation']==app.ref(dest/'preparation.json')
    app.pin(lease['sdkReturn']);require_parent(app.read(app.pin(p['parent'])))
    parent_p=app.read(app.pin(p['parentPreparation']))
    import sys
    for row in parent_p['observer']:app.pin(row)
    sys.path.insert(0,str(app.DEST/'observer'));import processes
    assert not processes.heavy_consumers(processes.processes())
    for row in p['sourceFiles']+p['payloadFiles']+[p['input'],p['runner'],p['sdkPins']]:app.pin(row)
    assert app.sha(app.DOTNET)==app.DOTNET_SHA
    env=os.environ.copy();tmp=dest/'temp';tmp.mkdir()
    env.update(TEMP=str(tmp),TMP=str(tmp),DOTNET_ROOT=str(app.DOTNET.parent),DOTNET_CLI_UI_LANGUAGE='en-US',DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1',MSBUILDDISABLENODEREUSE='1')
    commands=[];failure=None;completed=False
    try:
        for name,args in (
            ('build',['build','PcbRoundTripProbe.csproj','-c','Release','--disable-build-servers','-p:UseSharedCompilation=false','-m:1','--artifacts-path',str(build),'-p:CandidatePayload='+p['payload'],'--configfile',str(source/'NuGet.Config')]),
            ('roundtrip',[str(build/'bin/PcbRoundTripProbe/release_win-x64/PcbRoundTripProbe.dll'),p['input']['path'],str(dest/'result'),p['sdkPins']['path']])):
            out=dest/(name+'.stdout.log');err=dest/(name+'.stderr.log')
            with out.open('xb') as stdout,err.open('xb') as stderr:
                proc=subprocess.Popen([str(app.DOTNET),*args],cwd=source,env=env,stdout=stdout,stderr=stderr)
                app.write(dest/(name+'-start.json'),dict(pid=proc.pid,args=args));code=proc.wait()
            row=dict(name=name,exitCode=code,stdout=app.ref(out),stderr=app.ref(err));commands.append(row)
            app.write(dest/(name+'-exit.json'),row);assert code==0,name+' failed naturally; retain evidence'
            if name=='build':
                text=out.read_text('utf-8-sig');assert '0 Warning(s)' in text and '0 Error(s)' in text
        completed=True
    except BaseException:failure=traceback.format_exc();raise
    finally:app.write(dest/'terminal.json',dict(completed=completed,commands=commands,failure=failure,preparation=app.ref(dest/'preparation.json'),lease=app.ref(lease_path),AFComplete=False))


def audit(run_id):
    dest,build,_=locations(run_id);p=app.read(dest/'preparation.json');t=app.read(dest/'terminal.json')
    assert t['completed'] and t['failure'] is None and t['preparation']==app.ref(dest/'preparation.json')
    assert [(r['name'],r['exitCode']) for r in t['commands']]==[('build',0),('roundtrip',0)]
    for row in t['commands']:app.pin(row['stdout']);app.pin(row['stderr'])
    for row in p['sourceFiles']+p['payloadFiles']+[p['input'],p['runner']]:app.pin(row)
    require_parent(app.read(app.pin(p['parent'])));reception=app.read(app.pin(p['reception']))
    output=dest/'result';result=app.read(output/'result.json');census=app.read(output/'native-source-census.json')
    validate_counts(result,census,app.read(output/'imported-scene.json'),app.read(output/'reopened-scene.json'))
    modules=app.read(output/'actual-native.json');start=app.read(dest/'roundtrip-start.json')
    assert modules['pid']==start['pid'] and modules['count']==len(modules['modules'])==62
    assert {r['name'] for r in modules['modules']}==set(reception['native62'])
    for row in modules['modules']:
        assert Path(row['path'])==build/'bin/PcbRoundTripProbe/release_win-x64/occt'/row['name']
        assert app.sha(app.pin(row))==reception['native62'][row['name']]
    archive=output/'arduino4.cadoryx';assert archive.stat().st_size>0
    app.write(dest/'independent-pcb-reception.json',dict(state='CURRENT109_ORIGINAL4_IMPORT_SAVE_REOPEN_VERIFIED_NOT_WINDOW',
        parent=p['parent'],terminal=app.ref(dest/'terminal.json'),originalAssertionsChanged=False,
        outputs=[app.ref(f) for f in output.iterdir() if f.is_file()],sourceDefinitions=143,parts=30,expandedInstances=95,
        appDefinitions=144,assetsAfterClose=0,desktopAccepted=False,fullFidelity=False,AFComplete=False))


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['prepare','run','audit']);parser.add_argument('--run-id',required=True)
    parser.add_argument('--parent-run-id',default='af-context-full109-001');parser.add_argument('--lease',type=Path);parser.add_argument('--lease-sha');args=parser.parse_args()
    app.configure(args.parent_run_id)
    if args.mode=='prepare':prepare(args.run_id)
    elif args.mode=='run':run(args.run_id,args.lease,args.lease_sha)
    else:audit(args.run_id)
