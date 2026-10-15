"""Project the unchanged original workflows with raw HTTP response recording."""
from pathlib import Path
import datetime
import hashlib
import json
import sys
import argparse
import os

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/ArtifactRetention'))
from artifact_storage import require_artifact_storage
parser = argparse.ArgumentParser()
parser.add_argument('folder', type=Path)
parser.add_argument('--direct-physical', action='store_true')
parser.add_argument('--baseline', type=Path)
args = parser.parse_args()
storage = require_artifact_storage(ROOT, direct_physical=args.direct_physical)
original = ROOT / 'tools/CadAgentWorkflowProbe/Program.cs'
folder = Path(os.path.abspath(args.folder))
storage.reference(folder, artifacts_only=True)
if args.direct_physical:
    if not folder.is_relative_to(storage.cache / 'inputs'):
        raise ValueError('Direct projections belong in persistent cache inputs, never disposable build outputs')
    if args.baseline is None:
        raise ValueError('Direct projection requires the retained tracked original-source baseline')
    baseline = Path(os.path.abspath(args.baseline))
    if not baseline.is_relative_to(ROOT / 'capability-evidence'):
        raise ValueError('The original-source baseline must be retained repository evidence')
    storage.reference(baseline)
    frozen = json.loads(baseline.read_text(encoding='utf-8-sig'))
    rows = frozen['payload']
else:
    if args.baseline is not None:
        raise ValueError('--baseline is only for independent physical preparation')
    baseline = ROOT / 'artifacts/af1082-f5-d7-local87cu1-1/followup-preparation.json'
    frozen = json.loads(baseline.read_text(encoding='utf-8-sig'))
    rows = frozen['originalModelPromptAndAssertionSources']
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
sources = [original, ROOT / 'tools/CadAgentWorkflowProbe/DrawingProviderProbe.cs', ROOT / 'tools/CadAgentWorkflowProbe/WorkspaceProviderProbe.cs']
for source in sources:
    matches = [row for row in rows if row['path'] == source.relative_to(ROOT).as_posix()]
    if len(matches) != 1 or sha(source) != matches[0]['sha256']:
        raise ValueError('Original provider prompt/assertion source changed: ' + source.name)
assert not folder.exists(), 'Preserve every previous projection.'
old = original.read_bytes()
newline = b'\r\n' if b'\r\n' in old else b'\n'
wire_anchor = b'        return await base.SendAsync(request,token);'
wire_replacement = '''        var response=await base.SendAsync(request,token);
        if(request.Content is not null)
        {
            // This fixture handles only its owned synthetic workflow. Header
            // credentials/cookies are excluded; preserve actual response bytes.
            var body=await response.Content.ReadAsByteArrayAsync(token);
            await File.WriteAllBytesAsync(Path.Combine(output,$"wire-response-{number:D3}.json"),body,token);
            await File.WriteAllTextAsync(Path.Combine(output,$"wire-response-{number:D3}-status.json"),
                JsonSerializer.Serialize(new{statusCode=(int)response.StatusCode,bodyBytes=body.Length}),token);
        }
        if(request.Content is null&&request.Method==HttpMethod.Get&&
            request.RequestUri?.AbsolutePath.EndsWith("/api/v1/models",StringComparison.Ordinal)==true)
        {
            // Observe capability discovery made by the production client. This
            // recorder does not issue requests or alter a completion payload.
            int capabilityIndex=Directory.GetFiles(output,"reasoning-capability-*-response.json").Length+1;
            var body=await response.Content.ReadAsByteArrayAsync(token);
            await File.WriteAllBytesAsync(Path.Combine(output,$"reasoning-capability-{capabilityIndex:D3}-response.json"),body,token);
            await File.WriteAllTextAsync(Path.Combine(output,$"reasoning-capability-{capabilityIndex:D3}-status.json"),
                JsonSerializer.Serialize(new{statusCode=(int)response.StatusCode,bodyBytes=body.Length,
                    beforeCompletionOrdinal=number+1,method="GET",path=request.RequestUri.AbsolutePath}),token);
        }
        return response;'''.replace('\n', newline.decode()).encode()
chat_anchor = b'        var result=await real.CompleteAsync(request,token);await File.WriteAllTextAsync(Path.Combine(output,$"response-{index:D3}.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}),token);return result;'
chat_replacement = '''        try
        {
            var result=await real.CompleteAsync(request,token);
            await File.WriteAllTextAsync(Path.Combine(output,$"response-{index:D3}.json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}),token);
            return result;
        }
        catch(Exception error)
        {
            await File.WriteAllTextAsync(Path.Combine(output,$"response-{index:D3}-failure.json"),
                JsonSerializer.Serialize(new{type=error.GetType().FullName,message=error.Message}),CancellationToken.None);
            throw;
        }'''.replace('\n', newline.decode()).encode()
assert old.count(wire_anchor) == old.count(chat_anchor) == 1
projected = old.replace(wire_anchor, wire_replacement).replace(chat_anchor, chat_replacement)
assert projected.replace(wire_replacement, wire_anchor).replace(chat_replacement, chat_anchor) == old
folder.mkdir()
path = folder / 'Program.cs'; path.write_bytes(projected)
record = dict(recordedAt=datetime.datetime.now(datetime.timezone.utc).isoformat(),
    state='ORIGINAL_PROVIDER_WORKFLOWS_RAW_RESPONSE_RECORDING_PROJECTION_NOT_RUNTIME',
    originals=[dict(path=p.relative_to(ROOT).as_posix(), sha256=sha(p)) for p in sources],
    projected=dict(path=str(path) if args.direct_physical else path.relative_to(ROOT).as_posix(), sha256=sha(path)),
    baseline=dict(path=str(baseline), sha256=sha(baseline)),
    originalProgramRecoveredByteExactlyByReversingOnlyTwoRecordingReplacements=True,
    originalPromptsAssertionsModel8192Context16Rounds4MinutesUnchanged=True,
    originalTransportRequestBytesNotModified=True, headersRecorded=False,
    rawResponsesSyntheticOwnedScopeOnly=True, nativeReasoningCapabilityResponseCapture=True,
    capabilityCaptureIssuesNoRequests=True, liveProviderStarted=False, AFComplete=False)
(folder / 'projection-verification.json').write_text(json.dumps(record, indent=2)+'\n',encoding='utf-8')
print('Projected original provider workflows; only raw response/error recording changed, reverse byte comparison passed.')
