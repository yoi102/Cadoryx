"""Receive exact curve104 packages and qualify explicit application consumers."""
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
DEST=Path('G:/proCache/Cadoryx/persistent/native-curves104-001')
OLD=Path('G:/proCache/Cadoryx/persistent/native-topology102-003')
SDK=Path('G:/proCache/OcctSharp/persistent/analytic-owner-direct-g-001/analytic-sdk93-1/native-curves104-development5')
VERSION='8.0.1-preview.104.native-curves.5'
RUN='af-native-curves104-001'
PACKAGE_IDS={'OcctSharp','OcctSharp.Native.win-x64',*('OcctSharp.'+name for name in
    ('Runtime','Foundation','Geometry','MeshData','Modeling','Mesh','Documents','Visualization','DataExchange','Xde','IVtk','Draw'))}
USER_XAML=ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml'
TEST='Cadoryx.Tests/NativeCurveMigrationSemanticsTests.cs'
PROBE='tools/OcctCapabilityProbe/Program.cs'


def receive(identity_sha,return_sha):
    shared.physical(DEST,True)
    identity_file=SDK/'packages1/identity.json';return_file=SDK/'resource-return.json'
    identity=read(pin({'path':str(identity_file),'sha256':identity_sha}))
    returned=read(pin({'path':str(return_file),'sha256':return_sha}))
    assert identity['state']=='IMMUTABLE_LOCAL_NATIVE_CURVE104_AFFECTED_SCOPE_NOT_FULLSDK'
    assert returned['state']=='NATIVE_CURVE104_QUALIFIED_RETURNED' and not returned['sdkHeavyAllowed']
    assert identity['version']==VERSION and identity['nativeAbi']=='1.132' and identity['bridgeVersion']=='0.152.0'
    assert returned['identity']==ref(identity_file) and returned['qualification']==identity['qualification']
    references=[ref(identity_file),ref(return_file)]
    for key in ('qualification','sourceArchive','packages','nativePayload','managedPayload'):
        pin(identity[key]);references.append(identity[key])
    qualification=read(pin(identity['qualification']))
    assert qualification['state']=='LOCAL_NATIVE_CURVE104_MAIN_COLD_AFFECTED_SCOPE_PASS_NOT_FULLSDK'
    assert all(qualification['nativeBuilds'][lane]['freshNativeCompilation'] for lane in ('Main','Cold'))
    assert len(qualification['gates'])==33 and qualification['runtimeExecutionsEach']==83
    for row in qualification['gates']:
        terminal=read(pin(row));assert terminal['state']=='AUDITED_PASS';pin(terminal['audit']);references.append(row)
    for row in qualification['stockRecoveries']:
        recovery=read(pin(row));assert read(pin(recovery['originalTerminal']))['state']=='FAILED_PRESERVED'
        assert read(pin(recovery['recoveryTerminal']))['state']=='AUDITED_PASS'
        for input_row in recovery['verifiedInputs']:pin(input_row)
        references.append(row)
    pin(qualification['runtimeReconciliation']);references.append(qualification['runtimeReconciliation'])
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
    write(DEST/'reception.json',{'state':'INDEPENDENTLY_RECEIVED_CURVE104_NOT_FULLSDK','version':VERSION,
        'nativeAbi':'1.132','bridgeVersion':'0.152.0','references':references,'packages':packages['files'],
        'native62':seen_native,'managed13':seen_managed,'feed':str(DEST/'feed'),'application':'NOT RUN'})
    print('Received exact14 packages/13managed/62native; application NOT RUN',flush=True)


def migrate_probe(before):
    old=b'    using var arc=ShapeFactory.CreateArcEdge(new(0,0,0),new(10-10/Math.Sqrt(2),0,10/Math.Sqrt(2)),new(10,0,10));using var spine=NativeTopologyFixtures.CreateWire([arc]);'
    new=b'''    using var arcMaker=OcctSharp.OwnedValues.GCMakeArcOfCircle.Create(new Point3d(0,0,0),new Point3d(10-10/Math.Sqrt(2),0,10/Math.Sqrt(2)),new Point3d(10,0,10));
    Require(arcMaker.IsDone(),"Original three-point arc construction failed.");
    using var trimmedArc=arcMaker.Value() ?? throw new InvalidOperationException("Original arc returned no curve.");
    using var arcCurve=trimmedArc.AsGeomCurve();
    using var arcEdgeMaker=OcctSharp.OwnedValues.BRepBuilderAPIMakeEdge.Create(arcCurve);
    Require(arcEdgeMaker.IsDone(),"Original arc edge construction failed.");
    using var arc=arcEdgeMaker.Edge();using var spine=NativeTopologyFixtures.CreateWire([arc]);'''
    assert before.count(old)==1,'Exact old probe preimage required'
    newline=b'\r\n' if b'\r\n' in before else b'\n'
    return before.replace(old,new.replace(b'\n',newline))


