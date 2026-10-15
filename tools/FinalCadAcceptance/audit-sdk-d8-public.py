"""Independently audit public89 consumer executions and exact package payloads."""
from pathlib import Path
from collections import Counter
import json
import xml.etree.ElementTree as ET
from sdk_package_evidence import sha, inspect_packages

root=Path(__file__).resolve().parents[2]
sdk=root.parent/'OcctSharp'
base=sdk/'OcctSharp/artifacts/d8-unit-1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
def checked(row):
    p=Path(row['path'])
    if not p.is_absolute():p=sdk/p
    assert sha(p)==row['sha256'],p
    return p
def names(p, count):
    tree=ET.parse(p)
    rows=tree.findall('.//{*}UnitTestResult')
    counters=tree.find('.//{*}Counters').attrib
    assert len(rows)==count==int(counters['total'])==int(counters['executed'])==int(counters['passed'])
    assert int(counters['failed'])==0 and all(r.attrib['outcome']=='Passed' for r in rows)
    assert len({r.attrib['executionId'] for r in rows})==count
    return Counter(r.attrib['testName'] for r in rows)

verification=base/'public-consumers-1/verification-1.json'
data=read(verification)
assert data['packageVersion']=='8.0.1-preview.89'
feed=checked(data['feedFreeze'])
payload=inspect_packages(feed.parent,read(feed)['packages'],data['packageVersion'])
prep=read(checked(data['preparation']))
for row in prep['inputs']:
    assert sha(sdk/row['copy'])==row['sha256']
    if 'source' in row:assert sha(Path(row['source']))==row['sourceSha256']
assert {r['consumer'] for r in data['configurations']}=={'facade','modules'}
observations=[]
for row in data['configurations']:
    kind=row['consumer']; count=177 if kind=='facade' else 81
    current=names(checked(row['trx']),count)
    prior_dir=sdk/f'OcctSharp/artifacts/db-unit-1/public-consumers-1/{kind}-results-{1 if kind=="facade" else 2}'
    prior_trx,=prior_dir.glob('*.trx')
    prior=names(prior_trx,count-7)
    assert prior<=current and current-prior==Counter(row['newD8PublicCases'])
    binding=read(checked(row['actualNative']))
    assert binding['independentlySelectedSource'] and binding['observed']==binding['expectedPayloadDlls']==62
    assert {Path(r['path']).name:r['sha256'] for r in binding['modules']}==payload['native62']
    for module in binding['modules']:
        assert sha(Path(module['source']))==sha(Path(module['path']))==module['sha256']
    folder=base/'public-consumers-1'/kind
    project=ET.parse(folder/'FreshPackage.Tests.csproj')
    assert not project.findall('.//ProjectReference')
    refs=project.findall('.//PackageReference')
    occt=[r for r in refs if r.attrib['Include'].startswith('OcctSharp')]
    assert all(r.attrib['Version']==f'[{data["packageVersion"]}]' for r in occt)
    assert (any(r.attrib['Include']=='OcctSharp' for r in occt))==(kind=='facade')
    for p in folder.glob('*.cs'):
        assert 'InternalsVisibleTo' not in p.read_text(encoding='utf-8-sig')
    lock=read(checked(row['lock']))
    deps=[(n,d) for target in lock['dependencies'].values() for n,d in target.items() if n.startswith('OcctSharp')]
    assert len(deps)==row['exactCachePackages']
    for name,dep in deps:
        assert dep['resolved']==data['packageVersion']
        package=folder/'packages'/name.lower()/data['packageVersion']/f'{name.lower()}.{data["packageVersion"]}.nupkg'
        expected=next(p for p in payload['packages'] if p['id']==name)
        assert sha(package)==expected['sha256']
    output=folder/'bin/Release/net10.0/win-x64'
    managed={p.name:sha(p) for p in output.glob('OcctSharp*.dll')}
    assert len(managed)==row['managedOutputCount']
    assert all(payload['managed13'][n]==h for n,h in managed.items())
    assert ('OcctSharp.dll' not in managed)==(kind=='modules')
    observations.append(dict(consumer=kind,passed=count,retained=count-7,added=7,actualNative62=True,exactCachePackages=len(deps),managedOutputs=len(managed)))
out=root/'artifacts/d8-sdk-public-reception1'
assert not out.exists()
out.mkdir()
(out/'verification.json').write_text(json.dumps(dict(state='PUBLIC89_INDEPENDENTLY_AUDITED_APPLICATION_NOT_ACCEPTED',source=dict(path=str(verification),sha256=sha(verification)),consumers=observations,packageAccepted=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print(observations)
