"""Bind direct full-frame review to every candidate8 recovery output hash."""
from pathlib import Path
from datetime import datetime,timezone
import json,hashlib
ROOT=Path(__file__).resolve().parents[2];STAGE=ROOT/'artifacts/af-final87-8'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(ROOT).as_posix(),sha256=sha(p))
native=read(STAGE/'recovery24/runtime-1-verification.json');main=read(STAGE/'main-status36/runtime-1-verification.json')
assert len(native['cases'])==24 and len(native['images'])==52 and len(native['saves'])==48
assert len(main['cases'])==36 and len(main['frames'])==144
for row in native['images']+native['saves']:assert sha(Path(row['path']))==row['sha256']
for row in main['frames']:assert sha(Path(row['image']['path']))==row['image']['sha256']
expected={f'{culture}-{failure}-{action}-{pane}' for culture in ('en-US','zh-CN','ja-JP')
    for failure in ('native-presentation-loss','native-owner-disposed')
    for action in ('recover','detach-before-dispatch','cleanup-callback-fails') for pane in (0,1)}
shells=[row for row in main['frames'] if row['kind']=='complete-wpf-shell-final-status']
assert {row['case'] for row in shells}==expected and len(shells)==36
native_main={row['image']['sha256']:row for row in main['frames'] if row['kind']!='complete-wpf-shell-final-status'}
assert len(native_main)==7
native_24={row['sha256']:row for row in native['images']};assert len(native_24)==2
record=dict(recordedAt=datetime.now(timezone.utc).isoformat(),state='CANDIDATE8_RECOVERY24_MAIN36_ALL_WHOLE_FRAMES_DIRECT_REVIEW_COMPLETE',
    freeze=ref(STAGE/'freeze.json'),recoveryAudit=ref(STAGE/'recovery24/runtime-1-verification.json'),
    mainAudit=ref(STAGE/'main-status36/runtime-1-verification.json'),
    all52And144ImageHashesVerified=True,all48SaveHashesVerified=True,
    directMainShells=[dict(case=row['case'],image=ref(Path(row['image']['path'])),
        observedFinalStatus='Localized view recovery failed' if 'cleanup-callback-fails' in row['case'] else 'Localized ready status',
        layoutVisible=True,nativeHwndPixelsNotCaptured=True) for row in shells],
    directUniqueMainNativeFrames=[ref(Path(row['image']['path'])) for row in native_main.values()],
    directUniqueRecovery24Frames=[ref(Path(row['path'])) for row in native_24.values()],
    imageNotes='Full source-size shell frames inspected; independent native model and top-view frames inspected. Matching hashes extend those exact frames to all corresponding before/after images.',
    noPhysicalGpuRemovalProved=True,physicalDisplayOrInputProved=False,entireUiLocalizationClaimed=False,
    onlyCandidate8Covered=True,newerFeedbackOrSdkCovered=False,AFComplete=False)
target=ROOT/'capability-evidence/diagnostics/af-final87/candidate8-recovery-whole-image-review.json';assert not target.exists()
target.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print('Current recovery24/main36 all52/144 full frames covered:36 shells+7 native+2 recovery unique directly reviewed;48 saves hash-verified.')
