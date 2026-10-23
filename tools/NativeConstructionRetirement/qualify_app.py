"""Receive exact retirement109 packages and requalify unchanged explicit app consumers."""
import argparse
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
sys.path.insert(0,str(ROOT/'tools/NativePrimitiveMigration'))
import requalify_retirement as shared
sha,ref,pin,read,write=shared.sha,shared.ref,shared.pin,shared.read,shared.write
DEST=Path('G:/proCache/Cadoryx/persistent/native-construction109-001')
OLD=Path('G:/proCache/Cadoryx/persistent/native-construction108-001')
SDK=Path('G:/proCache/OcctSharp/persistent/analytic-owner-direct-g-001/analytic-sdk93-1/native-construction-retirement109-development2')
VERSION='8.0.1-preview.109.native-construction-retirement.2'
RUN='af-native-construction109-001'
PACKAGE_IDS={'OcctSharp','OcctSharp.Native.win-x64',*('OcctSharp.'+name for name in
    ('Runtime','Foundation','Geometry','MeshData','Modeling','Mesh','Documents','Visualization','DataExchange','Xde','IVtk','Draw'))}
USER_XAML=ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml'
TEST='Cadoryx.Tests/NativeConstructionSemanticsTests.cs'
PROBE='tools/OcctCapabilityProbe/Program.cs'


def validate_qualification(identity,returned,qualification):
    assert identity['state']=='IMMUTABLE_LOCAL_RETIREMENT109_AFFECTED_SCOPE'
    assert returned['state']=='RETIREMENT109_PACKAGE_CONTINUATION_RETURNED' and not returned['sdkHeavyAllowed']
    assert identity['version']==VERSION and identity['nativeAbi']=='1.134' and identity['bridgeVersion']=='0.155.0'
    assert qualification['state']=='LOCAL_RETIREMENT109_MAIN_COLD_AFFECTED_PASS_NOT_FULLSDK'
    assert len(qualification['gates'])==10 and qualification['runtimeCasesEach']==495
    assert not qualification['freshNativeCompilation'] and qualification['native25Groups192Races']=='REUSED_EXACT108_NOT_RERUN'
    assert qualification['api']=={'managedBefore':60743,'managedAfter':60738,'managedRemoved':5,'nativeExportsUnchanged':41725,'forwarders':4590}


def receive(identity_sha,return_sha):
    shared.physical(DEST,True)
    identity_file=SDK/'packages2/identity.json';return_file=SDK/'packages2/resource-return.json'
    identity=read(pin({'path':str(identity_file),'sha256':identity_sha}))
    returned=read(pin({'path':str(return_file),'sha256':return_sha}))
    qualification=read(pin(identity['qualification']));validate_qualification(identity,returned,qualification)
    assert returned['fresh0']['probeComplete'] and not returned['fresh0']['heavy']
    terminal=read(pin(returned['terminal']));assert terminal['state']=='AUDITED_PASS' and terminal['qualification']==identity['qualification']
    references=[ref(identity_file),ref(return_file)]
    for key in ('qualification','sourceArchive','packages','nativePayload','managedPayload'):
        pin(identity[key]);references.append(identity[key])
    independent=SDK/'independent-reception1.json'
    pin({'path':str(independent),'sha256':'6AF3C5B36FC512A090889A660CA6F5EEDB46CD36FFB8223C77B2569163C3F485'})
    review=read(independent);assert review['state']=='INDEPENDENTLY_RECEIVED_RETIREMENT109_AFFECTED_NOT_FULLSDK'
    assert review['identity']==ref(identity_file) and review['qualification']==identity['qualification']
    assert review['runtimeEach']==495 and not review['freshNativeCompilation'] and review['managedRemoved']==5 and review['packages']==14
    references.append(ref(independent))
    for row in qualification['gates']:
        gate=read(pin(row));assert gate['state']=='AUDITED_PASS';pin(gate['audit']);references.append(row)
        for command in gate['commands']:assert command['exitCode']==0;pin(command['log'])
    packages=read(pin(identity['packages']));native=read(pin(identity['nativePayload']));managed=read(pin(identity['managedPayload']))
    assert packages['version']==VERSION and len(packages['files'])==14 and len(native)==62 and len(managed)==13
    seen_native,seen_managed,ids={},{},set()
    for row in packages['files']:
        package=pin(row);assert package.parent==Path(identity['feed']) and row['id'] not in ids;ids.add(row['id'])
        with zipfile.ZipFile(package) as archive:
            names=archive.namelist();assert len(names)==len({name.casefold() for name in names})
            specs=[name for name in names if name.endswith('.nuspec')];assert len(specs)==1
            spec=ET.fromstring(archive.read(specs[0]));fields={e.tag.rsplit('}',1)[-1]:e.text for e in spec.iter()}
            assert fields['id']==row['id'] and fields['version']==VERSION
            for node in spec.iter():
                if node.tag.rsplit('}',1)[-1]=='dependency' and node.attrib['id'].startswith('OcctSharp'):
                    assert node.attrib['id'] in PACKAGE_IDS and node.attrib['version']=='['+VERSION+']'
            for name in names:
                leaf=Path(name).name
                if name.endswith('.dll') and '/occt/' in name:
                    assert leaf in native and leaf not in seen_native
                    digest=hashlib.sha256(archive.read(name)).hexdigest().upper();assert digest==native[leaf];seen_native[leaf]=digest
                elif name.startswith('lib/') and name.endswith('.dll'):
                    assert leaf in managed and leaf not in seen_managed
                    digest=hashlib.sha256(archive.read(name)).hexdigest().upper();assert digest==managed[leaf]['sha256'];seen_managed[leaf]=digest
    assert ids==PACKAGE_IDS and set(seen_native)==set(native) and set(seen_managed)==set(managed)
    DEST.mkdir();(DEST/'feed').mkdir()
    for row in packages['files']:
        target=DEST/'feed'/Path(row['path']).name;shutil.copyfile(pin(row),target);assert sha(target)==row['sha256']
    write(DEST/'reception.json',{'state':'INDEPENDENTLY_RECEIVED_CONSTRUCTION109_NOT_FULLSDK','version':VERSION,
        'nativeAbi':'1.134','bridgeVersion':'0.155.0','references':references,'packages':packages['files'],
        'native62':seen_native,'managed13':seen_managed,'feed':str(DEST/'feed'),'application':'NOT RUN'})
    print('Received exact14 packages/13managed/62native; application NOT RUN',flush=True)


