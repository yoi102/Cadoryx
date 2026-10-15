"""Audit exact local91 package consumers without restoring or running SDK code."""
from pathlib import Path
from datetime import datetime, timezone
from collections import Counter
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha, inspect_packages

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


def validate_preparation(prep):
    for row in prep['inputs']:
        copied = SDK / row['copy']
        assert sha(copied) == row['sha256']
        if 'source' not in row:
            continue
        source = Path(row['source'])
        assert sha(source) == row['sourceSha256']
        if row.get('publicSubset'):
            before = source.read_text(encoding='utf-8-sig')
            marker = '    [Fact]\n    public void ContextSnapshotParserRejectsTruncationTrailingAndInvalidHeader()'
            assert before.count(marker) == 1
            expected = before.split(marker)[0] + '}\n'
            expected = 'using OcctSharp;\n' + expected.replace('namespace OcctSharp.Runtime.Tests;', 'namespace D8.PublicPackage.Tests;').replace('class GeneratedDirectionalContextTests', 'class Context91PackageTests')
            assert copied.read_text(encoding='utf-8-sig') == expected
        elif row.get('identityOnlyAdjustment'):
            before = source.read_text(encoding='utf-8-sig')
            if source.name == 'FinalPackageIdentityTests.cs':
                assert before.count('new Version(1, 122)') == before.count('0.137.0') == 1
                expected = before.replace('new Version(1, 122)', 'new Version(1, 123)').replace('0.137.0', '0.138.0')
            else:
                assert source.name == 'FreshPackage.Tests.csproj' and before.count('8.0.1-preview.90') >= 2
                expected = before.replace('8.0.1-preview.90', '8.0.1-preview.91')
            assert copied.read_text(encoding='utf-8-sig') == expected
        else:
            assert source.read_bytes() == copied.read_bytes()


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


verification = BASE / 'public-consumers-1/verification-1.json'
data = read(verification)
assert data['packageVersion'] == '8.0.1-preview.91'
feed_path = checked(data['feedFreeze'])
payload = inspect_packages(feed_path.parent, read(feed_path)['packages'], data['packageVersion'])
prep_path = checked(data['preparation'])
prep = read(prep_path)
validate_preparation(prep)
received90 = read(ROOT / 'artifacts/d8-local90-public-reception1/verification.json')
old_verification = checked(received90['source'])
old = read(old_verification)
assert old['packageVersion'] == '8.0.1-preview.90'
assert len(data['configurations']) == 2 and {r['consumer'] for r in data['configurations']} == {'facade', 'modules'}
observations = []
for row in data['configurations']:
    kind = row['consumer']
    count, prior_count, cache_count, managed_count = (190, 185, 14, 13) if kind == 'facade' else (94, 89, 11, 10)
    current_trx = checked(row['trx'])
    old_row = next(r for r in old['configurations'] if r['consumer'] == kind)
    old_trx = checked(old_row['trx'])
    before, current = names(old_trx, prior_count), names(current_trx, count)
    assert not before - current and all(current[n] == v for n, v in before.items())
    assert row['retainedOriginalCases'] == prior_count and current - before == Counter(row['newD8PublicCases'])
    assert sum((current-before).values()) == 5
    assert all(n.startswith('D8.PublicPackage.Tests.Context91PackageTests.') for n in current-before)
    assert row['passed'] == count and row['failed'] == row['skipped'] == 0
    binding_path = checked(row['actualNative'])
    binding = read(binding_path)
    assert binding['independentlySelectedSource'] and binding['observed'] == binding['expectedPayloadDlls'] == len(binding['modules']) == 62
    assert {Path(r['path']).name: r['sha256'] for r in binding['modules']} == payload['native62']
    folder = BASE / 'public-consumers-1' / kind
    output = folder / 'bin/Release/net10.0/win-x64'
    for module in binding['modules']:
        assert Path(module['path']).parent.resolve() == (output / 'occt').resolve()
        assert sha(Path(module['source'])) == sha(Path(module['path'])) == module['sha256']
    project = ET.parse(folder / 'FreshPackage.Tests.csproj')
    assert not project.findall('.//ProjectReference')
    occt = [r for r in project.findall('.//PackageReference') if r.attrib['Include'].startswith('OcctSharp')]
    assert occt and all(r.attrib['Version'] == '[8.0.1-preview.91]' for r in occt)
    assert any(r.attrib['Include'] == 'OcctSharp' for r in occt) == (kind == 'facade')
    assert all('InternalsVisibleTo' not in p.read_text(encoding='utf-8-sig') for p in folder.glob('*.cs'))
    lock_path = checked(row['lock'])
    dependencies = [(n, d) for target in read(lock_path)['dependencies'].values() for n, d in target.items() if n.startswith('OcctSharp')]
    assert len(dependencies) == row['exactCachePackages'] == cache_count
    for name, dependency in dependencies:
        assert dependency['resolved'] == data['packageVersion']
        cached = folder / 'packages' / name.lower() / data['packageVersion'] / f'{name.lower()}.{data["packageVersion"]}.nupkg'
        assert sha(cached) == next(r['sha256'] for r in payload['packages'] if r['id'] == name)
    managed = {p.name: sha(p) for p in output.glob('OcctSharp*.dll')}
    assert len(managed) == row['managedOutputCount'] == managed_count
    assert all(payload['managed13'][n] == h for n, h in managed.items())
    assert ('OcctSharp.dll' not in managed) == (kind == 'modules')
    assert row['noSourceProjectReference'] and row['noFriend'] and row['noFacadeDll'] == (kind == 'modules')
    observations.append(dict(consumer=kind, passed=count, retained=prior_count, added=5, trx=ref(current_trx),
                             original90=ref(old_trx), actual62=ref(binding_path), lock=ref(lock_path),
                             exactCachePackages=cache_count, managedOutputs=managed_count))
out = ROOT / 'artifacts/d8-context91-public-reception1'
assert not out.exists(), 'Preserve immutable independent public-consumer audit'
out.mkdir()
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(), state='PUBLIC91_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED',
              source=ref(verification), preparation=ref(prep_path), feed=ref(feed_path), consumers=observations,
              packages=payload['packages'], managed13=payload['managed13'], native62=payload['native62'],
              coldQualificationAccepted=False, packageAccepted=False, rootRuntimeResumed=False, AFComplete=False)
(out / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Exact14 local91: facade190/modules94, old185/89 retained, new5 each, actual62/cache/managed bytes matched.')
