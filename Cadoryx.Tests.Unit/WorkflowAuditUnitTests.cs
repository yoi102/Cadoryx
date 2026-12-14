using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Unit;

/// <summary>
/// Pure-managed unit regression tests for CAD workflow improvements (Checkpoints A–F):
/// =expr parameter links, BOM IncludeHidden/CSV, ComponentInsertion 90° preview rotation & atomic AutoFixFirst,
/// Mechanism Mate auto-import, and Drawing filled ISO arrowheads + deferred HLR updates.
/// </summary>
public sealed class WorkflowAuditUnitTests
{
    private sealed class StubIcons : IToolboxIconProvider
    {
        public object ModelTree => "M";
        public object Properties => "P";
        public object Modeling => "B";
        public object Messages => "L";
    }

    private sealed class StubKernel : IGeometryKernel, ITechnicalDrawingKernel
    {
        public int ProjectionCalls { get; private set; }
        public string Version => "1.0";
        public bool Supports(GeometryRecipe recipe) => true;

        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe, IAssetStore assets, CancellationToken cancellationToken = default)
        {
            var lease = assets.Stage(new byte[] { 1, 2, 3, 4 });
            var bounds = recipe is BoxRecipe box
                ? new Bounds3d(Vector3d.Zero, new(box.X, box.Y, box.Z))
                : new Bounds3d(Vector3d.Zero, new(10, 10, 10));
            double vol = (bounds.Max.X - bounds.Min.X) * (bounds.Max.Y - bounds.Min.Y) * (bounds.Max.Z - bounds.Min.Z);
            var geom = new GeometryAssetRef(lease.Id, GeometryRevisionId.New(), BodyKind.Solid, bounds, Math.Max(1, vol));
            return Task.FromResult(new GeometryResult(geom, lease));
        }

