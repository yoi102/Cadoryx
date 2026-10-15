"""Bind application reader source, exact public packages and actual native10 results."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import sys
import xml.etree.ElementTree as ET

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
attempt=int(sys.argv[1]) if len(sys.argv)>1 else 1
stage=ROOT/f'artifacts/d8-reader90-qualification{attempt}'
prep_path=stage/'preparation.json';prep=read(prep_path);work=Path(prep['workspace'])
for row in prep['files']:assert sha(Path(row['path']))==row['sha256']
for row in prep['inputs']:
    assert row['source']['sha256']==row['copy']['sha256']
    assert sha(Path(row['source']['path']))==sha(Path(row['copy']['path']))==row['copy']['sha256']
assert sha(Path(prep['reception']['path']))==prep['reception']['sha256']
sdk=read(Path(prep['reception']['path']))
managed={r['name']:r['sha256'] for r in sdk['managed13']}
native={r['name']:r['sha256'] for r in sdk['native62']}
assert sdk['version']=='8.0.1-preview.90'
project=ET.parse(work/'Reader.Tests.csproj')
assert not project.findall('.//ProjectReference') and not project.findall('.//InternalsVisibleTo')
assert all('InternalsVisibleTo' not in p.read_text() for p in work.glob('*.cs'))
dependencies=[(n,d) for target in read(work/'packages.lock.json')['dependencies'].values() for n,d in target.items() if n.startswith('OcctSharp')]
assert len(dependencies)==14
for name,dep in dependencies:
    assert dep['resolved']==sdk['version']
    package_name=f'{name}.{sdk["version"]}.nupkg'
    expected=next(r['sha256'] for r in sdk['packages'] if r['name']==package_name)
    assert sha(stage/'packages'/name.lower()/sdk['version']/package_name.lower())==expected
configs=[];previous=None
for config in ('release','debug'):
    for kind in ('build','runtime'):
        terminal=read(stage/f'{kind}-{config}-exit.json')
        assert terminal['exitCode']==0 and terminal['logSha256']==sha(stage/f'{kind}-{config}.log')
    build=(stage/f'build-{config}.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in build and '0 Error(s)' in build
    trx=stage/config/'runtime.trx';tree=ET.parse(trx).getroot()
    results=tree.findall('.//{*}UnitTestResult');counts=tree.find('.//{*}Counters').attrib
    assert len(results)==int(counts['total'])==int(counts['executed'])==int(counts['passed'])==10
    assert int(counts['failed'])==0 and all(r.attrib['outcome']=='Passed' for r in results)
    assert len({r.attrib['executionId'] for r in results})==10
    names=Counter(r.attrib['testName'] for r in results)
    assert previous is None or names==previous
    previous=names
    output=work/f'bin/{config.title()}/net10.0/win-x64'
    assert {p.name:sha(p) for p in output.glob('OcctSharp*.dll')}==managed
    assert {p.name:sha(p) for p in (output/'occt').glob('*.dll')}==native
    observation_path=stage/f'actual-native-{config}.jsonl'
    observations=[json.loads(line) for line in observation_path.read_text().splitlines()]
    assert len(observations)==10 and len({r['pid'] for r in observations})==1
    for observation in observations:
        assert observation['observed']==len(observation['modules'])==62
        assert {r['name']:r['sha256'] for r in observation['modules']}==native
        for row in observation['modules']:
            assert Path(row['path']).resolve()==(output/'occt'/row['name']).resolve()
            assert sha(Path(row['path']))==row['sha256']
    configs.append(dict(configuration=config,passed=10,trx=ref(trx),actualNative=ref(observation_path),perCaseActual62=10))
completeOwnerCertification=False
retainedPrior=None
if any(Path(r['copy']['path']).name=='DirectionalBoundaryCoefficientCertificate90.cs' for r in prep['inputs']):
    earlier_path=ROOT/'artifacts/d8-reader90-qualification3/verification.json'
    earlier=read(earlier_path)
    assert Counter(earlier['cases'])==previous
    old=(earlier_path.parent/'workspace/OriginalBoundaryReader90NativeTests.cs').read_text(encoding='utf-8-sig')
    current=(work/'OriginalBoundaryReader90NativeTests.cs').read_text(encoding='utf-8-sig')
    begin=current.index('        var complete=DirectionalBoundaryCoefficientCertificate90.CertifyAll(')
    end=current.index('        using var projection=DirectionalBoundaryProjections.Project(',begin)
    assert current[:begin]+current[end:]==old, 'All prior test bodies must remain, with only the complete-owner checks added'
    completeOwnerCertification=True
    retainedPrior=ref(earlier_path)
out=stage/'verification.json';assert not out.exists()
out.write_text(json.dumps(dict(state='BOTH_APPLICATION_READER90_NATIVE10_PUBLIC_PACKAGES_AND_ACTUAL62_VERIFIED',
    preparation=ref(prep_path),reception=prep['reception'],configurations=configs,cases=list(previous.elements()),
    exactPackages=14,managed13Matched=True,wholeBasisProjectionErrorBounded=True,sourceIdentityPreserved=True,
    completeOwnerCoefficientCertificationVerified=completeOwnerCertification,retainedPriorReader10=retainedPrior,
    originalUntilPathReplaced=False,finiteTrimCoverageProved=False,FromUntilAuthorImplemented=False,
    productApplied=False,AFComplete=False),indent=2)+'\n')
print('Application reader native10 both passed: complete original coefficients, projected basis, cache14/managed13/actual62; material and FromUntil separate.')
