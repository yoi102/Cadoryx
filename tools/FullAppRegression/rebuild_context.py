"""Rebuild the one-message fix, preserving original tests and the failed run.

All source and evidence are retained outside disposable build. The existing full
suite runner executes both configurations unchanged after a small early check.
"""
from collections import Counter
from datetime import datetime,timezone
import os
from pathlib import Path
import shutil
import subprocess
import sys
import traceback
import xml.etree.ElementTree as ET
import run as app

RUN='af-context-full109-001'
BASE=app.STORE/'persistent/af-fullapp109-001'
PWSH=Path('C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/native/powershell/pwsh.exe')
CHANGED='Cadoryx.Agent/AgentRequestContextBuilder.cs'
CLASSES=('AgentContextTests','AgentSuccessfulActionReceiptTests','AgentNativeSelectionRetentionTests',
         'AgentLatestToolFeedbackRetentionTests','AgentAuthorContractRetentionTests','DrawingContractRequestGuideTests')


def source_delta(rows):
    changed=[]
    for row in rows:
        old=BASE/'source'/row['path'];assert app.sha(old)==row['sha256']
        current=app.ROOT/row['path']
        if current.is_file() and not row['path'].startswith('docs/') and app.sha(current)!=row['sha256']:
            changed.append(row['path'])
    assert changed==[CHANGED],changed
    before=(BASE/'source'/CHANGED).read_text('utf-8-sig')
    after=(app.ROOT/CHANGED).read_text('utf-8-sig')
    old='Context omitted the latest complete drawing author contract for this user turn;'
    new='Context omitted the latest complete tool feedback (the latest complete drawing author contract) for this user turn;'
    assert before.count(old)==1 and before.replace(old,new)==after
    return changed


