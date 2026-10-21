"""Finalize an exact Debug recovery; preserve the interrupted original driver."""
from datetime import datetime,timezone
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import qualify_app as app


def idle():
    deadline=time.monotonic()+120
    while True:
        rows=app.shared.processes.processes();heavy=app.shared.processes.heavy_consumers(rows)
        if not heavy:return {'probeComplete':True,'processes':rows,'heavy':[]}
        assert time.monotonic()<deadline,'Heavy consumers have not drained'
        time.sleep(.25)


def main():
    dest=app.DEST/'delivery-recovery1';assert not dest.exists();idle();dest.mkdir()
    config=app.ref(app.DEST/'config.json');scope=app.ref(app.DEST/'resource-scope.json')
    recovered=app.read(app.DEST/'validation1/debug-recovery1/terminal.json')
    assert recovered['state']=='PASSED_EXACT_DEBUG_RECOVERY'
    assert app.read(app.DEST/'validation1/terminal.json')['interruptedDebugRecovery']==app.ref(app.DEST/'validation1/debug-recovery1/terminal.json')
    tools=[Path(__file__),Path(app.__file__),app.ROOT/'tools/NativePrimitiveMigration/run.py',
           app.ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1',
           app.ROOT/'tools/ArtifactRetention/Manage-ArtifactRuns.ps1',Path(__file__).with_name('runtime_contract.py')]
    frozen=[]
    for tool in tools:
        copy=dest/tool.name;shutil.copyfile(tool,copy);frozen.append({'origin':app.ref(tool),'copy':app.ref(copy)})
    app.write(dest/'entry.json',{'scope':scope,'pid':os.getpid(),'tools':frozen,'startedUtc':datetime.now(timezone.utc).isoformat(),
        'originalDriver':app.ref(app.DEST/'delivery1/entry.json'),
        'interruptedDebugRecovery':app.ref(app.DEST/'validation1/debug-recovery1/terminal.json')})
    env=os.environ.copy();env.update(CADORYX_PRIMITIVE_REQUAL_CONFIG=config['path'],CADORYX_PRIMITIVE_REQUAL_CONFIG_SHA=config['sha256'])
    steps=[];failure=None
    def run(name,exe,args,expected=0):
        idle();app.pin(config);app.pin(scope)
        for row in frozen:app.pin(row['origin']);app.pin(row['copy'])
        print('START',name,flush=True)
        out=dest/(name+'.stdout.log');err=dest/(name+'.stderr.log')
        with out.open('xb') as stdout,err.open('xb') as stderr:
            process=subprocess.Popen([str(exe),*map(str,args)],cwd=app.ROOT,env=env,stdout=stdout,stderr=stderr)
            app.write(dest/(name+'-entry.json'),{'pid':process.pid,'args':list(map(str,args))})
            code=process.wait()
        row={'name':name,'exitCode':code,'stdout':app.ref(out),'stderr':app.ref(err),'naturalTerminal':True}
        steps.append(row);app.write(dest/(name+'-exit.json'),row);print('END',name,code,flush=True)
        if expected is not None:assert code==expected,'Failed delivery stage: '+name
        return row
    try:
        run('finalize',sys.executable,['-B','-X','utf8',Path(app.__file__),'finalize'])
        run('retention-complete',app.shared.PWSH,['-NoProfile','-File',app.ROOT/'tools/ArtifactRetention/Manage-ArtifactRuns.ps1',
            '-Mode','Complete','-RunId',app.RUN,'-Outcome','Passed','-QualificationReceipt',
            app.ROOT/'.local/evidence'/app.RUN/'qualification.json','-DirectPhysical'])
        planned=run('cleanup-plan',app.shared.PWSH,['-NoProfile','-File',app.ROOT/'tools/ArtifactRetention/Manage-ArtifactRuns.ps1',
            '-Mode','Plan','-DirectPhysical'],expected=None)
        assert planned['exitCode']!=0 and 'User manual cleanup is active' in app.pin(planned['stderr']).read_text('utf-8-sig')
        app.write(dest/'cleanup.json',{'plan':'BLOCKED_BEFORE_SCAN_MANUAL_LOCK','verify':'NOT RUN','apply':'NOT RUN','deleted':0,'command':planned})
    except BaseException as error:failure=repr(error);raise
    finally:
        try:fresh=idle()
        except BaseException as error:
            rows=app.shared.processes.processes();fresh={'probeComplete':True,'processes':rows,'heavy':app.shared.processes.heavy_consumers(rows)};failure=failure or repr(error)
        app.write(dest/'terminal.json',{'state':'FAILED_PRESERVED' if failure else 'AUDITED_PASS','scope':scope,
            'naturalTerminal':True,'steps':steps,'failure':failure,'fresh0':fresh})


if __name__=='__main__':main()
