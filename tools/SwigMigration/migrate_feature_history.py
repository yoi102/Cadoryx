"""Move authored feature-result and exact history consumers to application SWIG orchestration."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'feature-history-batch1.json'
    archive = DEST / 'feature-history-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    types = ('BooleanHistoryModeling', 'TopologyBooleanOperation', 'ShapeHistoryModeling', 'DefeatureHistoryModeling',
             'LocalFeatureResult', 'LocalFeatureHistoryKind', 'LocalFeatureGroupSupport', 'LocalFeatureOperation',
             'LocalFeatureFaultKind', 'LocalFeatureReference', 'LocalFeatureHistoryItem', 'LocalFeatureContour',
             'LocalFeatureContourEdge', 'FilletSection', 'LocalFeatureFault', 'LocalFeatureDiagnostics')
    changes = []
    consumers = []
    for name in filter(None, names):
        path = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        consumed = [kind for kind in types if re.search(r'\b' + kind + r'\b', old)]
        if not consumed:
            continue
        # Db.LocalFeatureOperation is a separate document enum.
        if consumed == ['LocalFeatureOperation'] and 'OcctSharp.LocalFeatureOperation' not in old and 'using OcctSharp;' not in old:
            continue
        new = old
        for kind in types:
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
        json.dump(dict(state='FEATURE_HISTORY_SOURCE_INTEGRATION_PENDING_ALL_LOCAL_BUILDERS_AND_BOUNDED_NATIVE_DIAGNOSTICS',
            changes=rows, consumers=consumers, preimages=dict(path=str(archive), sha256=sha(archive)),
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), consumerFiles=len(consumers), record=str(report))))


if __name__ == '__main__':
    main()
