"""Independently re-read terminal, source, binary, case and cleanup evidence."""
from collections import Counter
from pathlib import Path
import xml.etree.ElementTree as ET
import qualify_app as app


def cases(path, count):
    tree = ET.parse(path)
    ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
    rows = tree.findall('.//t:UnitTestResult', ns)
    counters = tree.find('.//t:Counters', ns).attrib
    assert len(rows) == int(counters['total']) == int(counters['passed']) == count
    assert int(counters['failed']) == int(counters['notExecuted']) == 0
    assert all(row.attrib['outcome'] == 'Passed' for row in rows)
    return Counter(row.attrib['testName'] for row in rows)


def main():
    dest = app.DEST
    returned = app.read(dest/'resource-return.json')
    assert returned['state'] == 'APP_INTERPOLATE106_TERMINAL_RETURNED'
    assert returned['nextScopeRequired'] and not returned['rootHeavyAllowed'] and not returned['sdkHeavyAllowed']
    assert returned['fresh0']['probeComplete'] and not returned['fresh0']['heavy']
    qualification = app.read(app.pin(returned['qualification']))
    terminal = app.read(app.pin(qualification['terminal']))
    assert terminal['state'] == 'PASSED_AFFECTED_APP_MIGRATION_NOT_FULL_AF'
    assert terminal['projects'] == qualification['projects'] == 55
    assert not qualification['AFComplete']
    commands = terminal['commands']
    expected = ['restore'] + [name+'-'+cfg for cfg in ('Release','Debug')
        for name in ('build-main','build','topology-smoke','test')]
    assert [row['name'] for row in commands] == expected
    for row in commands:
        assert row['exitCode'] == 0
        for key in ('stdout','stderr'):
            app.pin({'path': row[key], 'sha256': row[key+'Sha256']})
    attempt = dest/'validation1'
    inputs = app.read(attempt/'compiled-inputs.json')
    assert app.sha(attempt/'compiled-inputs.json') == terminal['sourceInputsSha256']
    for row in inputs['inputs']:
        assert app.sha(attempt/'source'/row['path']) == row['sha256']
    locks = app.read(attempt/'restored-locks.json')
    assert len(locks) == 55
    for row in locks:
        assert app.sha(app.ROOT/row['path']) == app.sha(attempt/'source'/row['path']) == row['sha256']
    config = app.read(dest/'config.json')
    reception = app.read(app.pin(qualification['sdkReception']))
    counts = {}
    for cfg in ('Release','Debug'):
        old = Counter()
        for row in config['originalRuntime'][cfg]:
            old.update(cases(app.pin(row), 886))
        current = cases(attempt/cfg/'affected.trx', 890)
        assert sum(old.values()) == 886 and not old-current
        extra = current-old
        assert sum(extra.values()) == 4
        assert all('Cadoryx.Tests.NativeInterpolateResultSemanticsTests.' in name for name in extra)
        cases(attempt/(cfg+'-smoke')/'smoke.trx', 1)
        counts[cfg] = {'original': 886, 'additional': 4, 'total': 890}
        assert counts[cfg] == qualification['runtimeCases'][cfg]
        metadata = app.read(app.pin(next(row for row in qualification['metadata'] if cfg in row['path'])))
        assert len(metadata['assemblies']) == 55
        for row in metadata['assemblies']:
            app.pin({'path': row['file'], 'sha256': row['sha256']})
        assert not any(metadata[key] for key in ('retiredFactoryReferences','directOcctImports','productFixtureLeaks'))
        build = Path('G:/proCache/Cadoryx/runs')/app.RUN/'build/validation1/bin/Cadoryx.Tests'/cfg.lower()
        for name, digest in reception['managed13'].items():
            assert app.sha(build/name) == digest
        for name, digest in reception['native62'].items():
            assert app.sha(build/'occt'/name) == digest
    delivery = app.read(dest/'delivery1/terminal.json')
    assert delivery['state'] == 'AUDITED_PASS' and delivery['naturalTerminal'] and not delivery['failure']
    assert delivery['fresh0']['probeComplete'] and not delivery['fresh0']['heavy']
    for step in delivery['steps']:
        app.pin(step['stdout']); app.pin(step['stderr']); assert step['naturalTerminal']
    cleanup = app.read(dest/'delivery1/cleanup.json')
    assert cleanup['plan'] == 'BLOCKED_BEFORE_SCAN_MANUAL_LOCK' and cleanup['deleted'] == 0
    assert cleanup['verify'] == cleanup['apply'] == 'NOT RUN'
    assert app.sha(app.USER_XAML) == app.read(dest/'source-migration.json')['userXamlSha256']
    assert not app.shared.idle()['heavy']
    output = dest/'independent-reception1.json'
    assert not output.exists()
    app.write(output, {'state': 'INDEPENDENTLY_RECEIVED_APP_INTERPOLATE106_NOT_FULL_AF',
        'qualification': returned['qualification'], 'return': app.ref(dest/'resource-return.json'),
        'delivery': app.ref(dest/'delivery1/terminal.json'), 'locks': 55, 'metadataEach': 55,
        'runtime': counts, 'nativeEach': 62, 'userXamlPreserved': True,
        'cleanup': cleanup['plan'], 'deleted': 0, 'fullApplication': 'NOT RUN', 'nextScopeRequired': True})
    print('Independently received app106: R/D890,55locks,55metadata each, own62; '+app.sha(output))


if __name__ == '__main__':
    main()
