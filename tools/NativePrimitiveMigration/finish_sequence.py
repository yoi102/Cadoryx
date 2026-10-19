"""Continue the authorized serial app scope after its original natural terminal."""
import datetime
import json
from pathlib import Path
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
DEST=Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
BASE=DEST/'validation2'
OUT=DEST/'finish-sequence1'


def main():
    OUT.mkdir()
    steps=[]
    try:
        print('Waiting for original validation2 natural terminal; no additional heavy work',flush=True)
        while not (BASE/'terminal.json').exists():time.sleep(2)
        assert json.loads((BASE/'terminal.json').read_text())['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
        inputs=json.loads((BASE/'compiled-inputs.json').read_text())
        b=Path('G:/proCache/Cadoryx/runs/af-native-primitives98-001/build/validation2/bin')
        for cfg in ('Release','Debug'):
            path=BASE/('primary-assemblies-'+cfg+'.json')
            if path.exists():continue
            files=[]
            for project in inputs['projects']:
                pr=Path(project);assembly=ET.parse(BASE/'source'/pr).findtext('.//AssemblyName') or pr.stem
                found=list((b/pr.stem).glob(cfg.lower()+'*/'+assembly+'.dll'))
                assert len(found)==1,(project,found)
                files.append(str(found[0]))
            assert len(files)==55
            path.write_text(json.dumps(files,indent=2)+'\n')
        for name in ('supplement','complete_wpf','finalize'):
            args=[sys.executable,'-B',str(ROOT/'tools/NativePrimitiveMigration'/(name+'.py'))]
            print('START '+name,flush=True)
            with (OUT/(name+'.stdout.log')).open('xb') as o,(OUT/(name+'.stderr.log')).open('xb') as e:
                code=subprocess.run(args,cwd=ROOT,stdout=o,stderr=e).returncode
            steps.append({'name':name,'args':args,'exitCode':code})
            print('END '+name+' '+str(code),flush=True)
            assert code==0,name+' failed naturally; preserve scope and logs'
        (OUT/'terminal.json').write_text(json.dumps({'state':'PASSED_APP_MIGRATION_SEQUENCE',
            'steps':steps,'endedUtc':datetime.datetime.now(datetime.timezone.utc).isoformat(),
            'cleanup':'NOT RUN pending explicit manual lock guard','commit':'NOT RUN'},indent=2)+'\n')
    except BaseException as error:
        (OUT/'terminal.json').write_text(json.dumps({'state':'FAILED_PRESERVED','error':repr(error),'steps':steps},indent=2)+'\n')
        raise


if __name__=='__main__':main()
