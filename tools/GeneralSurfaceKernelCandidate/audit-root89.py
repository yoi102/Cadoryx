"""Require original319 plus two actual analytic-boundary cases in both root configurations."""
from pathlib import Path
from collections import Counter
import json,hashlib,sys,xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[2]
attempt=int(sys.argv[1]) if len(sys.argv)>1 else 1
assert 1<=attempt<=100
stage=root/f'artifacts/d8-root89-verification{attempt}'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=p.relative_to(root).as_posix(),sha256=sha(p))
def cases(p):
    tree=ET.parse(p); rows=tree.findall('.//{*}UnitTestResult')
    assert all(r.attrib['outcome']=='Passed' for r in rows)
    assert len({r.attrib['executionId'] for r in rows})==len(rows)
    c=tree.find('.//{*}Counters').attrib
    assert len(rows)==int(c['total'])==int(c['executed'])==int(c['passed'])
    return Counter(r.attrib['testName'] for r in rows)
expected=cases(root/'artifacts/d8-root-combined-debug1/runtime.trx')+cases(root/'artifacts/af12-tool-description-fix1/release/runtime.trx')
assert sum(expected.values())==319
sdk=read(root/'artifacts/d8-sdk89-reception1/sdk-reception.json')
priorPath=root/'artifacts/af-final87-12/freeze.json'; prior=read(priorPath)
assert prior['expectedTotal']==7238 and prior['version']=='8.0.1-preview.88'
delta=None; discoveries=[];payloads=[]; results=[]
for config in ('Release','Debug'):
    run=stage/config.lower()
    assert read(run/'exit.json')['exitCode']==0
    actual=cases(run/'runtime.trx')
    added=actual-expected
    assert expected<=actual and sum(added.values())==2 and sum(actual.values())==321
    assert all(n.startswith('Cadoryx.Tests.GeneralUntilAnalyticBoundaryTests.') and v==1 for n,v in added.items())
    native=read(run/'loaded-native.json')['native']
    assert len(native)==62 and {r['name']:r['sha256'] for r in native}=={r['name']:r['sha256'] for r in sdk['native62']}
    for row in native:
        p=Path(row['path']);assert p.parent==root/f'Cadoryx.Tests/bin/{config}/net10.0/occt' and sha(p)==row['sha256']
    log=stage/f'discovery-{config.lower()}.log'
    discovered=Counter(line.strip() for line in log.read_text(encoding='utf-8-sig').splitlines() if line.strip().startswith('Cadoryx.Tests.'))
    before=Counter(next(c for c in prior['configurations'] if c['configuration']==config)['discoveredNames'])
    new=discovered-before
    assert discovered==before+new and sum(new.values())==2 and sum(discovered.values())==7240
    assert all(n.startswith('Cadoryx.Tests.GeneralUntilAnalyticBoundaryTests.') for n in new)
    assert delta is None or delta==new
    delta=new
    discoveries.append(ref(log));payloads.append(ref(root/f'Cadoryx.Tests/bin/{config}/net10.0/Cadoryx.Tests.dll'))
    results.append(dict(configuration=config,passed=321,trx=ref(run/'runtime.trx'),actualNative62=ref(run/'loaded-native.json')))
out=stage/'additional-discovery.json';assert not out.exists()
out.write_text(json.dumps(dict(priorFreeze=ref(priorPath),additionalNames=list(delta.elements()),rootDiscovery=discoveries,rootTestPayload=payloads,expectedTotal=7240,additionalProjects=['tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj'],AFComplete=False),indent=2)+'\n',encoding='utf-8')
(stage/'verification.json').write_text(json.dumps(dict(state='ROOT89_BOTH321_ORIGINAL319_PLUS_TWO_REAL_LINE_BOUNDARY_CASES',configurations=results,discoveredEach=7240,originalTestsAndBudgetsModified=False,outerGuardBeforeSource=ref(root/'artifacts/d8-root89-outer-guard1/OcctFiniteSurfaceExtrusion.cs'),laterOuterGuardChangeNotValidatedByTheseRuns=True,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Both root321 passed; original319 retained plus2; actual62 and discovery7240 exact.')
