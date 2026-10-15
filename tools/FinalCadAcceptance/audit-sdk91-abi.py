"""Independently bind terminal ABI checks and preserve the failed launcher attempt."""
from pathlib import Path
import json
from sdk_package_evidence import sha

ROOT=Path(__file__).resolve().parents[2]
SDK=ROOT.parent/'OcctSharp'
BASE=SDK/'OcctSharp/artifacts/d8-context-unit-1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
ref=lambda p:dict(path=str(p),sha256=sha(p))


def terminal(folder,expected):
    path=BASE/folder
    result=read(path/'exit.json')
    assert result['exitCode']==0 and result['logSha256']==sha(path/'output.log')
    text=(path/'output.log').read_text(encoding='utf-8-sig')
    for value in expected:assert value in text
    return dict(terminal=ref(path/'exit.json'),log=ref(path/'output.log'))


source=read(BASE/'source-final-1/freeze.json')
old=read(SDK/'OcctSharp/artifacts/d8-local90-unit-1/source-final-1/freeze.json')
old_rows={r['path']:r for r in old['sourceInputs']}
scripts=[]
for name in ('eng/verify-geometric-value-abi.ps1','eng/verify-owned-value-abi.ps1',
             'tests/native/GeometryValueProjectionTests.cpp','tests/native/OwnedValueRegistryTests.cpp'):
    row,=[r for r in source['sourceInputs'] if r['path']=='OcctSharp/'+name]
    assert row['sha256']==old_rows[row['path']]['sha256']==sha(BASE/'workspace'/row['path'])==sha(SDK/row['copy'])
    scripts.append(dict(path=row['path'],sha256=row['sha256']))
observations={}
for config in ('Release','Debug'):
    label=config.lower()
    observations[label]=dict(
        geometric=terminal(f'geometric-abi-{label}-1',[
            f'Geometric ABI PASS: {config}, 97 C11 headers, thirty-four native size/offset assertions, matrix/coordinate/direction/transform semantics.']),
        owned=terminal(f'owned-abi-{label}-{2 if config=="Debug" else 1}',[
            '250 release races / 16000 acquisitions, all destructors.',
            f'Owned ABI PASS: {config}, 97 C11 headers, registry lifetime and concurrent release checks.']))
private=terminal('private-headers-1',['Standalone private headers PASS: 46/46, MSVC /Zs /W4 /WX, no PCH.'])
failed=BASE/'owned-abi-debug-1'
failure=read(failed/'exit.json')
assert failure['exitCode']==1 and failure['logSha256']==sha(failed/'output.log')
text=(failed/'output.log').read_text(encoding='utf-8-sig')
assert 'The input line is too long.' in text and 'Cannot initialize the compiler environment.' in text
assert 'OwnedValueRegistryTests.cpp' not in text and 'Owned registry PASS:' not in text
repair=read(BASE/'launcher-path-repair1.json')
assert repair['state']=='PASS_IDEMPOTENT_PATH_PREPARATION_AND_UNCHANGED_DEBUG_OWNED_ABI_RETRY'
assert repair['repetitions']==128 and repair['oldRepeatedPrefixLength']>8191 and repair['deduplicatedLength']<8191
assert not repair['sourceInputsChanged'] and not repair['testAssertionsChanged']
out=ROOT/'artifacts/d8-context91-abi-reception1'
assert not out.exists(),'Preserve independent ABI audit'
out.mkdir()
(out/'verification.json').write_text(json.dumps(dict(
    state='CONTEXT91_BOTH_GEOMETRIC_OWNED_ABI_AND46_PRIVATE_HEADERS_ORIGINAL_ASSERTIONS_VERIFIED',
    configurations=observations,privateHeaders=private,unchangedOriginal90AssertionSources=scripts,
    failedDebugFirst=dict(terminal=ref(failed/'exit.json'),log=ref(failed/'output.log')),
    launcherRepair=ref(BASE/'launcher-path-repair1.json'),failedActualPathLengthClaimed=False,
    packageAccepted=False,SDKGrantStillActive=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Both ABI configurations and46 private headers verified; original90 scripts/assertions byte-exact; first Debug launcher failure retained.')
