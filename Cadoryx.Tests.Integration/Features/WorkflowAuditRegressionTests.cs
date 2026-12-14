using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Analysis;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Analysis;
using Cadoryx.Editor.Cam;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Cadoryx.Sketching;
using Cadoryx.Tests.Analysis;
using Cadoryx.Tests.Sketches;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// End-to-end regression suite for the CAD workflow audit (Checkpoints A–F):
/// topological persistence, honest freeze on ambiguity, rollback editing & serial insertion,
/// saved exploded views, configuration suppression, non-destructive sheet-metal 3D flatten,
/// CAM controller post-processors, and FEA safety factor / probing / 3D glyphs.
/// </summary>
public sealed class WorkflowAuditRegressionTests
{
    private static ExactTopologySelection SelectTopology(
        DocumentSnapshot doc,
        FeatureDefinition feature,
        IAssetStore assets,
        global::OCCT.TopAbs_ShapeEnum shapeKind,
        Func<ModelBounds, bool> match)
    {
        using var shape = OcctGeometryBridge.ReadShape(feature.Result, assets);
        using var map = TopologySnapshot.Create(shape);
        foreach (var entry in map.Topology)
        {
            if (entry.Kind != shapeKind) continue;
            using var sub = map.CopySubshape(entry.Selection);
            if (!match(sub.GetBoundingBox())) continue;
            var histKind = shapeKind == global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE ? HistoryShapeKind.Face : HistoryShapeKind.Edge;
            return new ExactTopologySelection(
                doc.Id, feature.Id, feature.Result.Revision, feature.Result.AssetId,
                map.Fingerprint, entry.Selection.Index, histKind, OcctGeometryKernel.HistoryAdapterVersion);
        }
        throw new InvalidOperationException("Expected topology entity was not found on feature shape.");
    }

    private static IReadOnlyList<ExactTopologySelection> SelectAllEdges(
        DocumentSnapshot doc,
        FeatureDefinition feature,
        IAssetStore assets,
        Func<ModelBounds, bool> match)
    {
        using var shape = OcctGeometryBridge.ReadShape(feature.Result, assets);
        using var map = TopologySnapshot.Create(shape);
        var found = new List<ExactTopologySelection>();
        foreach (var entry in map.Topology)
        {
            if (entry.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE) continue;
            using var sub = map.CopySubshape(entry.Selection);
            if (!match(sub.GetBoundingBox())) continue;
            found.Add(new ExactTopologySelection(
                doc.Id, feature.Id, feature.Result.Revision, feature.Result.AssetId,
                map.Fingerprint, entry.Selection.Index, HistoryShapeKind.Edge, OcctGeometryKernel.HistoryAdapterVersion));
        }
        return found;
    }

    [Fact]
    public async Task TaskABC_ParametricPlate_MultiHole_CornerFillets_ExactDatum_NativeProjection_Boss_RebuildsCleanlyFrom100To120Mm()
    {
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        var solver = new ManagedSketchConstraintSolver();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher())
        {
            AutoRematchTopology = true
        };

