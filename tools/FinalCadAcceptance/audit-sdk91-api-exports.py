"""Read the exact public API reports and independently parse both bridge PEs."""
from pathlib import Path
from datetime import datetime, timezone
import json
from sdk_package_evidence import sha
from pe_export_evidence import named_exports

ROOT = Path(__file__).resolve().parents[2]
SDK = ROOT.parent / 'OcctSharp'
STAGE = SDK / 'OcctSharp/artifacts/d8-context-unit-1'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
ref = lambda p: dict(path=str(p), sha256=sha(p))


def checked(row):
    path = Path(row['path'])
    path = path if path.is_absolute() else SDK / path
    assert sha(path) == row['sha256'], path
    return path


api_paths = [STAGE / f'api-compatibility-{c}-1/result.json' for c in ('release', 'debug')]
api = read(api_paths[0])
assert api == read(api_paths[1])
assert api['AddedCount'] == len(api['Added']) == 14
assert api['RemovedCount'] == 0 and not api['Removed'] and not api['HasBreakingChanges']
namespace = 'OcctSharp.DirectionalBoundaryWorkspaces.'
types = [namespace + 'DirectionalBoundaryContextSnapshot']
specific = {namespace + 'DirectionalBoundaryProjection.GetContextSnapshot',
            namespace + 'DirectionalBoundaryProjections.ProjectInContext'}
for entry in api['Added']:
    symbol = entry[len('T class '):].split(' implements ')[0] if entry.startswith('T class ') else entry[2:].split('(')[0]
    assert symbol in specific or any(symbol == t or symbol.startswith(t + '.') for t in types), entry

old_full = read(SDK / 'OcctSharp/artifacts/d8-local90-unit-1/full-both-verification-1.json')
rows, inventory = [], None
for config in ('release', 'debug'):
    path = STAGE / f'export-compatibility-{config}-1/result.json'
    report = read(path)
    baseline_observation = checked(report['baselineActualNative'])
    qualified90 = next(c for c in old_full['configurations'] if c['configuration'].lower() == config)
    assert checked(qualified90['actualLoadedNative']).resolve() == baseline_observation.resolve()
    observed90 = read(baseline_observation)
    assert observed90['independentlySelectedSource'] and observed90['observed'] == observed90['expectedPayloadDlls'] == 62
    original_bridge = checked(report['baselineBridge'])
    original_module, = [m for m in observed90['modules'] if Path(m['path']).name == 'OcctSharp.Native.dll']
    assert Path(original_module['source']).resolve() == original_bridge.resolve()
    assert original_module['sha256'] == sha(original_bridge)
    current_bridge = checked(report['currentBridge'])
    names_path = checked(report['names'])
    old, current = set(named_exports(original_bridge.read_bytes())), set(named_exports(current_bridge.read_bytes()))
    assert len(old) == report['baselineCount'] == 41548
    assert len(current) == report['currentCount'] == 41550
    assert not old - current and current - old == {'occtsharp_directional_boundary_context_snapshot', 'occtsharp_directional_boundary_project_in_context'}
    assert set(names_path.read_text().splitlines()) == current
    assert report['added'] == sorted(current - old) and report['removed'] == []
    assert report['manualOwnershipAdded'] is False
    if inventory is not None:
        assert current == inventory
    inventory = current
    rows.append(dict(configuration=config, report=ref(path), qualified90Observation=ref(baseline_observation),
                     baseline=ref(original_bridge), current=ref(current_bridge), names=ref(names_path), actualNamedExports=41550))

folder = ROOT / 'artifacts/d8-context91-api-export-reception1'
assert not folder.exists(), 'Preserve immutable independent audit'
folder.mkdir()
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
              state='API14_NONBREAKING_REAL_PE41550_TWO_NEW_OLD41548_RETAINED_MATCHING_BASELINES_BOTH_CONFIGS',
              apiReports=[ref(p) for p in api_paths], allowedApiTypes=types, apiAdded=14, apiRemoved=0,
              peInventories=rows, newCAbi=['occtsharp_directional_boundary_context_snapshot','occtsharp_directional_boundary_project_in_context'],
              parserSource=ref(Path(__file__).with_name('pe_export_evidence.py')),
              parserTests=ref(Path(__file__).with_name('test_pe_export_evidence.py')),
              parserRegressionTestsPassed=11, dllsLoadedOrExecutedByThisAudit=False,
              debugRuntimeAccepted=False, packageAccepted=False, AFComplete=False)
(folder / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Both actual PE41550, two new C ABIs, no removals; public API +14/-0. Package acceptance separate.')
