"""Run every current Cadoryx.Tests case except the exact user-deferred STEP24.

Reuse only the hash-verified109 application build, copy its test runtime into a
new registered G build, and retain source, discovery and results independently.
No restore/compiler, desktop, model request or legacy artifacts access.
"""
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import traceback
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
RUN='af-fullapp109-001'
STORE=Path('G:/proCache/Cadoryx')
OLD=STORE/'persistent/native-construction109-001'
DEST=STORE/'persistent'/RUN
BUILD=STORE/'runs'/RUN/'build'
EVIDENCE=ROOT/'.local/evidence'/RUN
DOTNET=STORE/'persistent/toolchains/dotnet10-401/runtime/dotnet.exe'
DOTNET_SHA='21A46F1E5235CF4E844B9DE5429F0E198B9C97A41F0503A66442F1D639CA3EE6'
POLICY=ROOT/'capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json'


def configure(run_id):
    """Select a separately registered candidate without reusing failed outputs."""
    assert re.fullmatch(r'af-(?:fullapp|context-full)109-[0-9]{3}',run_id)
    global RUN,DEST,BUILD,EVIDENCE
    RUN=run_id;DEST=STORE/'persistent'/run_id;BUILD=STORE/'runs'/run_id/'build';EVIDENCE=ROOT/'.local/evidence'/run_id

def sha(path): return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()
def ref(path): return dict(path=str(path),sha256=sha(path))
def read(path): return json.loads(Path(path).read_text(encoding='utf-8-sig'))
def write(path,value):
    with Path(path).open('x',encoding='utf-8') as stream: json.dump(value,stream,indent=2);stream.write('\n')
def pin(row):
    path=Path(row['path']);assert path.is_absolute() and sha(path)==row['sha256'],str(path)
    return path

def expected_cases(names,deferred,original):
    names,original=Counter(names),Counter(original)
    assert len(deferred)==len(set(deferred))==24,'Only original exact24 may be deferred'
    assert all(names[n]==1 for n in deferred),'Missing or ambiguous exact deferred case'
    assert not original-names,'Original full-suite names/multiplicities were lost'
    expected=names.copy()
    for name in deferred: del expected[name]
    return expected

def test_filter(deferred):
    return '&'.join('DisplayName!='+re.sub(r'([\\()&|=!~])',r'\\\1',n) for n in deferred)

def audit_results(path,expected):
    tree=ET.parse(path);rows=tree.findall('.//{*}UnitTestResult')
    assert Counter(r.get('testName') for r in rows)==expected,'Full discovery minus exact24 differs from TRX'
    assert all(r.get('outcome')=='Passed' for r in rows),'Nondeferred case failed or skipped'
    defs=tree.findall('.//{*}UnitTest');entries=tree.findall('.//{*}TestEntry')
    assert len(rows)==len(defs)==len(entries)==len({r.get('testId') for r in rows})
    assert {(r.get('testId'),r.get('executionId')) for r in rows}=={(r.get('testId'),r.get('executionId')) for r in entries}
    assert {r.get('testId') for r in rows}=={r.get('id') for r in defs}
    c=tree.find('.//{*}Counters').attrib
    assert all(int(c[k])==sum(expected.values()) for k in ('total','executed','passed'))
    assert all(int(c.get(k,0))==0 for k in ('failed','error','aborted','notExecuted'))
    return len(rows)

