"""Inventory current full-frame bytes against earlier direct reviews; do not infer UI success."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import hashlib
import json

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('candidate', type=int)
parser.add_argument('--kind', choices=('recovery', 'material'), required=True)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
assert 1 <= args.candidate <= 100
stage = ROOT / f'artifacts/af-final87-{args.candidate}'
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
resolve = lambda row: Path(row['path']) if Path(row['path']).is_absolute() else ROOT / row['path']
ref = lambda path: dict(path=str(path.resolve()), sha256=sha(path))

def checked(row):
    path = resolve(row)
    assert sha(path) == row['sha256'], path
    return path

if args.kind == 'recovery':
    prior_path = ROOT / 'capability-evidence/diagnostics/af-final87/candidate8-recovery-whole-image-review.json'
    prior = read(prior_path)
    assert prior['state'] == 'CANDIDATE8_RECOVERY24_MAIN36_ALL_WHOLE_FRAMES_DIRECT_REVIEW_COMPLETE'
    reviewed = [row['image'] for row in prior['directMainShells']] + prior['directUniqueMainNativeFrames'] + prior['directUniqueRecovery24Frames']
    audit_paths = [stage / label / 'runtime-1-verification.json' for label in ('recovery24', 'main-status36')]
    native, main = map(read, audit_paths)
    for audit in (native, main):
        assert audit['state'].startswith('PASS_FINAL87_CURRENT_')
        build = audit['semanticBuild'] if 'semanticBuild' in audit else audit['application']
        assert checked(build) == stage / 'freeze.json'
    assert len(native['cases']) == 24 and len(main['cases']) == 36
    assert len(native['images']) == 52 and len(native['saves']) == 48 and len(main['frames']) == 144
    for row in native['saves']:
        checked(row)
    frames = [dict(image=row, case='recovery24', kind='independent-native-frame') for row in native['images']]
    frames += main['frames']
else:
    prior_path = ROOT / 'capability-evidence/diagnostics/af-final87/candidate3-material82-whole-image-review.json'
    prior = read(prior_path)
    assert prior['state'] == 'FINAL87_MATERIAL82_ALL346_FULL_BYTES_EQUAL_14_CURRENT_UNIQUE_FULL_IMAGES_DIRECTLY_REVIEWED'
    reviewed = prior['directlyReviewed']
    audit_paths = [ROOT / f'capability-evidence/diagnostics/af-final87/candidate{args.candidate}-material82-verification.json']
    audit = read(audit_paths[0])
    assert audit['state'] == 'FINAL87_ORIGINAL82_NATIVE62_346_FULL_IMAGES_PENDING_DIRECT_REVIEW'
    assert checked(audit['freeze']) == stage / 'freeze.json'
    # Use actual renderer outputs named by the independent audit, never directory guesses.
    frames = [dict(image=row, case='material82', kind='independent-native-frame') for row in audit['frames']]
    assert len(frames) == 346

reviewed_by_hash = {}
for row in reviewed:
    path = checked(row)
    reviewed_by_hash.setdefault(row['sha256'], ref(path))
rows, pending = [], {}
for row in frames:
    path = checked(row['image'])
    digest = sha(path)
    prior_image = reviewed_by_hash.get(digest)
    rows.append(dict(case=row['case'], kind=row['kind'], image=ref(path),
                     earlierDirectReviewImage=prior_image,
                     status='ExactBytesOfEarlierDirectlyReviewedFrame' if prior_image else 'NeedsDirectReview'))
    if prior_image is None:
        pending.setdefault(digest, ref(path))
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
              state='CURRENT_FULL_FRAME_REVIEW_APPLICABILITY_INVENTORY',
              candidate=args.candidate, kind=args.kind, freeze=ref(stage / 'freeze.json'),
              runtimeAudits=[ref(path) for path in audit_paths], priorDirectReview=ref(prior_path),
              frames=rows, totalFrames=len(rows), distinctImages=len({row['image']['sha256'] for row in rows}),
              exactPriorReviewedFrameCount=sum(row['earlierDirectReviewImage'] is not None for row in rows),
              pendingDistinctImages=list(pending.values()),
              nativeHwndPixelsAbsentFromWpfShell=True if args.kind == 'recovery' else None,
              currentRuntimeOrDesktopSuccessInferred=False, physicalDisplayOrInputProved=False, AFComplete=False)
assert not args.output.exists(), 'Preserve immutable image inventory'
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print(json.dumps({key: record[key] for key in ('totalFrames', 'distinctImages', 'exactPriorReviewedFrameCount')} | dict(pendingDistinct=len(pending))))
