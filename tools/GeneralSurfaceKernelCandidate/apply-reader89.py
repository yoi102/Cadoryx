"""Apply qualified local89 and typed original guards as one recorded source transition."""
from pathlib import Path
import json,hashlib,shutil,os,xml.etree.ElementTree as ET

root=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
receipt=root/'artifacts/d8-sdk89-reception1/sdk-reception.json'
sdk=read(receipt)
assert sdk['version']=='8.0.1-preview.89' and not sdk['applicationAccepted']
assert read(root/'artifacts/d8-sdk-boundary-lane-grant1/return.json')['rootMayResume']
for row in sdk['packages']:assert sha(Path(sdk['feed'])/row['name'])==row['sha256']
draft=root/'artifacts/d8-reader89-source-draft1'
prep=read(draft/'preparation.json')
assert sha(Path(prep['original']['path']))==prep['original']['sha256']
assert sha(Path(prep['draft']['path']))==prep['draft']['sha256']
changes={}
props=root/'Directory.Build.props'
text=props.read_text(encoding='utf-8-sig')
old='<OcctSharpVersion>8.0.1-preview.88</OcctSharpVersion>'
assert text.count(old)==1
changes[props]=text.replace(old,'<OcctSharpVersion>8.0.1-preview.89</OcctSharpVersion>').encode()
config=root/'NuGet.Config'
tree=ET.parse(config)
entry=tree.find("./packageSources/add[@key='final87']")
assert entry is not None
entry.set('value',Path(sdk['feed']).relative_to(root).as_posix())
changes[config]=ET.tostring(tree.getroot(),encoding='utf-8',xml_declaration=True)+b'\n'
baseline=root/'Cadoryx.wpf/runtime-baseline.json'
data=read(baseline)
assert data['occtSharpPackage']=='8.0.1-preview.88'
data.update(occtSharpPackage=sdk['version'],nativeAbi=sdk['nativeAbi'],bridgeVersion=sdk['bridgeVersion'],nativeSha256=next(r['sha256'].lower() for r in sdk['native62'] if r['name']=='OcctSharp.Native.dll'))
changes[baseline]=(json.dumps(data,indent=2)+'\n').encode()
changes[Path(prep['original']['path'])]=Path(prep['draft']['path']).read_bytes()
test=root/'Cadoryx.Tests/GeneralUntilAnalyticBoundaryTests.cs'
assert not test.exists()
changes[test]=(root/'tools/GeneralSurfaceKernelCandidate/drafts'/test.name).read_bytes()
fixtureRoot=root/'artifacts/d8-analytic-general-fixture-reception1'
for name,digest in [('d8-bezier-plane-line-boundary.brep','A84C63013177A7414EFD8D7A448048B1C9CCF8C072F3099A62811236612A11CB'),('d8-bspline-plane-line-boundary.brep','80C14A9AE1A13407480853B78AD67C7FD1EF7E535A7168FBFE982D57B7DD4115')]:
    source=fixtureRoot/name
    assert sha(source)==digest
    target=root/'Cadoryx.Tests/Fixtures/Exchange'/name
    assert not target.exists()
    changes[target]=source.read_bytes()
stage=root/'artifacts/d8-root89-integration1'
assert not stage.exists()
stage.mkdir()
rows=[]
for target,content in changes.items():
    relative=target.relative_to(root)
    before=sha(target) if target.exists() else None
    if target.exists():
        backup=stage/'before'/relative
        backup.parent.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(target,backup)
    pending=stage/'after'/relative
    pending.parent.mkdir(parents=True,exist_ok=True)
    pending.write_bytes(content)
    rows.append(dict(path=relative.as_posix(),before=before,after=sha(pending)))
for target,content in changes.items():
    target.write_bytes(content)
(stage/'source-transition.json').write_text(json.dumps(dict(state='LOCAL89_ORIGINAL_GUARDS_AND_TWO_FIXTURES_APPLIED_NOT_COMPILED',sdkReception=dict(path=str(receipt),sha256=sha(receipt)),changes=rows,applicationAccepted=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Applied exact local89, original surface/pcurve guards and two real analytic-boundary cases; build/runtime not yet run.')
