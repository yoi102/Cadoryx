using Cadoryx.NativeOcct;
// Integration draft: move into Cadoryx.Tests only after the two actual SDK-authored
// BRep fixtures and qualified local SDK89 are independently received.
using System.Text.Json;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Xunit;
using DocumentSnapshot = Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Tests.Exchange;

namespace Cadoryx.Tests.Surfaces;

[Collection("ModelAgentNativeGates")]
public sealed class GeneralUntilAnalyticBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualLineBoundariesRetainGeneralUntilMaterialAuthorAndOriginalLimit(bool spline)
    {
        string fixture = ExchangeFixtureTests.Fixture(spline
            ? "d8-bspline-plane-line-boundary.brep" : "d8-bezier-plane-line-boundary.brep");
        using var source = NativeBrep.Read(fixture);
        Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE, source.Kind);
        var expectedKind = spline ? global::OCCT.GeomAbs_SurfaceType.GeomAbs_BSplineSurface : global::OCCT.GeomAbs_SurfaceType.GeomAbs_BezierSurface;
        var original = FreeformAuthoring.InspectOriginalSurfaceRepresentation(source);
        Assert.Equal(expectedKind, original.OriginalKind);
        Assert.False(original.HasAlternateEvaluator);
        var pcurves = FreeformAuthoring.InspectOriginalFacePCurveRepresentations(source);
        Assert.Equal(1, pcurves.WireCount);
        Assert.Equal(4, pcurves.EdgeOccurrenceCount);
        Assert.Equal(4, pcurves.PCurveBranchCount);
        var edges = source.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            Assert.Equal(4, edges.Count());
            Assert.All(edges, edge => Assert.Equal(global::OCCT.GeomAbs_CurveType.GeomAbs_Line, edge.GetEdgeCurveSnapshot().CurveType));
        }
        finally { foreach (var edge in edges) edge?.Dispose(); }
        Assert.InRange(Math.Abs(source.InspectAdaptiveProperties(MassPropertyKind.Area, 1e-11).Properties.Mass - 1), 0, 1e-7);

        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        string folder = Path.Combine(Path.GetTempPath(), "Cadoryx.GeneralUntilAnalyticBoundary", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); // Keep saved evidence on any assertion failure; clean up on pass.
        bool passed = false;
        try
        {
        await using (var session = new CadDocumentSession(DocumentSnapshot.Create("General line boundary"), assets, kernel, new InlineSessionDispatcher()))
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1, 1, 5, RigidTransform3d.Identity), "Target"));
            var target = session.Snapshot.Bodies.Values.Single();
            using var stop = source.Translated(0, 0, 12);
            using var stored = OcctGeometryBridge.StoreShape(stop, assets);
            await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry), "Line-boundary limit", target.PartId));
            var limiter = session.Snapshot.Features.Values.Single(f => f.Name == "Line-boundary limit");
            var inventory = await kernel.EnumerateSurfaceLimitsAsync(session.Snapshot, assets);
            var limit = Assert.Single(inventory, l => l.Selection.FeatureId == limiter.Id);
            Assert.Equal(ExtrusionSurfaceKind.General, limit.Kind);
            using var beforeSource = OcctGeometryBridge.ReadShape(limiter.Result, assets);
            using var beforeSourceMap = TopologySnapshot.Create(beforeSource);
            var recipe = new ExtrudeRecipe(new SketchProfile([new(.2, .2), new(.8, .2), new(.8, .8), new(.2, .8)]), 0,
                RigidTransform3d.Translate(0, 0, 5), new(Termination: ExtrusionTermination.FiniteSurface,
                    LimitFace: limit.Selection, LimitGeometry: limit.Geometry, SurfaceBranch: ExtrusionSurfaceBranch.Near));
            var before = session.Snapshot;
            await session.ExecuteAsync(new AddExtrusionCommand(recipe, "General line Until", target.PartId));
            var after = session.Snapshot;
            var feature = after.Features.Values.Single(f => f.Name == "General line Until");
            // Authored unit plane, a .6*.6 profile and exactly 12-5 height.
            Assert.InRange(Math.Abs(feature.Result.VolumeMm3 - 2.52), 0, 1e-7);
            Assert.Equal(before.Bodies.Count + 1, after.Bodies.Count);
            Assert.Equal(target, after.Bodies[target.Id]);
            Assert.Equal(limiter.Result, after.Features[limiter.Id].Result);
            using var afterSource = OcctGeometryBridge.ReadShape(after.Features[limiter.Id].Result, assets);
            using var afterSourceMap = TopologySnapshot.Create(afterSource);
            Assert.Equal(beforeSourceMap.Fingerprint, afterSourceMap.Fingerprint);
            await session.UndoAsync(); Assert.Same(before, session.Snapshot);
            await session.RedoAsync(); Assert.Same(after, session.Snapshot);
            var storage = new CadDocumentStorage(datumResolver: kernel);
            string saved = Path.Combine(folder, "general-lines.cadoryx");
            await session.SaveAsync(storage, saved);
            using var reopened = await storage.LoadAsync(saved, assets);
            var restored = reopened.Snapshot.Features[feature.Id];
            Assert.Equal(JsonSerializer.Serialize(feature.Recipe), JsonSerializer.Serialize(restored.Recipe));
            Assert.Equal(JsonSerializer.Serialize(feature.Result), JsonSerializer.Serialize(restored.Result));
            await kernel.ConfirmFiniteSurfaceExtrusionAsync((ExtrudeRecipe)restored.Recipe, restored.Result, assets);
        }
        Assert.Equal(0, assets.Count);
        passed = true;
        }
        finally { if (passed && Directory.Exists(folder)) try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
