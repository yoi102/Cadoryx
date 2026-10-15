"""Audit mathematical coefficient scope, source fidelity and actual no-OCCT observations."""
from pathlib import Path
from collections import Counter
import json,hashlib,sys,xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[2]
iteration=int(sys.argv[1]) if len(sys.argv)>1 else 1
assert iteration in (1,2,3,4)
expectedCount={1:6,2:10,3:22,4:22}[iteration]
stage=root/f'artifacts/d8-boundary-coefficient-draft1/qualification{iteration}'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
prep=read(stage/'preparation.json');work=stage/'workspace'
for row in prep['files']:assert sha(work/row['path'])==row['sha256']
for row in prep['sourceInputs']:
    original=Path(row['source']);copied=Path(row['copy'])
    assert sha(original)==row['sourceSha256'] and sha(copied)==row['sha256']
    source=original.read_text(encoding='utf-8-sig')
    if row['instrumentationOnly']:
        class_name=original.stem
        anchor=f'public sealed class {class_name}\n{{'
        source=source.replace(anchor,f'public sealed class {class_name} : IDisposable\n{{\n    public {class_name}()=>NativeObservation.Record("before");\n    public void Dispose()=>NativeObservation.Record("after");')
    assert source==copied.read_text(encoding='utf-8-sig')
project=ET.parse(work/'Proof.Tests.csproj')
assert not project.findall('.//ProjectReference')
assert all(not p.attrib['Include'].startswith('OcctSharp') for p in project.findall('.//PackageReference'))
lock=read(work/'packages.lock.json')
assert all(not n.startswith('OcctSharp') for target in lock['dependencies'].values() for n in target)
records=[];expected=None
for config in ('release','debug'):
    assert read(stage/f'build-{config}-exit.json')['exitCode']==read(stage/f'runtime-{config}-exit.json')['exitCode']==0
    log=(stage/f'build-{config}.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in log and '0 Error(s)' in log
    trx=stage/config/'runtime.trx';tree=ET.parse(trx);rows=tree.findall('.//{*}UnitTestResult')
    counts=tree.find('.//{*}Counters').attrib
    assert len(rows)==int(counts['total'])==int(counts['executed'])==int(counts['passed'])==expectedCount
    assert all(r.attrib['outcome']=='Passed' for r in rows) and len({r.attrib['executionId'] for r in rows})==expectedCount
    names=Counter(r.attrib['testName'] for r in rows)
    assert expected is None or names==expected
    expected=names
    observations=stage/f'native-observation-{config}.jsonl'
    actual=[json.loads(line) for line in observations.read_text().splitlines()]
    assert len(actual)==expectedCount*2 and Counter(r['phase'] for r in actual)=={'before':expectedCount,'after':expectedCount}
    assert len({r['pid'] for r in actual})==1
    assert all(r['observed']==0 and not r['modules'] for r in actual)
    output=work/f'bin/{config.title()}/net10.0'
    assert not list(output.glob('OcctSharp*.dll')) and not (output/'occt').exists()
    records.append(dict(configuration=config,passed=expectedCount,trx=dict(path=str(trx),sha256=sha(trx)),actualNoOcctObservations=dict(path=str(observations),sha256=sha(observations)),observations=expectedCount*2,processId=actual[0]['pid']))
retainedBodies=None
if iteration in (2,3,4):
    prior=root/f'artifacts/d8-boundary-coefficient-draft1/qualification{1 if iteration==2 else 2}/verification.json'
    earlier=read(prior)
    assert set(earlier['cases'])<=set(expected) and len(earlier['cases'])=={2:6,3:10,4:10}[iteration]
    original_path=root/'artifacts/d8-boundary-coefficient-draft1/ProjectedBoundaryCoefficientProofTests.cs' if iteration==2 else prior.parent/'source/ProjectedBoundaryCoefficientProofTests.cs'
    original=original_path.read_text(encoding='utf-8-sig')
    current=(stage/'source/ProjectedBoundaryCoefficientProofTests.cs').read_text(encoding='utf-8-sig')
    def body(text,name):
        start=text.index('public void '+name+'()');begin=text.index('{',start);depth=0
        for end in range(begin,len(text)):
            depth+=(text[end]=='{')-(text[end]=='}')
            if depth==0:return text[start:end+1]
        raise AssertionError('Unclosed test body')
    retainedBodies={}
    for name in earlier['cases']:
        method=name.split('.')[-1]
        old=body(original,method);assert old==body(current,method)
        retainedBodies[method]=hashlib.sha256(old.encode()).hexdigest().upper()
out=stage/'verification.json';assert not out.exists()
out.write_text(json.dumps(dict(state=f'BOTH_MANAGED_COEFFICIENT{expectedCount}_PASS_ORIGINAL_BODIES_AND_ACTUAL_OCCT_MODULE_ZERO',configurations=records,cases=list(expected.elements()),retainedOriginalSixBodies=retainedBodies,sourcePreparation=dict(path=str(stage/'preparation.json'),sha256=sha(stage/'preparation.json')),nativeCurveBindingProved=False,locationRepresentationProved=False,wholeTrimOrMaterialProved=False,FromUntilAuthorImplemented=False,rootProductApplied=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print(f'Both coefficient{expectedCount} passed, original bodies unchanged, each{expectedCount*2} actual observations report0 OCCT modules; native/domain/FromUntil obligations still open.')
