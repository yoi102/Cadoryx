"""Receive and qualify the retired primitive SDK against unchanged app callers."""
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

ROOT=Path(__file__).resolve().parents[2]
DEST=Path('G:/proCache/Cadoryx/persistent/native-retirement99-001')
RUN='af-native-retirement99-001'
SDK=Path('G:/proCache/OcctSharp/persistent/analytic-owner-direct-g-001/analytic-sdk93-1/primitive-retirement99-development5')
IDENTITY=SDK/'additional-qualification3/identity.json'
VERSION='8.0.1-preview.99.native-retirement.5'
OLD=Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
PWSH=Path('C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/native/powershell/pwsh.exe')
sys.path.insert(0,'C:/Users/yoiri/source/repos/OcctSharp/OcctSharp/tools/PrimitiveMakerExecution')
import processes


def sha(path):return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()
def ref(path):return {'path':str(path),'sha256':sha(path)}
def read(path):return json.loads(Path(path).read_text('utf-8-sig'))
def pin(row):
    path=Path(row['path'])
    if sha(path)!=row['sha256']:raise ValueError('Pinned input changed: '+str(path))
    return path
def write(path,value):
    with Path(path).open('x',encoding='utf-8') as stream:json.dump(value,stream,indent=2);stream.write('\n')
def physical(path,new=False):
    path=Path(path)
    if not path.is_absolute() or '..' in path.parts or not path.is_relative_to(Path('G:/proCache/Cadoryx')):raise ValueError('Owned absolute G path required')
    for ancestor in [*reversed(path.parents),path]:
        if ancestor.exists() and ancestor.lstat().st_file_attributes&0x400:raise ValueError('Reparse point rejected')
    if new and path.exists():raise ValueError('Preserve existing attempt')
def idle():
    rows=processes.processes()
    if processes.heavy_consumers(rows):raise ValueError('Heavy resource occupied')
    return {'probeComplete':True,'processes':rows,'heavy':[]}


def receive():
    physical(DEST,True)
    identity=read(pin({'path':str(IDENTITY),'sha256':'A212379D8BC47DCBA5F97F6607FCE5FE5C9F6DAB53D315C4B795307BD4B8780A'}))
    returned=read(pin({'path':str(SDK/'resource-return.json'),'sha256':'8B530F59094D43B61068AB32A3AD6ED62FEF7CC3333D7F1BB7040D4007530D5F'}))
    assert returned['allOwnedHeavyJobsNaturalTerminal'] and not returned['sdkHeavyAllowed'] and returned['nextExactScopeRequired']
    assert identity['version']==VERSION and identity['nativeAbi']=='1.130' and identity['bridgeVersion']=='0.147.0'
    references=[ref(IDENTITY),ref(SDK/'resource-return.json')]
    for key in ('qualification','sourceArchive','packages','nativePayload','managedPayload'):
        pin(identity[key]);references.append(identity[key])
    pin(returned['qualification']);references.append(returned['qualification'])
    packages=read(identity['packages']['path']);native=read(identity['nativePayload']['path']);managed=read(identity['managedPayload']['path'])
    assert packages['version']==VERSION and len(packages['files'])==14 and len(native)==62 and len(managed)==13
    seen_native={};seen_managed={}
    for row in packages['files']:
        package=pin({'path':row['path'],'sha256':row['sha256']})
        assert package.parent==Path(identity['feed'])
        with zipfile.ZipFile(package) as archive:
            assert len(archive.namelist())==len({n.casefold() for n in archive.namelist()})
            specs=[n for n in archive.namelist() if n.endswith('.nuspec')];assert len(specs)==1
            spec=ET.fromstring(archive.read(specs[0]));fields={e.tag.rsplit('}',1)[-1]:e.text for e in spec.iter()}
            assert fields['id']==row['id'] and fields['version']==VERSION
            for node in spec.iter():
                if node.tag.rsplit('}',1)[-1]=='dependency' and node.attrib['id'].startswith('OcctSharp'):
                    assert node.attrib['version']=='['+VERSION+']'
            for name in archive.namelist():
                leaf=Path(name).name
                if name.endswith('.dll') and '/occt/' in name:
                    assert leaf in native and hashlib.sha256(archive.read(name)).hexdigest().upper()==native[leaf]
                    assert leaf not in seen_native;seen_native[leaf]=native[leaf]
                elif name.startswith('lib/') and name.endswith('.dll'):
                    assert leaf in managed and hashlib.sha256(archive.read(name)).hexdigest().upper()==managed[leaf]['sha256']
                    assert leaf not in seen_managed;seen_managed[leaf]=managed[leaf]['sha256']
    assert set(seen_native)==set(native) and set(seen_managed)==set(managed)
    DEST.mkdir();(DEST/'feed').mkdir()
    for row in packages['files']:
        target=DEST/'feed'/Path(row['path']).name;shutil.copyfile(row['path'],target);assert sha(target)==row['sha256']
    write(DEST/'reception.json',{'state':'INDEPENDENTLY_RECEIVED_LOCAL_RETIREMENT_SDK_NOT_FULLSDK','version':VERSION,
        'nativeAbi':'1.130','bridgeVersion':'0.147.0','references':references,'packages':packages['files'],
        'native62':seen_native,'managed13':seen_managed,'feed':str(DEST/'feed'),'application':'NOT RUN'})
    print('Independently received14 exact packages/13 managed/62 native; app NOT RUN')


