"""Move authored topology/geometry inspections to raw SWIG and application snapshots."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'geometry-inspection-batch1.json'
    archive = DEST / 'geometry-inspection-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    snapshot_types = {
        'EdgeCurveSnapshot': 'EdgeGeometry', 'FaceSurfaceSnapshot': 'FaceGeometry',
        'CurveEvaluation': 'EdgeEvaluation', 'CurveDerivativeEvaluation': 'EdgeDerivativeEvaluation',
        'SurfaceEvaluation': 'FaceEvaluation', 'SurfaceDerivativeEvaluation': 'FaceDerivativeEvaluation',
        'PcurveSnapshot': 'EdgePcurveGeometry', 'PcurveEvaluation': 'EdgePcurveEvaluation',
        'TopologyAdjacencyMap': 'TopologyAdjacency',
    }
    point_files = {
        'Cadoryx.Kernel.Occt/NativeHoleInspector.cs',
        'Cadoryx.Kernel.Occt/NativePlanarSizeInspector.cs',
        'Cadoryx.Kernel.Occt/OcctAssemblyDatums.cs',
        'Cadoryx.Kernel.Occt/OcctSketchEdgeProjection.cs',
    }
    changes = []
    for name in filter(None, names):
        path = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        new = old
        for old_enum, raw_enum in [('CurveGeometryType', 'GeomAbs_CurveType'), ('SurfaceGeometryType', 'GeomAbs_SurfaceType')]:
            new = re.sub(r'\b(?:global::)?(?:OcctSharp\.)?' + old_enum + r'\.(\w+)',
                         lambda match: 'global::OCCT.' + raw_enum + '.GeomAbs_' + match[1], new)
            new = re.sub(r'\b(?:global::)?(?:OcctSharp\.)?' + old_enum + r'\b', 'global::OCCT.' + raw_enum, new)
        for old_type, new_type in snapshot_types.items():
            new = re.sub(r'\b(?:global::)?(?:OcctSharp\.)?' + old_type + r'\b',
                         'global::Cadoryx.NativeOcct.' + new_type, new)
        for old_call, new_call in [
            ('RepairSnapshot.FindTopologyIndex', 'NativeTopologyEditing.FindTopologyIndex'),
            ('RepairSnapshot.FindTopologyPartnerIndex', 'NativeTopologyEditing.FindTopologyPartnerIndex'),
            ('RepairDiagnostics.WithOrientation', 'NativeTopologyEditing.WithOrientation'),
        ]:
            new = new.replace(old_call, new_call)
        if name in point_files:
            new = re.sub(r'\bGpPoint\b', 'ModelPoint', new)
        if re.search(r'\.(?:GetTopologyAdjacency|GetEdgeCurveSnapshot|GetFaceSurfaceSnapshot|EvaluateEdge|EvaluateEdgeDerivatives|EvaluateFace|EvaluateFaceDerivatives|GetPcurveSnapshot|EvaluatePcurve|ReplaceSubshape|RemoveSubshape)\(', new) or 'NativeTopologyEditing.' in new:
            if 'using Cadoryx.NativeOcct;' not in new:
                new = 'using Cadoryx.NativeOcct;\n' + new
        if old != new:
            changes.append((name, full, new, sha(full)))
    with zipfile.ZipFile(archive, 'x', compression=zipfile.ZIP_DEFLATED) as output:
        for name, full, _, before in changes:
            assert sha(full) == before, name
            output.write(full, name)
    rows = []
    for name, full, new, before in changes:
        assert sha(full) == before, name
        full.write_text(new, encoding='utf-8', newline='\n')
        rows.append(dict(path=name, before=before, after=sha(full)))
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='GEOMETRY_INSPECTION_SOURCE_MIGRATION_IN_PROGRESS', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
