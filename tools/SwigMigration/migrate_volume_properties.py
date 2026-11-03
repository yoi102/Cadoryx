"""Migrate volume consumers to the complete raw-SWIG integration source; no tests."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'volume-properties-batch1.json'
    archive = DEST / 'volume-properties-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    changes = []
    count = 0
    for name in filter(None, names):
        p = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in p.parts):
            continue
        full = ROOT / p
        old = full.read_text('utf-8-sig')
        new = old
        for old_method, new_method in [('InspectAdaptiveProperties', 'InspectAdaptiveVolumeProperties'),
                                       ('InspectProperties', 'InspectVolumeProperties')]:
            prefix = r'\.' + old_method + r'\(\s*(?:global::)?(?:OcctSharp\.)?InspectionPropertyKind\.Volume\s*'
            new, n = re.subn(prefix + r',\s*', '.' + new_method + '(', new)
            count += n
            new, n = re.subn(prefix + r'\)', '.' + new_method + '()', new)
            count += n
        if old != new:
            if 'using Cadoryx.NativeOcct;' not in new:
                new = 'using Cadoryx.NativeOcct;\n' + new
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
        json.dump(dict(state='VOLUME_SOURCE_MIGRATION_NOT_BUILDABLE_NOT_EXECUTED', changes=rows,
            callSites=count, preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), volumeCalls=count, record=str(report))))


if __name__ == '__main__':
    main()
