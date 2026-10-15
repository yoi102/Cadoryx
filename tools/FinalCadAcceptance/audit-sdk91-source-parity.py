"""Read-only Main/Cold source, generated output, and public-contract audit."""
from pathlib import Path
import json
from sdk_package_evidence import sha
from pe_export_evidence import named_exports

ROOT=Path(__file__).resolve().parents[2]
SDK=ROOT.parent/'OcctSharp'
BASE=SDK/'OcctSharp/artifacts/d8-context-unit-1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
ref=lambda p:dict(path=str(p),sha256=sha(p))


def checked(row):
    path=Path(row['path'])
    path=path if path.is_absolute() else SDK/path
    assert sha(path)==row['sha256'],path
    return path


def walk(value):
    if isinstance(value,dict):
        if 'path' in value and 'sha256' in value:
            checked(value)
        else:
            for item in value.values():walk(item)
    elif isinstance(value,list):
        for item in value:walk(item)


parity_path=BASE/'cold-artifact-parity-1.json'
parity=read(parity_path)
assert parity['state']=='PASS_COLD_GENERATED426_MAIN_BYTES_BOTH_API_EXPORTS_AND_DETERMINISTIC_REPORTS'
walk(parity['refs'])
freeze_path=checked(parity['sourceFreeze'])
frozen=read(freeze_path)
assert frozen['candidatePackage']=='8.0.1-preview.91' and frozen['abi']=='1.123' and frozen['bridge']=='0.138.0'
grant=ROOT/'artifacts/d8-cap-context-sdk-grant1/grant.json'
assert checked(frozen['grant']).read_bytes()==grant.read_bytes()
assert frozen['inputCount']==len(frozen['sourceInputs'])==2893
assert len(frozen['bundledRuntimeInputs'])==62
assert len(frozen['generatedOutputs'])==426 and frozen['generatedIds']==28842
for row in frozen['sourceInputs']+frozen['bundledRuntimeInputs']:
    assert sha(SDK/row['copy'])==sha(BASE/'workspace'/row['path'])==sha(BASE/'source-final-1/workspace'/row['path'])==row['sha256']
for row in frozen['generatedOutputs']:
    assert sha(BASE/'workspace/OcctSharp'/row['path'])==sha(BASE/'source-final-1/workspace/OcctSharp'/row['path'])==row['sha256']
assert sha(BASE/'workspace/OcctSharp/generated/manifest.json')==frozen['manifestSha256']
main_api=read(BASE/'api-compatibility-release-1/result.json')
for config in ('release','debug'):
    assert read(BASE/f'cold-api-{config}-1/result.json')==main_api
    exports=read(BASE/f'cold-export-compatibility-{config}-1/result.json')
    current=checked(exports['currentBridge']);old=checked(exports['baselineBridge'])
    before,after=set(named_exports(old.read_bytes())),set(named_exports(current.read_bytes()))
    assert len(before)==41548 and len(after)==41550 and not before-after
    assert after-before=={'occtsharp_directional_boundary_context_snapshot','occtsharp_directional_boundary_project_in_context'}
    assert exports['added']==sorted(after-before) and exports['removed']==[]
    assert set(checked(exports['names']).read_text().splitlines())==after
    actual=read(BASE/f'cold-runtime-full-{config}-1/actual-loaded-native.json')
    bridge,=[r for r in actual['modules'] if Path(r['path']).name=='OcctSharp.Native.dll']
    assert sha(current)==bridge['sha256']==sha(Path(bridge['path']))
out=ROOT/'artifacts/d8-context91-source-parity-reception1'
assert not out.exists(),'Preserve independent audit'
out.mkdir()
(out/'verification.json').write_text(json.dumps(dict(
    state='CONTEXT91_MAIN_COLD_SOURCE2893_RUNTIME62_GENERATED426_AND_PUBLIC_CONTRACTS_VERIFIED',
    sourceFreeze=ref(freeze_path),sdkParity=ref(parity_path),inputCount=2893,generatedOutputs=426,
    generatedIds=28842,bundledRuntimeInputs=62,mainColdNativeBinaryEqualityClaimed=False,
    packageSourceAccepted=False,packageAccepted=False,SDKGrantStillActive=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Main/Cold2893 source+62 bundled inputs+426 generated outputs verified; both Cold APIs/PE sets and actual bridges match; package source separate.')
