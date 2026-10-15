"""Prepare an additional From UI matrix without changing the original D6 observer."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import itertools
import json
import sys

ROOT = Path(__file__).resolve().parents[2]
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref = lambda p: dict(path=str(p), sha256=sha(p))
freeze_path = ROOT / 'artifacts/af-final87-21/freeze.json'
freeze = read(freeze_path)
assert freeze['version'] == '8.0.1-preview.91'
assert len(sys.argv) == 2
stage = Path(sys.argv[1]).resolve()
assert stage.is_relative_to(ROOT / 'artifacts')
assert not stage.exists(), 'Preserve previous preparation'
original = Path(freeze['workspace']) / 'tools/CadFiniteSurfaceWindowProbe'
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
base = Path(freeze['configurations'][0]['testDirectory']) / 'from-product-artifacts'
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
            matches.append((folder / 'span.cadoryx', result))
    assert len(matches) == 1, matches
    fixtures.append(dict(surface='BSpline' if spline else 'Bezier', fixture=ref(matches[0][0]), result=ref(matches[0][1])))
stage.mkdir()
(stage / 'WindowHost.cs').write_text(source, encoding='utf-8')
(stage / 'WindowHost.csproj').write_bytes((original / 'WindowHost.csproj').read_bytes())
matrix = [dict(surface=f['surface'], fixture=f['fixture'], language=lang, route=route, phase=phase)
          for f, lang, route, phase in itertools.product(fixtures, ('en-US', 'zh-CN', 'ja-JP'), ('confirm', 'cancel', 'close'), ('create', 'edit'))]
assert len(matrix) == 36
record = dict(recordedUtc=datetime.now(timezone.utc).isoformat(), state='ADDITIONAL_FROM_WINDOW36_SOURCE_PREPARED_NOT_COMPILED_NOT_RUN',
              freeze=ref(freeze_path), originalSources=[ref(original / n) for n in ('WindowHost.cs', 'WindowHost.csproj')],
              maintainedInputs=[ref(Path(__file__)), ref(fragment)], generatedSources=[ref(stage / n) for n in ('WindowHost.cs', 'WindowHost.csproj')],
              matrix=matrix, originalD6MatrixUnchanged=True, readinessSeconds=30, deadlineSeconds=300,
              expectedVolumeMm3=80, toleranceMm3=1e-5, observerInjectsInput=False,
              nativeReplayUndoRedoPersistenceAssetsAndBindingChecksRetained=True, compiled=False, windowRun=False, AFComplete=False)
(stage / 'source-preparation.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Additional From UI36 source prepared from frozen product fixture2. Original D6 matrix and budgets retained; no compile/window/input.')
