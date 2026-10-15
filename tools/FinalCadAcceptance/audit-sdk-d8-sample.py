"""Read-only independent verification of the exact89 public sample evidence."""
from pathlib import Path
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha, inspect_packages

root=Path(__file__).resolve().parents[2]
sdk=root.parent/'OcctSharp'
base=sdk/'OcctSharp/artifacts/d8-unit-1/sample-exact-package-2'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
def check(row):
    p=Path(row['path'])
    if not p.is_absolute():p=sdk/p
    assert sha(p)==row['sha256'],p
    return p
freeze=base/'freeze.json'
record=read(freeze)
assert record['state']=='PASS_EXACT89_PUBLIC_PACKAGE_SAMPLE_UNCHANGED_SOURCE_SMOKE_AND_ACTUAL62'
refs={k:check(v) for k,v in record.items() if isinstance(v,dict) and 'path' in v and 'sha256' in v}
prep=read(refs['preparation'])
assert len(prep['inputs'])==17
originals=0
for row in prep['inputs']:
    assert sha(sdk/row['copy'])==row['sha256']
    if 'source' in row:
        assert sha(Path(row['source']))==row['sourceSha256']==row['sha256']
        if Path(row['source']).parent.name=='OcctSharp.Samples' and Path(row['source']).suffix=='.cs':originals+=1
assert originals==13
feed=read(refs['feed'])
payload=inspect_packages(refs['feed'].parent,feed['packages'],'8.0.1-preview.89')
assert read(refs['exit'])['exitCode']==0
assert 'ABI 1.121, bridge 0.136.0, OCCT 8.0.1, 62 DLLs, box faces 6, mesh triangles 12' in refs['smoke'].read_text(encoding='utf-8-sig')
observed=read(refs['actualNative'])
assert observed['independentlySelectedSource'] and observed['observed']==observed['expectedPayloadDlls']==62
assert {Path(r['path']).name:r['sha256'] for r in observed['modules']}==payload['native62']
for row in observed['modules']:
    assert sha(Path(row['path']))==sha(Path(row['source']))==row['sha256']
output=refs['sampleBinary'].parent
assert {p.name:sha(p) for p in output.glob('OcctSharp*.dll') if p.name!=refs['sampleBinary'].name}==payload['managed13']
project=ET.parse(base/'ExactPackage.Sample.csproj')
assert not project.findall('.//ProjectReference')
assert all('InternalsVisibleTo' not in p.read_text(encoding='utf-8-sig') for p in base.glob('*.cs'))
lock=read(refs['lock'])
deps=[(n,d) for target in lock['dependencies'].values() for n,d in target.items() if n.startswith('OcctSharp')]
assert len(deps)==14
for name,dep in deps:
    assert dep['resolved']=='8.0.1-preview.89'
    cached=base/'packages'/name.lower()/dep['resolved']/f'{name.lower()}.{dep["resolved"]}.nupkg'
    assert sha(cached)==next(p['sha256'] for p in payload['packages'] if p['id']==name)
out=root/'artifacts/d8-sdk-sample-reception1'
assert not out.exists()
out.mkdir()
(out/'verification.json').write_text(json.dumps(dict(state='EXACT89_SAMPLE_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED',source=dict(path=str(freeze),sha256=sha(freeze)),unchangedSampleBodies=13,exactCachePackages=14,managedOutputs=13,actualNative62=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Exact89 sample: original13 bodies unchanged, strict smoke0, cache14/managed13/actual62 exact; application not accepted.')