def prepare():
    assert read(DEST/'reception.json')['version']==VERSION
    prior_return=read(OLD/'resource-return.json');assert not prior_return['rootHeavyAllowed'] and prior_return['nextScopeRequired']
    user_hash=sha(USER_XAML);old_config=read(OLD/'config.json');prior=read(OLD/'source-migration.json')
    before=(ROOT/PROBE).read_bytes();after=migrate_probe(before)
    tools=[Path(__file__),Path(__file__).with_name('runtime_contract.py'),ROOT/'tools/NativePrimitiveMigration/run.py',
           ROOT/'tools/NativePrimitiveMigration/audit-compiled.ps1',ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs']
    (DEST/'runner-inputs').mkdir();frozen=[]
    for tool in tools:
        target=DEST/'runner-inputs'/tool.name;shutil.copyfile(tool,target);frozen.append(ref(target))
    write(DEST/'resource-scope.json',{'state':'APP_NATIVE_CURVE104_SCOPE','version':VERSION,'rootHeavyAllowed':True,
        'sdkHeavyAllowed':False,'desktopAllowed':False,'fresh0':shared.idle(),'sdkReturn':ref(SDK/'resource-return.json'),
        'previousAppReturn':ref(OLD/'resource-return.json'),'reception':ref(DEST/'reception.json'),
        'tools':[ref(tool) for tool in tools],'frozenTools':frozen,
        'authorization':'User assigned corresponding Cadoryx adaptation and requested complete native API dismantling'})
    write(DEST/'source-migration.json',{'testDiagnosticChanges':prior['testDiagnosticChanges']+[
        {'path':PROBE,'calls':1,'before':hashlib.sha256(before).hexdigest().upper(),'after':hashlib.sha256(after).hexdigest().upper()}],
        'priorMigration':ref(OLD/'source-migration.json'),'userXamlSha256':user_hash})
    additional=old_config['additionalSourceInputs']+[{'path':TEST,'sha256':sha(ROOT/TEST)}]
    config={'state':'NATIVE_CURVE104_APP_QUALIFICATION','destination':str(DEST),'runId':RUN,'version':VERSION,
        'scope':ref(DEST/'resource-scope.json'),'reception':ref(DEST/'reception.json'),
        'additionalTestClasses':sorted(set(old_config['additionalTestClasses'])|{'NativeCurveMigrationSemanticsTests'}),
        'extraRuntimeClasses':['NativeCurveMigrationSemanticsTests'],'additionalSourceInputs':additional,
        'originalRuntime':{cfg:[ref(OLD/'validation1'/cfg/'affected.trx')] for cfg in ('Release','Debug')},
        'smokeTest':old_config['smokeTest']}
    for rows in config['originalRuntime'].values():
        for row in rows:pin(row)
    write(DEST/'config.json',config)
    (DEST/'probe-before.cs.txt').write_bytes(before);(DEST/'probe-after.cs.txt').write_bytes(after)
    props=ROOT/'Directory.Build.props';raw=props.read_bytes();token=old_config['version'].encode();assert raw.count(token)==1
    nuget=ROOT/'NuGet.Config';nuget_before=nuget.read_bytes();feed=str(OLD/'feed').encode();assert nuget_before.count(feed)==1
    props.write_bytes(raw.replace(token,VERSION.encode()));nuget.write_bytes(nuget_before.replace(feed,str(DEST/'feed').encode()))
    (ROOT/PROBE).write_bytes(after)
    write(DEST/'protection.json',{'paths':[str(DEST),str(OLD)],'cleanup':'NOT RUN: manual lock; no old alias access','deleted':0})
    print('Prepared explicit arc steps; retained original883 plus3 new consumers; no application execution yet',flush=True)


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
                '-Manifest',str(manifest),'-Output',str(output),'-IncludeCurveFactories'],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT).returncode
        assert code==0;data=read(output)
        assert len(data['assemblies'])==55 and not data['retiredFactoryReferences'] and not data['directOcctImports'] and not data['productFixtureLeaks']
        audits.append(ref(output));counts[cfg]=read(attempt/cfg/'case-preservation.json');assert counts[cfg]=={'original':883,'additional':3,'total':886}
    assert sha(USER_XAML)==read(DEST/'source-migration.json')['userXamlSha256']
    local=ROOT/'.local/evidence'/RUN;assert local.exists()
    write(local/'replay-inputs.json',{'persistent':[ref(DEST/name) for name in ('config.json','reception.json','resource-scope.json')],
        'compiledInputs':ref(attempt/'compiled-inputs.json'),'rebuildRequiredAfterCleanup':True})
    write(local/'qualification.json',{'schema':1,'runId':RUN,'outcome':'Passed','scope':ref(DEST/'resource-scope.json'),
        'sdkReception':ref(DEST/'reception.json'),'terminal':ref(attempt/'terminal.json'),'projects':55,'runtimeCases':counts,
        'metadata':audits,'retiredFactoryTargets':15,'fullRegression':'NOT RUN','desktop':'NOT RUN','model':'NOT RUN','AFComplete':False,
        'cleanup':'NOT RUN: manual lock','replay':{'command':'Use pinned curve104 config/source in a new owned G run; restore/build both configurations and rerun original883 plus3 consumers',
        'inputs':[ref(local/'replay-inputs.json')]}})
    write(DEST/'resource-return.json',{'state':'APP_CURVE104_TERMINAL_RETURNED','scope':ref(DEST/'resource-scope.json'),
        'qualification':ref(local/'qualification.json'),'fresh0':shared.idle(),'sdkHeavyAllowed':False,'rootHeavyAllowed':False,'nextScopeRequired':True})
    print('App55 R/D,886 cases each and55 metadata each zero15 retired references PASS; full application NOT RUN',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('action',choices=['receive','prepare','finalize'])
    parser.add_argument('--identity-sha');parser.add_argument('--return-sha');args=parser.parse_args()
    if args.action=='receive':
        assert args.identity_sha and args.return_sha;receive(args.identity_sha,args.return_sha)
    else:{'prepare':prepare,'finalize':finalize}[args.action]()
