"""Independently audit the natural app terminal and retain replay evidence."""
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
DEST = Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
RUN = 'af-native-primitives98-001'


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()


def ref(path):
    return {'path': str(path), 'sha256': sha(path)}


def main():
    attempt = DEST/'validation2'
    terminal = json.loads((attempt/'terminal.json').read_text())
    assert terminal['state'] == 'PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    assert terminal['projects'] == 55
    wpf = DEST/'wpf-completion1'
    wpf_terminal = json.loads((wpf/'terminal.json').read_text())
    assert wpf_terminal['state'] == 'PASSED_WPF_SOURCE_COMPLETION_AND_ALL55_METADATA'
    for command in wpf_terminal['commands']:
        assert command['exitCode']==0
        assert sha(wpf/(command['name']+'.stdout.log'))==command['stdoutSha256']
        assert sha(wpf/(command['name']+'.stderr.log'))==command['stderrSha256']
    wpf_inputs = json.loads((wpf/'source-inputs.json').read_text())
    for row in wpf_inputs['inputs']:
        assert sha(wpf/'source'/row['path']) == row['sha256']
    supplement=DEST/'partial-class-supplement1'
    supplement_terminal=json.loads((supplement/'terminal.json').read_text())
    assert supplement_terminal['state']=='PASSED_PARTIAL_CLASS_SUPPLEMENT'
    inputs = json.loads((attempt/'compiled-inputs.json').read_text())
    for row in inputs['inputs']:
        assert sha(attempt/'source'/row['path']) == row['sha256']
    for command in terminal['commands']:
        assert command['exitCode'] == 0
        assert sha(command['stdout']) == command['stdoutSha256']
        assert sha(command['stderr']) == command['stderrSha256']
    migration = json.loads((DEST/'source-migration.json').read_text())
    normalized = lambda b: b.replace(b'\r\n', b'\n')
    for row in migration['testDiagnosticChanges']:
        original = subprocess.check_output(['git','show','HEAD:'+row['path']],cwd=ROOT)
        current = (ROOT/row['path']).read_bytes()
        assert normalized(current.replace(b'NativePrimitiveFixtures.',b'ShapeFactory.')) == normalized(original)
        assert normalized(current) == normalized((attempt/'source'/row['path']).read_bytes())
    production = []
    for folder in ('Cadoryx.Kernel.Occt', 'Cadoryx.Rendering.Occt', 'Cadoryx.wpf'):
        names = subprocess.check_output(['git','ls-files',folder+'/*.cs'],cwd=ROOT,text=True).splitlines()
        for name in names:
            data = (ROOT/name).read_text(encoding='utf-8-sig')
            assert not re.search(r'ShapeFactory\.Create(?:Box|Sphere|Cylinder|Cone)\b',data)
            assert 'NativePrimitiveFixtures' not in data
            count = len(re.findall(r'BRepPrimAPIMake(?:Box|Sphere|Cylinder|Cone)\.Create\(',data))
            if count:
                production.append({'path':name, 'calls':count, 'sha256':sha(ROOT/name)})
                compiled_source = wpf/'source'/name if folder == 'Cadoryx.wpf' else attempt/'source'/name
                assert normalized((ROOT/name).read_bytes()) == normalized(compiled_source.read_bytes())
    assert len(production) == 15 and sum(p['calls'] for p in production) == 18
    reception = json.loads((DEST/'reception.json').read_text())
    for package in reception['packages']:
        assert sha(DEST/'feed'/Path(package['path']).name) == package['sha256']
    results = []
    ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
    for cfg in ('Release','Debug'):
        trx_path=attempt/cfg/'affected.trx'
        trx=ET.parse(trx_path)
        rows=trx.findall('.//t:UnitTestResult',ns)
        counters=trx.find('.//t:Counters',ns).attrib
        assert len(rows)==int(counters['total'])==int(counters['passed'])
        assert all(row.attrib['outcome']=='Passed' for row in rows)
        definitions={r.attrib['id']:r for r in trx.findall('.//t:UnitTest',ns)}
        assert all(row.attrib['testId'] in definitions for row in rows)
        supplemental_path=supplement/cfg/'supplement.trx'
        supplemental_result=next(r for r in supplement_terminal['results'] if r['configuration']==cfg)
        assert sha(supplemental_path)==supplemental_result['trxSha256']
        assert sha(supplement/(cfg+'-modules.json'))==supplemental_result['actualNative62Sha256']
        extra=ET.parse(supplemental_path).findall('.//t:UnitTestResult',ns)
        assert extra and all(row.attrib['outcome']=='Passed' for row in extra)
        assert not {r.attrib['testName'] for r in rows}&{r.attrib['testName'] for r in extra}
        supplemental_modules=json.loads((supplement/(cfg+'-modules.json')).read_text())
        assert {r['name']:r['sha256'] for r in supplemental_modules['native']}==reception['native62']
        module_path=attempt/('test-'+cfg+'-modules.json')
        modules=json.loads(module_path.read_text())
        assert {r['name']:r['sha256'] for r in modules['native']}==reception['native62']
        compiled_metadata=json.loads((wpf/('all55-'+cfg+'.json')).read_text())
        assert len(compiled_metadata['assemblies'])==55
        assert not compiled_metadata['retiredFactoryReferences']
        assert not compiled_metadata['directOcctImports'] and not compiled_metadata['productFixtureLeaks']
        results.append({'configuration':cfg,'passed':len(rows)+len(extra),'originalPassed':len(rows),
                        'partialClassSupplementPassed':len(extra),'failed':0,'skipped':0,
                        'trx':ref(trx_path),'actualNative62':ref(module_path),
                        'supplementTrx':ref(supplemental_path),'supplementActualNative62':ref(supplement/(cfg+'-modules.json')),
                        'all55CompiledReferences':ref(wpf/('all55-'+cfg+'.json'))})
    assert sha(ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml')==migration['userXamlSha256']
    source_zip=wpf/'qualified-source.zip'
    with zipfile.ZipFile(source_zip,'x',compression=zipfile.ZIP_DEFLATED) as archive:
        for row in wpf_inputs['inputs']:
            archive.write(wpf/'source'/row['path'],row['path'])
    evidence=ROOT/'.local/evidence'/RUN
    evidence.mkdir(parents=True,exist_ok=True)
    replay={
        'schema':1,'source':ref(source_zip),'compiledInputs':ref(attempt/'compiled-inputs.json'),
        'rawProgram':ref(attempt/'RawProgram.cs'),'reception':ref(DEST/'reception.json'),
        'resourceScope':ref(DEST/'resource-scope.json'),'terminal':ref(attempt/'terminal.json'),
        'wpfSourceOnlyDelta':ref(wpf/'source-inputs.json'),'wpfCompletion':ref(wpf/'terminal.json'),
        'partialClassSupplement':ref(supplement/'terminal.json'),
        'failedAttempt':ref(DEST/'validation1/terminal.json'),
        'metadataCaughtWpfOmissions':ref(attempt/'all55-compiled-negative-Release.json'),
        'tools':[ref(p) for p in sorted((ROOT/'tools/NativePrimitiveMigration').iterdir())
                 if p.is_file() and p.suffix in ('.py','.ps1','.cs')],
        'observerInputs':[ref(Path('C:/Users/yoiri/source/repos/OcctSharp/OcctSharp/tools/PrimitiveMakerExecution')/n)
                          for n in ('processes.py','contract.py')],
        'packages':[ref(DEST/'feed'/Path(r['path']).name) for r in reception['packages']],
        'production':production,'results':results}
    replay_path=evidence/'replay.json'
    assert not replay_path.exists()
    replay_path.write_text(json.dumps(replay,indent=2)+'\n')
    qualification={
        'schema':1,'runId':RUN,'outcome':'Passed','scope':'Exact98.7 thin primitive app migration:55 projects Release/Debug zero warnings/errors; affected original headless tests; own62 native modules; not full regression/A-F/desktop/model/SDK retirement qualification',
        'productionCalls':18,'productionFiles':15,'testSetupCalls':60,'diagnosticSetupCalls':115,
        'WpfRequalification':'Three WPF diagnostic sources only; native kernel/test sources unchanged. Separate WPF R/D compilation, complete final55 metadata checks; original real runtime evidence retained for unchanged kernel/test scope.',
        'results':results,'fullRegression':'NOT RUN','desktop':'NOT RUN','WPFSmokeRuntime':'NOT RUN','model':'NOT RUN','AFComplete':False,
        'cleanup':'NOT RUN manual-purge lock; deletion0; old artifacts untouched',
        'replay':{'command':'Restore qualified-source.zip into a NEW owned G DirectPhysical source scope, independently rehash exact14 retained98.7 packages and raw provider projection, restore exact locks with dotnet10.0.401, build root then all55 using own FrozenCadoryx output. Run the retained672-case filter plus disjoint actual FiniteSurfaceExtrusionTests supplement in Release/Debug and audit actual62 modules. WPF correction is only3 files with unchanged kernel/test sources; qualify its R/D build and final55 primary-assembly metadata. No desktop or old artifacts. See sealed replay.json for every source/package/tool/test identity.',
                  'inputs':[ref(replay_path)]}}
    path=evidence/'qualification.json'
    assert not path.exists()
    path.write_text(json.dumps(qualification,indent=2)+'\n')
    print(json.dumps({'qualification':ref(path),'results':results},indent=2))


if __name__=='__main__':
    main()
