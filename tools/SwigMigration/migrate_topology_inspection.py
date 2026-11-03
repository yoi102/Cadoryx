"""Wire application inspection data to raw SWIG consumers. Source edits only."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'topology-inspection-batch.json'
    archive = DEST / 'topology-inspection-preimages.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    updates = []
    for name in filter(None, names):
        path = Path(name)
        if any(p.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for p in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        new = re.sub(r'\b(?:OcctSharp\.)?BoundingBox3d\b', 'global::Cadoryx.NativeOcct.ModelBounds', old)
        if re.search(r'\.(?:GetTopologySummary|GetValidationReport|GetBoundingBox|Revolve)\(', new):
            if 'using Cadoryx.NativeOcct;' not in new:
                new = 'using Cadoryx.NativeOcct;\n' + new
        if new != old:
            updates.append((name, full, new, sha(full)))
    with zipfile.ZipFile(archive, 'x', compression=zipfile.ZIP_DEFLATED) as output:
        for name, full, _, before in updates:
            assert sha(full) == before, name
            output.write(full, name)
    rows = []
    for name, full, new, before in updates:
        assert sha(full) == before, name
        full.write_text(new, encoding='utf-8', newline='\n')
        rows.append(dict(path=name, before=before, after=sha(full)))
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='SOURCE_MIGRATION_IN_PROGRESS_NOT_BUILDABLE', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            migrationComplete=False, restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN',
            legacyArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
