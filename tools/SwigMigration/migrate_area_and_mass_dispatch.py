"""Switch all mass-kind dispatch and existing wire-face consumers after source ports."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'area-mass-dispatch-batch1.json'
    archive = DEST / 'area-mass-dispatch-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    changes = []
    for name in filter(None, names):
        path = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        new = re.sub(r'\b(?:global::)?(?:OcctSharp\.)?InspectionPropertyKind\b', 'MassPropertyKind', old)
        new = re.sub(r'\b(?:global::)?(?:OcctSharp\.)?PlanarWireFaces\.Create\b', 'NativePlanarFaces.Create', new)
        # The full dispatch now returns application-owned properties for all kinds.
        # Remove the temporary volume-only branching introduced by the prior batch.
        new = re.sub(r'\((property|kind)==MassPropertyKind\.Volume\?(\w+)\.InspectAdaptiveVolumeProperties\(([^()]*)\)\.Properties\.Mass:\2\.InspectAdaptiveProperties\(\1,\3\)\.Properties\.Mass\)',
                     r'\2.InspectAdaptiveProperties(\1,\3).Properties.Mass', new)
        new = re.sub(r'\((property|kind)==MassPropertyKind\.Volume\?(\w+)\.InspectVolumeProperties\(\)\.Mass:\2\.InspectProperties\(\1\)\.Mass\)',
                     r'\2.InspectProperties(\1).Mass', new)
        if ('MassPropertyKind' in new or 'NativePlanarFaces.Create' in new or
                re.search(r'\.(?:InspectProperties|InspectAdaptiveProperties)\(', new)):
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
        json.dump(dict(state='AREA_CALLBACK_AND_MASS_SOURCE_INTEGRATED_PENDING_WRAPPER_GENERATION', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
