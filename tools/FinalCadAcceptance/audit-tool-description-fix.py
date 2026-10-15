"""Bind the preserved full failure and repaired original52 cases in both configurations."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import re
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[2]
stage = root / 'artifacts/af12-tool-description-fix1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p), sha256=sha(p))
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
results = lambda p: ET.parse(p).findall('.//t:UnitTestResult', ns)
freeze = read(root / 'artifacts/af-final87-12/freeze.json')
full_path = root / 'artifacts/af-final87-12/full-release-1/runtime.trx'
full = results(full_path)
assert len(full) == 7214 and Counter(r.attrib['outcome'] for r in full) == {'Passed':7209,'Failed':5}
classes = ('Cadoryx.Tests.AgentSuccessfulActionReceiptTests.','Cadoryx.Tests.AgentEmptyResponseRecoveryTests.')
failed = [r.attrib['testName'] for r in full if r.attrib['outcome'] == 'Failed']
assert all(n.startswith(classes) for n in failed)
configuration_results = []
for configuration in ('Release','Debug'):
    trx = stage / configuration.lower() / 'runtime.trx'
    rows = results(trx)
    expected = Counter(n for n in next(c for c in freeze['configurations'] if c['configuration']==configuration)['discoveredNames'] if n.startswith(classes))
    assert len(rows) == 52 and Counter(r.attrib['testName'] for r in rows) == expected
    assert all(r.attrib['outcome']=='Passed' for r in rows) and len({r.attrib['testId'] for r in rows}) == 52
    log = stage / f'build-{configuration.lower()}.log'
    text = log.read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in text and '0 Error(s)' in text
    configuration_results.append(dict(configuration=configuration, passed=52, trx=ref(trx), build=ref(log)))
for name in ('AgentSuccessfulActionReceiptTests.cs','AgentEmptyResponseRecoveryTests.cs'):
    assert sha(root / 'Cadoryx.Tests' / name) == sha(Path(freeze['workspace']) / 'Cadoryx.Tests' / name)
current = (stage / 'CadAgentToolset.cs').read_text(encoding='utf-8-sig')
prior = (root / 'artifacts/af-final87-11/workspace/Cadoryx.ViewModels/Toolboxes/CadAgentToolset.cs').read_text(encoding='utf-8-sig')
pattern = r'(Define\("cad_workspace", ")([^"\n]*)(", CadAgentWorkspaceTools.Schema\))'
old, new = re.search(pattern, prior), re.search(pattern, current)
assert old and new and len(old[2]) == len(new[2]) == 77
assert re.sub(pattern, r'\1DESCRIPTION\3', prior) == re.sub(pattern, r'\1DESCRIPTION\3', current)
out = stage / 'verification.json'
assert not out.exists(), 'Preserve previous audit'
record = dict(state='ORIGINAL_FULL_FIVE_FAILURES_PRESERVED_BOTH_REPAIRED52_PASSED',
    originalFull=dict(trx=ref(full_path), passed=7209, failed=5, exactFailedNames=failed),
    configurations=configuration_results, toolSource=ref(stage / 'CadAgentToolset.cs'),
    priorDescriptionCharacters=77, repairedDescriptionCharacters=77,
    originalTestsAndBudgetsModified=False, newCompleteRegressionVerified=False,
    newModelOrWindowVerified=False, actualNative62ForRepairRecorded=False, AFComplete=False)
out.write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Original full7209/5 preserved; repaired original52 pass both, same description cost/order baseline.')
