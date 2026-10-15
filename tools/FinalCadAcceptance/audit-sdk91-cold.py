"""Audit one completed cold SDK91 configuration without executing its binaries."""
from pathlib import Path
from collections import Counter
import argparse
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha
from pe_export_evidence import named_exports

ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT.parent / 'OcctSharp'
BASE = SDK / 'OcctSharp/artifacts/d8-context-unit-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
ref = lambda p: dict(path=str(p), sha256=sha(p))


def checked(row):
    p = Path(row['path'])
    p = p if p.is_absolute() else SDK / p
    assert sha(p) == row['sha256'], p
    return p


def names(path, count):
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


parser = argparse.ArgumentParser()
parser.add_argument('--configuration', choices=['Release', 'Debug'], required=True)
args = parser.parse_args()
config, label = args.configuration, args.configuration.lower()
out = ROOT / f'artifacts/d8-context91-cold-{label}-reception1'
assert not out.exists(), 'Preserve previous audit'
main_path = ROOT / 'artifacts/d8-context91-main-both-reception1/verification.json'
main = next(r for r in read(main_path)['configurations'] if r['configuration'] == config)
results = {}
for kind, count, folder in [('generator', 463, f'cold-generator-full-{label}-1'),
                            ('runtime', 2470, f'cold-runtime-full-{label}-1')]:
    stage = BASE / folder
    terminal = read(stage / 'exit.json')
    assert terminal['exitCode'] == 0 and terminal['logSha256'] == sha(stage / 'output.log')
    trx, = (stage / 'results').glob('*.trx')
    assert names(trx, count) == names(checked(main['suites'][kind]['trx']), count)
    results[kind] = dict(passed=count, trx=ref(trx), terminal=ref(stage / 'exit.json'))
build = BASE / f'cold-build-{label}-1/exit.json'
assert read(build)['exitCode'] == 0
binding_path = BASE / f'cold-runtime-full-{label}-1/actual-loaded-native.json'
binding = read(binding_path)
assert binding['state'] == 'PASS_ACTUALLY_OBSERVED_MODULES' and binding['independentlySelectedSource']
assert binding['observed'] == binding['expectedPayloadDlls'] == len(binding['modules']) == 62
assert len({Path(r['path']).name for r in binding['modules']}) == 62
expected_dir = BASE / f'source-final-1/workspace/OcctSharp/tests/OcctSharp.Runtime.Tests/bin/{config}/net10.0/win-x64/occt'
for row in binding['modules']:
    assert Path(row['path']).parent.resolve() == expected_dir.resolve()
    assert sha(Path(row['path'])) == sha(Path(row['source'])) == row['sha256']
bridge, = [Path(r['path']) for r in binding['modules'] if Path(r['path']).name == 'OcctSharp.Native.dll']
main_binding = read(checked(main['actual62']))
old_bridge, = [Path(r['path']) for r in main_binding['modules'] if Path(r['path']).name == 'OcctSharp.Native.dll']
assert named_exports(bridge.read_bytes()) == named_exports(old_bridge.read_bytes())
out.mkdir()
(out / 'verification.json').write_text(json.dumps(dict(
    state='COLD_LOCAL91_CONFIGURATION_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED',
    configuration=config, mainAudit=ref(main_path), suites=results, build=ref(build),
    actualNative=ref(binding_path), exportsMatchMain=True, packageAccepted=False,
    rootRuntimeResumed=False, AFComplete=False), indent=2) + '\n', encoding='utf-8')
print(f'Cold {config}: Generator463 / Runtime2470, exact Main catalogues, actual62, exports match.')