def main():
    app.configure(RUN)
    dest=app.DEST;build=app.BUILD;scope_file=app.ROOT/'.local/sdk-coordination'/f'{RUN}-resource.json'
    scope=app.read(scope_file)
    assert scope['state']=='CONTEXT109_REBUILD_AND_FULL_GRANTED' and scope['rootHeavyAllowed']
    assert scope['compileAllowed'] and not any(scope[k] for k in ('sdkHeavyAllowed','modelAllowed','desktopAllowed'))
    assert scope['runId']==RUN and not dest.exists()
    app.pin(scope['sdkReturn']);app.pin(scope['previousReturn'])
    assert app.ref(Path(__file__))==scope['runner']
    old=app.read(BASE/'preparation2.json');failed=app.read(app.pin(scope['failure']))
    assert failed['passed']==7572 and failed['failed']==1 and failed['debug']=='NOT RUN'
    changed=source_delta(old['sourceFiles'])
    sys.path.insert(0,str(app.ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage
    storage=require_artifact_storage(app.ROOT,direct_physical=True)
    reg=app.read(app.ROOT/'.local/artifact-retention/runs'/f'{RUN}.json')
    assert reg['state']=='Active' and reg['pinned'] and Path(reg['build'])==build
    for path in (dest,build):storage.reference(path,artifacts_only=True)
    for row in old['observer']:app.pin(row)
    sys.path.insert(0,str(BASE/'observer'));import processes
    assert not processes.heavy_consumers(processes.processes())
    assert app.sha(app.DOTNET)==app.DOTNET_SHA
    reception=app.read(app.pin(old['reception']))
    for row in reception['packages']:assert app.sha(app.OLD/'feed'/Path(row['path']).name)==row['sha256']
    dest.mkdir();source=dest/'source';source.mkdir()
    commands=[];complete=False;failure=None
    try:
        for row in old['sourceFiles']:
            original=app.ROOT/CHANGED if row['path']==CHANGED else BASE/'source'/row['path']
            target=source/row['path'];target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(original,target)
        source_rows=[dict(path=r['path'],sha256=app.sha(source/r['path'])) for r in old['sourceFiles']]
        app.write(dest/'compiled-inputs.json',dict(inputs=source_rows,changedProductInputs=changed,originalTestSourcesUnchanged=True))
        old_inputs=app.read(app.pin(old['sourceInputs']));projects=old_inputs['projects'];assert len(projects)==55
        assert [e.get('Path') for e in ET.parse(source/'NativePrimitiveProjects.slnx').getroot()]==projects
        raw=app.OLD/'validation1/RawProgram.cs';assert raw.is_file()
        shutil.copyfile(raw,dest/'RawProgram.cs')
        env=os.environ.copy();tmp=dest/'temp-build';tmp.mkdir()
        env.update(TEMP=str(tmp),TMP=str(tmp),DOTNET_ROOT=str(app.DOTNET.parent),DOTNET_CLI_UI_LANGUAGE='en-US',
                   DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1',MSBUILDDISABLENODEREUSE='1')
        def command(name,exe,args,cwd=source):
            app.pin(scope['runner']);app.pin(scope['sdkReturn']);app.pin(scope['previousReturn'])
            assert app.ref(scope_file)==scope_ref
            out=dest/(name+'.stdout.log');err=dest/(name+'.stderr.log')
            print('START',name,flush=True)
            with out.open('xb') as stdout,err.open('xb') as stderr:
                proc=subprocess.Popen([str(exe),*map(str,args)],cwd=cwd,env=env,stdout=stdout,stderr=stderr)
                app.write(dest/(name+'-start.json'),dict(pid=proc.pid,args=list(map(str,args)),exe=str(exe)))
                code=proc.wait()
            row=dict(name=name,exitCode=code,stdout=app.ref(out),stderr=app.ref(err))
            commands.append(row);app.write(dest/(name+'-exit.json'),row);print('END',name,code,flush=True)
            assert code==0,name+' naturally failed; preserve logs'
            if name.startswith('build'):
                text=out.read_text('utf-8-sig');assert '0 Warning(s)' in text and '0 Error(s)' in text
        scope_ref=app.ref(scope_file)
        common=['--artifacts-path',str(build),'--disable-build-servers','-p:RawProgramSource='+str(dest/'RawProgram.cs')]
        command('restore',app.DOTNET,['restore','NativePrimitiveProjects.slnx','--locked-mode','--configfile',str(source/'NuGet.Config'),*common])
        locks=app.read(app.pin(old['locks']))
        for row in locks:assert app.sha(source/row['path'])==row['sha256']
        app.write(dest/'restored-locks.json',locks)
        configs={};smoke=[]
        failed_trx=ET.parse(app.pin(failed['trx']))
        original_smoke=[r.get('testName') for r in failed_trx.findall('.//{*}UnitTestResult') if any(r.get('testName').startswith('Cadoryx.Tests.'+c+'.') for c in CLASSES)]
        assert failed['failedTest'] in original_smoke
        for cfg in ('Release','Debug'):
            command('build-main-'+cfg,app.DOTNET,['build','Cadoryx.slnx','-c',cfg,'--no-restore','-m:1','-p:UseSharedCompilation=false','-p:TreatWarningsAsErrors=true',*common])
            output=build/'bin/Cadoryx.Tests'/cfg.lower()
            command('build55-'+cfg,app.DOTNET,['build','NativePrimitiveProjects.slnx','-c',cfg,'--no-restore','-m:1','-p:UseSharedCompilation=false','-p:TreatWarningsAsErrors=true','-p:FrozenCadoryx='+str(output),*common])
            old_meta=app.read(app.pin(old['configurations'][cfg]['sourceMetadata']))
            original_build=Path(old_meta['assemblies'][0]['file'])
            original_build=next(p for p in original_build.parents if p.name=='build')/'validation1'
            paths=[str(build/Path(r['file']).relative_to(original_build)) for r in old_meta['assemblies']]
            manifest=dest/(cfg+'-assemblies.json');app.write(manifest,paths)
            metadata=dest/('metadata-'+cfg+'.json')
            command('metadata-'+cfg,PWSH,['-NoProfile','-File',app.ROOT/'tools/NativeConstructionRetirement/audit-compiled.ps1','-Manifest',manifest,'-Output',metadata,'-IncludeConstructionFactories'])
            for name,h in reception['managed13'].items():assert app.sha(output/name)==h
            for name,h in reception['native62'].items():assert app.sha(output/'occt'/name)==h
            smoke_dir=dest/(cfg+'-smoke')
            command('contract-smoke-'+cfg,app.DOTNET,['vstest',str(output/'Cadoryx.Tests.dll'),'/TestCaseFilter:'+'|'.join('FullyQualifiedName~Cadoryx.Tests.'+c+'.' for c in CLASSES),'/Logger:trx;LogFileName=smoke.trx','/ResultsDirectory:'+str(smoke_dir)])
            assert app.audit_results(smoke_dir/'smoke.trx',Counter(original_smoke))==len(original_smoke)
            smoke.append(dict(configuration=cfg,trx=app.ref(smoke_dir/'smoke.trx'),originalNames=original_smoke))
            files=[dict(name=p.relative_to(output).as_posix(),sha256=app.sha(p)) for p in sorted(output.rglob('*')) if p.is_file()]
            configs[cfg]=dict(directory=str(output),files=files,sourceMetadata=app.ref(metadata))
        rebuilt=dest/'rebuild-terminal.json'
        app.write(rebuilt,dict(state='BOTH55_REBUILT_WITH_ORIGINAL_CONTRACT_SMOKE_NOT_FULL_AF',commands=commands,smoke=smoke,changedProductInputs=changed,originalTestSourcesUnchanged=True,AFComplete=False))
        (dest/'observer').mkdir()
        for row in old['observer']:shutil.copyfile(app.pin(row),dest/'observer'/Path(row['path']).name)
        frozen=dest/'driver-final1.py';shutil.copyfile(Path(app.__file__),frozen)
        p=dict(old,runId=RUN,sourceFiles=source_rows,sourceInputs=app.ref(dest/'compiled-inputs.json'),locks=app.ref(dest/'restored-locks.json'),configurations=configs,
               observer=[app.ref(dest/'observer'/Path(r['path']).name) for r in old['observer']],driver=app.ref(Path(app.__file__)),frozenDriver=app.ref(frozen),rebuilt109=app.ref(rebuilt))
        prep=dest/'preparation2.json';app.write(prep,p)
        runtime_lease=dest/'runtime-scope.json'
        app.write(runtime_lease,dict(state='AF_FULLAPP109_HEADLESS_GRANTED',runId=RUN,rootHeavyAllowed=True,sdkHeavyAllowed=False,desktopAllowed=False,modelAllowed=False,sdkReturn=scope['sdkReturn'],preparation=app.ref(prep),parentScope=scope_ref))
        complete=True
    except BaseException:
        failure=traceback.format_exc();raise
    finally:
        app.write(dest/'build-execution-terminal.json',dict(complete=complete,failure=failure,commands=commands,scope=app.ref(scope_file),AFComplete=False))
    app.run(runtime_lease,app.sha(runtime_lease),prep)


if __name__=='__main__':main()
