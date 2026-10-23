"""Run isolated real app builds and headless affected tests; retain every attempt."""
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
from collections import Counter

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[2]
DEST = Path('G:/proCache/Cadoryx/persistent/native-primitives98-001')
REQUAL = None
if os.environ.get('CADORYX_PRIMITIVE_REQUAL_CONFIG'):
    config_path=Path(os.environ['CADORYX_PRIMITIVE_REQUAL_CONFIG'])
    assert config_path.is_relative_to(Path('G:/proCache/Cadoryx/persistent')) and '..' not in config_path.parts
    assert hashlib.sha256(config_path.read_bytes()).hexdigest().upper()==os.environ['CADORYX_PRIMITIVE_REQUAL_CONFIG_SHA']
    REQUAL=json.loads(config_path.read_text())
    assert REQUAL['state'] in ('NATIVE_RETIREMENT99_APP_REQUALIFICATION', 'NATIVE_TOPOLOGY102_APP_QUALIFICATION', 'NATIVE_CURVE104_APP_QUALIFICATION','NATIVE_INTERPOLATE106_APP_QUALIFICATION','NATIVE_CONSTRUCTION108_APP_QUALIFICATION','NATIVE_CONSTRUCTION109_APP_QUALIFICATION')
    DEST=Path(REQUAL['destination'])
    assert DEST.is_relative_to(Path('G:/proCache/Cadoryx/persistent')) and '..' not in DEST.parts
SOURCE = DEST / sys.argv[1] / 'source'
BUILD = Path('G:/proCache/Cadoryx/runs') / (REQUAL['runId'] if REQUAL else 'af-native-primitives98-001') / 'build' / sys.argv[1]
DOTNET = Path('G:/proCache/Cadoryx/persistent/toolchains/dotnet10-401/runtime/dotnet.exe')
SDK_TOOLS = Path('C:/Users/yoiri/source/repos/OcctSharp/OcctSharp/tools/PrimitiveMakerExecution')
sys.path.insert(0, str(SDK_TOOLS))
from processes import processes, heavy_consumers, descendants, selected_modules
sys.path.insert(0,str(ROOT/'tools/NativePrimitiveMigration'))
from prepare import actual_test_class


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()


def save(path, data):
    path.write_text(json.dumps(data, indent=2)+'\n')


