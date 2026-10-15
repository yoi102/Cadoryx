"""Record completed direct review, with exact earlier frame applicability kept separate."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import hashlib
import json

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument('inventory', type=Path)
parser.add_argument('--output', type=Path, required=True)
parser.add_argument('--directly-reviewed-sha256', nargs='*', default=[])
args = parser.parse_args()
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
resolve = lambda row: Path(row['path']) if Path(row['path']).is_absolute() else ROOT / row['path']
inventory = read(args.inventory)
assert inventory['state'] == 'CURRENT_FULL_FRAME_REVIEW_APPLICABILITY_INVENTORY'
direct = set(args.directly_reviewed_sha256)
pending = {row['sha256'] for row in inventory['pendingDistinctImages']}
assert direct == pending, 'Supply exactly the hashes actually reviewed, without omissions or extras'
for row in inventory['frames']:
    assert sha(resolve(row['image'])) == row['image']['sha256']
    prior = row['earlierDirectReviewImage']
    if prior:
        assert sha(resolve(prior)) == prior['sha256'] == row['image']['sha256']
    else:
        assert row['image']['sha256'] in direct
for row in inventory['runtimeAudits'] + [inventory['freeze'], inventory['priorDirectReview']]:
    assert sha(resolve(row)) == row['sha256']
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
    state='CURRENT_COMPLETE_FRAME_REVIEW_WITH_EXACT_PRIOR_APPLICABILITY',
    candidate=inventory['candidate'], kind=inventory['kind'],
    inventory=dict(path=str(args.inventory.resolve()), sha256=sha(args.inventory)),
    totalFrames=inventory['totalFrames'], exactPriorReviewedFrameCount=inventory['exactPriorReviewedFrameCount'],
    directlyReviewedCurrentDistinctImages=inventory['pendingDistinctImages'],
    observedStatusByCulture={'en-US': ['Ready', 'View recovery failed.'],
                            'zh-CN': ['就绪', '视图恢复失败。'],
                            'ja-JP': ['準備完了', 'ビューの復旧に失敗しました。']} if inventory['kind'] == 'recovery' else None,
    shellNativeHwndPixelsNotCaptured=inventory['nativeHwndPixelsAbsentFromWpfShell'],
    entireUiLocalizationClaimed=False, physicalDisplayOrInputProved=False, AFComplete=False)
assert not args.output.exists(), 'Preserve immutable review'
args.output.write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(f"Reviewed all {record['totalFrames']} frames; physical desktop acceptance remains separate.")
