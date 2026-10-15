"""Check source-level tool metadata invariants; no model success is inferred."""
from pathlib import Path
import hashlib
import json
import math
import re
import shutil

root = Path(__file__).resolve().parents[2]
original = root / 'artifacts/af-final87-11/workspace/Cadoryx.ViewModels/Toolboxes/CadAgentToolset.cs'
current = root / 'Cadoryx.ViewModels/Toolboxes/CadAgentToolset.cs'
before, after = (p.read_text(encoding='utf-8-sig') for p in (original,current))
pattern = r'(Define\("(cad_workspace|cad_drawing)", ")([^"\n]*)(")'
old = {m[2]:m[3] for m in re.finditer(pattern,before)}
new = {m[2]:m[3] for m in re.finditer(pattern,after)}
assert set(old) == set(new) == {'cad_workspace','cad_drawing'}
assert re.sub(pattern,r'\1DESCRIPTION\4',before) == re.sub(pattern,r'\1DESCRIPTION\4',after)
rows = []
for name in sorted(old):
    assert old[name].isascii() and new[name].isascii()
    assert len(old[name]) == len(new[name]) == (77 if name=='cad_workspace' else 132)
    rows.append(dict(tool=name,priorCharacters=len(old[name]),currentCharacters=len(new[name]),
        priorEstimatedDescriptionTokens=math.ceil(len(old[name])/3.6),
        currentEstimatedDescriptionTokens=math.ceil(len(new[name])/3.6)))
assert 'list:action only' in new['cad_workspace']
assert new['cad_drawing'].startswith('contract: only action/type, no IDs.')
assert 'type+documentId+stateId' in new['cad_drawing'] and 'contract first' in new['cad_drawing']
out = root / 'artifacts/f5-contract-first-source1'
assert not out.exists(), 'Preserve previous source observation'
out.mkdir()
shutil.copyfile(current,out / current.name)
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
record = dict(state='TWO_TOOL_DESCRIPTION_SOURCE_COST_AND_ORDER_KEYS_PRESERVED_NOT_COMPILED_OR_MODEL_VERIFIED',
    original=dict(path=str(original),sha256=sha(original)),
    source=dict(path=str(out/current.name),sha256=sha(out/current.name)), descriptions=rows,
    otherToolsetSourceIdentical=True, schemasChanged=False,
    originalPromptOutputAndSafetyBudgetsChanged=False,
    compiled=False, originalModelVerified=False, AFComplete=False)
(out/'verification.json').write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print('Only two descriptions differ; original character/order/cost keys retained. Compilation/model replay still required.')