def prepare():
    assert read(DEST/'reception.json')['version']==VERSION
    assert sha(ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml')=='41F81F57990541085FAFE72D1F7D81EC3AC47D0CB76F4D42C8929AC9909BE154'
    scope={'state':'APP_RETIRED_PRIMITIVE99_SCOPE','version':VERSION,'rootHeavyAllowed':True,'sdkHeavyAllowed':False,
        'desktopAllowed':False,'sdkReturn':ref(SDK/'resource-return.json'),'reception':ref(DEST/'reception.json'),'fresh0':idle(),
        'authorization':'User assigned this conversation corresponding Cadoryx adaptation; new package affected verification',
        'tools':[ref(Path(__file__)),ref(ROOT/'tools/NativePrimitiveMigration/run.py'),ref(ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1')]}
    (DEST/'runner-inputs').mkdir()
    scope['frozenTools']=[]
    for row in scope['tools']:
        source=pin(row);target=DEST/'runner-inputs'/source.name;shutil.copyfile(source,target);scope['frozenTools'].append(ref(target))
    write(DEST/'resource-scope.json',scope)
    prior=read(OLD/'source-migration.json')
    write(DEST/'source-migration.json',{'derivedFromQualified98Migration':ref(OLD/'source-migration.json'),
        'testDiagnosticChanges':prior['testDiagnosticChanges'],'userXamlSha256':prior['userXamlSha256'],'newCallerChanges':0})
    config={'state':'NATIVE_RETIREMENT99_APP_REQUALIFICATION','destination':str(DEST),'runId':RUN,'version':VERSION,
        'scope':ref(DEST/'resource-scope.json'),'reception':ref(DEST/'reception.json'),
        'additionalTestClasses':['FiniteSurfaceExtrusionTests'],'expectedTestsPerConfiguration':708,
        'originalRuntime':{cfg:[ref(OLD/'validation2'/cfg/'affected.trx'),ref(OLD/'partial-class-supplement1'/cfg/'supplement.trx')] for cfg in ('Release','Debug')}}
    write(DEST/'config.json',config)
    # Dependency-only update after independent SDK reception; caller source is
    # already native and must remain unchanged during requalification.
    properties=ROOT/'Directory.Build.props';before=properties.read_bytes();token=b'8.0.1-preview.98.native-primitives.7'
    assert before.count(token)==1;properties.write_bytes(before.replace(token,VERSION.encode()))
    nuget=ROOT/'NuGet.Config';before=nuget.read_bytes();token=str(OLD/'feed').encode()
    assert before.count(token)==1;nuget.write_bytes(before.replace(token,str(DEST/'feed').encode()))
    write(DEST/'protection.json',{'paths':[str(DEST)],'cleanup':'NOT RUN: manual purge lock','productionDeletedFiles':0})
    print('Fresh app scope/config prepared; only dependency version/feed changed')


def finalize():
    scope=read(DEST/'resource-scope.json');assert not (DEST/'resource-return.json').exists()
    for row in scope['tools']+scope['frozenTools']:pin(row)
    attempt=DEST/'validation1';terminal=read(attempt/'terminal.json')
    assert terminal['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF' and terminal['projects']==55
    inputs=read(attempt/'compiled-inputs.json');source=attempt/'source'
    for row in inputs['inputs']:assert sha(source/row['path'])==row['sha256']
    build=Path('G:/proCache/Cadoryx/runs')/RUN/'build/validation1/bin'
    audits=[]
    for cfg in ('Release','Debug'):
        files=[]
        for project in inputs['projects']:
            p=Path(project);name=ET.parse(source/p).findtext('.//AssemblyName') or p.stem
            found=list((build/p.stem).glob(cfg.lower()+'*/'+name+'.dll'));assert len(found)==1;files.append(str(found[0]))
        manifest=attempt/('primary-'+cfg+'.json');write(manifest,files)
        output=attempt/('metadata-'+cfg+'.json')
        with (attempt/('metadata-'+cfg+'.log')).open('xb') as log:
            code=subprocess.run([str(PWSH),'-NoProfile','-File',str(ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1'),'-Manifest',str(manifest),'-Output',str(output)],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT).returncode
        assert code==0;data=read(output)
        assert len(data['assemblies'])==55 and not data['retiredFactoryReferences'] and not data['directOcctImports'] and not data['productFixtureLeaks']
        audits.append(ref(output))
    assert sha(ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml')==read(DEST/'source-migration.json')['userXamlSha256']
    evidence=ROOT/'.local/evidence'/RUN
    evidence.mkdir(parents=True,exist_ok=True)
    receipt={'schema':1,'runId':RUN,'outcome':'Passed','scope':ref(DEST/'resource-scope.json'),'sdkReception':ref(DEST/'reception.json'),
        'terminal':ref(attempt/'terminal.json'),'projects':55,'testsPerConfiguration':708,'metadata':audits,
        'fullRegression':'NOT RUN','desktop':'NOT RUN','model':'NOT RUN','AFComplete':False,'cleanup':'NOT RUN: manual purge lock',
        'replay':{'command':'python -B tools/NativePrimitiveMigration/run.py validation1 with pinned config in a new owned run',
                  'inputs':[ref(DEST/'config.json'),ref(DEST/'reception.json'),ref(DEST/'resource-scope.json'),ref(attempt/'compiled-inputs.json')]}}
    write(evidence/'qualification.json',receipt)
    write(DEST/'resource-return.json',{'state':'APP_RETIREMENT99_TERMINAL_RETURNED','qualification':ref(evidence/'qualification.json'),
        'scope':ref(DEST/'resource-scope.json'),'fresh0':idle(),'sdkHeavyAllowed':False,'rootHeavyAllowed':False,'nextScopeRequired':True})
    print('App55 R/D + original708 each + metadata55 each PASS; full app/A-F NOT RUN')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('action',choices=['receive','prepare','finalize'])
    action=parser.parse_args().action
    {'receive':receive,'prepare':prepare,'finalize':finalize}[action]()