def prepare():
    assert read(DEST/'reception.json')['version']==VERSION
    previous=read(OLD/'resource-return.json');assert not previous['rootHeavyAllowed'] and previous['nextScopeRequired']
    old_config=read(OLD/'config.json');prior=read(OLD/'source-migration.json')
    assert sha(USER_XAML)==prior['userXamlSha256'],'Preserve original user XAML'
    previous_reception=read(pin({'path':str(OLD/'independent-reception1.json'),'sha256':'FABA885B8BB77A1D80C4E73138243BD85B6F3F3189B4F61FC782B1922A8CAF18'}))
    assert previous_reception['return']==ref(OLD/'resource-return.json')
    before_inputs=read(OLD/'validation1/compiled-inputs.json')
    for row in before_inputs['inputs']:
        current=ROOT/row['path']
        if current.is_file() and not row['path'].startswith('docs/'):
            assert sha(current)==row['sha256'],'Existing qualified application input changed: '+row['path']
    migration_file=Path('G:/proCache/Cadoryx/persistent/construction108-source1/audit.json');migration=read(migration_file)
    assert migration['state']=='CONSTRUCTION108_APP_SOURCE_MIGRATED_NOT_COMPILED'
    assert sum(row['calls'] for row in migration['productChanges'])==18
    assert sum(row['calls'] for row in migration['testDiagnosticChanges'])==23
    for row in migration['inputs']:assert sha(ROOT/row['path'])==row['after']
    fresh=shared.idle()  # Admission before changing dependency files or creating the scope.
    tools=[Path(__file__),Path(__file__).with_name('runtime_contract.py'),Path(__file__).with_name('run.py'),
           Path(__file__).with_name('audit-compiled.ps1'),ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs']
    (DEST/'runner-inputs').mkdir();frozen=[]
    for tool in tools:
        target=DEST/'runner-inputs'/tool.name;shutil.copyfile(tool,target);frozen.append(ref(target))
    write(DEST/'resource-scope.json',{'state':'APP_NATIVE_CONSTRUCTION109_SCOPE','version':VERSION,'rootHeavyAllowed':True,
        'sdkHeavyAllowed':False,'desktopAllowed':False,'fresh0':fresh,'sdkReturn':ref(SDK/'packages2/resource-return.json'),
        'previousAppReturn':ref(OLD/'resource-return.json'),'reception':ref(DEST/'reception.json'),
        'tools':[ref(tool) for tool in tools],'frozenTools':frozen,
        'authorization':'User assigned corresponding Cadoryx adaptation; explicit original construction operations before SDK recipe retirement'})
    by_path={row['path']:row for row in prior['testDiagnosticChanges']}
    by_path.update({row['path']:row for row in migration['testDiagnosticChanges']})
    write(DEST/'source-migration.json',{'testDiagnosticChanges':list(by_path.values()),'productChanges':migration['productChanges'],
        'sourceMigration':ref(migration_file),'priorMigration':ref(OLD/'source-migration.json'),'userXamlSha256':prior['userXamlSha256']})
    received=read(DEST/'reception.json')
    write(DEST/'from-product-expected-payload.json',{'state':'EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN',
        'nativeAbi':'1.134','bridgeVersion':'0.155.0','reception':ref(DEST/'reception.json'),
        'native62':[{'name':name,'sha256':digest} for name,digest in sorted(received['native62'].items())],
        'managed13':[{'name':name,'sha256':digest} for name,digest in sorted(received['managed13'].items())]})
    config={'state':'NATIVE_CONSTRUCTION109_APP_QUALIFICATION','destination':str(DEST),'runId':RUN,'version':VERSION,
        'scope':ref(DEST/'resource-scope.json'),'reception':ref(DEST/'reception.json'),
        'additionalTestClasses':sorted(set(old_config['additionalTestClasses'])|{'FiniteSurfaceFromProductTests','NativeConstructionSemanticsTests'}),
        'extraRuntimeClasses':[],
        'additionalSourceInputs':old_config['additionalSourceInputs'],
        'originalRuntime':{cfg:[ref(OLD/'validation1'/cfg/'affected.trx')] for cfg in ('Release','Debug')},
        'smokeTest':old_config['smokeTest'],'fromProductExpected':ref(DEST/'from-product-expected-payload.json')}
    for rows in config['originalRuntime'].values():
        for row in rows:pin(row)
    write(DEST/'config.json',config)
    props=ROOT/'Directory.Build.props';raw=props.read_bytes();token=old_config['version'].encode();assert raw.count(token)==1
    nuget=ROOT/'NuGet.Config';before=nuget.read_bytes();feed=str(OLD/'feed').encode();assert before.count(feed)==1
    props.write_bytes(raw.replace(token,VERSION.encode()));nuget.write_bytes(before.replace(feed,str(DEST/'feed').encode()))
    write(DEST/'protection.json',{'paths':[str(DEST),str(OLD)],'cleanup':'NOT RUN: manual lock/old alias prohibited','deleted':0})
    print('Prepared exact109.2 with unchanged explicit product callers; original946 cases each; runtime NOT RUN',flush=True)


def finalize():
    scope=read(DEST/'resource-scope.json');assert not (DEST/'resource-return.json').exists()
    for row in scope['tools']+scope['frozenTools']:pin(row)
    attempt=DEST/'validation1';terminal=read(attempt/'terminal.json')
    assert terminal['state']=='PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF' and terminal['projects']==55
    inputs=read(attempt/'compiled-inputs.json');source=attempt/'source'
    for row in inputs['inputs']:assert sha(source/row['path'])==row['sha256']
    build=Path('G:/proCache/Cadoryx/runs')/RUN/'build/validation1/bin';audits=[];counts={}
    for cfg in ('Release','Debug'):
        files=[]
        for project in inputs['projects']:
            p=Path(project);name=ET.parse(source/p).findtext('.//AssemblyName') or p.stem
            found=list((build/p.stem).glob(cfg.lower()+'*/'+name+'.dll'));assert len(found)==1;files.append(str(found[0]))
        manifest=attempt/('primary-'+cfg+'.json');write(manifest,files);output=attempt/('metadata-'+cfg+'.json')
        with (attempt/('metadata-'+cfg+'.log')).open('xb') as log:
            code=subprocess.run([str(shared.PWSH),'-NoProfile','-File',str(Path(__file__).with_name('audit-compiled.ps1')),
                '-Manifest',str(manifest),'-Output',str(output),'-IncludeConstructionFactories'],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT).returncode
        assert code==0;data=read(output)
        assert len(data['assemblies'])==55 and not data['retiredFactoryReferences'] and not data['directOcctImports'] and not data['productFixtureLeaks']
        audits.append(ref(output));counts[cfg]=read(attempt/cfg/'case-preservation.json');assert counts[cfg]=={'original':946,'additionalExisting':0,'additional':0,'total':946}
    assert sha(USER_XAML)==read(DEST/'source-migration.json')['userXamlSha256']
    local=ROOT/'.local/evidence'/RUN;assert local.exists()
    write(local/'replay-inputs.json',{'persistent':[ref(DEST/name) for name in ('config.json','reception.json','resource-scope.json')],
        'compiledInputs':ref(attempt/'compiled-inputs.json'),'rebuildRequiredAfterCleanup':True})
    write(local/'qualification.json',{'schema':1,'runId':RUN,'outcome':'Passed','scope':ref(DEST/'resource-scope.json'),
        'sdkReception':ref(DEST/'reception.json'),'terminal':ref(attempt/'terminal.json'),'projects':55,'runtimeCases':counts,
        'metadata':audits,'targetedFactoryMembers':19,'targetedGeneratedRegionMembers':1,'fullRegression':'NOT RUN','desktop':'NOT RUN','model':'NOT RUN','AFComplete':False,
        'cleanup':'NOT RUN: manual lock','replay':{'command':'Use pinned construction109 config/source in a new owned G run; restore/build both configurations and rerun all946 original cases',
        'inputs':[ref(local/'replay-inputs.json')]}})
    write(DEST/'resource-return.json',{'state':'APP_CONSTRUCTION109_TERMINAL_RETURNED','scope':ref(DEST/'resource-scope.json'),
        'qualification':ref(local/'qualification.json'),'fresh0':shared.idle(),'sdkHeavyAllowed':False,'rootHeavyAllowed':False,'nextScopeRequired':True})
    print('App55 R/D,946 cases each and55 metadata each zero19 retired references PASS; full application NOT RUN',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('action',choices=['receive','prepare','finalize'])
    parser.add_argument('--identity-sha');parser.add_argument('--return-sha');args=parser.parse_args()
    if args.action=='receive':
        assert args.identity_sha and args.return_sha;receive(args.identity_sha,args.return_sha)
    else:{'prepare':prepare,'finalize':finalize}[args.action]()
