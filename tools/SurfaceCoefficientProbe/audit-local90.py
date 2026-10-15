"""Audit domain diagnostics without treating process success as feature acceptance."""
from pathlib import Path
from itertools import product
import hashlib
import json
import math

ROOT=Path(__file__).resolve().parents[2]
STAGE=ROOT/'artifacts/d8-local90-domain-probe1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
prep=read(STAGE/'preparation.json')
assert prep['limitedCases']==8 and prep['limitedAssertionsAndTolerancesUnchanged']
for row in prep['files']:assert sha(Path(row['path']))==row['sha256']
for row in prep['inputs']:
    original=Path(row['source']['path']);copied=Path(row['copy']['path'])
    assert sha(original)==row['source']['sha256'] and sha(copied)==row['copy']['sha256']
    before,after=original.read_text(encoding='utf-8-sig'),copied.read_text(encoding='utf-8-sig')
    if row['versionReportLiteralOnly']:
        assert before.count('sdk = "8.0.1-preview.88"')==1
        before=before.replace('sdk = "8.0.1-preview.88"','sdk = "8.0.1-preview.90"')
    assert before==after
reception=Path(prep['reception']['path'])
assert sha(reception)==prep['reception']['sha256']
sdk=read(reception)
assert sdk['version']=='8.0.1-preview.90'
native={r['name']:r['sha256'] for r in sdk['native62']}
managed={r['name']:r['sha256'] for r in sdk['managed13']}
assert len(native)==62 and len(managed)==13
work=STAGE/'workspace'
dependencies=[(name,dep) for deps in read(work/'packages.lock.json')['dependencies'].values() for name,dep in deps.items() if name.startswith('OcctSharp')]
assert len(dependencies)==14
for name,dep in dependencies:
    assert dep['resolved']==sdk['version']
    filename=f'{name}.{sdk["version"]}.nupkg'
    expected=next(r['sha256'] for r in sdk['packages'] if r['name']==filename)
    assert sha(STAGE/'packages'/name.lower()/sdk['version']/filename.lower())==expected
configurations=[]
for config in ('release','debug'):
    for step in ('build','runtime'):
        terminal=read(STAGE/f'{step}-{config}-exit.json')
        assert terminal['exitCode']==0 and terminal['logSHA256']==sha(STAGE/f'{step}-{config}.log')
    build=(STAGE/f'build-{config}.log').read_text(encoding='utf-8-sig')
    assert '0 Warning(s)' in build and '0 Error(s)' in build
    result_path=STAGE/f'result-{config}.json';data=read(result_path)
    assert data['sdk']==sdk['version'] and data['diagnosisOnly'] and not data['productFeatureAccepted']
    assert len(data['rows'])==4
    assert len(data['locationRows'])==4 and {(r['spline'],r['locationOnly']) for r in data['locationRows']}==set(product((False,True),repeat=2))
    for row in data['locationRows']:
        assert row['sourceUnchanged'] and row['nativeGeometryAndCoefficientFrameMatched']
        assert all(math.isfinite(row[k]) and 0<=row[k]<=1e-7 for k in ('poleError','sampleError'))
    assert len(data['trimRows'])==2 and {r['spline'] for r in data['trimRows']}=={False,True}
    for row in data['trimRows']:
        assert row['sourceUnchanged'] and row['allBoundaryDefinitionsExact'] and not row['finiteProfileCoverageProved']
        assert len(row['loops'])==2 and sum(l['IsOuter'] for l in row['loops'])==1
        assert all(len(l['Segments'])==4 for l in row['loops'])
    output=work/f'bin/{config.title()}/net10.0/win-x64'
    assert {p.name:sha(p) for p in output.glob('OcctSharp*.dll')}==managed
    assert {r['name']:r['sha256'] for r in data['nativeModules']}==native
    assert len(data['nativeModules'])==62
    for row in data['nativeModules']:
        assert Path(row['path']).resolve()==(output/'occt'/row['name']).resolve()
        assert sha(Path(row['path']))==row['sha256']
    rows=data['limitedRows']
    assert len(rows)==8 and {(r['spline'],r['fromUntil'],r['hole']) for r in rows}==set(product((False,True),repeat=3))
    failures=[]
    for row in rows:
        assert not row['productFeatureAccepted']
        if not row['nativeBuildCompleted']:
            assert row['error']
            failures.append(dict(spline=row['spline'],fromUntil=row['fromUntil'],hole=row['hole'],error=row['error']))
            continue
        assert row['sourceUnchanged'] and row['completeNativeBoundaryCoverageChecked'] and row['originalFiniteStopCoversEntireNativeCaps']
        assert row['outsideVolume']<=1e-6 and abs(row['volume']-row['expectedVolume'])<=1e-7
        assert row['capArea']>1e-8 and not row['completeProfileCoverageProved']
        assert row['historyCopiesSurvivedResultDisposal']
        if row['fromUntil']:
            assert row['originalFiniteFromCoversEntireNativeCaps'] and row['fromCapArea']>1e-8
            assert abs(row['fromCapArea']-row['capArea'])<=1e-7
        else:assert row['completePlanarStartCoverageChecked']
    configurations.append(dict(configuration=config,result=ref(result_path),nativeBuildCasesPassed=8-len(failures),nativeBuildCasesFailed=len(failures),failures=failures,actual62=True))
out=STAGE/'verification.json';assert not out.exists()
record=dict(state='EXACT90_DOMAIN_DIAGNOSTIC_OUTCOMES_INDEPENDENTLY_AUDITED_NOT_PRODUCT_ACCEPTANCE',
    preparation=ref(STAGE/'preparation.json'),reception=prep['reception'],configurations=configurations,
    exactPackages=14,managed13=True,completeProfileCoverageProved=False,FromUntilAuthorImplemented=False,
    caseFailuresDeferred=False,productFeatureAccepted=False,AFComplete=False)
out.write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print(json.dumps(dict(domainNativeOutcomes=[dict(configuration=r['configuration'],passed=r['nativeBuildCasesPassed'],failed=r['nativeBuildCasesFailed']) for r in configurations],productFeatureAccepted=False)))
