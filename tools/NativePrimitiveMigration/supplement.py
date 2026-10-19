"""Run the actual partial extrusion test class omitted by the initial filename filter."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

sys.dont_write_bytecode=True
ROOT=Path(__file__).resolve().parents[2]
DEST=Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
BASE=DEST/'validation2'
OUT=DEST/'partial-class-supplement1'
BUILD=Path('G:/proCache/Cadoryx/runs/af-native-primitives98-001/build/validation2')
DOTNET=Path('G:/proCache/Cadoryx/persistent/toolchains/dotnet10-401/runtime/dotnet.exe')
sys.path.insert(0,'C:/Users/yoiri/source/repos/OcctSharp/OcctSharp/tools/PrimitiveMakerExecution')
from processes import processes,heavy_consumers,descendants,selected_modules


def sha(p):
    return hashlib.sha256(Path(p).read_bytes()).hexdigest().upper()


def save(p,value):
    p.write_text(json.dumps(value,indent=2)+'\n')


def main():
    assert json.loads((BASE/'terminal.json').read_text())['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    assert not heavy_consumers(processes())
    OUT.mkdir()
    sdk=json.loads((DEST/'reception.json').read_text())
    results=[]
    try:
        for cfg in ('Release','Debug'):
            output=BUILD/'bin/Cadoryx.Tests'/cfg.lower()
            args=[str(DOTNET),'vstest',str(output/'Cadoryx.Tests.dll'),
                '/TestCaseFilter:FullyQualifiedName~Cadoryx.Tests.FiniteSurfaceExtrusionTests.',
                '/Logger:trx;LogFileName=supplement.trx','/ResultsDirectory:'+str(OUT/cfg)]
            env=os.environ.copy();env.update(TEMP=str(BUILD/'temp'),TMP=str(BUILD/'temp'),DOTNET_ROOT=str(DOTNET.parent))
            print('START supplement-'+cfg,flush=True)
            observation=None
            with (OUT/(cfg+'.stdout.log')).open('xb') as o,(OUT/(cfg+'.stderr.log')).open('xb') as e:
                process=subprocess.Popen(args,cwd=BASE/'source',env=env,stdout=o,stderr=e)
                while process.poll() is None:
                    if observation is None:
                        rows=processes();own=descendants(rows,process.pid)
                        for row in rows:
                            if row['pid'] not in own or row['name'].lower()!='testhost.exe':continue
                            try:
                                candidate=selected_modules(row['pid'],sdk['native62'])
                                if len(candidate['native'])==62:
                                    for item in candidate['native']:
                                        assert item['sha256']==sdk['native62'][item['name']]
                                        assert Path(item['path']).parent==output/'occt'
                                    observation=candidate;save(OUT/(cfg+'-modules.json'),candidate)
                            except (OSError,ValueError):pass
                    time.sleep(.05 if observation is None else .25)
                code=process.wait()
            print('END supplement-'+cfg+' '+str(code),flush=True)
            assert code==0 and observation is not None
            ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
            x=ET.parse(OUT/cfg/'supplement.trx');rows=x.findall('.//t:UnitTestResult',ns)
            assert rows and all(r.attrib['outcome']=='Passed' for r in rows)
            prior=ET.parse(BASE/cfg/'affected.trx')
            previous={r.attrib['testName'] for r in prior.findall('.//t:UnitTestResult',ns)}
            assert not previous & {r.attrib['testName'] for r in rows}
            results.append({'configuration':cfg,'passed':len(rows),'failed':0,'skipped':0,
                            'trxSha256':sha(OUT/cfg/'supplement.trx'),'actualNative62Sha256':sha(OUT/(cfg+'-modules.json')),
                            'testAssemblySha256':sha(output/'Cadoryx.Tests.dll'),'args':args})
        save(OUT/'terminal.json',{'state':'PASSED_PARTIAL_CLASS_SUPPLEMENT','actualClass':'Cadoryx.Tests.FiniteSurfaceExtrusionTests',
            'noTestNamesOverlapInitial672':True,'baseTerminalSha256':sha(BASE/'terminal.json'),'results':results})
    except BaseException as error:
        save(OUT/'terminal.json',{'state':'FAILED_PRESERVED','error':repr(error),'results':results})
        raise


if __name__=='__main__':main()