def main():
    attempt = DEST / sys.argv[1]
    attempt.mkdir()  # Never overwrite a failed attempt.
    SOURCE.mkdir()
    BUILD.mkdir()
    commands = []
    try:
        assert sha(DOTNET) == '21A46F1E5235CF4E844B9DE5429F0E198B9C97A41F0503A66442F1D639CA3EE6'
        scope = json.loads((DEST/'resource-scope.json').read_text())
        if REQUAL:
            assert sha(Path(REQUAL['scope']['path']))==REQUAL['scope']['sha256']
            assert sha(Path(REQUAL['reception']['path']))==REQUAL['reception']['sha256']
            assert scope['version']==REQUAL['version']
        assert scope['rootHeavyAllowed'] and not scope['sdkHeavyAllowed'] and not scope['desktopAllowed']
        assert not (DEST/'resource-return.json').exists()
        rows = processes()
        assert not heavy_consumers(rows), 'Another heavy consumer is active'
        save(attempt/'fresh-zero.json', {'processes': rows, 'heavy': []})
        baseline = json.loads((ROOT/'.local/evidence/af-preview-context97-001/preparation.json').read_text(encoding='utf-8-sig'))
        for row in baseline['rootSource']:
            path = ROOT/row['path']
            if path.is_file():
                target = SOURCE/row['path']
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(path, target)
        for path in (ROOT/'tools/NativePrimitiveMigration').iterdir():
            if path.is_file():
                (SOURCE/'tools/NativePrimitiveMigration').mkdir(parents=True, exist_ok=True)
                shutil.copyfile(path, SOURCE/'tools/NativePrimitiveMigration'/path.name)
        for row in (REQUAL or {}).get('additionalSourceInputs', []):
            name=Path(row['path'])
            assert name.is_relative_to(Path('Cadoryx.Tests')) and '..' not in name.parts and name.suffix=='.cs'
            assert sha(ROOT/name)==row['sha256'], 'Additional source changed'
            target=SOURCE/name;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(ROOT/name,target)
        if REQUAL and REQUAL['state'] in ('NATIVE_TOPOLOGY102_APP_QUALIFICATION','NATIVE_CURVE104_APP_QUALIFICATION','NATIVE_INTERPOLATE106_APP_QUALIFICATION','NATIVE_CONSTRUCTION108_APP_QUALIFICATION','NATIVE_CONSTRUCTION109_APP_QUALIFICATION'):
            folder={'NATIVE_CURVE104_APP_QUALIFICATION':'NativeCurveMigration','NATIVE_TOPOLOGY102_APP_QUALIFICATION':'NativeTopologyMigration','NATIVE_INTERPOLATE106_APP_QUALIFICATION':'NativeInterpolateMigration','NATIVE_CONSTRUCTION108_APP_QUALIFICATION':'NativeConstructionMigration','NATIVE_CONSTRUCTION109_APP_QUALIFICATION':'NativeConstructionRetirement'}[REQUAL['state']]
            sys.path.insert(0, str(ROOT/'tools'/folder))
            from runtime_contract import check_cases
            for row in scope['tools'] + scope['frozenTools']:
                assert sha(Path(row['path'])) == row['sha256'], 'Frozen qualification tool changed'
        projects = baseline['projects'] + ['tools/ExchangeOccurrenceProbe/ExchangeOccurrenceProbe.csproj']
        assert len(projects) == len(set(projects)) == 55
        solution = ET.Element('Solution')
        for project in projects:
            ET.SubElement(solution, 'Project', Path=project)
        ET.ElementTree(solution).write(SOURCE/'NativePrimitiveProjects.slnx', encoding='utf-8', xml_declaration=True)
        raw = Path(baseline['rawProgramSource'])
        raw_ref = next(r for r in baseline['generatedInputs'] if r['path'] == str(raw))
        assert sha(raw) == raw_ref['sha256']
        shutil.copyfile(raw, attempt/'RawProgram.cs')
        reception = json.loads((DEST/'reception.json').read_text())
        for row in reception['packages']:
            assert sha(DEST/'feed'/Path(row['path']).name) == row['sha256']
        env = os.environ.copy()
        temp = BUILD/'temp'
        temp.mkdir(exist_ok=True)
        env.update(TEMP=str(temp), TMP=str(temp), DOTNET_ROOT=str(DOTNET.parent),
                   DOTNET_CLI_UI_LANGUAGE='en-US', DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1',
                   MSBUILDDISABLENODEREUSE='1', NUGET_PACKAGES=str(DEST/'nuget'))
        if REQUAL:
            for key,folder in [('DOTNET_CLI_HOME','cli'),('NUGET_HTTP_CACHE_PATH','http'),('NUGET_PLUGINS_CACHE_PATH','plugins'),('NUGET_SCRATCH','scratch')]:
                env[key]=str(DEST/'cache'/folder)
        if REQUAL and REQUAL['state'] in ('NATIVE_CONSTRUCTION108_APP_QUALIFICATION','NATIVE_CONSTRUCTION109_APP_QUALIFICATION'):
            expected_payload=Path(REQUAL['fromProductExpected']['path'])
            assert expected_payload==DEST/'from-product-expected-payload.json' and sha(expected_payload)==REQUAL['fromProductExpected']['sha256']
            env.update(CADORYX_FROM_PRODUCT_ARTIFACTS=str(attempt/'from-product'),
                       CADORYX_FROM_PRODUCT_EXPECTED_PAYLOAD=str(expected_payload))
        common = ['--artifacts-path', str(BUILD), '--disable-build-servers',
                  '-p:RawProgramSource='+str(attempt/'RawProgram.cs')]

        def run(name, args, native=False):
            out, err = attempt/(name+'.stdout.log'), attempt/(name+'.stderr.log')
            print('START '+name, flush=True)
            observation = None
            with out.open('xb') as stdout, err.open('xb') as stderr:
                process = subprocess.Popen([str(DOTNET), *args], cwd=SOURCE, env=env, stdout=stdout, stderr=stderr)
                while process.poll() is None:
                    if native and observation is None:
                        snapshot = processes()
                        own = descendants(snapshot, process.pid)
                        for child in snapshot:
                            if child['pid'] not in own or child['name'].lower() != 'testhost.exe':
                                continue
                            try:
                                candidate = selected_modules(child['pid'], reception['native62'])
                                if len(candidate['native']) == 62:
                                    for item in candidate['native']:
                                        assert item['sha256'] == reception['native62'][item['name']]
                                        assert Path(item['path']).parent == BUILD/'bin/Cadoryx.Tests'/name.rsplit('-',1)[-1].lower()/'occt'
                                    observation = candidate
                                    save(attempt/(name+'-modules.json'), observation)
                            except (OSError, ValueError):
                                pass
                    time.sleep(.05 if native and observation is None else .25)
                code = process.wait()
            row = {'name': name, 'args': args, 'exitCode': code, 'stdout': str(out),
                   'stdoutSha256': sha(out), 'stderr': str(err), 'stderrSha256': sha(err)}
            commands.append(row)
            save(attempt/(name+'-exit.json'), row)
            print('END '+name+' '+str(code), flush=True)
            assert code == 0, name+' naturally failed; see retained logs'
            if name.startswith('build'):
                log = out.read_text(encoding='utf-8-sig')
                assert '0 Warning(s)' in log and '0 Error(s)' in log
            if native:
                assert observation is not None, 'No complete own62 actual module observation'

        run('restore', ['restore', 'NativePrimitiveProjects.slnx', '--force-evaluate', '--configfile', str(SOURCE/'NuGet.Config'), *common])
        locks = []
        for project in projects:
            lock = SOURCE/Path(project).parent/'packages.lock.json'
            if not lock.exists():
                continue
            old_path = ROOT/lock.relative_to(SOURCE)
            old = json.loads(old_path.read_text(encoding='utf-8-sig')) if old_path.exists() else None
            new = json.loads(lock.read_text(encoding='utf-8-sig'))
            for framework, entries in new['dependencies'].items():
                for key, value in entries.items():
                    if key.startswith('OcctSharp'):
                        assert value['resolved'] == reception['version']
                    elif old and key in old['dependencies'].get(framework, {}):
                        before = json.loads(json.dumps(old['dependencies'][framework][key]))
                        after = json.loads(json.dumps(value))
                        for entry in (before, after):
                            for dep in list(entry.get('dependencies', {})):
                                if dep.startswith('OcctSharp'):
                                    entry['dependencies'].pop(dep)
                        assert before == after, 'Unrelated dependency changed: '+key
            locks.append({'path': lock.relative_to(SOURCE).as_posix(), 'sha256': sha(lock)})
        save(attempt/'restored-locks.json', locks)
        inputs = []
        for path in SOURCE.rglob('*'):
            if path.is_file():
                inputs.append({'path': path.relative_to(SOURCE).as_posix(), 'sha256': sha(path)})
        save(attempt/'compiled-inputs.json', {'projects': projects, 'inputs': inputs})
        migration = json.loads((DEST/'source-migration.json').read_text())
        classes = set()
        for row in migration['testDiagnosticChanges']:
            if not row['path'].startswith('Cadoryx.Tests/'):
                continue
            classes.add(actual_test_class((SOURCE/row['path']).read_text(encoding='utf-8-sig')))
        classes |= {'ViewportPreviewResourceTests', 'HoleTests', 'ModeledMetricThreadTests',
                    'MetricThreadIntegrationTests', 'M8SolidHandleTests', 'ExtrusionTests'}
        if REQUAL:
            classes |= set(REQUAL['additionalTestClasses'])
        test_filter = '|'.join('FullyQualifiedName~Cadoryx.Tests.'+name+'.' for name in sorted(classes))
        save(attempt/'test-scope.json', {'classes': sorted(classes), 'filter': test_filter,
            'scope': 'Affected original headless test classes, unchanged assertions; full regression/model/window NOT RUN'})
        results = []
        for cfg in ('Release', 'Debug'):
            run('build-main-'+cfg, ['build', 'Cadoryx.slnx', '-c', cfg, '--no-restore',
                                   '-m:1', '-p:UseSharedCompilation=false', '-p:TreatWarningsAsErrors=true', *common])
            frozen = BUILD/'bin/Cadoryx.Tests'/cfg.lower()
            run('build-'+cfg, ['build', 'NativePrimitiveProjects.slnx', '-c', cfg, '--no-restore',
                              '-m:1', '-p:UseSharedCompilation=false', '-p:TreatWarningsAsErrors=true',
                              '-p:FrozenCadoryx='+str(frozen), *common])
            output = BUILD/'bin/Cadoryx.Tests'/cfg.lower()
            for name, expected in reception['managed13'].items():
                assert sha(output/name) == expected
            for name, expected in reception['native62'].items():
                assert sha(output/'occt'/name) == expected
            if REQUAL and REQUAL.get('smokeTest'):
                smoke_directory=attempt/(cfg+'-smoke')
                run('topology-smoke-'+cfg, ['vstest',str(output/'Cadoryx.Tests.dll'),
                    '/TestCaseFilter:FullyQualifiedName='+REQUAL['smokeTest'], '/Logger:trx;LogFileName=smoke.trx',
                    '/ResultsDirectory:'+str(smoke_directory)])
                smoke=ET.parse(smoke_directory/'smoke.trx')
                smoke_ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
                counts=smoke.find('.//t:Counters',smoke_ns).attrib
                assert int(counts['total'])==int(counts['passed'])==1 and int(counts['failed'])==int(counts['notExecuted'])==0
            run('test-'+cfg, ['vstest', str(output/'Cadoryx.Tests.dll'), '/TestCaseFilter:'+test_filter,
                              '/Logger:trx;LogFileName=affected.trx', '/ResultsDirectory:'+str(attempt/cfg)], native=True)
            trx = ET.parse(attempt/cfg/'affected.trx')
            ns = {'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
            counter = trx.find('.//t:Counters', ns).attrib
            assert int(counter['failed']) == 0 and int(counter['notExecuted']) == 0
            assert int(counter['total']) == int(counter['passed']) > 0
            if REQUAL:
                expected=Counter()
                for reference in REQUAL['originalRuntime'][cfg]:
                    assert sha(Path(reference['path']))==reference['sha256']
                    original=ET.parse(reference['path'])
                    expected.update(r.attrib['testName'] for r in original.findall('.//t:UnitTestResult',ns))
                current=Counter(r.attrib['testName'] for r in trx.findall('.//t:UnitTestResult',ns))
                if REQUAL['state'] in ('NATIVE_TOPOLOGY102_APP_QUALIFICATION','NATIVE_CURVE104_APP_QUALIFICATION','NATIVE_INTERPOLATE106_APP_QUALIFICATION','NATIVE_CONSTRUCTION108_APP_QUALIFICATION','NATIVE_CONSTRUCTION109_APP_QUALIFICATION'):
                    save(attempt/cfg/'case-preservation.json', check_cases(current, expected, REQUAL['extraRuntimeClasses']))
                else:
                    assert current==expected and sum(current.values())==REQUAL['expectedTestsPerConfiguration']
            results.append({'configuration': cfg, 'counters': counter, 'trxSha256': sha(attempt/cfg/'affected.trx')})
        # Lock-only sync, after both actual build/runtime configurations passed.
        for row in locks:
            shutil.copyfile(SOURCE/row['path'], ROOT/row['path'])
        assert sha(ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml') == migration['userXamlSha256']
        save(attempt/'terminal.json', {'state':'PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF', 'commands':commands,
            'projects':len(projects), 'results':results, 'sourceInputsSha256':sha(attempt/'compiled-inputs.json'),
            'fullRegression':'NOT RUN', 'desktop':'NOT RUN', 'model':'NOT RUN', 'fullSDK':'NOT RUN', 'AFComplete':False})
    except BaseException as error:
        save(attempt/'terminal.json', {'state':'FAILED_PRESERVED', 'error':repr(error), 'commands':commands})
        raise


if __name__ == '__main__':
    main()
