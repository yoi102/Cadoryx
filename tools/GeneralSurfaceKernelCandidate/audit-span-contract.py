"""Audit the two pure data-contract runs without claiming a FromUntil feature."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import sys
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
attempt=int(sys.argv[1]) if len(sys.argv)>1 else 1
assert 1<=attempt<=20
stage=ROOT/f'artifacts/d8-span-contract{attempt}';work=stage/'workspace'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
prep=read(stage/'preparation.json')
assert prep['expectedCases']==27 and not prep['SDKPackageReference'] and not prep['recipeActivated']
for row in prep['files']:assert sha(Path(row['path']))==row['sha256']
for row in prep['sourceInputs']:
    source,copied=Path(row['source']['path']),Path(row['copy']['path'])
    assert sha(source)==row['source']['sha256'] and sha(copied)==row['copy']['sha256']
    original=source.read_text(encoding='utf-8-sig')
    if row['observationInstrumentationOnly']:
        anchor='public sealed class FiniteSurfaceSpanReferenceTests\n{'
        original=original.replace(anchor,'public sealed class FiniteSurfaceSpanReferenceTests : IDisposable\n{\n    public FiniteSurfaceSpanReferenceTests()=>SpanNativeObservation.Record("before");\n    public void Dispose()=>SpanNativeObservation.Record("after");')
    assert original==copied.read_text(encoding='utf-8-sig')
project=ET.parse(work/'Span.Tests.csproj')
assert not project.findall('.//ProjectReference')
assert len(project.findall('.//Reference'))==1 and project.find('.//Reference').attrib['Include']=='Cadoryx.Db'
lock=read(work/'packages.lock.json')
assert all(not name.startswith('OcctSharp') for deps in lock['dependencies'].values() for name in deps)
configs=[];previous=None
for config,assembly in zip(('release','debug'),prep['baseDbAssemblies'],strict=True):
    assert sha(Path(assembly['path']))==assembly['sha256']
    for kind in ('build','runtime'):
        terminal=read(stage/f'{kind}-{config}-exit.json')
        assert terminal['exitCode']==0 and terminal['logSHA256']==sha(stage/f'{kind}-{config}.log')
    build=(stage/f'build-{config}.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in build and '0 Error(s)' in build
    output=work/f'bin/{config.title()}/net10.0'
    assert sha(output/'Cadoryx.Db.dll')==assembly['sha256']
    assert not list(output.glob('OcctSharp*.dll')) and not (output/'occt').exists()
    trx=stage/config/'runtime.trx';tree=ET.parse(trx).getroot()
    rows=tree.findall('.//{*}UnitTestResult');counts=tree.find('.//{*}Counters').attrib
    assert len(rows)==int(counts['total'])==int(counts['executed'])==int(counts['passed'])==27
    assert int(counts['failed'])==0 and all(row.attrib['outcome']=='Passed' for row in rows)
    assert len({row.attrib['executionId'] for row in rows})==27
    names=Counter(row.attrib['testName'] for row in rows)
    assert previous is None or names==previous
    previous=names
    observation_path=stage/f'native-observation-{config}.jsonl'
    observations=[json.loads(line) for line in observation_path.read_text().splitlines()]
    assert len(observations)==54 and Counter(row['phase'] for row in observations)=={'before':27,'after':27}
    assert len({row['pid'] for row in observations})==1
    assert all(row['observed']==0 and not row['modules'] for row in observations)
    configs.append(dict(configuration=config,passed=27,trx=ref(trx),nativeObservation=ref(observation_path),
        actualOCCTModuleObservations=54,loadedOCCTModules=0,baseDbAssembly=assembly))
out=stage/'verification.json';assert not out.exists()
out.write_text(json.dumps(dict(state='BOTH_FROMUNTIL_REFERENCE_CONTRACT27_PASS_ACTUAL_OCCT_MODULE_ZERO',
    sourcePreparation=ref(stage/'preparation.json'),configurations=configs,cases=list(previous.elements()),
    sourceIdentityAndRoleContractVerified=True,nativeTopologyConfirmed=False,geometryConstructed=False,
    recipeActivated=False,persistedFormatChanged=False,currentFull16CoversNewDataContract=False,
    firstFixtureSyntaxFailurePreserved=str(ROOT/'artifacts/d8-span-contract1/build-release.log'),AFComplete=False),indent=2)+'\n')
print('FromUntil data contract27 both passed; each54 observations report0 OCCT modules; recipe/kernel/storage/UI still not implemented.')
