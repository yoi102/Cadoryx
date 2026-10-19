"""Qualify the four extra WPF diagnostic callers without rerunning unchanged native tests."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess

ROOT=Path(__file__).resolve().parents[2]
DEST=Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
BASE=DEST/'validation2'
OUT=DEST/'wpf-completion1'
BUILD=Path('G:/proCache/Cadoryx/runs/af-native-primitives98-001/build/wpf-completion1')
DOTNET=Path('G:/proCache/Cadoryx/persistent/toolchains/dotnet10-401/runtime/dotnet.exe')
PWSH=Path('C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/native/powershell/pwsh.exe')
CHANGES=['Cadoryx.wpf/Diagnostics/'+n for n in (
    'PlanarFaceEditingSmokeRunner.cs','MirrorStyleSmokeRunner.cs','RepetitionPresentationSmokeRunner.cs')]


def sha(p):
    return hashlib.sha256(Path(p).read_bytes()).hexdigest().upper()


def save(p,value):
    p.write_text(json.dumps(value,indent=2)+'\n')


def main():
    terminal=json.loads((BASE/'terminal.json').read_text())
    assert terminal['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    OUT.mkdir();BUILD.mkdir()
    source=OUT/'source';source.mkdir()
    commands=[]
    try:
        inputs=json.loads((BASE/'compiled-inputs.json').read_text())
        refs=[]
        for row in inputs['inputs']:
            before=BASE/'source'/row['path']
            assert sha(before)==row['sha256']
            target=source/row['path'];target.parent.mkdir(parents=True,exist_ok=True)
            if row['path'] in CHANGES:
                shutil.copyfile(ROOT/row['path'],target)
            else:
                shutil.copyfile(before,target)
            refs.append({'path':row['path'],'sha256':sha(target),'baseSha256':row['sha256']})
        assert {r['path'] for r in refs if r['sha256']!=r['baseSha256']}==set(CHANGES)
        save(OUT/'source-inputs.json',{'inputs':refs,'changedOnly':CHANGES,
            'nativeTestSourceAndKernelUnchanged':True,'reusedNativeQualification':str(BASE/'terminal.json'),
            'reusedTerminalSha256':sha(BASE/'terminal.json')})
        shutil.copyfile(BASE/'RawProgram.cs',OUT/'RawProgram.cs')
        env=os.environ.copy();(BUILD/'temp').mkdir()
        env.update(TEMP=str(BUILD/'temp'),TMP=str(BUILD/'temp'),DOTNET_ROOT=str(DOTNET.parent),
                   DOTNET_CLI_UI_LANGUAGE='en-US',DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1',
                   MSBUILDDISABLENODEREUSE='1',NUGET_PACKAGES=str(DEST/'nuget'))

        def run(name,args,executable=DOTNET):
            print('START '+name,flush=True)
            with (OUT/(name+'.stdout.log')).open('xb') as o,(OUT/(name+'.stderr.log')).open('xb') as e:
                code=subprocess.run([str(executable),*args],cwd=source,env=env,stdout=o,stderr=e).returncode
            row={'name':name,'args':args,'exitCode':code,'stdoutSha256':sha(OUT/(name+'.stdout.log')),
                 'stderrSha256':sha(OUT/(name+'.stderr.log'))}
            commands.append(row);save(OUT/(name+'-exit.json'),row)
            print('END '+name+' '+str(code),flush=True)
            assert code==0,name+' failed naturally'
            if name.startswith('build'):
                text=(OUT/(name+'.stdout.log')).read_text(encoding='utf-8-sig')
                assert '0 Warning(s)' in text and '0 Error(s)' in text

        common=['--artifacts-path',str(BUILD),'--disable-build-servers',
                '-p:RawProgramSource='+str(OUT/'RawProgram.cs')]
        project='Cadoryx.wpf/Cadoryx.wpf.csproj'
        run('restore',['restore',project,'--locked-mode','--configfile',str(source/'NuGet.Config'),*common])
        for cfg in ('Release','Debug'):
            run('build-'+cfg,['build',project,'-c',cfg,'--no-restore','-m:1',
                              '-p:UseSharedCompilation=false','-p:TreatWarningsAsErrors=true',*common])
            primary=json.loads((BASE/('primary-assemblies-'+cfg+'.json')).read_text())
            actual=list((BUILD/'bin/Cadoryx.wpf').glob(cfg.lower()+'*/Cadoryx.wpf.dll'))
            assert len(actual)==1
            original=[n for n in primary if Path(n).name=='Cadoryx.wpf.dll']
            assert len(original)==1
            files=[str(actual[0]) if n==original[0] else n for n in primary]
            manifest=OUT/('primary-assemblies-'+cfg+'.json');save(manifest,files)
            run('metadata-'+cfg,['-NoProfile','-File',str(ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1'),
                                '-Manifest',str(manifest),'-Output',str(OUT/('all55-'+cfg+'.json'))],PWSH)
        save(OUT/'terminal.json',{'state':'PASSED_WPF_SOURCE_COMPLETION_AND_ALL55_METADATA',
            'commands':commands,'changes':CHANGES,'productionCalls':18,'productionFiles':15,
            'nativeTestsReusedOnlyForUnchangedKernelAndTestSource':str(BASE/'terminal.json'),
            'WPFSmokeRuntime':'NOT RUN','desktop':'NOT RUN','fullRegression':'NOT RUN'})
    except BaseException as error:
        save(OUT/'terminal.json',{'state':'FAILED_PRESERVED','error':repr(error),'commands':commands})
        raise


if __name__=='__main__':
    main()