        // 1. Base plate 100 x 60 x 20 driven by parameter Width = 100 mm
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100, 60, 20, RigidTransform3d.Identity), "Plate", part));
        var plate = session.Snapshot.Features.Values.Single();
        var widthParam = new CadParameter(Guid.NewGuid(), "Width", ParameterDimension.Length, "100 mm");
        var widthBinding = new ParameterBinding(Guid.NewGuid(), widthParam.Id, ParameterTarget.Feature(plate.Id, "X"));
        await session.ExecuteAsync(new SetParametersCommand(new([widthParam], [widthBinding])));
        plate = session.Snapshot.Features[plate.Id];

        // 2. Multi-point 4x M6 counterbored Hole feature on top face (Z = 20)
        var topFrame = RigidTransform3d.Translate(0, 0, 20);
        var holeRecipe = new HoleRecipe(
            plate.Result,
            topFrame,
            new Point2d(15, 15),
            Diameter: 6.6,
            Through: true,
            Depth: 0,
            Head: HoleHead.Counterbore,
            HeadDiameter: 11.0,
            HeadDepth: 6.0)
        {
            AdditionalPositions = [new(15, 45), new(85, 15), new(85, 45)]
        };
        await session.ExecuteAsync(new AddHoleCommand(plate.OutputBodyId, holeRecipe, "MountingHoles"));
        var holes = session.Snapshot.Features.Values.Single(f => f.Recipe is HoleRecipe);
        // 2026-12-14 audit: "less than the plate minus 1000 mm³" passed with one hole (one counterbore removes about 1049 mm³). Each of the
        // four removes the counterbore (Ø11 x 6) and the rest of the through hole (Ø6.6 x 14).
        double oneHole = Math.PI * (5.5 * 5.5 * 6 + 3.3 * 3.3 * 14);
        Assert.InRange(holes.Result.VolumeMm3, plate.Result.VolumeMm3 - 4 * oneHole - 0.5, plate.Result.VolumeMm3 - 4 * oneHole + 0.5);

        // 3. 4x R5 vertical corner ContourLocal fillets
        var cornerEdges = SelectAllEdges(session.Snapshot, holes, assets, b =>
            b.SizeX < 1e-4 && b.SizeY < 1e-4 && b.SizeZ > 19.9 &&
            (Math.Abs(b.Minimum.X) < 1e-4 || Math.Abs(b.Maximum.X - 100) < 1e-4) &&
            (Math.Abs(b.Minimum.Y) < 1e-4 || Math.Abs(b.Maximum.Y - 60) < 1e-4));
        Assert.Equal(4, cornerEdges.Count);
        var programs = ImmutableArray.CreateBuilder<ContourLocalProgram>(4);
        foreach (var edge in cornerEdges)
        {
            var chain = await kernel.DiscoverContourAsync(session.Snapshot, edge, LocalFeatureOperation.Fillet, null, assets);
            programs.Add(new ContourLocalProgram(Guid.NewGuid(), edge, chain, new ConstantContourRadius(5.0)));
        }
        await session.ExecuteAsync(new AddContourLocalCommand(
            holes.OutputBodyId,
            new ContourLocalRecipe(holes.Result, LocalFeatureOperation.Fillet, programs.ToImmutable()),
            "CornerFillets"));
        var fillets = session.Snapshot.Features.Values.Single(f => f.Recipe is ContourLocalRecipe);

        // 4. ExactFace Datum Plane on top face (Z = 20)
        var topFace = SelectTopology(session.Snapshot, fillets, assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,
            b => Math.Abs(b.Minimum.Z - 20) < 1e-4 && Math.Abs(b.Maximum.Z - 20) < 1e-4);
        var topExact = await kernel.ResolveDatumGeometryAsync(session.Snapshot, topFace, assets);
        var datumId = Guid.NewGuid();
        var topDatum = new CadDatumPlane(datumId, part, "TopFaceDatum", DatumPlaneKind.Offset,
            DatumPlaneSource.Face(topExact, topFrame));
        await session.ExecuteAsync(new SetDatumsCommand(new DatumBook(
            ImmutableDictionary<Guid, CadDatumPlane>.Empty.Add(datumId, topDatum),
            ImmutableDictionary<SketchId, SketchDatumBinding>.Empty)));
        var resolvedDatum = session.Snapshot.Datums.Planes[datumId];

        // 5. Face-mounted Sketch bound to TopFaceDatum with a linked SketchNativeProjection edge + boss rectangle
        var frontTopEdge = SelectTopology(session.Snapshot, fillets, assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,
            b => Math.Abs(b.Minimum.Z - 20) < 1e-4 && Math.Abs(b.Maximum.Z - 20) < 1e-4 &&
                 Math.Abs(b.Minimum.Y) < 1e-4 && Math.Abs(b.Maximum.Y) < 1e-4 && b.SizeX > 50);
        var projectedEdge = await kernel.ProjectEdgeAsync(session.Snapshot, part, frontTopEdge, resolvedDatum.Frame, assets);
        var sketchDraft = new SketchDraft(CadSketch.Create(part, "BossSketch", resolvedDatum.Frame));
        var projectedId = sketchDraft.ProjectNative(projectedEdge);
        sketchDraft.SetConstruction([projectedId], true);
        sketchDraft.AddLine(new Point2d(35, 20), new Point2d(65, 20));
        var l0 = sketchDraft.Value.Lines[^1];
        sketchDraft.AddLine(new Point2d(65, 20), new Point2d(65, 40), start: l0.End);
        var l1 = sketchDraft.Value.Lines[^1];
        sketchDraft.AddLine(new Point2d(65, 40), new Point2d(35, 40), start: l1.End);
        var l2 = sketchDraft.Value.Lines[^1];
        sketchDraft.AddLine(new Point2d(35, 40), new Point2d(35, 20), start: l2.End, end: l0.Start);
        var l3 = sketchDraft.Value.Lines[^1];
        await session.ExecuteAsync(new UpsertSketchCommand(sketchDraft.Value, solver));
        var sketchId = sketchDraft.Value.Id;
        var updatedBook = session.Snapshot.Datums with
        {
            SketchBindings = session.Snapshot.Datums.SketchBindings.Add(sketchId, new SketchDatumBinding(sketchId, datumId, resolvedDatum.Revision))
        };
        await session.ExecuteAsync(new SetDatumsCommand(updatedBook));

        // 6. Extrude Boss (Add) from BossSketch onto filleted plate
        var sketch = session.Snapshot.Sketches[sketchId];
        var profileRef = SketchProfileReference.Create(sketch, [l0.Id, l1.Id, l2.Id, l3.Id]);
        var extrudeOptions = new ExtrusionOptions(Operation: ExtrusionOperation.Fuse, Source: fillets.Result);
        var extrudeRecipe = (ExtrudeRecipe)profileRef.Resolve(session.Snapshot, part,
            new ExtrudeRecipe(new([]), 12.0, sketch.Plane) { Options = extrudeOptions });
        await session.ExecuteAsync(new AddExtrusionCommand(extrudeRecipe, "CenterBoss", part, fillets.OutputBodyId, sketchSource: profileRef));
        var boss = session.Snapshot.Features.Values.Single(f => f.Recipe is ExtrudeRecipe);
        double volumeBefore = boss.Result.VolumeMm3;

        // 7. Parametric rebuild: change Width 100 mm -> 120 mm under AutoRematchTopology = true
        await session.ExecuteAsync(new SetParametersCommand(
            new([widthParam with { Expression = "120 mm" }], [widthBinding])));
        var after = session.Snapshot;
        after.Validate();

        Assert.Equal(120.0, after.Features[plate.Id].Result.Bounds.Max.X, 4);
        Assert.All(after.Features.Values, f => Assert.False(f.IsStale, $"Feature '{f.Name}' unexpectedly froze stale."));
        Assert.False(after.Datums.Planes[datumId].IsStale);
        var afterSketch = after.Sketches[sketchId];
        Assert.Single(afterSketch.NativeProjections);
        Assert.True(SketchNativeProjectionGeometry.IsCurrent(after, afterSketch, afterSketch.NativeProjections[0]));
        Assert.True(after.Features[boss.Id].Result.VolumeMm3 > volumeBefore + 20_000,
            "Final plate+boss solid volume should grow cleanly after 100 -> 120 mm resize.");

        // 8. Verify RepairStaleTopologyCommand recovers frozen references when AutoRematchTopology was off
        session.AutoRematchTopology = false;
        await session.ExecuteAsync(new SetParametersCommand(
            new([widthParam with { Expression = "130 mm" }], [widthBinding])));
        Assert.True(session.Snapshot.Features[fillets.Id].IsStale, "Strict-freeze mode must freeze downstream contour.");
        await session.ExecuteAsync(new RepairStaleTopologyCommand(solver));
        var repaired = session.Snapshot;
        repaired.Validate();
        Assert.All(repaired.Features.Values, f => Assert.False(f.IsStale, $"Feature '{f.Name}' remained stale after repair."));
        Assert.False(repaired.Datums.Planes[datumId].IsStale);
        Assert.True(SketchNativeProjectionGeometry.IsCurrent(repaired, repaired.Sketches[sketchId], repaired.Sketches[sketchId].NativeProjections[0]));
    }

    [Fact]
    public async Task TopologicalPersistence_FreezesHonestly_WhenReferencedFaceSplitsSymmetrically()
    {
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher())
        {
            AutoRematchTopology = true
        };

        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40, 40, 20, RigidTransform3d.Identity), "Base", part));
        var baseFeat = session.Snapshot.Features.Values.Single();
        // 2026-12-14 audit: with a plain 40 x 40 box the halves of the split face lay 0.275 from the old centre in bounding-box coordinates,
        // outside the 0.15 window, so the freeze came from "no candidate" and the tie of two candidates was never reached. A wing along Y,
        // away from the face, makes the body three times as long as the face: the halves now lie inside the window (checked below).
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 120, 20, RigidTransform3d.Translate(0, -40, 0)), "Wing", part));
        var wing = session.Snapshot.Features.Values.Single(f => f.Name == "Wing");
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse, [baseFeat.OutputBodyId, wing.OutputBodyId]));
        var fused = session.Snapshot.Features.Values.Single(f => f.Recipe is BooleanRecipe);
        // Start with a non-intersecting tool box so the cut initially preserves one intact XMax face.
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20, 4, 30, RigidTransform3d.Translate(60, 18, -5)), "Splitter", part));
        var splitter = session.Snapshot.Features.Values.Single(f => f.Name == "Splitter");
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut, [fused.OutputBodyId, splitter.OutputBodyId]));
        var cut = session.Snapshot.Features.Values.Single(f => f.Recipe is BooleanRecipe && f.Id != fused.Id);

        // Bind a PlanarPushPull face feature to the single XMax face (x = 40, y in [0, 40])
        var xMaxFace = SelectTopology(session.Snapshot, cut, assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,
            b => Math.Abs(b.Minimum.X - 40) < 1e-4 && Math.Abs(b.Maximum.X - 40) < 1e-4);
        await session.ExecuteAsync(new AddFaceFeatureCommand(
            cut.OutputBodyId, new PlanarPushPullRecipe(cut.Result, xMaxFace, 5.0, new Vector3d(1, 0, 0)), "PushFront"));
        var pushPull = session.Snapshot.Features.Values.Single(f => f.Recipe is PlanarPushPullRecipe);
        Assert.False(pushPull.IsStale);
        double pushed = pushPull.Result.VolumeMm3;

        // Control: a slot that leaves the face whole (x in [5, 25]) changes the cut, and the face is matched again on it.
        await session.ExecuteAsync(new RecomputeCommand(splitter.Id,
            new BoxRecipe(20, 4, 30, RigidTransform3d.Translate(5, 18, -5))));
        Assert.False(session.Snapshot.Features[pushPull.Id].IsStale, "A face the slot does not touch is matched again on the changed cut.");
        Assert.InRange(session.Snapshot.Features[pushPull.Id].Result.VolumeMm3, pushed - 20 * 4 * 20 - 0.01, pushed - 20 * 4 * 20 + 0.01);

        // Move the splitter to cut directly down the Y-symmetry axis (y in [18, 22]), splitting XMax into two identical faces!
        await session.ExecuteAsync(new RecomputeCommand(splitter.Id,
            new BoxRecipe(20, 4, 30, RigidTransform3d.Translate(30, 18, -5))));
        var after = session.Snapshot;
        Assert.False(after.Features[cut.Id].IsStale);
        // Both halves are candidates (inside the window): the freeze is the tie of two, not a face that is gone.
        var source = after.Features[cut.Id].Result;
        using (var shape = OcctGeometryBridge.ReadShape(source, assets))
        using (var map = TopologySnapshot.Create(shape))
        {
            var halves = new List<double>();
            foreach (var entry in map.Topology)
            {
                if (entry.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE) continue;
                using var sub = map.CopySubshape(entry.Selection);
                var b = sub.GetBoundingBox();
                if (Math.Abs(b.Minimum.X - 40) < 1e-4 && Math.Abs(b.Maximum.X - 40) < 1e-4)
                    halves.Add(((b.Minimum.Y + b.Maximum.Y) / 2 - source.Bounds.Min.Y) / (source.Bounds.Max.Y - source.Bounds.Min.Y));
            }
            Assert.Equal(2, halves.Count);
            Assert.All(halves, y => Assert.InRange(Math.Abs(y - 0.5), 0.01, OcctGeometryKernel.RelativeWindow));
        }
        Assert.True(after.Features[pushPull.Id].IsStale,
            "Ambiguous symmetric face split must honestly freeze the downstream face feature instead of guessing.");
    }

    /// <summary>A plate of the given width with through holes of Ø6 at the given X positions (Y = 20), as one hole feature.</summary>
    private static async Task<FeatureDefinition> DrilledPlate(CadDocumentSession session, DefinitionId part, string name, double width, params double[] xs)
    {
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(width, 40, 10, RigidTransform3d.Identity), name, part));
        var plate = session.Snapshot.Features.Values.Single(f => f.Name == name);
        var recipe = new HoleRecipe(plate.Result, RigidTransform3d.Translate(0, 0, 10), new Point2d(xs[0], 20), Diameter: 6, Through: true, Depth: 0)
        {
            AdditionalPositions = [.. xs.Skip(1).Select(x => new Point2d(x, 20))]
        };
        await session.ExecuteAsync(new AddHoleCommand(plate.OutputBodyId, recipe, name + " holes"));
        return session.Snapshot.Features.Values.Single(f => f.Recipe is HoleRecipe h && h.Source == plate.Result);
    }

    private static bool HoleWall(ModelBounds b, double x) =>
        Math.Abs(b.Minimum.X - (x - 3)) < 1e-3 && Math.Abs(b.Maximum.X - (x + 3)) < 1e-3 && b.SizeZ > 9.9;

    private static bool HoleRim(ModelBounds b, double x) =>
        Math.Abs(b.Minimum.X - (x - 3)) < 1e-3 && Math.Abs(b.Maximum.X - (x + 3)) < 1e-3 &&
        Math.Abs(b.Minimum.Z - 10) < 1e-3 && Math.Abs(b.Maximum.Z - 10) < 1e-3;

    [Fact]
    public async Task TopologicalPersistence_FreezesWhenLikeHolesShareTheWindow_InsteadOfPickingTheNearest()
    {
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher());
        var face = global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE;
        var edge = global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;

        // Widening a plate from 100 to 125 moves the bounding-box position of the hole at x = 50 from 0.5 to 0.4 and that of the hole at
        // x = 60 from 0.6 to 0.48: the wrong hole is the nearer one, so only "two candidates = ambiguous" keeps the reference from moving to it.
        var narrow = await DrilledPlate(session, part, "Narrow", 100, 50, 60);
        var wide = await DrilledPlate(session, part, "Wide", 125, 50, 60);
        var wall = SelectTopology(session.Snapshot, narrow, assets, face, b => HoleWall(b, 50));
        Assert.Null(await kernel.RematchAsync(session.Snapshot.Id, wide.Id, narrow.Result, wide.Result, wall, assets));
        var rim = SelectTopology(session.Snapshot, narrow, assets, edge, b => HoleRim(b, 50));
        Assert.Null(await kernel.RematchAsync(session.Snapshot.Id, wide.Id, narrow.Result, wide.Result, rim, assets));

        // The hole at x = 50 deleted: the one at x = 60 is the only candidate, but it descends from its own old hole as well, so the match is not mutual.
        var deleted = await DrilledPlate(session, part, "Deleted", 100, 60);
        Assert.Null(await kernel.RematchAsync(session.Snapshot.Id, deleted.Id, narrow.Result, deleted.Result, wall, assets));
        Assert.Null(await kernel.RematchAsync(session.Snapshot.Id, deleted.Id, narrow.Result, deleted.Result, rim, assets));

        // With one hole the same resize is unambiguous and the wall and the rim move to that hole.
        var single = await DrilledPlate(session, part, "Single", 100, 50);
        var singleWide = await DrilledPlate(session, part, "SingleWide", 125, 50);
        using var shape = OcctGeometryBridge.ReadShape(singleWide.Result, assets);
        using var map = TopologySnapshot.Create(shape);
        foreach (var (kind, at) in new (global::OCCT.TopAbs_ShapeEnum, Func<ModelBounds, bool>)[] { (face, b => HoleWall(b, 50)), (edge, b => HoleRim(b, 50)) })
        {
            var selection = SelectTopology(session.Snapshot, single, assets, kind, at);
            var rebound = await kernel.RematchAsync(session.Snapshot.Id, singleWide.Id, single.Result, singleWide.Result, selection, assets);
            Assert.NotNull(rebound);
            using var found = map.CopySubshape(map.Select(rebound!.FullTopologyIndex));
            Assert.True(at(found.GetBoundingBox()));
        }
    }

    [Fact]
    public async Task TopologicalPersistence_FreezesHonestly_WhenReferencedFaceSplitsUnevenly()
    {
        // An uneven split leaves the larger fragment as the only face inside the window; it is still a split, so the face feature freezes.
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher()) { AutoRematchTopology = true };
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40, 40, 20, RigidTransform3d.Identity), "Base", part));
        var baseFeat = session.Snapshot.Features.Values.Single();
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20, 2, 30, RigidTransform3d.Translate(60, 34, -5)), "Splitter", part));
        var splitter = session.Snapshot.Features.Values.Single(f => f.Id != baseFeat.Id);
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut, [baseFeat.OutputBodyId, splitter.OutputBodyId]));
        var cut = session.Snapshot.Features.Values.Single(f => f.Recipe is BooleanRecipe);
        var xMaxFace = SelectTopology(session.Snapshot, cut, assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,
            b => Math.Abs(b.Minimum.X - 40) < 1e-4 && Math.Abs(b.Maximum.X - 40) < 1e-4);
        await session.ExecuteAsync(new AddFaceFeatureCommand(
            cut.OutputBodyId, new PlanarPushPullRecipe(cut.Result, xMaxFace, 5.0, new Vector3d(1, 0, 0)), "PushFront"));
        var pushPull = session.Snapshot.Features.Values.Single(f => f.Recipe is PlanarPushPullRecipe);
        Assert.False(pushPull.IsStale);
        // A slot at y in [34, 36] splits the XMax face into y in [0, 34] (centre 0.425, inside the window) and y in [36, 40] (centre 0.95).
        await session.ExecuteAsync(new RecomputeCommand(splitter.Id, new BoxRecipe(20, 2, 30, RigidTransform3d.Translate(30, 34, -5))));
        Assert.False(session.Snapshot.Features[cut.Id].IsStale);
        Assert.True(session.Snapshot.Features[pushPull.Id].IsStale, "An uneven split must freeze, not bind the larger fragment.");

        // Moving the slot clear of the face again leaves one face on that plane, which re-matches.
        await session.ExecuteAsync(new RecomputeCommand(splitter.Id, new BoxRecipe(20, 2, 30, RigidTransform3d.Translate(60, 34, -5))));
        await session.ExecuteAsync(new RepairStaleTopologyCommand());
        Assert.False(session.Snapshot.Features[pushPull.Id].IsStale);
    }

    [Fact]
    public async Task RollbackEditing_SketchAndHoleAboveCursor_AndSerialMidHistoryInsertion()
    {
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        var solver = new ManagedSketchConstraintSolver();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher())
        {
            AutoRematchTopology = true
        };

        // Build [Box, Hole1, ExtrudeBoss]
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100, 60, 20, RigidTransform3d.Identity), "Plate", part));
        var plate = session.Snapshot.Features.Values.Single();
        var hole1Recipe = new HoleRecipe(plate.Result, RigidTransform3d.Translate(0, 0, 20), new Point2d(20, 30), 6.0, Through: true);
        await session.ExecuteAsync(new AddHoleCommand(plate.OutputBodyId, hole1Recipe, "Hole1"));
        var hole1 = session.Snapshot.Features.Values.Single(f => f.Recipe is HoleRecipe);

        var draft = new SketchDraft(CadSketch.Create(part, "BossSketch", RigidTransform3d.Translate(0, 0, 20)));
        draft.AddCircle(new Point2d(75, 30), 8.0);
        var circle = draft.Value.Circles.Single().Id;
        await session.ExecuteAsync(new UpsertSketchCommand(draft.Value, solver));
        var sketch = session.Snapshot.Sketches[draft.Value.Id];
        var profile = SketchProfileReference.CreateCircle(sketch, circle);
        var extrude = (ExtrudeRecipe)profile.Resolve(session.Snapshot, part,
            new ExtrudeRecipe(new([]), 10.0, sketch.Plane) { Options = new ExtrusionOptions(Operation: ExtrusionOperation.Fuse, Source: hole1.Result) });
        await session.ExecuteAsync(new AddExtrusionCommand(extrude, "Boss", part, hole1.OutputBodyId, sketchSource: profile));
        var boss = session.Snapshot.Features.Values.Single(f => f.Recipe is ExtrudeRecipe);

        // Roll back to cursor position 2 (above Boss)
        await session.RollbackFeaturesAsync(part, 2);
        var cursor = session.FeatureCursor!;
        Assert.True(EditSketchBeforeCursor.CanEdit(session.Snapshot, cursor, sketch.Id));
        Assert.True(EditFeatureBeforeCursorCommand.CanEdit(session.Snapshot, cursor, hole1.Id));
        Assert.False(EditFeatureBeforeCursorCommand.CanEdit(session.Snapshot, cursor, boss.Id));

        // Edit Hole1 above cursor (diameter 6 -> 10) and verify cursor stays at 2 while Boss rebuilds cleanly
        var editedHole = hole1Recipe with { Diameter = 10.0 };
        await session.ExecuteAsync(new EditFeatureBeforeCursorCommand(new RecomputeCommand(hole1.Id, editedHole), cursor, hole1.Id));
        Assert.NotNull(session.FeatureCursor);
        Assert.Equal(2, session.FeatureCursor!.Position);
        Assert.Equal(10.0, ((HoleRecipe)session.Snapshot.Features[hole1.Id].Recipe).Diameter, 6);
        Assert.False(session.Snapshot.Features[boss.Id].IsStale);

        // Edit sketch above cursor while rolled back (radius constraint 8 -> 12) via CommitPreparedDocumentCommand keeping cursor
        var currentSketch = session.Snapshot.Sketches[sketch.Id];
        var updatedConstraints = currentSketch.Constraints
            .Select(c => c is RadiusConstraint rc ? rc with { Radius = 12.0 } : c)
            .ToImmutableArray();
        var updatedSketch = currentSketch with
        {
            Circles = [currentSketch.Circles[0] with { Radius = 12.0 }],
            Constraints = updatedConstraints
        };
        using (var prepared = await UpdateAssociatedSections.PrepareCommandAsync(
            new UpsertSketchCommand(updatedSketch, solver),
            new DocumentCommandContext(session.Snapshot, session.Generation, assets, kernel, false, true),
            CancellationToken.None))
        {
            await session.ExecuteAsync(new CommitPreparedDocumentCommand(
                prepared.Snapshot, session.Generation, "Edit sketch", session.FeatureCursor, keepsCursor: true));
        }
        Assert.NotNull(session.FeatureCursor);
        Assert.Equal(2, session.FeatureCursor!.Position);
        Assert.False(session.Snapshot.Features[boss.Id].IsStale);
        Assert.Equal(12.0, session.Snapshot.Sketches[sketch.Id].Circles.Single().Radius, 6);

        // Roll back to position 1 (after Plate) and serially insert Hole2 between Plate and Hole1
        await session.RollbackFeaturesAsync(part, 1);
        var hole2Recipe = new HoleRecipe(plate.Result, RigidTransform3d.Translate(0, 0, 20), new Point2d(45, 30), 8.0, Through: true);
        await session.ExecuteAsync(new InsertFeatureAtCursorCommand(
            new AddHoleCommand(plate.OutputBodyId, hole2Recipe, "Hole2"), session.FeatureCursor!, serial: true));
        var afterSerial = session.Snapshot;
        afterSerial.Validate();
        Assert.Null(session.FeatureCursor);
        var partDef = (PartDefinition)afterSerial.Definitions[part];
        Assert.Equal(4, partDef.Features.Length);
        var hole2Id = partDef.Features[1];
        Assert.Equal("Hole2", afterSerial.Features[hole2Id].Name);
        Assert.Equal([hole2Id], afterSerial.Features[hole1.Id].Inputs.ToArray());
        Assert.Single(partDef.Bodies);
        Assert.All(afterSerial.Features.Values, f => Assert.False(f.IsStale));
    }

    [Fact]
    public async Task ExplodedViewBook_SaveLoadRoundTrip_SequentialExplode_AndTrails()
    {
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        var doc = DocumentSnapshot.Create("ExplodeAssembly");
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());

        var p1 = DefinitionId.New(); var p2 = DefinitionId.New();
        var s1 = ComponentSlotId.New(); var s2 = ComponentSlotId.New();
        var root = (AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId];
        await session.ExecuteAsync(new EditDocumentCommand("Setup parts", d => d with
        {
            Definitions = d.Definitions
                .Add(p1, new PartDefinition(p1, "Base", [], []))
                .Add(p2, new PartDefinition(p2, "Cap", [], []))
                .SetItem(root.Id, root with
                {
                    Children = [new(s1, p1, "Base-1", RigidTransform3d.Identity), new(s2, p2, "Cap-1", RigidTransform3d.Translate(0, 0, 20))]
                })
        }));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20, 20, 20, RigidTransform3d.Identity), "BaseBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20, 20, 10, RigidTransform3d.Identity), "CapBody", p2));

        var viewId = Guid.NewGuid();
        var view = new ExplodedViewDefinition(viewId, "Maintenance",
        [
            new ExplodedViewStep(s2, new Vector3d(0, 0, 1), 40),
            new ExplodedViewStep(s1, new Vector3d(1, 0, 0), 30)
        ]);
        await session.ExecuteAsync(new SetExplodedViewsCommand(new ExplodedViewBook([view], viewId)));

        using var files = new TestFiles();
        var path = files.PathFor("exploded.cadoryx");
        var storage = new CadDocumentStorage();
        await session.SaveAsync(storage, path);
        using var loaded = await storage.LoadAsync(path, assets);
        loaded.Snapshot.Validate();
        Assert.Single(loaded.Snapshot.ExplodedViews.Views);
        Assert.Equal(viewId, loaded.Snapshot.ExplodedViews.Active);
        Assert.Equal(2, loaded.Snapshot.ExplodedViews.ActiveView!.Steps.Length);

        var assembled = CadScene.FromDocument(loaded.Snapshot);
        // At 50% of 2 sequential steps: step 0 (Cap +40 Z) is at 100%, step 1 (Base +30 X) is still at 0%.
        var half = CadDocumentViewModel.Explode(assembled, 0.5, loaded.Snapshot.ExplodedViews.ActiveView);
        var capHalf = half.Items.Single(i => i.Path.Slots[0] == s2);
        var baseHalf = half.Items.Single(i => i.Path.Slots[0] == s1);
        Assert.Equal(60.0, capHalf.WorldTransform.Translation.Z, 6);
        Assert.Equal(0.0, baseHalf.WorldTransform.Translation.X, 6);

        // At 100%: both moved and 2 trails connect assembled centers to exploded centers.
        var full = CadDocumentViewModel.Explode(assembled, 1.0, loaded.Snapshot.ExplodedViews.ActiveView);
        var trails = CadDocumentViewModel.ExplodeTrails(assembled, full);
        Assert.Equal(2, trails.Length);
    }

    [Fact]
    public async Task ConfigurationBook_FeatureAndSlotSuppression_RoundTripAndActivation()
    {
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        var doc = DocumentSnapshot.Create("ConfigSuppression");
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());

        var p1 = DefinitionId.New(); var p2 = DefinitionId.New();
        var s1 = ComponentSlotId.New(); var s2 = ComponentSlotId.New();
        var root = (AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId];
        await session.ExecuteAsync(new EditDocumentCommand("Setup parts", d => d with
        {
            Definitions = d.Definitions
                .Add(p1, new PartDefinition(p1, "Main", [], []))
                .Add(p2, new PartDefinition(p2, "OptionalGuard", [], []))
                .SetItem(root.Id, root with
                {
                    Children = [new(s1, p1, "Main-1", RigidTransform3d.Identity), new(s2, p2, "Guard-1", RigidTransform3d.Translate(50, 0, 0))]
                })
        }));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40, 40, 20, RigidTransform3d.Identity), "Block", p1));
        var block = session.Snapshot.Features.Values.Single();
        await session.ExecuteAsync(new AddHoleCommand(block.OutputBodyId,
            new HoleRecipe(block.Result, RigidTransform3d.Translate(0, 0, 20), new Point2d(20, 20), 8.0, Through: true), "CenterHole"));
        var hole = session.Snapshot.Features.Values.Single(f => f.Recipe is HoleRecipe);
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 40, 20, RigidTransform3d.Identity), "GuardBody", p2));

        // 2026-12-14: "Full" captured its suppression and it is empty: it restores everything. "Keep" never captured any: it leaves the
        // suppression as it is. Before, an empty list meant either, depending on whether another row had a list.
        var fullCfg = new ParameterConfiguration(Guid.NewGuid(), "Full", [], [], []);
        var simpleCfg = new ParameterConfiguration(Guid.NewGuid(), "Simplified", [], [hole.Id], [s2]);
        var keepCfg = new ParameterConfiguration(Guid.NewGuid(), "Keep", []);
        await session.ExecuteAsync(new SetConfigurationsCommand(new ConfigurationBook([fullCfg, simpleCfg, keepCfg], fullCfg.Id)));

        using var files = new TestFiles();
        var path = files.PathFor("configs.cadoryx");
        var storage = new CadDocumentStorage();
        await session.SaveAsync(storage, path);
        using (var loaded = await storage.LoadAsync(path, assets))
        {
            loaded.Snapshot.Validate();
            var restoredSimple = loaded.Snapshot.Configurations.Configurations.Single(c => c.Name == "Simplified");
            Assert.Equal([hole.Id], restoredSimple.EffectiveSuppressedFeatures.ToArray());
            Assert.Equal([s2], restoredSimple.EffectiveSuppressedSlots.ToArray());
            var restoredFull = loaded.Snapshot.Configurations.Configurations.Single(c => c.Name == "Full");
            Assert.True(restoredFull.SetsFeatureSuppression && restoredFull.SetsSlotSuppression);
            Assert.Empty(restoredFull.EffectiveSuppressedFeatures);Assert.Empty(restoredFull.EffectiveSuppressedSlots);
            var restoredKeep = loaded.Snapshot.Configurations.Configurations.Single(c => c.Name == "Keep");
            Assert.False(restoredKeep.SetsFeatureSuppression || restoredKeep.SetsSlotSuppression);
        }

        await session.ExecuteAsync(new ActivateConfigurationCommand(simpleCfg.Id));
        Assert.True(session.Snapshot.Features[hole.Id].IsSuppressed);
        AssertGuard(suppressed: true);

        // A suppressed instance is saved as one.
        var suppressedPath = files.PathFor("suppressed.cadoryx");
        await session.SaveAsync(storage, suppressedPath);
        using (var loaded = await storage.LoadAsync(suppressedPath, assets))
            Assert.True(((AssemblyDefinition)loaded.Snapshot.Definitions[loaded.Snapshot.RootAssemblyId]).Children.Single(c => c.Id == s2).IsSuppressed);

        // A configuration that never captured the suppression leaves it.
        await session.ExecuteAsync(new ActivateConfigurationCommand(keepCfg.Id));
        Assert.True(session.Snapshot.Features[hole.Id].IsSuppressed);
        AssertGuard(suppressed: true);

        await session.ExecuteAsync(new ActivateConfigurationCommand(fullCfg.Id));
        Assert.False(session.Snapshot.Features[hole.Id].IsSuppressed);
        AssertGuard(suppressed: false);

        void AssertGuard(bool suppressed)
        {
            var snapshot = session.Snapshot;
            var slot = ((AssemblyDefinition)snapshot.Definitions[snapshot.RootAssemblyId]).Children.Single(c => c.Id == s2);
            // Suppression is not visibility: the instance keeps its own visibility and is out of the model while suppressed.
            Assert.Equal(suppressed, slot.IsSuppressed);
            Assert.True(slot.IsVisible);
            var occurrence = snapshot.EnumerateOccurrences().Single(o => o.Path.Slots[^1] == s2);
            Assert.Equal(suppressed, occurrence.IsSuppressed);
            Assert.Equal(!suppressed, occurrence.IsVisible);
            Assert.Equal(!suppressed, BillOfMaterials.Create(snapshot, visibleOnly: false).Parts.Any(p => p.DefinitionId == p2));
            Assert.Equal(!suppressed, CadScene.FromDocument(snapshot).Items.Any(i => i.Path.Slots[^1] == s2));
        }
    }

    [Fact]
    public async Task SheetMetal_DevelopFlatBodyAsync_AndNonDestructive3DFlattenToggle()
    {
        var (initial, part) = TestDocuments.SinglePart();
        var assets = new MemoryAssetStore();
        var kernel = new OcctGeometryKernel();
        await using var session = new CadDocumentSession(initial, assets, kernel, new InlineSessionDispatcher());

        ImmutableArray<Point2d> outline = [new(0, 0), new(100, 0), new(100, 60), new(0, 60)];
        var tray = new SheetMetalRecipe(outline, 2, 1, 0.44,
            [new(0, 20, 90, SheetMetalBendDirection.Up), new(2, 20, 90, SheetMetalBendDirection.Up)],
            RigidTransform3d.Identity, false);
        await session.ExecuteAsync(new AddBodyCommand(tray, "Tray", part));

        var vm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var stateBefore = session.Snapshot.StateId;
            int featureCountBefore = session.Snapshot.Features.Count;
            double foldedMaxZ = vm.Scene.Items.Single().Geometry.Bounds.Max.Z;
            Assert.True(foldedMaxZ > 20.0);

            bool flatOn = await vm.ToggleSheetMetalFlatAsync(kernel);
            Assert.True(flatOn);
            Assert.True(vm.IsSheetMetalFlattened);
            Assert.Equal(stateBefore, session.Snapshot.StateId);
            Assert.Equal(featureCountBefore, session.Snapshot.Features.Count);
            double flatMaxZ = vm.Scene.Items.Single().Geometry.Bounds.Max.Z;
            Assert.InRange(flatMaxZ, 1.9, 2.1);

            // 2026-12-14: a click on the flattened body picks the body itself (the scene shows the blank's geometry, another revision, and
            // the pick was dropped), so its right-click menu, where Fold is, is reached; a scene item of no current revision is still dropped.
            var flatItem = vm.Scene.Items.Single();
            var body = session.Snapshot.Bodies[flatItem.BodyId];
            Assert.NotEqual(body.Geometry.Revision, flatItem.Geometry.Revision);
            var picked = vm.SelectionTargetsOf([flatItem]);
            Assert.Equal([new SelectionTarget(flatItem.Path, body.Id, body.Geometry.Revision)], picked);
            Assert.Empty(vm.SelectionTargetsOf([flatItem with { Geometry = flatItem.Geometry with { Revision = GeometryRevisionId.New() } }]));
            vm.Selection.Replace(picked);
            Assert.True(vm.IsSheetMetalSelected);

            bool flatOff = await vm.ToggleSheetMetalFlatAsync(kernel);
            Assert.False(flatOff);
            Assert.False(vm.IsSheetMetalFlattened);
            Assert.Equal(foldedMaxZ, vm.Scene.Items.Single().Geometry.Bounds.Max.Z, 4);
        }
        finally { vm.Detach(); }
    }

    [Fact]
    public void CamPostProcessors_EmitDistinctControllerDialects_WithCannedDrillCycles()
    {
        var tool = new CamTool(Guid.NewGuid(), "D6 Drill", 2, CamToolKind.Drill, 6, 30, 118, 2400, 300, 120);
        var drillOp = new CamOperation(Guid.NewGuid(), "DrillHoles", CamOperationKind.Drill, tool.Id,
            [], new CamHeight(CamHeightKind.StockTop, 0), new CamHeight(CamHeightKind.StockTop, -12))
        {
            StepDown = 4.0
        };
        var setup = new CamSetup(Guid.NewGuid(), "Op1", BodyId.New(), RigidTransform3d.Identity,
            new CamStock(2, 2, 1, 0), 15, 5, [drillOp]);
        // The holes as the path builder pecks them (from the retract height, as G83 counts from R): the cycle is used only when it drills so.
        var path = new CamPathBuilder(drillOp, new CamHeights(15, 5, 0, -20, 0, -12))
            .Drill([new CamDrillStroke(new(10, 20), 0, -12), new CamDrillStroke(new(30, 20), 0, -12)], 0).Finish().Build();
        var steps = new[] { new CamProgramStep(drillOp, tool, path) };

        string grbl = CamGCode.Write("Plate", setup, 0, steps, CamPostProcessor.Grbl);
        Assert.DoesNotContain("%", grbl);
        Assert.Contains("G90 G17 G21 G94", grbl);
        Assert.DoesNotContain("G81", grbl);
        Assert.DoesNotContain("G83", grbl);

        string fanuc = CamGCode.Write("Plate", setup, 0, steps, CamPostProcessor.Fanuc);
        Assert.Contains("%", fanuc);
        Assert.Contains("\r\nO0001\r\n", fanuc);
        // G99: back to R between holes, where the path travels (G98 went up to the initial height the backplot never shows).
        Assert.Contains("G99 G83 X10.0 Y20.0 Z-12.0 R5.0 Q4.0", fanuc);
        Assert.DoesNotContain("G98", fanuc);
        Assert.Contains("G80", fanuc);
        Assert.Contains("M30", fanuc);
        // Z goes home before the tool change.
        Assert.Contains("G91 G28 Z0.\r\nG90\r\nT2 M6", fanuc);

        // Haas NGC numbers programs with five digits; the setup's number is used.
        string haas = CamGCode.Write("Plate", setup with { ProgramNumber = 7 }, 0, steps, CamPostProcessor.Haas);
        Assert.Contains("\r\nO00007\r\n", haas);
        Assert.Contains("G99 G83", haas);
        Assert.Contains("G53 G0 Z0.\r\nT2 M6", haas);

        string linux = CamGCode.Write("Plate", setup, 0, steps, CamPostProcessor.LinuxCnc);
        Assert.Contains("G64 P0.01", linux);
        Assert.True(linux.Contains("G81") || linux.Contains("G83"), "LinuxCNC post should emit a canned drill cycle.");
        Assert.Contains("G80", linux);
    }

    [Fact]
    public async Task FeaStaticStudy_SafetyFactorPlot_ProbeReadout_And3DGlyphs()
    {
        await using var b = await StudyBody.Create(new BoxRecipe(60, 20, 10, RigidTransform3d.Identity), StudyBody.Steel);
        var docVm = new CadDocumentViewModel(b.Session, StudyBody.Kernel, new CadMessageLog());
        try
        {
            await using var vm = new StaticStudyViewModel(docVm, StudyBody.Kernel);
            await vm.InitializeAsync();
            Assert.NotEmpty(vm.Faces);

            var feature = b.Document.Features.Values.Single();
            var fixedSel = SelectTopology(b.Document, feature, b.Session.Assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,
                bb => Math.Abs(bb.Minimum.X) < 1e-4 && Math.Abs(bb.Maximum.X) < 1e-4);
            var loadSel = SelectTopology(b.Document, feature, b.Session.Assets, global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,
                bb => Math.Abs(bb.Minimum.X - 60) < 1e-4 && Math.Abs(bb.Maximum.X - 60) < 1e-4);
            var fixedFace = vm.Faces.Single(f => f.Face.Selection.FullTopologyIndex == fixedSel.FullTopologyIndex);
            var loadFace = vm.Faces.Single(f => f.Face.Selection.FullTopologyIndex == loadSel.FullTopologyIndex);
            fixedFace.IsSelected = true;
            vm.AddFixtureCommand.Execute(null);
            fixedFace.IsSelected = false;

            loadFace.IsSelected = true;
            vm.AddLoadCommand.Execute(StudyLoadKind.Force);
            vm.SelectedLoad!.VectorZ = -1000; // well below the 15 the safety factor plot is capped at
            vm.MeshSize = 10;

            await vm.RunCommand.ExecuteAsync(null);
            Assert.True(vm.HasResult, vm.Status);
            Assert.NotEmpty(vm.Glyphs);
            Assert.Contains(vm.Glyphs, g => g.IsFixture);
            Assert.Contains(vm.Glyphs, g => !g.IsFixture);

            // Von Mises: the largest stress is the red (right) end of the scale.
            var stress = vm.Plot!;
            Assert.False(stress.LowIsCritical);
            Assert.Equal(1, stress.ScaleFraction(stress.Maximum));
            Assert.EndsWith("MPa", vm.LegendMaximum);

            vm.PlotKind = StaticStudyPlotKind.SafetyFactor;
            Assert.NotNull(vm.Plot);
            // 2026-12-14: a safety factor has no unit ("SF" was shown as one) and its lowest value, the weakest place, is red.
            Assert.Equal("", vm.Plot!.Unit);
            Assert.True(vm.Plot.Minimum > 0 && double.IsFinite(vm.Plot.Minimum));
            Assert.True(vm.Plot.LowIsCritical);
            Assert.True(vm.Plot.Maximum > vm.Plot.Minimum);
            Assert.Equal(1, vm.Plot.ScaleFraction(vm.Plot.Minimum));
            Assert.Equal(0, vm.Plot.ScaleFraction(vm.Plot.Maximum));
            // The legend's right end (red) is the smallest safety factor, its left end (blue) the largest.
            Assert.Equal(vm.Plot.Minimum.ToString("G4", System.Globalization.CultureInfo.CurrentCulture), vm.LegendMaximum);
            Assert.Equal(vm.Plot.Maximum.ToString("G4", System.Globalization.CultureInfo.CurrentCulture), vm.LegendMinimum);

            vm.ProbePoint(new Vector3d(30, 10, 5));
            Assert.Contains("MPa", vm.ProbeReadout);
            Assert.Contains("mm", vm.ProbeReadout);
            Assert.DoesNotContain("SF =", vm.ProbeReadout);

            // After solving, a click on the picture still chooses or releases a face (and reads the values there).
            bool wasChosen = loadFace.IsSelected;
            vm.Pick(loadFace.Face.Index, new Vector3d(60, 10, 5));
            Assert.NotEqual(wasChosen, loadFace.IsSelected);
            Assert.NotEqual("", vm.ProbeReadout);
        }
        finally { docVm.Detach(); }
    }
}