def prepare():
    sys.path.insert(0,str(ROOT/'tools/ArtifactRetention'))
    from artifact_storage import require_artifact_storage,_ordinary_ancestors
    storage=require_artifact_storage(ROOT,direct_physical=True)
    assert storage.cache==STORE
    registry=read(ROOT/'.local/artifact-retention/runs'/f'{RUN}.json')
    assert registry['state']=='Active' and Path(registry['build'])==BUILD and registry['pinned']
    assert not DEST.exists()
    reception_path=OLD/'independent-reception1.json'
    assert sha(reception_path)=='DDB98AEEB2ADD381CD5AD056A5453E1A5E2ADEAC546B0CCAFDC5E4ED97AD59AB'
    independent=read(reception_path)
    q=read(pin(independent['qualification']));terminal=read(pin(q['terminal']))
    assert q['outcome']=='Passed' and q['projects']==55 and terminal['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    reception=read(pin(q['sdkReception']))
    assert reception['version']=='8.0.1-preview.109.native-construction-retirement.2'
    inputs_file=OLD/'validation1/compiled-inputs.json';inputs=read(inputs_file)
    assert sha(inputs_file)==terminal['sourceInputsSha256'] and len(inputs['projects'])==55
    source=OLD/'validation1/source'
    for row in inputs['inputs']:
        assert sha(source/row['path'])==row['sha256']
        current=ROOT/row['path']
        if current.is_file() and not row['path'].startswith('docs/'): assert sha(current)==row['sha256'],row['path']
    locks=read(OLD/'validation1/restored-locks.json');assert len(locks)==55
    for row in locks: assert sha(ROOT/row['path'])==row['sha256']
    for row in reception['packages']:assert sha(OLD/'feed'/Path(row['path']).name)==row['sha256']
    assert sha(DOTNET)==DOTNET_SHA
    prior=ROOT/'.local/evidence/af-liveclip97-integration-002/Discover/Release.json'
    prior_names=read(prior)['discoveredNames'];assert len(prior_names)==7568
    policy=read(POLICY);assert policy['state']=='USER_DEFERRED_EXACT_24_KNOWN_STRICT_STEP_FAILURES_NOT_PASSED'
    assert len(policy['exactTestNames'])==24
    for path in (DEST,BUILD):_ordinary_ancestors(path)
    DEST.mkdir();(DEST/'source').mkdir()
    for row in inputs['inputs']:
        target=DEST/'source'/row['path'];target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source/row['path'],target)
    configs={}
    for cfg in ('Release','Debug'):
        metadata=read(pin(next(r for r in q['metadata'] if cfg in r['path'])))
        assert len(metadata['assemblies'])==55
        for row in metadata['assemblies']:assert sha(row['file'])==row['sha256']
        test=Path(next(r['file'] for r in metadata['assemblies'] if r['assembly']=='Cadoryx.Tests')).parent
        target=BUILD/'bin/Cadoryx.Tests'/cfg.lower()
        files=[]
        for path in sorted(test.rglob('*')):
            assert not path.is_symlink()
            if path.is_file():files.append(dict(name=path.relative_to(test).as_posix(),sha256=sha(path)))
        shutil.copytree(test,target)
        for row in files:assert sha(target/row['name'])==row['sha256']
        for name,h in reception['native62'].items():assert sha(target/'occt'/name)==h
        for name,h in reception['managed13'].items():assert sha(target/name)==h
        configs[cfg]=dict(directory=str(target),files=files,sourceMetadata=next(r for r in q['metadata'] if cfg in r['path']))
    observer=Path('C:/Users/yoiri/source/repos/OcctSharp/OcctSharp/tools/PrimitiveMakerExecution')
    (DEST/'observer').mkdir()
    for name in ('processes.py','contract.py'):shutil.copyfile(observer/name,DEST/'observer'/name)
    prep=dict(state='FULLAPP109_RUNTIME_PREPARED_NOT_EXECUTED',runId=RUN,priorApplication=independent['qualification'],
        priorBuildTerminal=q['terminal'],sourceInputs=ref(inputs_file),sourceFiles=inputs['inputs'],locks=ref(OLD/'validation1/restored-locks.json'),
        reception=q['sdkReception'],configurations=configs,policy=ref(POLICY),originalFullDiscovery=ref(prior),
        originalNames=prior_names,observer=[ref(DEST/'observer'/n) for n in ('processes.py','contract.py')],
        expectedPayload=ref(OLD/'from-product-expected-payload.json'),driver=ref(Path(__file__)),
        reusedBuilds='Prior exact109.2 main+55 Release/Debug verified; no recompilation',AFComplete=False)
    write(DEST/'preparation.json',prep)
    print('Prepared exact109 runtime clones;55 prior builds/1771 source inputs checked;full tests NOT RUN',flush=True)

