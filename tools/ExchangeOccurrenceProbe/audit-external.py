"""Bind actual three-leg observations and report measured differences, not certification."""
from pathlib import Path
from datetime import datetime,timezone
import argparse,hashlib,json,math

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
def checked(row):
    path=Path(row['path'])
    if not path.is_absolute():path=ROOT/path
    assert sha(path)==row['sha256'],path
    return path
def ref(path):return dict(path=str(path),sha256=sha(path))
def comparison(name,before,after,basis):
    return dict(name=name,status='SameObservation' if before==after else 'Different',source=before,returned=after,basis=basis)
def pmi_counts(record):return {key:len(value) for key,value in record['pmi'].items() if isinstance(value,list)}
def close(a,b,tolerance):
    assert isinstance(a,(float,int)) and isinstance(b,(float,int)) and math.isfinite(a) and math.isfinite(b)
    return abs(a-b)<=tolerance
def leaf_geometry(left,right,same_graph):
    units=[r['documentLengthUnit'] for r in (left,right)]
    if not same_graph or not all(u['HasDeclaredLengthUnit'] for u in units):
        return dict(name='PerOccurrenceGeometry',status='NotComparable',basis='Ordered hierarchy and declared document units are both required')
    scales=[u['MetersPerUnit'] for u in units]
    if not all(isinstance(s,(float,int)) and math.isfinite(s) and s>0 for s in scales) or scales[0]!=scales[1]:
        return dict(name='PerOccurrenceGeometry',status='NotComparable',basis='Document unit scales differ or are invalid; no coordinate conversion inferred')
    before,after=left['leaves'],right['leaves']
    assert len(before)==len(after)
    rows=[]
    for index,(a,b) in enumerate(zip(before,after,strict=True)):
        rows.append(comparison('TopologyInventory',
            [a['valid'],a['solids'],a['faces']],[b['valid'],b['solids'],b['faces']],f'Ordered leaf {index}; no face identity mapping'))
        for key,tolerance in [('volume',1e-7),('area',1e-7)]:
            rows.append(dict(name=key,orderedLeaf=index,status='WithinTolerance' if close(a[key],b[key],tolerance) else 'Different',
                source=a[key],returned=b[key],comparisonUnit='NativeCoordinateCubed' if key=='volume' else 'NativeCoordinateSquared',absoluteTolerance=tolerance))
        coordinates=lambda leaf:[leaf['bounds'][corner][axis] for corner in ('Minimum','Maximum') for axis in ('X','Y','Z')]
        source_bounds,returned_bounds=coordinates(a),coordinates(b)
        matches=all(close(x,y,1e-5) for x,y in zip(source_bounds,returned_bounds,strict=True))
        rows.append(dict(name='NativeBoundingBox',orderedLeaf=index,status='WithinTolerance' if matches else 'Different',source=source_bounds,returned=returned_bounds,
            comparisonUnit='NativeCoordinate',absoluteTolerance=1e-5,basis='Raw native bounding-box observations; document attribute scale is not applied to geometry'))
    return dict(name='PerOccurrenceGeometry',status='Different' if any(r['status']=='Different' for r in rows) else 'WithinTolerance',measurements=rows,
        documentAttributeMetersPerUnit=scales[0],geometryToDocumentUnitCorrespondenceProved=False,
        basis='Raw numeric observations under identical hierarchy and document attribute scale; physical-unit conversion and persistent node or face identity are not inferred')
