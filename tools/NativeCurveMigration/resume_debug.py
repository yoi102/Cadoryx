"""Recover an interrupted Debug test only after rechecking exact completed inputs.

The interrupted logs stay immutable. This runs the same complete filter into the
still-empty Debug result directory, with new command/module/exit evidence. It
never interprets a missing process, output or exit record as a passing result.
"""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

import qualify_app as app
from runtime_contract import check_cases

DEST = Path('G:/proCache/Cadoryx/persistent/native-curves104-001')
ATTEMPT = DEST/'validation1'
BUILD = Path('G:/proCache/Cadoryx/runs/af-native-curves104-001/build/validation1')
DOTNET = Path('G:/proCache/Cadoryx/persistent/toolchains/dotnet10-401/runtime/dotnet.exe')
NAMES = ('restore', 'build-main-Release', 'build-Release', 'topology-smoke-Release',
         'test-Release', 'build-main-Debug', 'build-Debug', 'topology-smoke-Debug')
NS = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}


def completed_command(root, name):
    row = app.read(root/(name+'-exit.json'))
    assert row['name'] == name and row['exitCode'] == 0
    for field in ('stdout', 'stderr'):
        assert app.sha(Path(row[field])) == row[field+'Sha256'], 'Completed log changed'
    if name.startswith('build'):
        log = Path(row['stdout']).read_text('utf-8-sig')
        assert '0 Warning(s)' in log and '0 Error(s)' in log
    return row


def cases(file, config, cfg):
    tree = ET.parse(file)
    counts = tree.find('.//t:Counters', NS).attrib
    assert int(counts['total']) == int(counts['passed']) > 0
    assert int(counts['failed']) == int(counts['notExecuted']) == 0
    names = [row.attrib['testName'] for row in tree.findall('.//t:UnitTestResult', NS)]
    assert len(names) == int(counts['total'])
    original = []
    for row in config['originalRuntime'][cfg]:
        original.extend(item.attrib['testName'] for item in ET.parse(app.pin(row)).findall('.//t:UnitTestResult', NS))
    preservation = check_cases(names, original, config['extraRuntimeClasses'])
    return {'configuration': cfg, 'counters': counts, 'trxSha256': app.sha(file)}, preservation


