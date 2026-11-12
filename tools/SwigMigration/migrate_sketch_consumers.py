"""Move basic sketch author references while preserving their original inputs and assertions."""
import json
from pathlib import Path
import re
import subprocess
import zipfile

from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')
TYPES = (
    'SketchPoint2d', 'SketchVector2d', 'SketchDirection2d', 'SketchPlane', 'SketchCurveKind',
    'SketchCurve2d', 'SketchTransform2d', 'SketchEvaluation', 'SketchProjection', 'SketchIntersection',
    'SketchIntersectionInspection', 'SketchModeling', 'SketchDiagnosticCode', 'SketchDiagnostic',
    'SketchValidationException', 'SketchBounds2d', 'SketchLoopMeasurement', 'SketchCurveChain2d',
    'SketchProfile2d', 'PlanarOffsetJoin',
)


def main():
    report = DEST / 'sketch-consumers-batch1.json'
    archive = DEST / 'sketch-consumers-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    changes = []
    consumers = []
    for name in filter(None, names):
        path = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        sdk_import = re.search(r'\busing\s+(?:static\s+)?OcctSharp(?:[.;])', old)
        explicit_sdk_type = any(re.search(r'\b(?:global::)?OcctSharp\.' + kind + r'\b', old) for kind in TYPES)
        if not sdk_import and not explicit_sdk_type:
            continue
        consumed = [kind for kind in TYPES if re.search(r'\b' + kind + r'\b', old)]
        if not consumed:
            continue
        new = old
        for kind in TYPES:
            new = re.sub(r'\b(?:global::)?OcctSharp\.' + kind + r'\b',
                         'global::Cadoryx.NativeOcct.' + kind, new)
        if 'using Cadoryx.NativeOcct;' not in new:
            new = 'using Cadoryx.NativeOcct;\n' + new
        consumers.append(dict(path=name, types=consumed))
        if new != old:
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
    for consumer in consumers:
        consumer['sha256'] = sha(ROOT / consumer['path'])
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='BASIC_SKETCH_SOURCE_CONSUMERS_PORTED_PENDING_EXPRESSIONS_AND_FREEFORM',
            changes=rows, consumers=consumers, preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), consumerFiles=len(consumers), record=str(report))))


if __name__ == '__main__':
    main()
