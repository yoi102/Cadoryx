"""Read-only independent verification of the exact90 public sample evidence."""
from pathlib import Path
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha, inspect_packages

root=Path(__file__).resolve().parents[2]
sdk=root.parent/'OcctSharp'
base=sdk/'OcctSharp/artifacts/d8-local90-unit-1/sample-exact-package-1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
def check(row):
    p=Path(row['path'])
    if not p.is_absolute():p=sdk/p
    assert sha(p)==row['sha256'],p
    return p
freeze=base/'freeze.json'
record=read(freeze)
assert record['state']=='PASS_EXACT90_PUBLIC_PACKAGE_SAMPLE_UNCHANGED_SOURCE_SMOKE_ACTUAL62'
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
payload=inspect_packages(refs['feed'].parent,feed['packages'],'8.0.1-preview.90')
assert read(refs['exit'])['exitCode']==0
assert 'ABI 1.122, bridge 0.137.0, OCCT 8.0.1, 62 DLLs, box faces 6, mesh triangles 12' in refs['smoke'].read_text(encoding='utf-8-sig')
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
    assert dep['resolved']=='8.0.1-preview.90'
    cached=base/'packages'/name.lower()/dep['resolved']/f'{name.lower()}.{dep["resolved"]}.nupkg'
    assert sha(cached)==next(p['sha256'] for p in payload['packages'] if p['id']==name)
old=read(root/'artifacts/d8-sdk-sample-reception1/verification.json')
old_sample=read(check(old['source']))
old_prep=read(check(old_sample['preparation']))
prior={Path(r['source']).name:r for r in old_prep['inputs'] if 'source' in r and Path(r['source']).parent.name=='OcctSharp.Samples' and Path(r['source']).suffix=='.cs'}
assert len(prior)==13
for row in prior.values():
    assert sha(sdk/row['copy'])==row['sha256']
changed=[]
for row in prep['inputs']:
    if 'source' not in row or Path(row['source']).name not in prior:continue
    name=Path(row['source']).name
    if row['sha256']==prior[name]['sha256']:continue
    assert name=='Program.cs'
    before=(sdk/prior[name]['copy']).read_text(encoding='utf-8-sig')
    after=(sdk/row['copy']).read_text(encoding='utf-8-sig')
    assert before.count('new Version(1, 121)')==1 and before.count('0.136.0')==1
    assert before.replace('new Version(1, 121)','new Version(1, 122)').replace('0.136.0','0.137.0')==after
    changed.append(name)
assert changed==['Program.cs']
out=root/'artifacts/d8-local90-sample-reception1'
assert not out.exists()
out.mkdir()
(out/'verification.json').write_text(json.dumps(dict(state='EXACT90_SAMPLE_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED',source=dict(path=str(freeze),sha256=sha(freeze)),corrected90SampleBodiesMatched=13,versionOnlyChangesSince89=changed,exactCachePackages=14,managedOutputs=13,actualNative62=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Exact90 sample: 13 corrected90 bodies matched; only Program version literals changed since89, strict smoke0, cache14/managed13/actual62 exact; application not accepted.')