def main():
    assert not (ATTEMPT/'terminal.json').exists() and not (DEST/'resource-return.json').exists()
    assert not (ATTEMPT/'test-Debug-exit.json').exists()
    assert (ATTEMPT/'Debug').is_dir() and not list((ATTEMPT/'Debug').iterdir()), 'Do not overwrite partial results'
    config = app.read(DEST/'config.json')
    assert config['state'] == 'NATIVE_CURVE104_APP_QUALIFICATION'
    assert Path(config['destination']) == DEST and config['runId'] == 'af-native-curves104-001'
    scope = app.read(app.pin(config['scope']))
    assert scope['rootHeavyAllowed'] and not scope['sdkHeavyAllowed'] and not scope['desktopAllowed']
    for row in scope['tools'] + scope['frozenTools']:
        app.pin(row)
    reception = app.read(app.pin(config['reception']))
    assert reception['version'] == config['version'] == '8.0.1-preview.104.native-curves.5'
    for row in reception['packages']:
        assert app.sha(DEST/'feed'/Path(row['path']).name) == row['sha256']
    source = ATTEMPT/'source'
    inputs = app.read(ATTEMPT/'compiled-inputs.json')
    assert len(inputs['projects']) == 55
    for row in inputs['inputs']:
        assert app.sha(source/row['path']) == row['sha256'], 'Compiled source changed'
    commands = [completed_command(ATTEMPT, name) for name in NAMES]
    results, preservation = cases(ATTEMPT/'Release/affected.trx', config, 'Release')
    assert app.read(ATTEMPT/'Release/case-preservation.json') == preservation == {'original':883,'additional':3,'total':886}
    binaries = []
    for cfg in ('Release', 'Debug'):
        output = BUILD/'bin/Cadoryx.Tests'/cfg.lower()
        for name, digest in reception['managed13'].items():
            assert app.sha(output/name) == digest
        for name, digest in reception['native62'].items():
            assert app.sha(output/'occt'/name) == digest
        for project in inputs['projects']:
            path = Path(project)
            name = ET.parse(source/path).findtext('.//AssemblyName') or path.stem
            files = list((BUILD/'bin'/path.stem).glob(cfg.lower()+'*/'+name+'.dll'))
            assert len(files) == 1
            binaries.append(app.ref(files[0]))
    assert app.sha(DOTNET) == '21A46F1E5235CF4E844B9DE5429F0E198B9C97A41F0503A66442F1D639CA3EE6'
    assert app.sha(app.USER_XAML) == app.read(DEST/'source-migration.json')['userXamlSha256']
    fresh = app.shared.idle()
    recovery = ATTEMPT/'debug-recovery1'
    recovery.mkdir()  # No replay or overwrite of this recovery attempt.
    shutil.copyfile(Path(__file__), recovery/'resume_debug.py')
    prior = [app.ref(ATTEMPT/name) for name in ('test-Debug.stdout.log', 'test-Debug.stderr.log', 'test-Debug-modules.json')]
    app.write(recovery/'scope.json', {'state': 'INTERRUPTED_DEBUG_REEXECUTION_SAME_SOURCE_AND_BINARY',
        'interruptedExit': 'UNKNOWN: no terminal record, process absent; not accepted',
        'priorEvidence': prior, 'fresh0': fresh, 'config': app.ref(DEST/'config.json'),
        'compiledInputs': app.ref(ATTEMPT/'compiled-inputs.json'), 'binary110': binaries,
        'runner': app.ref(recovery/'resume_debug.py'), 'completedCommandsRechecked': NAMES,
        'authorization': 'User continue; complete original affected acceptance without changing inputs or assertions',
        'desktopAllowed': False, 'cleanupApplyAllowed': False})
    args = ['vstest', str(BUILD/'bin/Cadoryx.Tests/debug/Cadoryx.Tests.dll'),
        '/TestCaseFilter:'+app.read(ATTEMPT/'test-scope.json')['filter'],
        '/Logger:trx;LogFileName=affected.trx', '/ResultsDirectory:'+str(ATTEMPT/'Debug')]
    expected = commands[4]['args']
    assert args[0] == expected[0] and args[2:4] == expected[2:4]
    env = os.environ.copy()
    env.update(TEMP=str(BUILD/'temp'), TMP=str(BUILD/'temp'), DOTNET_ROOT=str(DOTNET.parent),
        DOTNET_CLI_UI_LANGUAGE='en-US', DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1',
        MSBUILDDISABLENODEREUSE='1', NUGET_PACKAGES=str(DEST/'nuget'))
    for key, folder in [('DOTNET_CLI_HOME', 'cli'), ('NUGET_HTTP_CACHE_PATH', 'http'),
                        ('NUGET_PLUGINS_CACHE_PATH', 'plugins'), ('NUGET_SCRATCH', 'scratch')]:
        env[key] = str(DEST/'cache'/folder)
    observation = None
    try:
        print('START exact Debug886 recovery; Release886 and both55 builds rechecked', flush=True)
        with (recovery/'stdout.log').open('xb') as out, (recovery/'stderr.log').open('xb') as err:
            process = subprocess.Popen([str(DOTNET), *args], cwd=source, env=env, stdout=out, stderr=err)
            app.write(recovery/'process.json', {'pid': process.pid, 'args': args})
            while process.poll() is None:
                if observation is None:
                    rows = app.shared.processes.processes()
                    own = app.shared.processes.descendants(rows, process.pid)
                    for child in rows:
                        if child['pid'] not in own or child['name'].lower() != 'testhost.exe':
                            continue
                        try:
                            candidate = app.shared.processes.selected_modules(child['pid'], reception['native62'])
                            if len(candidate['native']) == 62:
                                for row in candidate['native']:
                                    assert row['sha256'] == reception['native62'][row['name']]
                                    assert Path(row['path']).parent == BUILD/'bin/Cadoryx.Tests/debug/occt'
                                observation = candidate
                                app.write(recovery/'actual-modules.json', candidate)
                        except (OSError, ValueError):
                            pass
                time.sleep(.05 if observation is None else .25)
            code = process.wait()
        row = {'name': 'test-Debug-recovery1', 'args': args, 'exitCode': code,
            'stdout': str(recovery/'stdout.log'), 'stdoutSha256': app.sha(recovery/'stdout.log'),
            'stderr': str(recovery/'stderr.log'), 'stderrSha256': app.sha(recovery/'stderr.log'),
            'actualModules': app.ref(recovery/'actual-modules.json') if observation else None}
        app.write(recovery/'exit.json', row)
        assert code == 0 and observation is not None, 'Debug recovery failed; retain this attempt'
        for row_ref in binaries:
            app.pin(row_ref)
        for row_ref in prior:
            app.pin(row_ref)
        for row_source in inputs['inputs']:
            assert app.sha(source/row_source['path']) == row_source['sha256']
        debug_result, preservation = cases(ATTEMPT/'Debug/affected.trx', config, 'Debug')
        assert preservation == {'original':883,'additional':3,'total':886}
        app.write(ATTEMPT/'Debug/case-preservation.json', preservation)
        for lock in app.read(ATTEMPT/'restored-locks.json'):
            assert app.sha(source/lock['path']) == lock['sha256']
            shutil.copyfile(source/lock['path'], app.ROOT/lock['path'])
        assert app.sha(app.USER_XAML) == app.read(DEST/'source-migration.json')['userXamlSha256']
        app.write(recovery/'terminal.json', {'state': 'PASSED_EXACT_DEBUG_RECOVERY',
            'exit': app.ref(recovery/'exit.json'), 'cases': preservation,
            'actualModules': app.ref(recovery/'actual-modules.json'), 'binariesUnchanged': 110})
        app.write(ATTEMPT/'terminal.json', {'state': 'PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF',
            'commands': [*commands, row], 'projects': 55, 'results': [results, debug_result],
            'sourceInputsSha256': app.sha(ATTEMPT/'compiled-inputs.json'),
            'interruptedDebugRecovery': app.ref(recovery/'terminal.json'),
            'fullRegression': 'NOT RUN', 'desktop': 'NOT RUN', 'model': 'NOT RUN', 'fullSDK': 'NOT RUN', 'AFComplete': False})
        print('PASS Debug886 recovery; original interrupted logs preserved; full application NOT RUN', flush=True)
    except BaseException as error:
        app.write(recovery/'failure.json', {'state': 'FAILED_PRESERVED', 'error': repr(error)})
        raise


if __name__ == '__main__':
    main()
