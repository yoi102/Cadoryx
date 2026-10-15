"""Audit the independent frozen-product analytic FromUntil probe, including failures."""
from pathlib import Path
from collections import Counter
from datetime import datetime, timezone
import hashlib
import itertools
import json
import re
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
STAGE = ROOT / 'artifacts/d8-analytic-from-lifecycle1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=p.relative_to(ROOT).as_posix(), sha256=sha(p))
prep = read(STAGE / 'source-preparation2.json')
freeze_path = Path(prep['applicationFreeze']['path'])
assert sha(freeze_path) == prep['applicationFreeze']['sha256']
freeze = read(freeze_path)
assert freeze['version'] == '8.0.1-preview.91'
for row in prep['sources']:
    assert sha(Path(row['path'])) == row['sha256']
terminal = read(STAGE / 'both-exit2.json')
assert terminal['state'] == 'ANALYTIC27_BOTH_ACTUAL_TERMINAL_REQUIRES_INDEPENDENT_AUDIT'
assert len(terminal['configurations']) == 2
expected = Counter(itertools.product(range(3), ('plane', 'sphere', 'cylinder'), ('disk', 'annulus', 'island')))
native = {r['name'].lower(): r['sha256'] for r in freeze['native62']}
assert len(native) == 62
sdk = {r['name']: r['sha256'] for r in freeze['managed13']}
assert len(sdk) == 13
configs = []
for config in freeze['configurations']:
    label = config['configuration']
    folder = STAGE / f'runtime-{label.lower()}-2'
    outcome, build = read(folder / 'exit.json'), read(folder / 'build-exit.json')
    assert build['exitCode'] == 0 and not build['productionRebuilt']
    build_log=(folder / 'build.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in build_log and '0 Error(s)' in build_log
    assert build['configuration'] == outcome['configuration'] == label
    app = Path(config['candidate'])
    assert Path(build['frozenApp']) == app
    for row in config['appPayload']:
        assert sha(app / row['path']) == row['sha256']
    tree = ET.parse(folder / 'analytic.trx').getroot()
    ns = {'t': tree.tag.split('}')[0].strip('{')}
    results = tree.findall('.//t:UnitTestResult', ns)
    assert len(results) == len({r.attrib['testId'] for r in results}) == 27
    cases = []
    for result in results:
        name = result.attrib['testName']
        match = re.search(r'operation: (\d+), kind: "(plane|sphere|cylinder)", family: "(disk|annulus|island)"', name)
        assert match, name
        cases.append((int(match[1]), match[2], match[3]))
        assert result.attrib['outcome'] in ('Passed', 'Failed')
    assert Counter(cases) == expected
    passed = sum(r.attrib['outcome'] == 'Passed' for r in results)
    assert outcome['exitCode'] == (0 if passed == 27 else 1)
    records = []
    for case_folder in folder.iterdir():
        if not case_folder.is_dir() or not re.match(r'^[012]-(plane|sphere|cylinder)-(disk|annulus|island)-', case_folder.name):
            continue
        success_path, failure_path = case_folder / 'result.json', case_folder / 'failure.json'
        assert success_path.exists() != failure_path.exists()
        path = success_path if success_path.exists() else failure_path
        data = read(path)
        case = data['operation'], data['kind'], data['family']
        assert case in expected
        actual_path = case_folder / 'actual-native.json'
        actual = read(actual_path)
        assert actual['observed'] == len(actual['modules']) == 62
        assert actual['pid'] == data['pid']
        assert actual['managed13'] and actual['productionFilesMatchFrozenApplication']
        assert Path(actual['frozen']) == app
        assert {m['name'].lower(): m['sha256'] for m in actual['modules']} == native
        loaded_folder = None
        for module in actual['modules']:
            module_path = Path(module['path'])
            assert module_path.parent.name == 'occt' and sha(module_path) == module['sha256']
            loaded_folder = module_path.parent.parent
        assert loaded_folder is not None
        for name, digest in sdk.items():
            assert sha(loaded_folder / name) == digest
        for production in app.glob('Cadoryx*.dll'):
            if production.name != 'Cadoryx.wpf.dll':
                assert sha(loaded_folder / production.name) == sha(production)
        if success_path.exists():
            assert data['undoRedo'] and data['nativeReplay'] and data['saveReopen']
            assert abs(data['expected'] - data['actual']) <= 1e-6
        else:
            assert data['snapshotUnchanged']
            assert data['generationBefore'] == data['generationAfter']
            assert data['assetsBefore'] == data['assetsAfter']
        records.append(dict(case=case, passed=success_path.exists(), result=ref(path), actualNative62=ref(actual_path),
                            error=None if success_path.exists() else data['error']))
    assert Counter(tuple(r['case']) for r in records) == expected
    assert sum(r['passed'] for r in records) == passed
    configs.append(dict(configuration=label, passed=passed, failed=27-passed, skipped=0,
                        terminal=ref(folder / 'exit.json'), trx=ref(folder / 'analytic.trx'), cases=records))
record = dict(recordedUtc=datetime.now(timezone.utc).isoformat(), state='ANALYTIC_FROMUNTIL_ACTUAL_LIFECYCLE_OUTCOMES_AUDITED',
              freeze=ref(freeze_path), sourcePreparation=ref(STAGE / 'source-preparation2.json'), configurations=configs,
              allPassed=all(c['passed'] == 27 for c in configs), productionRebuilt=False,
              originalVolumeToleranceMm3=1e-6, positiveNativeRejectionsCountAsFailures=True, AFComplete=False)
out = ROOT / 'capability-evidence/diagnostics/af-final87/candidate21-analytic-lifecycle-verification.json'
assert not out.exists(), 'Preserve prior independent audit'
out.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print(json.dumps({c['configuration']: dict(passed=c['passed'], failed=c['failed']) for c in configs}))