def run(lease_path,lease_sha,preparation=None):
    lease=read(pin(dict(path=str(lease_path),sha256=lease_sha)))
    assert lease['state']=='AF_FULLAPP109_HEADLESS_GRANTED' and lease['rootHeavyAllowed'] and not lease['sdkHeavyAllowed']
    assert not lease['desktopAllowed'] and not lease['modelAllowed'] and lease['runId']==RUN
    preparation=preparation or DEST/'preparation.json'
    assert preparation.parent==DEST and preparation.name.startswith('preparation')
    pin(lease['sdkReturn']);p=read(preparation);pin(p['driver'])
    if 'frozenDriver' in p:assert sha(pin(p['frozenDriver']))==sha(Path(__file__))
    assert lease['preparation']==ref(preparation)
    sys.path.insert(0,str(DEST/'observer'))
    for row in p['observer']:pin(row)
    from processes import processes,heavy_consumers,descendants,selected_modules
    heavy=heavy_consumers(processes());assert not heavy,heavy
    reception=read(pin(p['reception']));policy=read(pin(p['policy']));pin(p['originalFullDiscovery'])
    for row in p['sourceFiles']:assert sha(DEST/'source'/row['path'])==row['sha256']
    for config in p['configurations'].values():
        for row in config['files']:assert sha(Path(config['directory'])/row['name'])==row['sha256']
    commands=[];discovered={};failure=None;completed=False
    try:
        for cfg in ('Release','Debug'):
            folder=DEST/cfg;folder.mkdir();directory=Path(p['configurations'][cfg]['directory'])
            env=os.environ.copy();temporary=DEST/'temp'/cfg;temporary.mkdir(parents=True)
            env.update(TEMP=str(temporary),TMP=str(temporary),DOTNET_ROOT=str(DOTNET.parent),DOTNET_CLI_UI_LANGUAGE='en-US',
                CADORYX_FROM_PRODUCT_ARTIFACTS=str(folder/'from-product'),CADORYX_FROM_PRODUCT_EXPECTED_PAYLOAD=str(pin(p['expectedPayload'])),
                CADORYX_CURVED_EXCHANGE_EVIDENCE_ROOT=str(folder/'curved-exchange'))
            def command(name,args,observe=False):
                pin(p['driver']);pin(dict(path=str(lease_path),sha256=lease_sha));pin(lease['sdkReturn'])
                assert sha(DOTNET)==DOTNET_SHA
                out=folder/(name+'.stdout.log');err=folder/(name+'.stderr.log');observation=None;native_failure=None
                with out.open('xb') as stdout,err.open('xb') as stderr:
                    proc=subprocess.Popen([str(DOTNET),*args],cwd=DEST/'source',env=env,stdout=stdout,stderr=stderr)
                    write(folder/(name+'-start.json'),dict(pid=proc.pid,parent=os.getpid(),args=args))
                    print('START',cfg,name,proc.pid,flush=True)
                    while proc.poll() is None:
                        if observe and observation is None:
                            rows=processes();own=descendants(rows,proc.pid)
                            for child in rows:
                                if child['pid'] not in own or child['name'].lower()!='testhost.exe':continue
                                try: candidate=selected_modules(child['pid'],reception['native62'])
                                except (OSError,ValueError):continue
                                if len(candidate['native'])==62:
                                    if any('windhawk' in n.lower() for n in candidate['allModulePaths']):native_failure='Injected Windhawk module'
                                    for row in candidate['native']:
                                        if Path(row['path']).parent!=directory/'occt' or row['sha256']!=reception['native62'][row['name']]:native_failure='Wrong native path/hash'
                                    observation=candidate;write(folder/'actual-native.json',candidate)
                        time.sleep(.05 if observe and observation is None else .3)
                    code=proc.wait()
                row=dict(configuration=cfg,name=name,exitCode=code,stdout=ref(out),stderr=ref(err))
                commands.append(row);write(folder/(name+'-exit.json'),row);print('END',cfg,name,code,flush=True)
                assert code==0,'Natural test command failed; preserve original results'
                if observe:assert observation is not None and native_failure is None,native_failure or 'Missing own62 native observation'
                return out
            discovery=command('discover',['vstest',str(directory/'Cadoryx.Tests.dll'),'/ListTests'])
            names=[line.strip() for line in discovery.read_text(encoding='utf-8-sig').splitlines() if line.strip().startswith('Cadoryx.Tests.')]
            expected=expected_cases(names,policy['exactTestNames'],p['originalNames'])
            assert not discovered or Counter(names)==Counter(discovered['Release'])
            discovered[cfg]=names;write(folder/'discovery.json',dict(names=names,expected=dict(expected),deferred=policy['exactTestNames']))
            command('full',['vstest',str(directory/'Cadoryx.Tests.dll'),'/TestCaseFilter:'+test_filter(policy['exactTestNames']),
                '/Logger:trx;LogFileName=runtime.trx','/ResultsDirectory:'+str(folder/'results')],True)
            count=audit_results(folder/'results/runtime.trx',expected)
            write(folder/'result.json',dict(passed=count,deferredNotPassed=24,trx=ref(folder/'results/runtime.trx')))
        completed=True
    except BaseException: failure=traceback.format_exc();raise
    finally:write(DEST/'terminal.json',dict(state='PASS_FULL_MAIN_TESTS_NOT_AF_COMPLETE' if completed else 'FAILED_PRESERVED',
        commands=commands,failure=failure,preparation=ref(preparation),lease=ref(lease_path),AFComplete=False))

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['prepare','run']);parser.add_argument('--lease',type=Path);parser.add_argument('--lease-sha');parser.add_argument('--preparation',type=Path)
    parser.add_argument('--run-id',default='af-fullapp109-001')
    args=parser.parse_args()
    configure(args.run_id)
    if args.mode=='prepare':prepare()
    else:run(args.lease,args.lease_sha,args.preparation)
