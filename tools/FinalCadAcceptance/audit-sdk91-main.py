"""Independently bind Main Release/Debug SDK91 results; no package acceptance."""
from pathlib import Path
from datetime import datetime, timezone
from collections import Counter
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha

ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT.parent / 'OcctSharp'
STAGE = SDK / 'OcctSharp/artifacts/d8-context-unit-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
ref = lambda p: dict(path=str(p), sha256=sha(p))


def checked(row):
    p = Path(row['path'])
    p = p if p.is_absolute() else SDK / p
    assert sha(p) == row['sha256'], p
    return p


def suite(path, count):
    tree = ET.parse(path).getroot()
    rows = tree.findall('.//{*}UnitTestResult')
    counters = tree.find('.//{*}Counters').attrib
    assert len(rows) == int(counters['total']) == int(counters['executed']) == int(counters['passed']) == count
    assert int(counters['failed']) == 0 and all(r.attrib['outcome'] == 'Passed' for r in rows)
    assert len({r.attrib['executionId'] for r in rows}) == count
    definitions = {r.attrib['id']: r for r in tree.findall('.//{*}UnitTest')}
    entries = {(r.attrib['testId'], r.attrib['executionId']) for r in tree.findall('.//{*}TestEntry')}
    # Dynamically enumerated xUnit theories share a method-level definition;
    # each execution still needs its own exact result/TestEntry pair.
    assert len(entries) == count and set(definitions) == {r.attrib['testId'] for r in rows}
    for identity, definition in definitions.items():
        assert definition.find('{*}Execution').attrib['id'] in {
            r.attrib['executionId'] for r in rows if r.attrib['testId'] == identity}
    for row in rows:
        attributes = row.attrib
        assert (attributes['testId'], attributes['executionId']) in entries
        definition = definitions[attributes['testId']]
        method = definition.find('{*}TestMethod')
        assert method is not None and method.attrib['className'] and method.attrib['name']
        assert method.attrib['codeBase'].lower().endswith('.dll')
        assert method.attrib['codeBase'].lower() == definition.attrib['storage'].lower()
        name = method.attrib['className'] + '.' + method.attrib['name']
        assert attributes['testName'] == name or attributes['testName'].startswith(name + '(')
    return Counter(r.attrib['testName'] for r in rows)


received90 = read(ROOT / 'artifacts/d8-sdk90-reception1/sdk-reception.json')
qualified90 = read(checked(received90['qualification']))
old_full_path = checked(qualified90['refs']['full-both-verification-1.json'])
old_full = read(old_full_path)
exports_path = ROOT / 'artifacts/d8-context91-api-export-reception1/verification.json'
exports = read(exports_path)
observations, names_by_config = [], {}
for config in ('Release', 'Debug'):
    label = config.lower()
    old_config = next(c for c in old_full['configurations'] if c['configuration'] == config)
    current_suites, inventories = {}, []
    for kind, count, old_count, attempt in (('generator', 463, 462, 1), ('runtime', 2470, 2464, 2 if config == 'Release' else 1)):
        folder = STAGE / f'{kind}-full-{label}-{attempt}'
        terminal_path = folder / 'exit.json'
        terminal = read(terminal_path)
        assert terminal['exitCode'] == 0 and terminal['logSha256'] == sha(folder / 'output.log')
        trx, = (folder / 'results').glob('*.trx')
        old_path = checked(old_config[kind]['trx'])
        before, current = suite(old_path, old_count), suite(trx, count)
        assert not before - current and all(current[n] == v for n, v in before.items())
        inventories.append(current)
        current_suites[kind] = dict(passed=count, retained=old_count, added=count-old_count,
                                    trx=ref(trx), original90=ref(old_path), terminal=ref(terminal_path))
    names_by_config[config] = inventories
    runtime_folder = STAGE / f'runtime-full-{label}-{2 if config == "Release" else 1}'
    binding_path = runtime_folder / 'actual-loaded-native.json'
    binding = read(binding_path)
    assert binding['state'] == 'PASS_ACTUALLY_OBSERVED_MODULES' and binding['independentlySelectedSource']
    assert binding['observed'] == binding['expectedPayloadDlls'] == len(binding['modules']) == 62
    assert len({Path(r['path']).name for r in binding['modules']}) == 62
    expected_dir = STAGE / f'workspace/OcctSharp/tests/OcctSharp.Runtime.Tests/bin/{config}/net10.0/win-x64/occt'
    for module in binding['modules']:
        assert Path(module['path']).parent.resolve() == expected_dir.resolve()
        assert sha(Path(module['path'])) == sha(Path(module['source'])) == module['sha256']
    exported = next(r for r in exports['peInventories'] if r['configuration'] == label)
    native_module, = [r for r in binding['modules'] if Path(r['path']).name == 'OcctSharp.Native.dll']
    assert native_module['sha256'] == exported['current']['sha256']
    checked(exported['current'])
    native_folder = STAGE / f'native-fixture-main-{label}-{2 if config == "Release" else 1}'
    native = read(native_folder / 'result.json')
    assert native['passedCases'] == 84 and not native['productionBridgeDllLoaded']
    assert read(native_folder / 'exit.json')['exitCode'] == 0
    lines = (native_folder / 'runtime.log').read_text().splitlines()
    runs = [l[4:] for l in lines if l.startswith('RUN ')]
    passes = [l[5:] for l in lines if l.startswith('PASS ')]
    assert runs == passes and len(runs) == len(set(runs)) == 84
    inputs_path = native_folder / 'inputs.json'
    inputs = read(inputs_path)
    assert sha(native_folder / 'source.cpp') == inputs['sourceSha256']
    assert inputs['bridgeSha256'] == native_module['sha256']
    observations.append(dict(configuration=config, suites=current_suites, actual62=ref(binding_path),
                             native84Result=ref(native_folder / 'result.json'), nativeInputs=ref(inputs_path),
                             actualBridgeMatchedExportAudit=True))
assert names_by_config['Release'] == names_by_config['Debug']

out = ROOT / 'artifacts/d8-context91-main-both-reception1'
assert not out.exists(), 'Preserve immutable Main audit'
out.mkdir()
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
              state='MAIN_LOCAL91_BOTH_GENERATOR463_RUNTIME2470_NATIVE84_ACTUAL62_INDEPENDENTLY_VERIFIED',
              old90Qualification=received90['qualification'], originalFull=ref(old_full_path),
              apiExports=ref(exports_path), configurations=observations,
              priorFailedRelease=ref(ROOT / 'artifacts/d8-context-runtime-first-failure-reception1/verification.json'),
              coldConfigurationsComplete=False, publicConsumersAccepted=False, packageAccepted=False,
              rootRuntimeResumed=False, AFComplete=False)
(out / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Main Release/Debug: Generator463, Runtime2470, native84, actual62; Cold/packages/application still separate.')
