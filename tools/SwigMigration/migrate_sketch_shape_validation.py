"""Replace validation properties on the reviewed native edge receivers only."""
import json
from pathlib import Path
import re
import zipfile

from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')
RECEIVERS = {
    'Cadoryx.Tests/SketchEndpointCurvatureTests.cs': ('edge',),
    'Cadoryx.Tests/SketchFiniteParametricContactSolveTests.cs': ('edge',),
    'Cadoryx.Tests/SketchMixedFiniteContactTests.cs': ('edge',),
    'Cadoryx.wpf/Diagnostics/SketchEndpointCurvatureSmokeRunner.cs': ('edge',),
    'tools/AnalyticalOffsetNativeProbe/Program.cs': ('edge',),
    'tools/EndpointCurvatureProbe/Program.cs': ('edge', 'solid'),
    'tools/FiniteContactProbe/Program.cs': ('edge',),
    'tools/MixedContactGeometryProbe/Program.cs': ('edge',),
    'tools/MixedContactProbe/Program.cs': ('edge',),
    'tools/OcctCapabilityProbe/Program.cs': ('edge', 'owned'),
    'tools/SlidingContactGeometryProbe/Program.cs': ('edge',),
    'tools/SlidingContactProbe/Program.cs': ('edge',),
}


def main():
    report = DEST / 'sketch-shape-validation-batch1.json'
    archive = DEST / 'sketch-shape-validation-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    changes = []
    for name, receivers in RECEIVERS.items():
        path = ROOT / name
        old = path.read_text('utf-8-sig')
        new = old
        count = 0
        for receiver in receivers:
            new, replaced = re.subn(r'\b' + receiver + r'\.IsValid\b', 'NativeBrep.IsValid(' + receiver + ')', new)
            count += replaced
        assert count > 0, name
        assert 'using Cadoryx.NativeOcct;' in new, name
        changes.append((name, path, new, sha(path), count))
    with zipfile.ZipFile(archive, 'x', compression=zipfile.ZIP_DEFLATED) as output:
        for name, path, _, before, _ in changes:
            assert sha(path) == before
            output.write(path, name)
    rows = []
    for name, path, new, before, count in changes:
        assert sha(path) == before
        path.write_text(new, encoding='utf-8', newline='\n')
        rows.append(dict(path=name, before=before, after=sha(path), nativeValidationCalls=count))
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='REVIEWED_SKETCH_NATIVE_SHAPE_VALIDATION_SOURCE_PORTED', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)), compilation='NOT RUN', tests='NOT RUN',
            originalAssertionsPreserved=True, legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), nativeValidationCalls=sum(row['nativeValidationCalls'] for row in rows))))


if __name__ == '__main__':
    main()
