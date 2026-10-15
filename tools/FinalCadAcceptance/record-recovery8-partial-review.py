"""Record only directly inspected candidate8 full frames, without broadening scope."""
from pathlib import Path
from datetime import datetime,timezone
import json,hashlib
ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
stage=ROOT/'artifacts/af-final87-8'
recovery=read(stage/'recovery24/runtime-1-verification.json')
main=read(stage/'main-status36/runtime-1-verification.json')
assert len(recovery['images'])==52 and len(main['frames'])==144
for row in recovery['images']:assert sha(Path(row['path']))==row['sha256']
for row in main['frames']:assert sha(Path(row['image']['path']))==row['image']['sha256']
native={row['sha256']:row for row in recovery['images']}
assert set(native)=={'013E487AE29C1FB87DE42E36D6AC751D4CECD31F40B8659DD66C60B2D891DE15','A128793B4618B795F712ED3CFEB0A7B44DA706FDD6E72BEACE6464F0859662D1'}
reviewed=[]
for culture in ('en-US','zh-CN','ja-JP'):
    for scenario in ('native-presentation-loss-recover-0','native-owner-disposed-recover-0','native-owner-disposed-cleanup-callback-fails-1'):
        name=culture+'-'+scenario
        matches=[r for r in main['frames'] if r['case']==name and r['kind']=='complete-wpf-shell-final-status']
        assert len(matches)==1
        reviewed.append(dict(case=name,image=ref(Path(matches[0]['image']['path'])),
            observed='Full shell layout and localized final status visible; injected cleanup-failure case shows failure status; native HwndHost pixels absent from WPF image.'))
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='CANDIDATE8_RECOVERY52_NATIVE_IMAGES_AND_NINE_OF36_MAIN_SHELLS_DIRECTLY_REVIEWED',
    recoveryAudit=ref(stage/'recovery24/runtime-1-verification.json'),mainAudit=ref(stage/'main-status36/runtime-1-verification.json'),
    originalRecoveryCases=24,mainCases=36,all52And144ImageHashesVerified=True,
    uniqueRecoveryImagesDirectlyReviewed=[ref(Path(r['path'])) for r in native.values()],
    directMainShellReviews=reviewed,remainingMainShells=27,entireMainMatrixDirectlyReviewed=False,
    WpfImageExcludesNativeHwndHost=True,physicalDisplayOrInputProved=False,entireUiLocalizationClaimed=False,
    newerFeedbackCodeCovered=False,AFComplete=False)
target=ROOT/'capability-evidence/diagnostics/af-final87/candidate8-recovery-partial-image-review.json'
assert not target.exists();target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print('All image hashes verified; native two unique + main9 directly reviewed; main27 still pending.')
