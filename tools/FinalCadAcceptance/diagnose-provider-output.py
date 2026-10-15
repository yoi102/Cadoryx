"""Keep observed output exhaustion and workspace bootstrap schema evidence separate."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import json
import argparse

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('candidate', type=int)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p.resolve()), sha256=sha(p))
stage = ROOT / f'artifacts/af-final87-{args.candidate}'
rows = []
for scenario, numbers in [('drawing', [28]), ('workspace', [23, 24])]:
    for number in numbers:
        request_path = stage / f'provider-{scenario}-1/wire-request-{number:03}.json'
        response_path = stage / f'provider-{scenario}-1/wire-response-{number:03}.json'
        request, response = read(request_path), read(response_path)
        choice = response['choices'][0]
        assert choice['finish_reason'] == 'length'
        assert request['max_tokens'] == response['usage']['completion_tokens'] == 1024
        assert response['usage']['completion_tokens_details']['reasoning_tokens'] == 1024
        assert not choice['message']['content'] and not choice['message'].get('tool_calls')
        rows.append(dict(scenario=scenario, request=ref(request_path), response=ref(response_path),
                         usage=response['usage'], finishReason=choice['finish_reason'],
                         noCompleteToolCalls=True))
workspace = read(stage / 'provider-workspace-1/wire-request-023.json')
tool = next(t['function'] for t in workspace['tools'] if t['function']['name'] == 'cad_workspace')
assert tool['parameters']['required'] == ['action']
assert tool['parameters']['properties']['expected']['required'] == [
    'workspaceStateId', 'activeSessionId', 'documentId', 'stateId']
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
    state='ORIGINAL_PROVIDER_OUTPUT_EXHAUSTION_AND_OPTIONAL_BOOTSTRAP_SCHEMA_OBSERVED',
    candidate=args.candidate, exhaustedResponses=rows,
    workspaceListTopLevelExpectedRequired=False,
    expectedFieldsRequiredOnlyWhenExpectationProvided=True,
    originalToolDescription=tool['description'],
    productExplanationSource=ref(ROOT / 'Cadoryx.ViewModels/Toolboxes/CadAgentToolset.cs'),
    explanationChangeCompiled=False, actualModelFixVerified=False,
    outputBudgetChanged=False, identityGuardsChanged=False, AFComplete=False)
assert not args.output.exists(), 'Preserve immutable diagnosis'
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Original three exhausted responses preserved; list bootstrap requires only action. Model remediation unverified.')
