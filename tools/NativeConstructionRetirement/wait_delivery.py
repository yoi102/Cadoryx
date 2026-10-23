"""Wait for global idle, then enter the unstarted app109 scope exactly once."""
from datetime import datetime,timezone
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import qualify_app as app


def unstarted(dest):
    assert not (dest/'resource-scope.json').exists(),'Preserve existing app scope'
    assert not (dest/'runner-inputs').exists(),'Preserve partial preparation'
    assert not (dest/'delivery1').exists(),'Preserve existing delivery'


def main():
    dest=app.DEST;unstarted(dest);out=dest/'admission1';assert not out.exists();out.mkdir()
    tools=[Path(__file__),Path(app.__file__),Path(__file__).with_name('run_delivery.py'),
        Path(__file__).with_name('runtime_contract.py'),Path(__file__).with_name('run.py'),app.ROOT/'tools/ArtifactRetention/Manage-ArtifactRuns.ps1',
        Path(__file__).with_name('audit-compiled.ps1'),app.ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs']
    frozen=[]
    for source in tools:
        copy=out/source.name;shutil.copyfile(source,copy);frozen.append({'origin':app.ref(source),'copy':app.ref(copy)})
    app.write(out/'entry.json',{'pid':os.getpid(),'startedUtc':datetime.now(timezone.utc).isoformat(),
        'state':'WAITING_FOR_FRESH_APP_ADMISSION_NOT_BUILDING','tools':frozen,
        'authorization':'Existing user takeover and decomposition goal; keep other live jobs running and wait',
        'priorAdmission':'prepare refused before scope/runner creation because external cmake/ninja/cl were live'})
    commands=[];failure=None
    def check():
        for row in frozen:app.pin(row['origin']);app.pin(row['copy'])
    try:
        last=None
        with (out/'observations.jsonl').open('x',encoding='utf-8') as observations:
            while True:
                rows=app.shared.processes.processes();heavy=app.shared.processes.heavy_consumers(rows)
                signature=tuple((r['pid'],r['name']) for r in heavy)
                if signature!=last:
                    import json
                    observations.write(json.dumps({'utc':datetime.now(timezone.utc).isoformat(),'probeComplete':True,'heavy':heavy})+'\n');observations.flush();last=signature
                if not heavy:break
                time.sleep(2)
        check();unstarted(dest)
        for name,argv in [('prepare',[sys.executable,'-B','-X','utf8',str(Path(app.__file__)),'prepare']),
                          ('register',[str(app.shared.PWSH),'-NoProfile','-File',str(app.ROOT/'tools/ArtifactRetention/Manage-ArtifactRuns.ps1'),
                            '-Mode','Start','-RunId',app.RUN,'-Family','native-construction','-Pinned','-DirectPhysical']),
                          ('delivery',[sys.executable,'-B','-X','utf8',str(Path(__file__).with_name('run_delivery.py'))])]:
            check();print('START',name,flush=True)
            stdout=out/(name+'.stdout.log');stderr=out/(name+'.stderr.log')
            with stdout.open('xb') as output,stderr.open('xb') as error:
                p=subprocess.Popen(argv,cwd=app.ROOT,stdout=output,stderr=error)
                app.write(out/(name+'-entry.json'),{'pid':p.pid,'arguments':argv});code=p.wait()
            row={'name':name,'exitCode':code,'naturalTerminal':True,'stdout':app.ref(stdout),'stderr':app.ref(stderr)}
            commands.append(row);app.write(out/(name+'-exit.json'),row);print('END',name,code,flush=True)
            assert code==0,'App admission/delivery failed; preserve all entered phases'
    except BaseException as error:failure=repr(error);raise
    finally:
        rows=app.shared.processes.processes();heavy=app.shared.processes.heavy_consumers(rows)
        app.write(out/'terminal.json',{'state':'FAILED_PRESERVED' if failure else 'APP_ADMISSION_AND_DELIVERY_PASS',
            'commands':commands,'failure':failure,'fresh0':{'probeComplete':True,'processes':rows,'heavy':heavy}})


if __name__=='__main__':main()
