"""Move existing diagnostic geometry setup out of the removed SDK namespace."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'fixture-consumers-batch.json'
    archive = DEST / 'fixture-consumers-preimages.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    point_files = {
        'Cadoryx.Tests/CurvedExchangeBoundsProbeTests.cs',
        'Cadoryx.Tests/ExchangeMeasurementTests.cs',
        'Cadoryx.Tests/PlanarFaceEditingBoundaryTests.cs',
        'Cadoryx.Tests/SolidOffsetTests.cs',
        'tools/OcctCapabilityProbe/IgesExtrusionProbe.cs',
        'tools/OcctCapabilityProbe/PlanarSizeFeatureProbe.cs',
    }
    changes = []
    for name in filter(None, names):
        p = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in p.parts):
            continue
        full = ROOT / p
        old = full.read_text('utf-8-sig')
        if not re.search(r'\bNative(?:Primitive|Topology|Construction)Fixtures\b', old):
            continue
        if name == 'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs':
            continue
        new = re.sub(r'\bOcctSharp\.(Native(?:Primitive|Topology|Construction)Fixtures)\b',
                     r'global::Cadoryx.NativeFixtures.\1', old)
        if 'using Cadoryx.NativeFixtures;' not in new:
            new = 'using Cadoryx.NativeFixtures;\n' + new
        if name in point_files:
            new = re.sub(r'\bGpPoint\b', 'global::Cadoryx.NativeOcct.ModelPoint', new)
        if re.search(r'\.(?:Extrude|GetTopologySummary|GetValidationReport|GetBoundingBox|CountSubShapes|Section|Offset|MakeThickSolid)\(', new):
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
        json.dump(dict(state='SOURCE_MIGRATION_IN_PROGRESS_NOT_BUILDABLE', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
