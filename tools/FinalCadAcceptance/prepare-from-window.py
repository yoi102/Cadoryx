"""Prepare an additional From UI matrix without changing the original D6 observer."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import itertools
import json
import sys
import argparse
import os
import re

ROOT = Path(__file__).resolve().parents[2]
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p), sha256=sha(p))
sys.path.insert(0, str(ROOT / 'tools/ArtifactRetention'))
from artifact_storage import require_artifact_storage
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('stage', type=Path)
parser.add_argument('--direct-physical', action='store_true')
parser.add_argument('--parent-run-id')
args = parser.parse_args()
storage = require_artifact_storage(ROOT, direct_physical=args.direct_physical)
stage = Path(os.path.abspath(args.stage))
storage.reference(stage, artifacts_only=True)
parent_proof = None
if args.direct_physical:
    assert args.parent_run_id and re.fullmatch(r'[a-z0-9][a-z0-9-]{0,79}', args.parent_run_id), 'Exact parent ID required'
    assert stage.is_relative_to(storage.cache / 'inputs'), 'Prepared source belongs in persistent G inputs'
    from prepare_direct_candidate import verify
    from audit_direct_candidate import audit_trx, audit_payload
    verify(ROOT, args.parent_run_id)
    evidence = ROOT / '.local/evidence' / args.parent_run_id
    freeze_path = evidence / 'preparation.json'
    prep = read(freeze_path)
    assert len(prep['sdk']['packages']) == 14 and all(p['version'] == '8.0.1-preview.91' for p in prep['sdk']['packages'])
    release = evidence / 'FullRegression'
    discovery = read(evidence / 'Discover/Release.json')
    deferred = read(ROOT / 'capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json')
    executed = audit_trx(release / 'Release/runtime.trx', discovery['discoveredNames'], deferred['exactTestNames'])
    native_path = release / 'full-Release-actual-native.json'
    native = read(native_path)
    audit_payload(discovery['testDirectory'], prep['sdk']['managed'], prep['sdk']['native'], native)
    exit_path = release / 'full-Release-exit.json'
    terminal = read(exit_path)
    assert terminal['exitCode'] == 0
    for key in ('stdout', 'stderr'):
        assert sha(Path(terminal[key])) == terminal[key + 'Sha256']
    original = Path(prep['source']) / 'tools/CadFiniteSurfaceWindowProbe'
    base = release / 'full-Release-from-product'
    parent_proof = dict(parentRunId=args.parent_run_id, preparation=ref(freeze_path),
                        releaseTrx=ref(release / 'Release/runtime.trx'), executed=executed,
                        native=ref(native_path), terminal=ref(exit_path),
                        fullBothConfigurationAuditRequiredBeforeWindow=True)
else:
    assert args.parent_run_id is None, '--parent-run-id requires direct physical mode'
    freeze_path = ROOT / 'artifacts/af-final87-21/freeze.json'
    freeze = read(freeze_path)
    assert freeze['version'] == '8.0.1-preview.91'
    original = Path(freeze['workspace']) / 'tools/CadFiniteSurfaceWindowProbe'
    base = Path(freeze['configurations'][0]['testDirectory']) / 'from-product-artifacts'
assert not stage.exists(), 'Preserve previous preparation'
fragment = Path(__file__).with_name('from-window-observer.cs.txt')
source = (original / 'WindowHost.cs').read_text(encoding='utf-8-sig')
def replace_once(before, after):
    global source
    assert source.count(before) == 1, before
    source = source.replace(before, after, 1)

replace_once('--d6-newbody-ui-smoke', '--d8-from-ui-smoke')
begin = source.index('    static double Expected(string kind)=>kind switch')
end = source.index('    static T Control<T>', begin)
source = source[:begin] + '    static double Expected(string kind)=>80;\n' + source[end:]
replace_once('"Exact independent fixture required.");', '"Exact independent fixture required.");\n' +
    '            Require(options.FromSurface is not null&&recipe.Placement==RigidTransform3d.Identity&&\n' +
    '                options.Side==ExtrusionSide.Positive&&recipe.Profile.PolygonHoles.IsEmpty&&recipe.Profile.Holes.IsEmpty&&\n' +
    '                recipe.Profile.Islands.IsEmpty,"Exact positive unholed From fixture required.");')
begin = source.index('            bool closed=false;host.Closed+=(_,_)=>closed=true;')
end = source.index('            await productionOpen;', begin)
source = source[:begin] + fragment.read_text(encoding='utf-8') + '\n' + source[end:]
old = 'Require(evidence.SetEquals(new[]{"INVENTORY_CLEARED_EXPLICIT_SELECTION","MISSING_LIMIT_PREVIEW_REJECTED","NEAR_PREVIEW_READY","BRANCH_INVALIDATED_READY_PREVIEW","FAR_PREVIEW_REJECTED","NEAR_PREVIEW_RESTORED"}),"Required actual control trace incomplete.");'
new = '''var required=new HashSet<string>{"INVENTORY_UNTIL_CLEARED","MISSING_UNTIL_PREVIEW_REJECTED","NEAR_PREVIEW_READY",
                "FROM_FAR_INVALIDATED","NEAR_PREVIEW_RESTORED","PROFILE_PLANE_INVALIDATED",
                "FROM_MODE_RETURNED_INVALIDATED","NEAR_PREVIEW_FINAL_READY"};
            required.Add(phase=="edit"?"INITIAL_FROM_RETAINED":"MISSING_FROM_PREVIEW_REJECTED");
            required.Add(phase=="edit"?"FROM_FAR_EDIT_FROZEN_EXPLAINED":"FROM_FAR_CREATE_PREVIEW_REJECTED");
            Require(evidence.SetEquals(required),"Required actual From control trace incomplete.");'''
replace_once(old, new)
replace_once('requiredLimit=options.LimitFace', 'requiredFrom=options.FromSurface,requiredLimit=options.LimitFace')
replace_once('Require(author.Options==options&&actual.Inputs.IsEmpty&&',
             'Require(!actual.IsStale&&author.Options==options&&actual.Inputs.IsEmpty&&')
replace_once('restored.Inputs.IsEmpty&&Math.Abs(restored.Result.VolumeMm3-expected)',
             '!restored.IsStale&&restored.Inputs.IsEmpty&&Math.Abs(restored.Result.VolumeMm3-expected)')
source = source.replace('D6 owned UI acceptance', 'D8 From owned UI acceptance').replace('FAIL_OWNED_D6_WINDOW_OBSERVER', 'FAIL_OWNED_FROM_WINDOW_OBSERVER')
source = source.replace('D6_PRODUCTION_WINDOW_CONTROL_TRACE_AND_DOCUMENT_CHECKS_COMPLETE_PENDING_DESKTOP_REVIEW',
                        'FROM_PRODUCTION_WINDOW_CONTROL_TRACE_AND_DOCUMENT_CHECKS_COMPLETE_PENDING_DESKTOP_REVIEW')
fixtures = []
for spline in (False, True):
    matches = []
    for folder in base.iterdir():
        result = folder / 'result.json'
        if not result.is_file():
            continue
        row = read(result)
        if (row['operation'], row['spline'], row['hole'], row['sharedGraph'], row['frame'], row['negative']) == (0, spline, False, False, 0, False):
            assert row['expected'] == 80 and abs(row['actual'] - 80) < 1e-6
            assert row['undoRedo'] and row['saveReopen'] and row['nativeReplay']
            if args.direct_physical:
                assert row['pid'] == native['pid']
                # The unchanged product test runs extended controls on the
                # unholed Bezier case only. False on BSpline means NOT RUN.
                for control in ('foreignReplayRejected', 'sourceRevisionFreezeChecked', 'structuredNativeEditChecked'):
                    assert row[control] is (not spline)
            matches.append((folder / 'span.cadoryx', result))
    assert len(matches) == 1, matches
    fixtures.append(dict(surface='BSpline' if spline else 'Bezier', fixture=ref(matches[0][0]), result=ref(matches[0][1]),
                         extendedControls='NOT RUN' if spline else 'PASS'))
stage.mkdir()
(stage / 'WindowHost.cs').write_text(source, encoding='utf-8')
(stage / 'WindowHost.csproj').write_bytes((original / 'WindowHost.csproj').read_bytes())
matrix = [dict(surface=f['surface'], fixture=f['fixture'], language=lang, route=route, phase=phase)
          for f, lang, route, phase in itertools.product(fixtures, ('en-US', 'zh-CN', 'ja-JP'), ('confirm', 'cancel', 'close'), ('create', 'edit'))]
assert len(matrix) == 36
record = dict(recordedUtc=datetime.now(timezone.utc).isoformat(), state='ADDITIONAL_FROM_WINDOW36_SOURCE_PREPARED_NOT_COMPILED_NOT_RUN',
              originalSources=[ref(original / n) for n in ('WindowHost.cs', 'WindowHost.csproj')],
              maintainedInputs=[ref(Path(__file__)), ref(fragment)], generatedSources=[ref(stage / n) for n in ('WindowHost.cs', 'WindowHost.csproj')],
              fixtures=fixtures, matrix=matrix, originalD6MatrixUnchanged=True, readinessSeconds=30, deadlineSeconds=300,
              expectedVolumeMm3=80, toleranceMm3=1e-5, observerInjectsInput=False,
              nativeReplayUndoRedoPersistenceAssetsAndBindingChecksRetained=True, compiled=False, windowRun=False, AFComplete=False)
if args.direct_physical:
    record.update(parentReleaseProof=parent_proof, directPhysical=True, oldArtifactsAccessed=False)
else:
    record['freeze'] = ref(freeze_path)
(stage / 'source-preparation.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Additional From UI36 source prepared from frozen product fixture2. Original D6 matrix and budgets retained; no compile/window/input.')
