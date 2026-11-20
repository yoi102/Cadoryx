using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Xunit;
using Cadoryx.Db.History;

namespace Cadoryx.Tests.History;

public sealed class SwigHistoryProvenanceTests
{
    [Fact]
    public void CurrentTopologySelectionsRetainTheOriginalFullMapAdapter()
    {
        Assert.True(OcctGeometryKernel.IsTopologySelectionAdapter(OcctGeometryKernel.HistoryAdapterVersion));
        Assert.True(OcctGeometryKernel.IsTopologySelectionAdapter("OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / full-topology-brep-axis-v2"));
        Assert.False(OcctGeometryKernel.IsTopologySelectionAdapter(OcctGeometryKernel.LegacyHistoryAdapterVersion));
        Assert.False(OcctGeometryKernel.IsTopologySelectionAdapter(OcctGeometryKernel.PreviousAxisHistoryAdapterVersion));
        Assert.False(OcctGeometryKernel.IsTopologySelectionAdapter("future-adapter"));
    }

    [Theory]
    [InlineData(OcctGeometryKernel.HistoryAdapterVersion, "OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / full-topology-brep-axis-v2", 1)]
    [InlineData(OcctGeometryKernel.BooleanHistoryAdapterVersion, "OcctSharp 8.0.1-preview.28.cadoryx.h2b2.2 / boolean-full-topology-brep-axis-v1", 2)]
    [InlineData(OcctGeometryKernel.DefeatureHistoryAdapterVersion, "OcctSharp SDK30 / full-topology-brep-defeature-v1", 1)]
    [InlineData(OcctGeometryKernel.ComposedHoleHistoryAdapterVersion, "OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.6 / composed-drilling-history-v1", 3)]
    [InlineData(OcctGeometryKernel.RepetitionHistoryAdapterVersion, "OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.10 / multicopy-native-history-v1", 4)]
    [InlineData(OcctGeometryKernel.RepetitionHistoryAdapterVersion, "OcctSharp 8.0.1-preview.31.cadoryx.curve-inspection.9 / multicopy-native-history-v1", 4)]
    public void LegacyReplayRequiresIdenticalSourcesFingerprintsCountsAndNativeRows(string current, string legacy, int schema)
    {
        var expected = History(legacy, schema);
        var actual = expected with { AdapterVersion = current };
        expected.Validate();
        actual.Validate();
        Assert.True(OcctGeometryKernel.SameNativeHistoryReplay(actual, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { SourceRevision = GeometryRevisionId.New() }, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { SourceFingerprint = new string('E', 64) }, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { ResultFingerprint = new string('E', 64) }, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { ResultCount = 3 }, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual, expected with { AdapterVersion = "future-adapter" }));

        var swapped = actual with
        {
            Entries = actual.Entries.Select(row => row.ResultIndex is { } target ? row with { ResultIndex = 1 - target } : row).ToImmutableArray()
        };
        swapped.Validate();
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(swapped, expected));
        Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { Entries = actual.Entries.RemoveAt(0) }, expected));
        if (schema == 2)
        {
            var changedInput = actual.AdditionalSources[0] with { Fingerprint = new string('E', 64) };
            Assert.False(OcctGeometryKernel.SameNativeHistoryReplay(actual with { AdditionalSources = [changedInput] }, expected));
        }
    }

    private static TopologyHistory History(string adapter, int schema)
    {
        Guid? copyId = schema == 4 ? Guid.NewGuid() : null;
        var rows = ImmutableArray.Create(
            new TopologyHistoryEntry(0, HistoryShapeKind.Edge, TopologyEvolution.Modified, 0, HistoryShapeKind.Edge, CopyId: copyId),
            new TopologyHistoryEntry(1, HistoryShapeKind.Edge, TopologyEvolution.Unchanged, 1, HistoryShapeKind.Edge, CopyId: copyId));
        var history = new TopologyHistory(GeometryRevisionId.New(), new AssetId(new string('a', 64)),
            GeometryRevisionId.New(), new AssetId(new string('b', 64)), adapter,
            new string('C', 64), new string('D', 64), 2, 2, rows, schema);
        if (schema == 2)
            history = history with
            {
                AdditionalSources = [new(GeometryRevisionId.New(), new AssetId(new string('e', 64)), new string('F', 64), 2)],
                Entries = history.Entries.Add(new(0, HistoryShapeKind.Edge, TopologyEvolution.Unmapped, null, null, SourceArgument: 1))
            };
        return history;
    }
}
