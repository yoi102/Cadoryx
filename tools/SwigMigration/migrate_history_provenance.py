"""Stamp SWIG-written history while preserving recognized original adapter contracts."""
import json
from pathlib import Path
import re
import subprocess
import zipfile
from inventory import ROOT, sha

DEST = Path('G:/proCache/Cadoryx/persistent/swig-migration-001')
CURRENT = 'OCCT.CSharp.Wrapper 8.0.1-preview.2 / '


def replace(text, previous, current):
    assert previous in text, previous
    return text.replace(previous, current)


def main():
    report = DEST / 'history-provenance-batch1.json'
    archive = DEST / 'history-provenance-preimages1.zip'
    assert not report.exists() and not archive.exists(), 'Preserve prior source evidence'
    names = subprocess.check_output(['git', 'ls-files', '-z', 'Cadoryx.Kernel.Occt/*.cs'], cwd=ROOT).decode().split('\0')
    changes = []
    for name in filter(None, names):
        full = ROOT / name
        old = full.read_text('utf-8-sig')
        new = old
        if name.endswith('/OcctLocalHistory.cs'):
            new = replace(new,
                'public const string HistoryAdapterVersion="OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / full-topology-brep-axis-v2";',
                'public const string HistoryAdapterVersion="' + CURRENT + 'full-topology-brep-axis-v2";\n'
                '    private const string OcctSharpHistoryAdapterVersion="OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / full-topology-brep-axis-v2";\n'
                '    private static bool IsTopologySelectionAdapter(string value)=>value is HistoryAdapterVersion or OcctSharpHistoryAdapterVersion;')
            new = replace(new, 'public const string DefeatureHistoryAdapterVersion="OcctSharp SDK30 / full-topology-brep-defeature-v1";',
                'public const string DefeatureHistoryAdapterVersion="' + CURRENT + 'full-topology-brep-defeature-v1";\n'
                '    private const string OcctSharpDefeatureHistoryAdapterVersion="OcctSharp SDK30 / full-topology-brep-defeature-v1";\n'
                '    private static bool IsDefeatureHistoryAdapter(string value)=>value is DefeatureHistoryAdapterVersion or OcctSharpDefeatureHistoryAdapterVersion;')
        if name.endswith('/OcctBooleanHistory.cs'):
            new = replace(new,
                'public const string BooleanHistoryAdapterVersion="OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / boolean-full-topology-brep-axis-v1";',
                'public const string BooleanHistoryAdapterVersion="' + CURRENT + 'boolean-full-topology-brep-axis-v1";\n'
                '    private const string OcctSharpBooleanHistoryAdapterVersion="OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / boolean-full-topology-brep-axis-v1";\n'
                '    private static bool IsBooleanHistoryAdapter(string value)=>value is BooleanHistoryAdapterVersion or OcctSharpBooleanHistoryAdapterVersion;')
        if name.endswith('/OcctRepetitionHistory.cs'):
            new = replace(new,
                'public const string RepetitionHistoryAdapterVersion="OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.10 / multicopy-native-history-v1";',
                'public const string RepetitionHistoryAdapterVersion="' + CURRENT + 'multicopy-native-history-v1";\n'
                '    private const string OcctSharpRepetitionHistoryAdapterVersion="OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.10 / multicopy-native-history-v1";')
            new = replace(new, 'value is RepetitionHistoryAdapterVersion or LegacyRepetitionHistoryAdapterVersion;',
                'value is RepetitionHistoryAdapterVersion or OcctSharpRepetitionHistoryAdapterVersion or LegacyRepetitionHistoryAdapterVersion;')
        if name.endswith('/OcctComposedHoleHistory.cs'):
            new = replace(new,
                'public const string ComposedHoleHistoryAdapterVersion="OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.6 / composed-drilling-history-v1";',
                'public const string ComposedHoleHistoryAdapterVersion="' + CURRENT + 'composed-drilling-history-v1";\n'
                '    private const string OcctSharpComposedHoleHistoryAdapterVersion="OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.6 / composed-drilling-history-v1";\n'
                '    private static bool IsComposedHoleHistoryAdapter(string value)=>value is ComposedHoleHistoryAdapterVersion or OcctSharpComposedHoleHistoryAdapterVersion;')
        new = re.sub(r'\b(selection|selected|face)\.AdapterVersion!=HistoryAdapterVersion',
                     lambda match: '!IsTopologySelectionAdapter(' + match[1] + '.AdapterVersion)', new)
        if name.endswith('/OcctContourLocalGeometry.cs'):
            new = replace(new, 'a.AdapterVersion==b.AdapterVersion;',
                '(a.AdapterVersion==b.AdapterVersion||IsTopologySelectionAdapter(a.AdapterVersion)&&IsTopologySelectionAdapter(b.AdapterVersion));')
        if name.endswith('/OcctHistoryResolver.cs'):
            new = replace(new, 'composed?history.AdapterVersion==ComposedHoleHistoryAdapterVersion:',
                'composed?IsComposedHoleHistoryAdapter(history.AdapterVersion):')
            new = replace(new, 'feature.Recipe is DefeatureRecipe?history.AdapterVersion==DefeatureHistoryAdapterVersion:',
                'feature.Recipe is DefeatureRecipe?IsDefeatureHistoryAdapter(history.AdapterVersion):')
            new = replace(new, 'feature.Recipe is BooleanRecipe?history.AdapterVersion==BooleanHistoryAdapterVersion:',
                'feature.Recipe is BooleanRecipe?IsBooleanHistoryAdapter(history.AdapterVersion):')
            new = replace(new, 'history.AdapterVersion==HistoryAdapterVersion||history.AdapterVersion==PreviousAxisHistoryAdapterVersion',
                'IsTopologySelectionAdapter(history.AdapterVersion)||history.AdapterVersion==PreviousAxisHistoryAdapterVersion')
            new = replace(new,
                '(actual.AdapterVersion==expected.AdapterVersion||expected.SchemaVersion==4&&IsRepetitionHistoryAdapter(actual.AdapterVersion)&&IsRepetitionHistoryAdapter(expected.AdapterVersion))&&',
                'SameHistoryAdapter(actual.AdapterVersion,expected.AdapterVersion,expected.SchemaVersion)&&')
            new = replace(new, '    private static int DrillingStageCount(GeometryRecipe recipe)=>recipe switch',
                '    private static bool SameHistoryAdapter(string actual,string expected,int schema)=>\n'
                '        actual==expected||\n'
                '        IsTopologySelectionAdapter(actual)&&IsTopologySelectionAdapter(expected)||\n'
                '        IsBooleanHistoryAdapter(actual)&&IsBooleanHistoryAdapter(expected)||\n'
                '        IsDefeatureHistoryAdapter(actual)&&IsDefeatureHistoryAdapter(expected)||\n'
                '        schema==3&&IsComposedHoleHistoryAdapter(actual)&&IsComposedHoleHistoryAdapter(expected)||\n'
                '        schema==4&&IsRepetitionHistoryAdapter(actual)&&IsRepetitionHistoryAdapter(expected);\n\n'
                '    private static int DrillingStageCount(GeometryRecipe recipe)=>recipe switch')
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
    with report.open('x', encoding='utf-8') as output:
        json.dump(dict(state='SWIG_HISTORY_WRITER_PROVENANCE_WITH_LEGACY_SELECTION_AND_REPLAY_COMPATIBILITY_SOURCE',
            changes=rows, preimages=dict(path=str(archive), sha256=sha(archive)),
            oldStoredHistoryRewritten=False, unknownAdaptersAccepted=False, geometricRebindingAdded=False,
            exactReplayFingerprintsCountsSourcesAndRowsRetained=True,
            restore='NOT RUN', compilation='NOT RUN', tests='NOT RUN', migrationComplete=False,
            legacyCadoryxArtifactsAccessed=False), output, indent=2)
        output.write('\n')
    print(json.dumps(dict(changedFiles=len(rows), record=str(report))))


if __name__ == '__main__':
    main()
