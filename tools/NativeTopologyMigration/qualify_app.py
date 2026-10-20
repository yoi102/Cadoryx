"""Receive exact native-builder packages, then qualify explicit application calls."""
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

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT/'tools/NativePrimitiveMigration'))
import requalify_retirement as shared
from prepare import actual_test_class
sha, ref, pin, read, write = shared.sha, shared.ref, shared.pin, shared.read, shared.write
DEST = Path('G:/proCache/Cadoryx/persistent/native-topology102-001')
SOURCE_REVIEW = Path('G:/proCache/Cadoryx/persistent/topology-builders-source1')
OLD = Path('G:/proCache/Cadoryx/persistent/native-retirement99-001')
SDK = Path('G:/proCache/OcctSharp/persistent/analytic-owner-direct-g-001/analytic-sdk93-1/topology-builders102-development3')
VERSION = '8.0.1-preview.102.native-builders.3'
RUN = 'af-native-topology102-001'
ATTEMPT = 1
USER_XAML = ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml'
USER_HASH = '41F81F57990541085FAFE72D1F7D81EC3AC47D0CB76F4D42C8929AC9909BE154'
PACKAGE_IDS = {'OcctSharp','OcctSharp.Native.win-x64',*('OcctSharp.'+name for name in
    ('Runtime','Foundation','Geometry','MeshData','Modeling','Mesh','Documents','Visualization','DataExchange','Xde','IVtk','Draw'))}


def receive(identity_sha, return_sha):
    shared.physical(DEST, True)
    identity_file = SDK/'packages1/identity.json'
    return_file = SDK/'resource-return.json'
    identity = read(pin({'path':str(identity_file),'sha256':identity_sha}))
    returned = read(pin({'path':str(return_file),'sha256':return_sha}))
    assert identity['state']=='IMMUTABLE_LOCAL_NATIVE_BUILDERS102_AFFECTED_SCOPE_NOT_FULLSDK'
    assert returned['state']=='NATIVE_BUILDERS102_QUALIFIED_RETURNED' and not returned['sdkHeavyAllowed']
    assert identity['version']==VERSION and identity['nativeAbi']=='1.132' and identity['bridgeVersion']=='0.150.0'
    assert returned['identity']==ref(identity_file) and returned['qualification']==identity['qualification']
    references = [ref(identity_file),ref(return_file)]
    for key in ('qualification','sourceArchive','packages','nativePayload','managedPayload'):
        pin(identity[key]);references.append(identity[key])
    qualification = read(pin(identity['qualification']))
    assert qualification['state']=='LOCAL_NATIVE_BUILDERS_MAIN_COLD_AFFECTED_SCOPE_PASS_NOT_FULLSDK'
    assert qualification['nativeBuilds']['Main']['freshNativeCompilation'] is False
    assert qualification['nativeBuilds']['Cold']['freshNativeCompilation'] is True
    assert len(qualification['gates'])==29
    for row in qualification['gates']:
        terminal=read(pin(row));assert terminal['state']=='AUDITED_PASS'
        pin(terminal['audit']);references.append(row)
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
                    assert node.attrib['version']=='['+VERSION+']'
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
    write(DEST/'reception.json',{'state':'INDEPENDENTLY_RECEIVED_NATIVE_BUILDERS102_NOT_FULLSDK','version':VERSION,
        'nativeAbi':'1.132','bridgeVersion':'0.150.0','references':references,'packages':packages['files'],
        'native62':seen_native,'managed13':seen_managed,'feed':str(DEST/'feed'),'application':'NOT RUN'})
    print('Received exact14 packages/13managed/62native; no application build yet',flush=True)


