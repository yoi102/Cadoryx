"""Bind the complete application63 result to its exact public-package payload."""
from collections import Counter
from pathlib import Path
import argparse
import hashlib
import json
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
parser=argparse.ArgumentParser();parser.add_argument('--attempt',type=int,required=True);args=parser.parse_args()
stage=ROOT/f'artifacts/d8-context-material91-{args.attempt}'
prep=read(stage/'preparation.json');work=Path(prep['workspace'])
assert prep['expectedCases']==63 and prep['expectedNativeCases']==46
for row in prep['files']:assert sha(Path(row['path']))==row['sha256']
assert sha(Path(prep['reception']['path']))==prep['reception']['sha256']
sdk=read(Path(prep['reception']['path']))
assert sdk['state']=='FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
expected_native={r['name']:r['sha256'] for r in sdk['native62']}
expected_managed={r['name']:r['sha256'] for r in sdk['managed13']}
assert len(expected_native)==62 and len(expected_managed)==13
project=ET.parse(work/'Reader.Tests.csproj')
assert not project.findall('.//ProjectReference')
assert [(r.get('Include'),r.get('Version')) for r in project.findall('.//PackageReference') if r.get('Include','').startswith('OcctSharp')]==[('OcctSharp','[8.0.1-preview.91]')]
locked=read(work/'packages.lock.json')
dependencies=[(n,d) for values in locked['dependencies'].values() for n,d in values.items() if n.startswith('OcctSharp')]
assert len(dependencies)==14
for name,dependency in dependencies:
    assert dependency['resolved']=='8.0.1-preview.91'
    package=stage/'packages'/name.lower()/'8.0.1-preview.91'/f'{name.lower()}.8.0.1-preview.91.nupkg'
    assert sha(package)==next(r['sha256'] for r in sdk['packages'] if r['name']==f'{name}.8.0.1-preview.91.nupkg')
catalogues=[];observations=[]
for config in ('release','debug'):
    build=read(stage/f'build-{config}-exit.json');terminal=read(stage/f'runtime-{config}-exit.json')
    assert build['exitCode']==terminal['exitCode']==0
    assert build['logSha256']==sha(stage/f'build-{config}.log') and terminal['logSha256']==sha(stage/f'runtime-{config}.log')
    text=(stage/f'build-{config}.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in text and '0 Error(s)' in text
    trx=stage/config/'runtime.trx';tree=ET.parse(trx).getroot();rows=tree.findall('.//{*}UnitTestResult')
    counts=tree.find('.//{*}Counters').attrib
    assert len(rows)==int(counts['total'])==int(counts['executed'])==int(counts['passed'])==63
    assert int(counts['failed'])==int(counts['notExecuted'])==0 and all(r.get('outcome')=='Passed' for r in rows)
    entries={(r.get('testId'),r.get('executionId')) for r in tree.findall('.//{*}TestEntry')}
    definitions={r.get('id'):r for r in tree.findall('.//{*}UnitTest')}
    assert len(entries)==63 and len({r.get('executionId') for r in rows})==63
    assert set(definitions)=={r.get('testId') for r in rows}
    for row in rows:
        assert (row.get('testId'),row.get('executionId')) in entries
        definition=definitions[row.get('testId')];method=definition.find('{*}TestMethod')
        name=method.get('className')+'.'+method.get('name')
        assert row.get('testName')==name or row.get('testName').startswith(name+'(')
        assert method.get('codeBase').lower()==definition.get('storage').lower()
    names=Counter(r.get('testName') for r in rows);original=Counter(prep['originalCaseNames'])
    assert sum(original.values())==26 and all(names[n]==v for n,v in original.items())
    new=names-original
    for family,count in [('FiniteFromUntilNativeCandidate91Tests',4),('FiniteFromUntilCut91NativeTests',4),
                         ('FiniteFromUntilOverlap91NativeTests',8),('SurfaceEvaluatorBranchProofTests',17),('NativeSurfaceEvaluatorProof91Tests',4)]:
        assert sum(v for n,v in new.items() if n.startswith('Cadoryx.Tests.'+family+'.'))==count
    binary=work/f'bin/{config.title()}/net10.0/win-x64'
    assert {p.name:sha(p) for p in binary.glob('OcctSharp*.dll')}==expected_managed
    native_path=stage/f'actual-native-{config}.jsonl'
    actual=[json.loads(line) for line in native_path.read_text(encoding='utf-8-sig').splitlines()]
    assert len(actual)==46 and len({r['pid'] for r in actual})==1
    cache={}
    for row in actual:
        assert row['observed']==len(row['modules'])==62
        assert {m['name']:m['sha256'] for m in row['modules']}==expected_native
        for module in row['modules']:
            path=Path(module['path']);assert path.parent.resolve()==(binary/'occt').resolve()
            if path not in cache:cache[path]=sha(path)
            assert cache[path]==module['sha256']
    catalogues.append(names)
    observations.append(dict(configuration=config,passed=63,trx=ref(trx),actualNative=ref(native_path),nativeCases=46,actualNative62=True,managed13=True))
assert catalogues[0]==catalogues[1]
target=stage/'verification.json';assert not target.exists(),'Preserve independent audit'
target.write_text(json.dumps(dict(state='BOTH_CONTEXT91_APPLICATION63_ORIGINAL26_FROMUNTIL16_MATH17_NATIVE_EVALUATOR4_EXACT14_VERIFIED',
    preparation=ref(stage/'preparation.json'),reception=prep['reception'],configurations=observations,
    original26NamesAndMultiplicityRetained=True,exactCachePackages=14,managedOutputs=13,productApplied=False,
    physicalWindow=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Both application63 verified: original26 retained, FromUntil16/math17/native-evaluator4, exact14/managed13, native62 observed in46 cases each. Product/UI acceptance separate.')