def native(path,expected):
    observed=read(path)
    modules=observed['nativeModules']
    assert len(modules)==62 and {Path(r['path']).name:r['sha256'] for r in modules}==expected
    for row in modules:checked(row)
    for row in observed['records']:assert sha(Path(row['path']))==row['sha256']
    return observed['records']

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('preparation',type=Path);parser.add_argument('--iteration',type=int,default=1)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();assert 1<=args.iteration<=100
    stage=args.preparation.resolve().parent;preparation=read(args.preparation)
    freeze=read(checked(preparation['applicationFreeze']))
    assert preparation['sdk']==freeze['version']
    assert freeze['version'] in ('8.0.1-preview.88','8.0.1-preview.89','8.0.1-preview.90','8.0.1-preview.91')
    for row in preparation['source']+preparation['payload']:checked(row)
    output=args.output.resolve();assert output.is_relative_to(stage) and not output.exists()
    terminals=[]
    for action in ('source','external','returned'):
        path=stage/f'runtime-{action}-{args.iteration}.exit.json'
        terminal=read(path);assert terminal['exitCode']==0 and terminal['action'].lower()==action
        assert terminal['preparationSHA256']==sha(args.preparation)
        terminals.append(ref(path))
    expected={r['name']:r['sha256'] for r in freeze['native62']}
    sourcePath=stage/f'source-{args.iteration}/native-observation.json'
    returnedPath=stage/f'returned-native-{args.iteration}.json'
    externalPath=stage/f'freecad-{args.iteration}/observation.json'
    source=native(sourcePath,expected);returned=native(returnedPath,expected)
    assert len(source)==2 and len(returned)==1
    author,written=source;back=returned[0];external=read(externalPath)
    assert external['observationCompleted']
    assert external['inputSha256']==written['sha256'] and external['returnedSha256']==back['sha256']
    assert sha(Path(external['input']))==external['inputSha256']
    assert sha(Path(external['returned']))==external['returnedSha256']
    assert pmi_counts(author)==dict(dimensions=1,tolerances=1,datums=1)
    assert len(author['leaves'])==5 and len(author['graph'])==8
    reports=[]
    for label,left,right in [('NativeToWrittenSTEP',author,written),('WrittenSTEPToExternalReturn',written,back)]:
        rows=[]
        # Canonical definition groups are meaningful only under the exact ordered hierarchy.
        graph=lambda r:[(g['name'],g['definitionName'],g['depth'],g['assembly']) for g in r['graph']]
        sameGraph=graph(left)==graph(right)
        rows.append(comparison('OrderedHierarchy',graph(left),graph(right),'Actual per-file ordered occurrence graph; no inferred identity'))
        if sameGraph:
            rows.append(comparison('DefinitionSharing',[g['definitionGroup'] for g in left['graph']],
                [g['definitionGroup'] for g in right['graph']],'First-observed canonical per-file definition groups'))
            worldLeft=[g['worldMatrix3x4'] for g in left['graph']];worldRight=[g['worldMatrix3x4'] for g in right['graph']]
            assert all(len(m)==12 for m in worldLeft+worldRight)
            matches=all(close(a,b,1e-5 if index%4==3 else 1e-7)
                for before,after in zip(worldLeft,worldRight,strict=True) for index,(a,b) in enumerate(zip(before,after,strict=True)))
            rows.append(dict(name='WorldPlacements',status='WithinTolerance' if matches else 'Different',
                source=worldLeft,returned=worldRight,translationTolerance=1e-5,axisTolerance=1e-7,
                basis='Native numeric coordinates; document and original STEP unit observations remain separate'))
            rows.append(comparison('AssignedGraphLayers',
                [{k:g[k] for k in ('layers','occurrenceLayers','definitionLayers') if k in g} for g in left['graph']],
                [{k:g[k] for k in ('layers','occurrenceLayers','definitionLayers') if k in g} for g in right['graph']],
                'Copied explicit root/occurrence/definition layers; per-face layers not measured'))
        else:
            for name in ('DefinitionSharing','WorldPlacements','AssignedGraphLayers'):
                rows.append(dict(name=name,status='NotComparable',basis='Ordered graph differs; no node mapping is inferred'))
        rows.append(leaf_geometry(left,right,sameGraph))
        rows.append(comparison('PMIInventoryCounts',pmi_counts(left),pmi_counts(right),
            'Owned native dimension/tolerance/datum inventories; matching counts do not establish semantic or reference preservation'))
        rows.append(dict(name='PMISemanticsAndReferences',status='NotComparable',
            basis='No cross-file face or label correspondence; full source and returned snapshots retained'))
        rows.append(dict(name='PerFaceGeometryAndStyle',status='NotComparable',
            basis='Measured face/style snapshots retained; observed slots are not persistent cross-file identity'))
        reports.append(dict(leg=label,measurements=rows))
    declarations=[]
    for directory in (stage/f'source-{args.iteration}',stage/f'freecad-{args.iteration}'):
        path=directory/'step-length-unit-declarations.json';unit=read(path)
        assert unit['inputSha256']==sha(Path(unit['input']))
        declarations.append(dict(reference=ref(path),observation=unit))
    result=dict(recordedAt=datetime.now(timezone.utc).isoformat(),schemaVersion=1,
        state='ACTUAL_EXTERNAL_OCCURRENCE_ROUNDTRIP_OBSERVED_WITH_EXPLICIT_COMPARABILITY_LIMITS',
        preparation=ref(args.preparation),applicationFreeze=preparation['applicationFreeze'],terminals=terminals,
        observations=[ref(sourcePath),ref(externalPath),ref(returnedPath)],reports=reports,
        documentUnits=[dict(path=r['path'],observation=r['documentLengthUnit']) for r in source+returned],
        originalSTEPDeclarations=declarations,
        externalPMIStatus=external['imported']['pmi'],
        externalObjectCountsAreNotOccurrenceCounts=True,perPMIOriginalUnitCorrespondenceProved=False,
        fullGeometryEquivalence=False,fullInteroperabilityAccepted=False,AFComplete=False)
    output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(result['state'])

if __name__=='__main__':main()