def prepare():
    assert read(DEST/'reception.json')['version']==VERSION and sha(USER_XAML)==USER_HASH
    original=read(OLD/'source-migration.json');review=read(SOURCE_REVIEW/'source-review1.json');fixtures=read(SOURCE_REVIEW/'fixtures.json')
    for row in review['productChanges']+fixtures['changes']:
        assert sha(ROOT/row['path'])==row['after'], 'Reviewed caller changed: '+row['path']
    extra_files=[row['path'] for row in fixtures['changes'] if row['path'].startswith('Cadoryx.Tests/')]
    old_classes=set(read(OLD/'validation1/test-scope.json')['classes'])
    new_classes={actual_test_class((ROOT/name).read_text('utf-8-sig')) for name in extra_files}
    if ATTEMPT>1:new_classes.add('NativeTopologyMigrationSemanticsTests')
    tools=[Path(__file__),Path(__file__).with_name('runtime_contract.py'),ROOT/'tools/NativePrimitiveMigration/run.py',
           ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1',ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs']
    frozen=[];(DEST/'runner-inputs').mkdir()
    for file in tools:
        target=DEST/'runner-inputs'/file.name;shutil.copyfile(file,target);frozen.append(ref(target))
    prior_return=None
    if ATTEMPT>1:
        prior_path=DEST.parent/('native-topology102-'+str(ATTEMPT-1).zfill(3))/'resource-return.json'
        prior=read(prior_path);assert not prior['rootHeavyAllowed'] and prior['nextScopeRequired'];prior_return=ref(prior_path)
    write(DEST/'resource-scope.json',{'state':'APP_NATIVE_TOPOLOGY102_SCOPE','version':VERSION,
        'rootHeavyAllowed':True,'sdkHeavyAllowed':False,'desktopAllowed':False,'fresh0':shared.idle(),
        'sdkReturn':ref(SDK/'resource-return.json'),'reception':ref(DEST/'reception.json'),
        'tools':[ref(file) for file in tools],'frozenTools':frozen,'previousReturnedScope':prior_return,
        'authorization':'User assigned corresponding Cadoryx adaptation and requested complete native API dismantling'})
    write(DEST/'source-migration.json',{'testDiagnosticChanges':original['testDiagnosticChanges']+fixtures['changes'],
        'userXamlSha256':USER_HASH,'priorMigration':ref(OLD/'source-migration.json'),'topologySourceReview':ref(SOURCE_REVIEW/'source-review1.json'),
        'beforeHashKind':'topology product before hashes are Git HEAD blob bytes, not working-tree preimages',
        'topologyFixtures':ref(SOURCE_REVIEW/'fixtures.json')})
    config={'state':'NATIVE_TOPOLOGY102_APP_QUALIFICATION','destination':str(DEST),'runId':RUN,'version':VERSION,
        'scope':ref(DEST/'resource-scope.json'),'reception':ref(DEST/'reception.json'),
        'additionalTestClasses':sorted(old_classes|new_classes),'extraRuntimeClasses':sorted(new_classes-old_classes),
        'originalRuntime':{cfg:[ref(OLD/'validation1'/cfg/'affected.trx')] for cfg in ('Release','Debug')}}
    if ATTEMPT>1:
        file=ROOT/'Cadoryx.Tests/NativeTopologyMigrationSemanticsTests.cs'
        config['additionalSourceInputs']=[{'path':file.relative_to(ROOT).as_posix(),'sha256':sha(file)}]
        config['smokeTest']='Cadoryx.Tests.NativeTopologyMigrationSemanticsTests.FaceFixturePreservesLegacyFalsePlaneFlagForCylindricalBoundary'
    write(DEST/'config.json',config)
    props=ROOT/'Directory.Build.props';before=props.read_bytes();token=b'8.0.1-preview.99.native-retirement.5' if ATTEMPT==1 else VERSION.encode();assert before.count(token)==1
    if ATTEMPT==1:props.write_bytes(before.replace(token,VERSION.encode()))
    prior_feed=OLD/'feed' if ATTEMPT==1 else DEST.parent/('native-topology102-'+str(ATTEMPT-1).zfill(3))/'feed'
    nuget=ROOT/'NuGet.Config';before=nuget.read_bytes();token=str(prior_feed).encode();assert before.count(token)==1
    nuget.write_bytes(before.replace(token,str(DEST/'feed').encode()))
    write(DEST/'protection.json',{'paths':[str(DEST),str(SOURCE_REVIEW)],'cleanup':'NOT RUN: manual lock','deleted':0})
    print('Prepared fresh headless scope; preserve original708 plus additional classes:',sorted(new_classes-old_classes),flush=True)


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
            code=subprocess.run([str(shared.PWSH),'-NoProfile','-File',str(ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1'),
                '-Manifest',str(manifest),'-Output',str(output),'-IncludeTopologyFactories'],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT).returncode
        assert code==0;data=read(output)
        assert len(data['assemblies'])==55 and not data['retiredFactoryReferences'] and not data['directOcctImports'] and not data['productFixtureLeaks']
        audits.append(ref(output));counts[cfg]=read(attempt/cfg/'case-preservation.json')
    assert sha(USER_XAML)==USER_HASH
    local=ROOT/'.local/evidence'/RUN;local.mkdir(parents=True,exist_ok=True)
    assert not (local/'qualification.json').exists() and not (local/'replay-inputs.json').exists()
    external=[ref(DEST/name) for name in ('config.json','reception.json','resource-scope.json')]+[ref(attempt/'compiled-inputs.json')]
    write(local/'replay-inputs.json',{'externalPersistentInputs':external,'sourceArchive':read(DEST/'reception.json')['references'],
        'rebuildRequiredAfterCleanup':True})
    write(local/'qualification.json',{'schema':1,'runId':RUN,'outcome':'Passed','scope':ref(DEST/'resource-scope.json'),
        'sdkReception':ref(DEST/'reception.json'),'terminal':ref(attempt/'terminal.json'),'projects':55,'runtimeCases':counts,
        'metadata':audits,'retiredFactoryTargets':12,'fullRegression':'NOT RUN','desktop':'NOT RUN','model':'NOT RUN','AFComplete':False,
        'cleanup':'NOT RUN: manual lock','replay':{'command':'Use pinned topology102 config and source in a new owned G run; restore/build both configurations and run original708 plus scoped classes',
        'inputs':[ref(local/'replay-inputs.json')]}})
    write(DEST/'resource-return.json',{'state':'APP_TOPOLOGY102_TERMINAL_RETURNED','scope':ref(DEST/'resource-scope.json'),
        'qualification':ref(local/'qualification.json'),'fresh0':shared.idle(),'sdkHeavyAllowed':False,'rootHeavyAllowed':False,'nextScopeRequired':True})
    print('App55 R/D and retained original708 plus added affected cases PASS; metadata55 each zero12 retired calls',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('action',choices=['receive','prepare','finalize'])
    parser.add_argument('--identity-sha');parser.add_argument('--return-sha');parser.add_argument('--attempt',type=int,default=1);args=parser.parse_args()
    assert args.attempt>0
    ATTEMPT=args.attempt
    if ATTEMPT>1:
        DEST=DEST.parent/('native-topology102-'+str(ATTEMPT).zfill(3));RUN='af-native-topology102-'+str(ATTEMPT).zfill(3)
        SOURCE_REVIEW=SOURCE_REVIEW.parent/('topology-builders-source'+str(ATTEMPT))
    if args.action=='receive':
        assert args.identity_sha and args.return_sha,'Explicit independently checked identity/return hashes required'
        receive(args.identity_sha,args.return_sha)
    else:{'prepare':prepare,'finalize':finalize}[args.action]()
