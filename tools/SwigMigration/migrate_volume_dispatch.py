"""Route existing mixed area/volume measure helpers through the new volume source."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'volume-dispatch-batch1.json'
    archive = DEST / 'volume-dispatch-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    changes = []
    for name in filter(None, names):
        p = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in p.parts):
            continue
        full = ROOT / p
        old = full.read_text('utf-8-sig')
        def adaptive(match):
            receiver, kind, tolerance = match.groups()
            return (f'({kind}==InspectionPropertyKind.Volume?{receiver}.InspectAdaptiveVolumeProperties({tolerance}).Properties.Mass:'
                    f'{receiver}.InspectAdaptiveProperties({kind},{tolerance}).Properties.Mass)')
        new = re.sub(r'\b(\w+)\.InspectAdaptiveProperties\((property|kind),\s*([\deE.+-]+)\)\.Properties\.Mass', adaptive, old)
        def ordinary(match):
            receiver, kind = match.groups()
            return f'({kind}==InspectionPropertyKind.Volume?{receiver}.InspectVolumeProperties().Mass:{receiver}.InspectProperties({kind}).Mass)'
        new = re.sub(r'\b(\w+)\.InspectProperties\((property|kind)\)\.Mass', ordinary, new)
        if old != new:
            if 'using Cadoryx.NativeOcct;' not in new:
                new = 'using Cadoryx.NativeOcct;\n' + new
            # This receiver is explicitly a TopoDS_Shape in each affected helper.
            new = new.replace('if(shape.Kind==kind)', 'if(shape.ShapeType()==kind)')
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
        json.dump(dict(state='SOURCE_DISPATCH_MIGRATED_AREA_LENGTH_STILL_PENDING', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
