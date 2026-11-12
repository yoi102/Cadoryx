"""Move authored snapshot consumers to the application-owned SWIG graph protocol."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')


def main():
    report = DEST / 'topology-snapshots-batch1.json'
    archive = DEST / 'topology-snapshots-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', '*.cs'], cwd=ROOT).decode().split('\0')
    types = {
        'RepairSnapshot': 'TopologySnapshot',
        'RepairIdentity': 'TopologySnapshotIdentity',
        'RepairSelection': 'TopologySelection',
        'RepairTopologyItem': 'TopologySnapshotItem',
        'RepairFindingKind': 'TopologyFindingKind',
        'RepairFinding': 'TopologyFinding',
        'RepairMetrics': 'TopologySnapshotMetrics',
        'RepairToleranceDistribution': 'TopologyToleranceDistribution',
        'RepairInspectionOptions': 'TopologyInspectionOptions',
        'RepairFreeBoundary': 'FreeTopologyBoundary',
    }
    changes = []
    for name in filter(None, names):
        path = Path(name)
        if any(part.lower() in {'artifacts', 'bin', 'obj', '.local', 'capability-evidence'} for part in path.parts):
            continue
        full = ROOT / path
        old = full.read_text('utf-8-sig')
        new = old.replace('RepairSnapshot.FindTopologyIndex', 'NativeTopologyEditing.FindTopologyIndex')
        new = new.replace('RepairSnapshot.FindTopologyPartnerIndex', 'NativeTopologyEditing.FindTopologyPartnerIndex')
        for previous, current in types.items():
            new = re.sub(r'\b(?:global::)?OcctSharp\.' + previous + r'\b',
                         'global::Cadoryx.NativeOcct.' + current, new)
            new = re.sub(r'\b' + previous + r'\b', current, new)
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
        json.dump(dict(state='TOPOLOGY_SNAPSHOT_SOURCE_WITH_PENDING_NATIVE_ITERATOR_BINDING', changes=rows,
            preimages=dict(path=str(archive), sha256=sha(archive)),
            pendingWrapperBinding='TopoDS_Iterator with retained native source graph and copied Value return',
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
