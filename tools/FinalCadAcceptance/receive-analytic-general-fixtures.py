"""Receive actual authored BReps; native/application checks remain separate."""
from pathlib import Path
import hashlib
import json
import shutil

root=Path(__file__).resolve().parents[2]
stage=root.parent/'OcctSharp/OcctSharp/artifacts/d8-unit-1/analytic-general-fixtures-1'
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
freeze=read(stage/'freeze.json')
assert freeze['state']=='FROZEN_TWO_EXACT_GENERAL_SURFACE_LINE_FIXTURES'
assert sha(stage/'inputs.json')==freeze['inputsSha256']
assert sha(stage/'observations.json')==freeze['observationsSha256']
inputs=read(stage/'inputs.json')
assert sha(stage/'source.cpp')==inputs['sourceSha256']
assert sha(Path(inputs['compiler']))==inputs['compilerSha256']
observed=read(stage/'observations.json')
assert observed['state']=='PASS_AUTHORED_EXACT_PLANAR_GENERAL_SURFACE_LINE_BOUNDARIES'
author=observed['author']
assert author['poleGrid']==[[0,0,0],[0,1,0],[1,0,0],[1,1,0]]
assert author['weights']==[1,1,1,1] and author['degrees']==[1,1]
assert author['extent']==[0,1,0,1,0,0] and author['holes']==0 and not author['samplingOrFitting']
names={'bezier-unit-square-line-boundaries.brep':('Geom_BezierSurface',5,'d8-bezier-plane-line-boundary.brep'),
       'bspline-unit-square-line-boundaries.brep':('Geom_BSplineSurface',6,'d8-bspline-plane-line-boundary.brep')}
assert {Path(r['path']).name for r in freeze['files']}==set(names)
assert {r['name'] for r in observed['fixtures']}==set(names)
for row in observed['fixtures']:
    expected=names[row['name']]
    for key in ('beforeWrite','afterRead'):
        value=row[key]
        assert value['support']==expected[0] and not value['supportHasAlternateEvaluator']
        assert value['surfaceGuard']==[expected[1],0,0] and value['pcurveGuard']==[1,4,4]
        assert value['curve3DTypes']==['Geom_Line']*4 and value['pcurveTypes']==['Geom2d_Line']*4
        assert value['uvBounds']==[0,1,0,1] and abs(value['fullFaceArea']-1)<=1e-12
        assert value['allFourPolesAndWeightsChecked'] and value['valid']
for row in freeze['files']:
    path=Path(row['path'])
    assert path.parent==stage and path.stat().st_size==row['bytes'] and sha(path)==row['sha256']
out=root/'artifacts/d8-analytic-general-fixture-reception1'
assert not out.exists(),'Preserve prior fixture reception'
out.mkdir()
for name in ('freeze.json','inputs.json','observations.json','source.cpp'):
    shutil.copyfile(stage/name,out/name)
copied=[]
for row in freeze['files']:
    source=Path(row['path']);target=out/names[source.name][2]
    shutil.copyfile(source,target)
    copied.append(dict(source=str(source),path=str(target),sha256=sha(target)))
record=dict(state='TWO_ACTUAL_BREP_FIXTURE_BYTES_AUTHOR_OBSERVATIONS_AND_SOURCE_BOUND_NOT_APPLICATION_PROOF',
    files=copied,observationsSha256=sha(out/'observations.json'),
    independentlyNativeRead=False,productionBridgeDllLoadProof=False,
    rootTestFixturesApplied=False,commandVolumeVerified=False,AFComplete=False)
(out/'verification.json').write_text(json.dumps(record,indent=2)+'\n',encoding='utf-8')
print('Two real BRep fixture files and immutable author observations received; application/native reread not yet performed.')
