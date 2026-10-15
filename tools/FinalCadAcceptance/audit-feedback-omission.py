"""Bind the actual full failure and exact-test-assembly Agent-only repair results."""
from pathlib import Path
from collections import Counter
from datetime import datetime, timezone
import hashlib
import json
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
stage = ROOT / 'artifacts/f5-feedback-omission-1'
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
ref = lambda path: dict(path=path.relative_to(ROOT).as_posix(), sha256=sha(path))
def results(path):
    root = ET.parse(path).getroot()
    rows = root.findall('.//t:UnitTestResult', {'t': root.tag.split('}')[0].strip('{')})
    assert len({row.attrib['executionId'] for row in rows}) == len(rows)
    return rows
prep = read(stage / 'preparation.json')
freeze_path = Path(prep['freeze']['path'])
assert sha(freeze_path) == prep['freeze']['sha256']
freeze = read(freeze_path)
failed_folder = freeze_path.parent / 'full-release-1'
terminal = read(failed_folder / 'exit.json')
assert terminal['exitCode'] == 1 and not terminal['STEP24Retried'] and terminal['actualNativeBinding']
rows = results(failed_folder / 'runtime.trx')
config = next(row for row in freeze['configurations'] if row['configuration'] == 'Release')
expected = Counter(config['discoveredNames']) - Counter(freeze['deferredNames'])
assert Counter(row.attrib['testName'] for row in rows) == expected and len(rows) == 7190
assert Counter(row.attrib['outcome'] for row in rows) == {'Passed': 7188, 'Failed': 2}
failures = {row.attrib['testName'] for row in rows if row.attrib['outcome'] == 'Failed'}
assert failures == {f'Cadoryx.Tests.AgentSuccessfulActionReceiptTests.ExchangeThatCannotFitIsOmittedAsAWholeWithTruthfulContextMetadata(aggressive: {value})' for value in ('True', 'False')}
binding_path = failed_folder / 'loaded-native.json'
binding = read(binding_path)
assert len(binding['native']) == 62
assert {row['name']: row['sha256'] for row in binding['native']} == {row['name']: row['sha256'] for row in freeze['native62']}
for row in binding['native']:
    path = Path(row['path'])
    assert path.parent == Path(config['testDirectory']) / 'occt' and sha(path) == row['sha256']
for row in prep['sources']:
    for key in ('original', 'copied'):
        assert sha(Path(row[key]['path'])) == row[key]['sha256']
for row in prep['originalTestSources']:
    path = Path(row['path'])
    assert sha(path) == row['sha256'] == sha(ROOT / 'Cadoryx.Tests' / path.name)
outcomes = []
for suite, count in (('runtime', 8), ('expanded', 32)):
    receipts = read(stage / ('run-exit.json' if suite == 'runtime' else 'expanded-exit.json'))
    assert {row['configuration'] for row in receipts} == {'Release', 'Debug'}
    for receipt in receipts:
        assert receipt['testExit'] == 0
        proof = next(row for row in prep['configurations'] if row['configuration'] == receipt['configuration'])
        output = Path(proof['output'])
        assert sha(output / 'Cadoryx.Agent.dll') == receipt['agentSHA256']
        assert sha(output / 'Cadoryx.Tests.dll') == receipt['testAssemblySHA256'] == proof['originalTestAssembly']['sha256']
        for row in proof['originalPayload']:
            if row['path'] != 'Cadoryx.Agent.dll':
                assert sha(output / row['path']) == row['sha256']
        log = stage / f"build-{receipt['configuration'].lower()}.log"
        text = log.read_text(encoding='utf-8-sig')
        assert '0 Warning(s)' in text and '0 Error(s)' in text
        assert not re.search(r'\b(?:warning|error)\s+[A-Z]+\d+', text, re.I)
        trx = Path(receipt['runtime']) / 'runtime.trx'
        actual = results(trx)
        assert len(actual) == count and all(row.attrib['outcome'] == 'Passed' for row in actual)
        names = Counter(row.attrib['testName'] for row in actual)
        assert failures <= set(names)
        assert sum(value for name, value in names.items() if name.startswith('Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.')) == 6
        if suite == 'expanded':
            original_names = Counter(name for name in config['discoveredNames'] if name.startswith(('Cadoryx.Tests.AgentSuccessfulActionReceiptTests.', 'Cadoryx.Tests.AgentLatestToolFeedbackRetentionTests.')) and 'RealNativeSheetReceiptSurvivesActualSourceReadsWithoutAdditionalEdits' not in name)
            assert names == original_names
        outcomes.append(dict(configuration=receipt['configuration'], suite=suite, passed=count, failed=0,
                             trx=ref(trx), unchangedOriginalTestAssembly=ref(output/'Cadoryx.Tests.dll'), rebuiltAgent=ref(output/'Cadoryx.Agent.dll')))
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(), state='ORIGINAL_TWO_OMISSION_FAILURES_REPAIRED_EXACT_FULL_TEST_ASSEMBLIES_BOTH8_AND32_PASS',
              failedCandidateFreeze=ref(freeze_path), failedFullTerminal=ref(failed_folder/'exit.json'),
              failedFullTrx=ref(failed_folder/'runtime.trx'), actualFailedFullNative62=ref(binding_path),
              failedFullPassed=7188, failedFullFailed=2, failedNames=sorted(failures),
              exactSTEP24NotExecuted=True, failedCandidateDebugNotRun=True, preparation=ref(stage/'preparation.json'),
              outcomes=outcomes, originalTestSources=prep['originalTestSources'], originalAssertionsOrBudgetsChanged=False,
              repairedFullApplicationOrProviderAccepted=False, nativeOrDesktopAcceptance=False, AFComplete=False)
target = ROOT / 'capability-evidence/diagnostics/f5-feedback-omission/verification.json'
assert not target.exists()
target.parent.mkdir(parents=True, exist_ok=True)
target.write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Original full Release7188/2 retained; exact original test DLLs with only rebuilt Agent pass both8 and32; full replacement application pending.')
