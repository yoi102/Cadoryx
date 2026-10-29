"""Wait for real heavy consumers to finish, then resume the prepared full run.

Never repeats compilation or an already started test run. Every observation and
the eventual natural exits are retained in a fresh persistent attempt directory.
"""
from datetime import datetime,timezone
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import traceback
import run as app


def main():
    app.configure('af-context-full109-001')
    prep=app.DEST/'preparation2.json';lease=app.DEST/'runtime-scope.json'
    p=app.read(prep);s=app.read(lease);parent_scope=app.pin(s['parentScope'])
    assert not (app.DEST/'Release').exists() and not (app.DEST/'terminal.json').exists()
    assert s['preparation']==app.ref(prep) and app.read(parent_scope)['rootHeavyAllowed']
    for row in p['observer']:app.pin(row)
    sys.path.insert(0,str(app.DEST/'observer'));import processes
    dest=app.DEST/'runtime-resume1';dest.mkdir()
    tools=[app.ref(Path(__file__)),app.ref(Path(app.__file__)),app.ref(Path(__file__).with_name('audit.py'))]
    app.write(dest/'entry.json',dict(pid=os.getpid(),preparation=app.ref(prep),lease=app.ref(lease),tools=tools,
        reason='Previous coordinator stopped before full runtime at live foreign native consumer guard;both55 builds and108 smoke each preserved.',AFComplete=False))
    commands=[];failure=None
    try:
        last=None
        with (dest/'wait-observations.jsonl').open('x',encoding='utf-8') as log:
            while True:
                app.pin(s['parentScope']);app.pin(s['sdkReturn'])
                assert not (app.ROOT/'.local/sdk-coordination/af-context-full109-001-resource-return.json').exists()
                heavy=processes.heavy_consumers(processes.processes())
                json.dump(dict(observedUtc=datetime.now(timezone.utc).isoformat(),heavy=heavy),log);log.write('\n');log.flush()
                ids=[r['pid'] for r in heavy]
                if ids!=last:print('WAIT' if ids else 'FRESH0',ids,flush=True);last=ids
                if not heavy:break
                time.sleep(5)
        for row in tools:app.pin(row)
        for name,args in (
            ('full',['-X','utf8','-B',str(Path(app.__file__)),'run','--run-id',app.RUN,'--lease',str(lease),'--lease-sha',app.sha(lease),'--preparation',str(prep)]),
            ('audit',['-X','utf8','-B',str(Path(__file__).with_name('audit.py')),'--run-id',app.RUN])):
            for row in tools:app.pin(row)
            out=dest/(name+'.stdout.log');err=dest/(name+'.stderr.log')
            with out.open('xb') as stdout,err.open('xb') as stderr:
                proc=subprocess.Popen([sys.executable,*args],cwd=app.ROOT,stdout=stdout,stderr=stderr)
                app.write(dest/(name+'-start.json'),dict(pid=proc.pid,args=args))
                print('START',name,proc.pid,flush=True);code=proc.wait()
            row=dict(name=name,exitCode=code,stdout=app.ref(out),stderr=app.ref(err));commands.append(row)
            app.write(dest/(name+'-exit.json'),row);print('END',name,code,flush=True)
            assert code==0,name+' failed naturally; do not restart automatically'
    except BaseException:failure=traceback.format_exc();raise
    finally:app.write(dest/'terminal.json',dict(state='FULL_AND_AUDIT_NATURALLY_PASSED' if failure is None else 'FAILED_PRESERVED',
        commands=commands,failure=failure,AFComplete=False))


if __name__=='__main__':main()
