"""Receive pinned projector source evidence; this is not SDK/runtime acceptance."""
from pathlib import Path
import hashlib
import json
import shutil

root = Path(__file__).resolve().parents[2]
sdk = root.parent / 'OcctSharp'
review = sdk / 'OcctSharp/artifacts/d8-directional-projection/sdk-review2'
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
identity = read(review / 'source-identity.json')
assert identity['state'] == 'D8_DIRECTIONAL_PROJECTOR_SOURCE_REVIEW_NOT_RUNTIME'
assert identity['commit'] == 'b8f597c677811d1f9f4d8a97f5ae2825c0353a42'
assert {Path(r['path']).name for r in identity['files']} == {
    'GeomProjLib.hxx', 'GeomProjLib.cxx', 'ProjLib_ProjectOnPlane.hxx', 'ProjLib_ProjectOnPlane.cxx'}
received = root / 'artifacts/d8-directional-source-reception1'
assert not received.exists(), 'Preserve prior source receipt'
rows = []
for row in identity['files']:
    original = sdk / row['path']
    assert original.parent == review and sha(original) == row['sha256']
    assert f"/{identity['commit']}/src/ModelingData/TKGeomBase/" in row['url']
    if original.suffix == '.hxx':
        assert row['installedByteExact'] and sha(Path(row['installedPath'])) == row['sha256']
    rows.append(dict(path=str(original), sha256=sha(original), installedHeaderChecked=original.suffix == '.hxx'))
received.mkdir()
for row in rows:
    original = Path(row['path'])
    shutil.copyfile(original, received / original.name)
shutil.copyfile(review / 'source-identity.json', received / 'source-identity.json')
record = dict(state='FOUR_PINNED_PROJECTOR_SOURCES_TWO_INSTALLED_HEADERS_BYTE_EXACT_NOT_RUNTIME',
    commit=identity['commit'], sources=rows,
    localCopies=[dict(path=str(received / Path(r['path']).name), sha256=r['sha256']) for r in rows],
    generated88ApiAccepted=False, noApproximationBranchRuntimeVerified=False,
    completeFiniteDomainProved=False, productFeatureAccepted=False, AFComplete=False)
(received / 'verification.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print('Four pinned projector sources and two installed headers independently matched; runtime not verified.')
