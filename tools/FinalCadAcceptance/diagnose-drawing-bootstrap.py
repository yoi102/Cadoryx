"""Record the actual tool exchanges preceding original drawing exhaustion."""
from pathlib import Path
import hashlib
import json

root = Path(__file__).resolve().parents[2]
stage = root / 'artifacts/af-final87-11/provider-drawing-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
request_path = stage / 'wire-request-028.json'
response_path = stage / 'wire-response-028.json'
request, response = read(request_path), read(response_path)
exchanges = []
for message in request['messages']:
    for call in message.get('tool_calls', []):
        function = call['function']
        author = json.loads(function['arguments'])
        exchanges.append(dict(tool=function['name'], action=author.get('action'),
                              type=author.get('type'), callId=call['id']))
tool_results = []
for message in request['messages']:
    if message['role'] == 'tool':
        result = json.loads(message['content'])
        tool_results.append(dict(callId=message['tool_call_id'],
            success=result.get('success'), action=result.get('action'),
            offset=result.get('offset'), limit=result.get('limit'),
            completeSourceOffsets=[r['offset'] for r in result.get('contextPage', {}).get('completeSourceItems', [])]))
assert len(exchanges) == 2 and all(r['tool'] == 'cad_drawing' and r['action'] == 'inspect_sources' for r in exchanges)
assert [r['callId'] for r in exchanges] == [r['callId'] for r in tool_results]
assert all(r['success'] is True for r in tool_results)
assert 38 in tool_results[0]['completeSourceOffsets']
assert response['choices'][0]['finish_reason'] == 'length'
assert response['usage']['completion_tokens_details']['reasoning_tokens'] == 1024
record = dict(state='ORIGINAL_DRAWING_EXHAUSTION_PREAUTHOR_TOOL_EXCHANGES_OBSERVED',
    request=dict(path=str(request_path), sha256=sha(request_path)),
    response=dict(path=str(response_path), sha256=sha(response_path)),
    actualCalls=exchanges, actualResults=tool_results,
    contractCallInRetainedRequest=False, createCallInRetainedRequest=False,
    cylinderCompleteRowRetained=True, originalOutputBudget=1024,
    rootCauseProved=False, productFixVerified=False, AFComplete=False)
out = root / 'artifacts/af-final87-11/drawing-bootstrap-observation1.json'
assert not out.exists(), 'Preserve prior observation'
out.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Original request retains two native inspection calls and CylinderFace; no contract/create exchange.')
