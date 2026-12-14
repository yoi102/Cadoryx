using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;
using Point2d=Cadoryx.Db.Features.Point2d;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-14: the technical-drawing findings of the feature audit: a length between faces drawn the way it is measured (and so written to
/// DXF), the sheet's right-click menu deleting what is under the pointer, a delivery package that leaves out only the out-of-date sheets,
/// "Defer 3D updates" ending with the drawing window, the hole and bend tables picked where they are drawn, the wheel zoom keeping the
/// paper under the pointer, and the deferred reason kept as a code and shown in the interface language.
/// </summary>
[Collection("Interface language")]
public sealed class DrawingAuditFixTests
{
    private sealed class StubKernel : IGeometryKernel, ITechnicalDrawingKernel
    {
        public int ProjectionCalls { get; private set; }
        public string Version => "1.0";
        public bool Supports(GeometryRecipe recipe) => true;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe, IAssetStore assets, CancellationToken cancellationToken = default)
        {
            var lease = assets.Stage(new byte[] { 1, 2, 3, 4 });
            var bounds = recipe is BoxRecipe box ? new Bounds3d(Vector3d.Zero, new(box.X, box.Y, box.Z)) : new Bounds3d(Vector3d.Zero, new(10, 10, 10));
            double volume = (bounds.Max.X - bounds.Min.X) * (bounds.Max.Y - bounds.Min.Y) * (bounds.Max.Z - bounds.Min.Z);
            return Task.FromResult(new GeometryResult(new GeometryAssetRef(lease.Id, GeometryRevisionId.New(), BodyKind.Solid, bounds, Math.Max(1, volume)), lease));
        }
        public Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CadExportOptions options, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<DrawingProjectionResult> ProjectAsync(IReadOnlyList<GeometryInstance> instances, DrawingViewKind kind, Vector3d? sectionNormal, double sectionOffsetMm,
            IAssetStore assets, CancellationToken token = default, double sectionHatchSpacingMm = 2.5, IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns = null)
        {
            ProjectionCalls++;
            var strokes = ImmutableArray.Create(new DrawingStroke(DrawingLineKind.Sharp, false, [new(0, 0), new(20, 0), new(20, 10), new(0, 10), new(0, 0)]));
            return Task.FromResult(new DrawingProjectionResult(strokes, new Point2d(0, 0), new Point2d(20, 10)));
        }
    }

    /// <summary>Writes the native document as a few bytes: a delivery needs it in its package, not its content.</summary>
    private sealed class StubStorage : IDocumentStorage
    {
        public Task<LoadedDocument> LoadAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SaveAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) =>
            File.WriteAllBytesAsync(path, [1, 2, 3], cancellationToken);
        public Task<DocumentSettings> ReadSettingsAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private delegate AssemblyDatumReference DatumMaker(int index, AssemblyDatumGeometry geometry, Vector3d point, Vector3d axis);

    /// <summary>A plate in an assembly and a sheet with its Front view at (120, 100), scale 1 (page x is model X, page up model Z).</summary>
    private static async Task<(CadDocumentSession Session, StubKernel Kernel, Guid SheetId, Guid ViewId, DatumMaker Datum)> SheetAsync()
    {
        var doc = DocumentSnapshot.Create("Drawing audit fixes");
        var partId = DefinitionId.New(); var slotId = ComponentSlotId.New();
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc = doc with
        {
            Definitions = doc.Definitions.Add(partId, new PartDefinition(partId, "Plate", [], []))
                .SetItem(root.Id, root with { Children = [new(slotId, partId, "Plate-1", RigidTransform3d.Identity)] })
        };
        var kernel = new StubKernel();
        var session = new CadDocumentSession(doc, new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60, 20, 20, RigidTransform3d.Identity), "Plate", partId));
        var sheet = TechnicalDrawingSheet.A4Landscape("Sheet 1"); var viewId = Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id, viewId, "Front", DrawingViewKind.Front, new(120, 100), 1.0));
        var plate = session.Snapshot.Features.Values.Single(); var path = new OccurrencePath(session.Snapshot.Id, [slotId]);
        AssemblyDatumReference Datum(int index, AssemblyDatumGeometry geometry, Vector3d point, Vector3d axis) =>
            new(path, partId, plate.OutputBodyId, plate.Id, plate.Result.Revision, plate.Result.AssetId, new string('a', 64), index, geometry, point, axis,
                geometry == AssemblyDatumGeometry.CylinderFace ? 3 : 0);
        return (session, kernel, sheet.Id, viewId, Datum);
    }

    private static TechnicalDrawingSheet WithLength(CadDocumentSession session, Guid sheetId, Guid viewId, AssemblyDatumReference first,
        AssemblyDatumReference second, out TechnicalDrawingDimension dimension)
    {
        dimension = new(Guid.NewGuid(), viewId, DrawingMeasureKind.Length, first, second, new(150, 130), 60);
        return session.Snapshot.DrawingSheets[sheetId] with { Dimensions = [dimension] };
    }

    private static DrawingPageLine[] DimensionLines(DrawingPageLayout layout, Guid id) => [.. layout.Lines.Where(l => l.Dimension == id)];

    [Fact]
    public async Task ALengthBetweenParallelFaces_IsDrawnSquareToThem_NotAlongItsPoints()
    {
        var (session, _, sheetId, viewId, datum) = await SheetAsync();
        await using var _session = session;
        // Two end faces of the plate 60 mm apart in X, picked 10 mm apart in height: the length is measured along X.
        var sheet = WithLength(session, sheetId, viewId, datum(1, AssemblyDatumGeometry.PlaneFace, new(0, 10, 5), new(-1, 0, 0)),
            datum(2, AssemblyDatumGeometry.PlaneFace, new(60, 10, 15), new(1, 0, 0)), out var dimension);
        var lines = DimensionLines(DrawingPageLayout.Create(sheet, 1, 1), dimension.Id);
        Assert.Equal(3, lines.Length);
        var line = lines[^1];
        // The dimension line is horizontal through the text and spans the 60 mm; the extension lines are vertical, 60 mm apart.
        Assert.Equal(line.A.Y, line.B.Y, 9);
        Assert.Equal(dimension.TextPositionMm.Y, line.A.Y, 9);
        Assert.True(Math.Abs(line.B.X - line.A.X) >= 60 - 1e-9);
        Assert.All(lines[..2], extension => Assert.Equal(extension.A.X, extension.B.X, 9));
        Assert.Equal(60, Math.Abs(lines[1].A.X - lines[0].A.X), 9);
    }

    [Fact]
    public async Task ALengthBetweenParallelAxes_IsDrawnSquareToThem()
    {
        var (session, _, sheetId, viewId, datum) = await SheetAsync();
        await using var _session = session;
        // Two vertical holes 40 mm apart in X, picked at different heights.
        var sheet = WithLength(session, sheetId, viewId, datum(1, AssemblyDatumGeometry.CylinderFace, new(10, 10, 5), new(0, 0, 1)),
            datum(2, AssemblyDatumGeometry.CylinderFace, new(50, 10, 15), new(0, 0, 1)), out var dimension);
        var lines = DimensionLines(DrawingPageLayout.Create(sheet, 1, 1), dimension.Id);
        Assert.Equal(3, lines.Length);
        Assert.Equal(lines[^1].A.Y, lines[^1].B.Y, 9);
        Assert.All(lines[..2], extension => Assert.Equal(extension.A.X, extension.B.X, 9));
        Assert.Equal(40, Math.Abs(lines[1].A.X - lines[0].A.X), 9);
    }

    [Fact]
    public async Task ALengthPointToPoint_StaysAlongItsPoints()
    {
        var (session, _, sheetId, viewId, datum) = await SheetAsync();
        await using var _session = session;
        // Two circle edges are measured centre to centre: the dimension line stays along the line joining them (60 right, 10 up).
        var sheet = WithLength(session, sheetId, viewId, datum(1, AssemblyDatumGeometry.CircleEdge, new(0, 10, 5), new(0, 1, 0)),
            datum(2, AssemblyDatumGeometry.CircleEdge, new(60, 10, 15), new(0, 1, 0)), out var dimension);
        var line = DimensionLines(DrawingPageLayout.Create(sheet, 1, 1), dimension.Id)[^1];
        Assert.Equal(-10d / 60, (line.B.Y - line.A.Y) / (line.B.X - line.A.X), 9);
    }

    [Fact]
    public async Task ALengthBetweenParallelFaces_IsARotatedLinearDimensionInDxf()
    {
        var (session, _, sheetId, viewId, datum) = await SheetAsync();
        await using var _session = session;
        var sheet = WithLength(session, sheetId, viewId, datum(1, AssemblyDatumGeometry.PlaneFace, new(0, 10, 5), new(-1, 0, 0)),
            datum(2, AssemblyDatumGeometry.PlaneFace, new(60, 10, 15), new(1, 0, 0)), out _);
        var snapshot = session.Snapshot with { DrawingSheets = session.Snapshot.DrawingSheets.SetItem(sheetId, sheet) };
        var entity = FirstEntity(TechnicalDrawingDxf.Create(snapshot), "DIMENSION");
        // Type 0 (rotated, horizontal or vertical) at 0°, as it is measured; it was an aligned one (type 1) along the slanted points.
        Assert.Equal("0", entity[70]);
        Assert.Equal("0", entity[50]);
    }

    private static Dictionary<int, string> FirstEntity(string dxf, string type)
    {
        var parts = dxf.Split("\r\n");
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (parts[i].Trim() != "0" || parts[i + 1] != type) continue;
            var groups = new Dictionary<int, string>();
            for (int j = i + 2; j + 1 < parts.Length && parts[j].Trim() != "0"; j += 2) groups.TryAdd(int.Parse(parts[j].Trim(), System.Globalization.CultureInfo.InvariantCulture), parts[j + 1]);
            return groups;
        }
        throw new Xunit.Sdk.XunitException("No " + type + " entity.");
    }

    [Fact]
    public async Task TheRightClickMenu_DeletesWhatIsUnderThePointer()
    {
        var (session, kernel, sheetId, viewId, datum) = await SheetAsync();
        await using var _session = session;
        var sheet = WithLength(session, sheetId, viewId, datum(1, AssemblyDatumGeometry.PlaneFace, new(0, 10, 5), new(-1, 0, 0)),
            datum(2, AssemblyDatumGeometry.PlaneFace, new(60, 10, 15), new(1, 0, 0)), out var dimension);
        var snapshot = session.Snapshot with { DrawingSheets = session.Snapshot.DrawingSheets.SetItem(sheetId, sheet) };
        var layout = DrawingPageLayout.Create(sheet, 1, 1);
        var text = layout.Labels.First(l => l.Dimension == dimension.Id).Position;

        // On the size's text: that size, whatever is chosen in the lists (the menu used to delete the chosen one wherever it was opened).
        var onSize = DrawingSheetInteraction.DeleteAt(sheet, layout, new(text.X + .2, text.Y - .2));
        Assert.NotNull(onSize);
        Assert.Equal(Strings.DrawingDeleteDimension, onSize.Value.Header);
        using (var deleted = await onSize.Value.Command.PrepareAsync(new(snapshot, 0, session.Assets, kernel), default))
        {
            Assert.Empty(deleted.Snapshot.DrawingSheets[sheetId].Dimensions);
            Assert.Single(deleted.Snapshot.DrawingSheets[sheetId].Views);
        }

        // On the view's lines: the view.
        var onView = DrawingSheetInteraction.DeleteAt(sheet, layout, new(120, 100));
        Assert.NotNull(onView);
        Assert.Equal(Strings.DrawingDeleteView, onView.Value.Header);
        using (var deleted = await onView.Value.Command.PrepareAsync(new(snapshot, 0, session.Assets, kernel), default))
            Assert.Empty(deleted.Snapshot.DrawingSheets[sheetId].Views);

        // Over empty paper the menu has no delete row.
        Assert.Null(DrawingSheetInteraction.DeleteAt(sheet, layout, new(30, 30)));
    }

    [Fact]
    public async Task ADeliveryPackage_LeavesOutOnlyTheOutOfDateSheet_AndNamesIt()
    {
        var (session, kernel, _, _, _) = await SheetAsync();
        await using var _session = session;
        var second = TechnicalDrawingSheet.A4Landscape("Sheet 2"); var secondView = Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(second));
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(second.Id, secondView, "Front", DrawingViewKind.Front, new(120, 100), 1.0));
        var current = session.Snapshot.DrawingSheets[second.Id];
        var snapshot = session.Snapshot with
        {
            DrawingSheets = session.Snapshot.DrawingSheets.SetItem(second.Id, current with { Views = [current.Views[0] with { StaleReason = UpdateTechnicalDrawings.DeferredReason }] })
        };
        Assert.True(DrawingStaleness.IsStale(snapshot.DrawingSheets[second.Id]));
        var drawn = DrawingStaleness.WithCurrentSheets(snapshot, out var stale);
        Assert.Equal(new[] { "Sheet 2" }, stale);
        Assert.Equal(new[] { "Sheet 1" }, drawn.DrawingSheets.Values.Select(s => s.Name));

        var directory = Path.Combine(Path.GetTempPath(), "cadoryx-delivery-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "package.zip");
            var options = new DeliveryOptions(IncludeStep: false, IncludeDrawingPdf: true, IncludeDrawingDxf: true);
            // One stale view used to fail the whole package.
            var result = await new DocumentDeliveryService(new StubStorage(), kernel).WriteAsync(snapshot, session.Assets, path, options);
            var diagnostic = Assert.Single(result.Diagnostics, d => d.Code == DeliveryDiagnostics.StaleDrawings);
            Assert.Contains("Sheet 2", diagnostic.Message);
            using var zip = ZipFile.OpenRead(path);
            Assert.NotNull(zip.GetEntry("drawings.dxf"));
            using var pdf = new MemoryStream();
            await using (var entry = zip.GetEntry("drawings.pdf")!.Open()) await entry.CopyToAsync(pdf);
            // The current sheet only: one page.
            Assert.Single(Regex.Matches(Encoding.Latin1.GetString(pdf.ToArray()), @"/Type\s*/Page(?![a-zA-Z])"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ADelivery_RefreshesTheDeferredViewsFirst_AndSaysWhichSheetsItLeftOut()
    {
        var (session, kernel, sheetId, _, _) = await SheetAsync();
        await using var _session = session;
        var document = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var plate = session.Snapshot.Features.Values.Single();
            session.DeferDrawingUpdates = true;
            await session.ExecuteAsync(new RecomputeCommand(plate.Id, new BoxRecipe(70, 20, 20, RigidTransform3d.Identity)));
            session.DeferDrawingUpdates = false;
            Assert.True(DrawingStaleness.IsStale(session.Snapshot.DrawingSheets[sheetId]));
            var withDrawings = new DeliveryOptions(IncludeDrawingPdf: true);
            Assert.False(DeliveryDrawings.HasStale(session.Snapshot, new DeliveryOptions()));
            Assert.True(DeliveryDrawings.HasStale(session.Snapshot, withDrawings));

            // Nothing is refreshed when no drawing file is asked for, or when the document changed since the delivery window showed it.
            Assert.False(await DeliveryDrawings.RefreshAsync(document, session.Snapshot, new DeliveryOptions(), default));
            Assert.False(await DeliveryDrawings.RefreshAsync(document, session.Snapshot.WithNewState(), withDrawings, default));
            int calls = kernel.ProjectionCalls;
            Assert.True(await DeliveryDrawings.RefreshAsync(document, session.Snapshot, withDrawings, default));
            Assert.Equal(calls + 1, kernel.ProjectionCalls);
            Assert.False(DrawingStaleness.IsStale(session.Snapshot.DrawingSheets[sheetId]));

            var refreshed = session.Snapshot.DrawingSheets[sheetId];
            var stale = session.Snapshot with
            {
                DrawingSheets = session.Snapshot.DrawingSheets.SetItem(sheetId,
                    refreshed with { Name = "Sheet A", Views = [refreshed.Views[0] with { StaleReason = "Refresh requested" }] })
            };
            Assert.Equal("已生成交付文件：package.zip", InCulture("zh-CN", () => DeliveryDrawings.Completed(@"C:\out\package.zip", session.Snapshot, withDrawings)));
            var left = InCulture("zh-CN", () => DeliveryDrawings.Completed(@"C:\out\package.zip", stale, withDrawings));
            Assert.StartsWith("已生成交付文件：package.zip。", left);
            Assert.Contains("Sheet A", left);
        }
        finally { document.Detach(); }
    }

    [Fact]
    public async Task ClosingTheDrawingWindow_EndsDeferredUpdates_AndProjectsWhatWasPutOff()
    {
        var (session, kernel, sheetId, _, _) = await SheetAsync();
        await using var _session = session;
        var document = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var plate = session.Snapshot.Features.Values.Single();
            int calls = kernel.ProjectionCalls;
            session.DeferDrawingUpdates = true;
            await session.ExecuteAsync(new RecomputeCommand(plate.Id, new BoxRecipe(70, 20, 20, RigidTransform3d.Identity)));
            Assert.Equal(calls, kernel.ProjectionCalls);
            // The deferred view is kept with a language-neutral code, not English text.
            Assert.Equal(UpdateTechnicalDrawings.DeferredReason, session.Snapshot.DrawingSheets[sheetId].Views[0].StaleReason);

            await document.EndDrawingUpdateDeferralAsync();
            Assert.False(session.DeferDrawingUpdates);
            Assert.Null(session.Snapshot.DrawingSheets[sheetId].Views[0].StaleReason);
            Assert.Equal(calls + 1, kernel.ProjectionCalls);

            // With nothing deferred, closing the window changes nothing (no projection, no undo step).
            var state = session.Snapshot.StateId;
            await document.EndDrawingUpdateDeferralAsync();
            Assert.Equal(state, session.Snapshot.StateId);
            Assert.Equal(calls + 1, kernel.ProjectionCalls);
        }
        finally { document.Detach(); }
    }

    [Fact]
    public void TheHoleAndBendTables_ArePickedWhereTheyAreDrawn()
    {
        var doc = DocumentSnapshot.Create("Tables");
        var view = new TechnicalDrawingView(Guid.NewGuid(), "Flat", DrawingViewKind.FlatPattern, null, new(100, 100), 1, [], []);
        var blank = SheetMetalFlatViewTests.Blank();
        view = view with { FlatPattern = blank with { Bends = [.. Enumerable.Repeat(blank.Bends[0], 6)] } };
        var holes = new DrawingHoleTable(Guid.NewGuid(), view.Id, "Holes", new OccurrencePath(doc.Id, []), DefinitionId.New(), RigidTransform3d.Identity, new(20, 20));
        var bends = new DrawingBendTable(Guid.NewGuid(), view.Id, "Bends", new(20, 100));
        var sheet = TechnicalDrawingSheet.A4Landscape("Sheet 1") with { Views = [view], HoleTables = [holes], BendTables = [bends] };

        // The hole table is 150 mm wide as drawn (it was picked over its left 88 mm only).
        Assert.Equal(holes.Id, DrawingSheetInteraction.HoleTableUnder(sheet, new(20 + 120, 25)));
        Assert.Null(DrawingSheetInteraction.HoleTableUnder(sheet, new(20 + DrawingHoleTable.WidthMm + 1, 25)));
        Assert.Null(DrawingSheetInteraction.HoleTableUnder(sheet, new(30, 20 + DrawingHoleTable.HeightMm(0) + 1)));
        // The bend table has a row per bend of its view: six bends, 56 mm high (it was picked over two rows, 28 mm, whatever it had).
        Assert.Equal(56, DrawingBendTable.HeightMm(6));
        Assert.Equal(bends.Id, DrawingSheetInteraction.BendTableUnder(sheet, new(30, 100 + 50)));
        Assert.Null(DrawingSheetInteraction.BendTableUnder(sheet, new(30, 100 + 57)));
    }

    [Fact]
    public void TheWheelZoom_KeepsThePaperUnderThePointer_WithItsMargin()
    {
        // The paper starts 18 px into the scrolled content (its margin), scrolled 100 px: it starts at -82 in the viewer. Doubled at the
        // pointer (50 px), the paper point there (132 px into the paper) is at 18 + 264 = 282 px in the content: the offset is 232. The
        // margin used to be scaled with the paper, giving 250.
        Assert.Equal(232, DrawingSheetInteraction.ZoomScrollOffset(100, -82, -82, 50, 2), 9);
        // A 400 px paper centred in a 1000 px viewer starts at 300; zoomed four times at 500 px (200 px into it) it outgrows the viewer
        // and starts at its 18 px margin: the point is then at 18 + 800 in the content, so the offset is 318 (the old way gave 1500).
        Assert.Equal(318, DrawingSheetInteraction.ZoomScrollOffset(0, 18, 300, 500, 4), 9);
        // Never before the start of the content.
        Assert.Equal(0, DrawingSheetInteraction.ZoomScrollOffset(0, 100, 300, 350, 2), 9);
    }

    [Fact]
    public void TheDeferredReason_IsShownInTheInterfaceLanguage_FromTheCodeOrTheOldEnglishText()
    {
        Assert.True(UpdateTechnicalDrawings.IsDeferred(UpdateTechnicalDrawings.DeferredReason));
        Assert.True(UpdateTechnicalDrawings.IsDeferred(UpdateTechnicalDrawings.LegacyDeferredReason));
        foreach (var reason in new[] { UpdateTechnicalDrawings.DeferredReason, UpdateTechnicalDrawings.LegacyDeferredReason })
        {
            Assert.Equal("已延迟（请单击“刷新投影”）", InCulture("zh-CN", () => DrawingStaleText.Of(reason)));
            Assert.Equal("保留中（「投影を更新」をクリック）", InCulture("ja-JP", () => DrawingStaleText.Of(reason)));
            Assert.Equal(UpdateTechnicalDrawings.LegacyDeferredReason, InCulture("en-US", () => DrawingStaleText.Of(reason)));
        }
        // Other fixed reasons kept in English in files are shown in the interface language too.
        Assert.Equal("尚未测量。", InCulture("zh-CN", () => DrawingStaleText.Of("Not measured yet.")));
        Assert.Equal("投影の更新待ち", InCulture("ja-JP", () => DrawingStaleText.Of("Refresh requested")));
    }
}