        public Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CadExportOptions options, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DrawingProjectionResult> ProjectAsync(
            IReadOnlyList<GeometryInstance> instances, DrawingViewKind kind, Vector3d? sectionNormal, double sectionOffsetMm,
            IAssetStore assets, CancellationToken token = default, double sectionHatchSpacingMm = 2.5,
            IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns = null)
        {
            ProjectionCalls++;
            var strokes = ImmutableArray.Create(new DrawingStroke(DrawingLineKind.Sharp, false, [new(0, 0), new(20, 0), new(20, 10), new(0, 10), new(0, 0)]));
            return Task.FromResult(new DrawingProjectionResult(strokes, new Point2d(0, 0), new Point2d(20, 10)));
        }
    }

    private static (DocumentSnapshot Doc, DefinitionId Part1, DefinitionId Part2, ComponentSlotId Slot1, ComponentSlotId Slot2) TwoPartAssembly()
    {
        var doc = DocumentSnapshot.Create("Assembly");
        var p1 = DefinitionId.New(); var p2 = DefinitionId.New();
        var s1 = ComponentSlotId.New(); var s2 = ComponentSlotId.New();
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        var next = doc with
        {
            Definitions = doc.Definitions
                .Add(p1, new PartDefinition(p1, "Bracket", [], []))
                .Add(p2, new PartDefinition(p2, "Pin", [], []))
                .SetItem(root.Id, root with
                {
                    Children =
                    [
                        new ComponentSlot(s1, p1, "Bracket-1", RigidTransform3d.Identity),
                        new ComponentSlot(s2, p2, "Pin-1", RigidTransform3d.Translate(50, 0, 0))
                    ]
                })
        };
        return (next, p1, p2, s1, s2);
    }

    [Fact]
    public async Task EditorParameterLinks_WrapPersistsAndClearsEqualsExpressionBinding()
    {
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        var doc = DocumentSnapshot.Create("ParamLinks");
        var partId = DefinitionId.New();
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc = doc with
        {
            Definitions = doc.Definitions
                .Add(partId, new PartDefinition(partId, "Part1", [], []))
                .SetItem(root.Id, root with { Children = [new(ComponentSlotId.New(), partId, "Part1-1", RigidTransform3d.Identity)] })
        };
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());

        var widthParam = new CadParameter(Guid.NewGuid(), "Width", ParameterDimension.Length, "80 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([widthParam], [])));

        var slot = new ParameterLinkSlot();
        slot.Typed("Width / 2");
        var wrapped = EditorParameterLinks.Wrap(
            new AddBodyCommand(new BoxRecipe(40, 20, 10, RigidTransform3d.Identity), "Block", partId),
            editing: null,
            [(slot, "X")]);
        await session.ExecuteAsync(wrapped);

        var feat = session.Snapshot.Features.Values.Single();
        Assert.Equal("Width / 2", ParameterLinks.DrivenBy(session.Snapshot, ParameterTarget.Feature(feat.Id, "X")));
        Assert.Equal(40.0, ((BoxRecipe)feat.Recipe).X, 6);

        var updatedParams = session.Snapshot.Parameters.Parameters.Select(p => p.Id == widthParam.Id ? p with { Expression = "120 mm" } : p).ToImmutableArray();
        await session.ExecuteAsync(new SetParametersCommand(session.Snapshot.Parameters with { Parameters = updatedParams }));
        Assert.Equal(60.0, ((BoxRecipe)session.Snapshot.Features[feat.Id].Recipe).X, 6);

        // 2026-12-14 audit: the name promised clearing, which was not checked. The feature opened again shows its link; a number typed
        // without a parameter takes the link away in the same step as the edit, and the parameter no longer drives the value.
        EditorParameterLinks.Reset(session.Snapshot, feat.Id, [(slot, "X")]);
        Assert.False(slot.Changed); Assert.Equal("Width / 2", slot.Link); Assert.Equal("= Width / 2", slot.Tip);
        slot.Typed(null);
        Assert.True(slot.Changed); Assert.Null(slot.Link); Assert.Null(slot.Tip);
        int steps = session.UndoNames.Count;
        await session.ExecuteAsync(EditorParameterLinks.Wrap(
            new RecomputeCommand(feat.Id, new BoxRecipe(25, 20, 10, RigidTransform3d.Identity)), feat.Id, [(slot, "X")]));
        Assert.Equal(steps + 1, session.UndoNames.Count);
        Assert.Null(ParameterLinks.DrivenBy(session.Snapshot, ParameterTarget.Feature(feat.Id, "X")));
        Assert.Equal(25.0, ((BoxRecipe)session.Snapshot.Features[feat.Id].Recipe).X, 6);
        var widened = session.Snapshot.Parameters.Parameters.Select(p => p.Id == widthParam.Id ? p with { Expression = "200 mm" } : p).ToImmutableArray();
        await session.ExecuteAsync(new SetParametersCommand(session.Snapshot.Parameters with { Parameters = widened }));
        Assert.Equal(25.0, ((BoxRecipe)session.Snapshot.Features[feat.Id].Recipe).X, 6);
        // Undoing the parameter change and the edit brings the link back with the value it gave.
        await session.UndoAsync(); await session.UndoAsync();
        Assert.Equal("Width / 2", ParameterLinks.DrivenBy(session.Snapshot, ParameterTarget.Feature(feat.Id, "X")));
        Assert.Equal(60.0, ((BoxRecipe)session.Snapshot.Features[feat.Id].Recipe).X, 6);
    }

    [Fact]
    public async Task BomToolbox_IncludeHiddenToggle_AndRfc4180CsvExport()
    {
        var (doc, p1, p2, _, _) = TwoPartAssembly();
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5, 5, 20, RigidTransform3d.Identity), "PinBody", p2));
        var pinBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p2);
        await session.ExecuteAsync(DocumentEdits.SetVisibility(pinBody.Id, false));

        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var bom = new BomToolboxViewModel(new StubIcons());
            bom.Bind(docVm);
            Assert.False(bom.IncludeHidden);
            Assert.Single(bom.Parts);
            Assert.Equal("Bracket", bom.Parts[0].Name);

            bom.IncludeHidden = true;
            Assert.Equal(2, bom.Parts.Length);
            string csv = bom.BuildCsv();
            Assert.Contains("Bracket", csv);
            Assert.Contains("Pin", csv);
            Assert.Contains("Quantity", csv);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task ComponentInsertion_RotatePreview90Degrees_AndAtomicAutoFixFirst()
    {
        var doc = DocumentSnapshot.Create("InsertTest");
        var partId = DefinitionId.New();
        doc = doc with { Definitions = doc.Definitions.Add(partId, new PartDefinition(partId, "Cube", [], [])) };
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "CubeBody", partId));

        // 1. Atomic Place with fixPlaced: true executes in ONE undo step
        var rootPath = new OccurrencePath(session.Snapshot.Id, []);
        var slotId = ComponentSlotId.New();
        await session.ExecuteAsync(AssemblyComponentCommands.Place(rootPath, partId, slotId, "Cube-1", RigidTransform3d.Translate(5, 0, 0), fixPlaced: true));
        Assert.Single(session.Snapshot.EnumerateOccurrences());
        Assert.Single(session.Snapshot.AssemblyConstraints);
        Assert.Equal(AssemblyConstraintKind.Fixed, session.Snapshot.AssemblyConstraints.Values.Single().Kind);

        await session.UndoAsync();
        Assert.Empty(session.Snapshot.EnumerateOccurrences());
        Assert.Empty(session.Snapshot.AssemblyConstraints);

        // 2. Preview 90° X/Y/Z rotation helper on ComponentInsertionViewModel
        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            docVm.ComponentInsertion.StartCommand.Execute(null);
            docVm.ComponentInsertion.Hover(new Vector3d(10, 20, 0));
            var beforeRot = docVm.ComponentInsertion.PreviewPlacement!.Value.Rotation;
            docVm.ComponentInsertion.RotatePreview(Vector3d.UnitZ, 90);
            var afterRot = docVm.ComponentInsertion.PreviewPlacement!.Value.Rotation;
            var rotatedX = afterRot.Rotate(new Vector3d(1, 0, 0));
            Assert.NotEqual(beforeRot, afterRot);
            Assert.InRange(rotatedX.Y, 0.999, 1.001);
            docVm.ComponentInsertion.Stop();
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task MechanismEditor_ImportFromMates_MapsCoaxialAndParallelToRevoluteAndSlider()
    {
        var (doc, p1, p2, s1, s2) = TwoPartAssembly();
        var p3 = DefinitionId.New(); var s3 = ComponentSlotId.New();
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc = doc with
        {
            Definitions = doc.Definitions
                .Add(p3, new PartDefinition(p3, "SliderBlock", [], []))
                .SetItem(root.Id, root with { Children = root.Children.Add(new(s3, p3, "Slider-1", RigidTransform3d.Translate(0, 40, 0))) })
        };
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        var occ1 = new OccurrencePath(doc.Id, [s1]);
        var occ2 = new OccurrencePath(doc.Id, [s2]);
        var occ3 = new OccurrencePath(doc.Id, [s3]);

        // Fix occ1; mate occ2 to occ1 with Coaxial + PlanarMate (-> Revolute); mate occ3 to occ1 with ParallelAxes + PlanarMate (-> Slider)
        await session.ExecuteAsync(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(), "FixBase", occ1));
        var idCoax = AssemblyConstraintId.New();
        var idPlanar1 = AssemblyConstraintId.New();
        var idParallel = AssemblyConstraintId.New();
        var idPlanar2 = AssemblyConstraintId.New();
        await session.ExecuteAsync(new EditDocumentCommand("Add mates", d => d with
        {
            AssemblyConstraints = d.AssemblyConstraints
                .Add(idCoax, new AssemblyConstraint(idCoax, "Coax", AssemblyConstraintKind.Coaxial, occ1, p1, occ2, p2, Vector3d.Zero, Vector3d.Zero, PrimaryLocalAxis: Vector3d.UnitZ, SecondaryLocalAxis: Vector3d.UnitZ))
                .Add(idPlanar1, new AssemblyConstraint(idPlanar1, "Planar1", AssemblyConstraintKind.PlanarMate, occ1, p1, occ2, p2, Vector3d.Zero, Vector3d.Zero, PrimaryLocalAxis: Vector3d.UnitZ, SecondaryLocalAxis: Vector3d.UnitZ))
                .Add(idParallel, new AssemblyConstraint(idParallel, "Parallel", AssemblyConstraintKind.ParallelAxes, occ1, p1, occ3, p3, Vector3d.Zero, Vector3d.Zero, PrimaryLocalAxis: new(1, 0, 0), SecondaryLocalAxis: new(1, 0, 0)))
                .Add(idPlanar2, new AssemblyConstraint(idPlanar2, "Planar2", AssemblyConstraintKind.PlanarMate, occ1, p1, occ3, p3, Vector3d.Zero, Vector3d.Zero, PrimaryLocalAxis: Vector3d.UnitZ, SecondaryLocalAxis: Vector3d.UnitZ))
        }));

        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            await using var mech = new MechanismEditorViewModel(docVm, kernel);
            mech.ImportFromMatesCommand.Execute(null);
            Assert.Equal(2, mech.Joints.Count);
            Assert.Equal(MechanismJointKind.Revolute, mech.Joints.Single(j => j.Path.Equals(occ2)).Kind);
            Assert.Equal(MechanismJointKind.Slider, mech.Joints.Single(j => j.Path.Equals(occ3)).Kind);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task DrawingSheet_FilledArrowheads_AndDeferDrawingUpdates()
    {
        var doc = DocumentSnapshot.Create("DrawingAudit");
        var partId = DefinitionId.New();
        var slotId = ComponentSlotId.New();
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc = doc with
        {
            Definitions = doc.Definitions
                .Add(partId, new PartDefinition(partId, "Plate", [], []))
                .SetItem(root.Id, root with { Children = [new(slotId, partId, "Plate-1", RigidTransform3d.Identity)] })
        };
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40, 20, 10, RigidTransform3d.Identity), "Plate", partId));
        var plate = session.Snapshot.Features.Values.Single();

        var sheet = TechnicalDrawingSheet.A4Landscape("Sheet 1");
        var viewId = Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id, viewId, "Front", DrawingViewKind.Front, new(120, 100), 1.0));
        int callsAfterAdd = kernel.ProjectionCalls;
        Assert.Equal(1, callsAfterAdd);

        // DeferDrawingUpdates = true skips synchronous HLR on 3D edit and marks the drawing view deferred
        session.DeferDrawingUpdates = true;
        await session.ExecuteAsync(new RecomputeCommand(plate.Id, new BoxRecipe(60, 20, 10, RigidTransform3d.Identity)));
        Assert.Equal(callsAfterAdd, kernel.ProjectionCalls);
        Assert.False(string.IsNullOrEmpty(session.Snapshot.DrawingSheets[sheet.Id].Views[0].StaleReason));

        // Explicit Refresh with DeferDrawingUpdates = false runs HLR and clears StaleReason
        session.DeferDrawingUpdates = false;
        await session.ExecuteAsync(TechnicalDrawingCommands.Refresh());
        Assert.Equal(callsAfterAdd + 1, kernel.ProjectionCalls);
        Assert.Null(session.Snapshot.DrawingSheets[sheet.Id].Views[0].StaleReason);

        // Verify filled ISO arrowheads exist in DrawingPageLayout.Create output for a linear dimension
        var occPath = new OccurrencePath(session.Snapshot.Id, [slotId]);
        var plateAfter = session.Snapshot.Features[plate.Id];
        string fp = new string('a', 64);
        var f1 = new AssemblyDatumReference(occPath, partId, plateAfter.OutputBodyId, plateAfter.Id,
            plateAfter.Result.Revision, plateAfter.Result.AssetId, fp, 1, AssemblyDatumGeometry.PlaneFace,
            new(0, 10, 5), new(-1, 0, 0), 0);
        var f2 = new AssemblyDatumReference(occPath, partId, plateAfter.OutputBodyId, plateAfter.Id,
            plateAfter.Result.Revision, plateAfter.Result.AssetId, fp, 2, AssemblyDatumGeometry.PlaneFace,
            new(60, 10, 5), new(1, 0, 0), 0);
        var dim = new TechnicalDrawingDimension(Guid.NewGuid(), viewId, DrawingMeasureKind.Length, f1, f2, new(150, 130), 60.0);
        var sheetWithDim = session.Snapshot.DrawingSheets[sheet.Id] with { Dimensions = [dim] };
        var layout = DrawingPageLayout.Create(sheetWithDim, 1, 1);
        Assert.NotEmpty(layout.Fills);
    }
}
