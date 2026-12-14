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

    private sealed class NoStorage : IDocumentStorage
    {
        public Task<LoadedDocument> LoadAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SaveAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentSettings> ReadSettingsAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
            // 2026-12-14: the panel writes the engineering delivery's CSV, columns and formula guard alike.
            Assert.Equal(BillOfMaterials.Create(session.Snapshot, visibleOnly: false).ToCsv(session.Snapshot, docVm.FileStem), csv);
            Assert.StartsWith("DefinitionId,Name,Quantity,BodiesPerInstance,UnitVolumeMm3,UnitMassKg,TotalMassKg,VisibleOnly,DocumentId,StateId", csv);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task BomPanelCsv_NeutralisesFormulaNamesAndPropertyValues()
    {
        var (doc, p1, _, _, _) = TwoPartAssembly();
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(AssemblyOccurrenceCommands.RenameDefinition(p1, "=HYPERLINK(\"x\")"));
        await session.ExecuteAsync(new EditDocumentCommand("Property", d => d with
        {
            CustomProperties = d.CustomProperties.With(p1, [new CustomProperty("Vendor", CustomPropertyType.Text, "@SUM(A1)")])
        }));
        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var bom = new BomToolboxViewModel(new StubIcons());
            bom.Bind(docVm);
            string csv = bom.BuildCsv();
            // Before, the panel wrote these cells as they were: a spreadsheet ran them as formulas.
            Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", csv);
            Assert.Contains("\"'@SUM(A1)\"", csv);
            Assert.Contains(",\"Vendor\"", csv.Split("\r\n")[0]);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public void CsvText_GuardsEveryFormulaStartAndQuotesWhenNeeded()
    {
        foreach (var text in new[] { "=1+1", "+1", "-1", "@A1", "\tx", "\rx", "  =1" })
            Assert.StartsWith("'", CsvText.Cell(text).TrimStart('"'));
        Assert.Equal("Plate", CsvText.Cell("Plate"));
        Assert.Equal("\"Plate\"", CsvText.Cell("Plate", quote: true));
        Assert.Equal("\"a,b\"", CsvText.Cell("a,b"));
        Assert.Equal("\"say \"\"hi\"\"\"", CsvText.Cell("say \"hi\""));
        // The family BOM of the configurations guards its cells too.
        Assert.Equal("'=2*3", CsvText.Cell("=2*3"));
    }

    [Fact]
    public async Task ComponentSuppression_TakesTheInstanceOutOfTheModel_AndHidingOnlyHides()
    {
        var (doc, p1, p2, s1, s2) = TwoPartAssembly();
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5, 5, 20, RigidTransform3d.Identity), "PinBody", p2));
        var pin = new OccurrencePath(session.Snapshot.Id, [s2]);
        var bracket = new OccurrencePath(session.Snapshot.Id, [s1]);
        var pinBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p2);
        var bracketBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p1);
        var volume = CustomProperty.Linked("Volume", CustomPropertyLink.Volume);
        string Volume() => CustomPropertyValues.Evaluate(session.Snapshot, null, volume);
        var pinTarget = new SelectionTarget(pin, pinBody.Id, pinBody.Geometry.Revision);
        var bracketTarget = new SelectionTarget(bracket, bracketBody.Id, bracketBody.Geometry.Revision);
        Assert.StartsWith("1500", Volume());

        await session.ExecuteAsync(AssemblyOccurrenceCommands.SetSuppression(pin, true));
        var slot = ((AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId]).Children.Single(c => c.Id == s2);
        Assert.True(slot.IsSuppressed);Assert.True(slot.IsVisible);
        // Out of the model: no volume or mass, not in the bill of materials even with the hidden ones, no interference or measurement,
        // no mechanism collision body, and its bodies leave the selection.
        Assert.StartsWith("1000", Volume());
        Assert.DoesNotContain(BillOfMaterials.Create(session.Snapshot, visibleOnly: false).Parts, p => p.DefinitionId == p2);
        Assert.Equal([bracketTarget.Path], InspectionSelection.Resolve(session.Snapshot, [pinTarget, bracketTarget]).Select(i => i.Path).ToArray());
        Assert.DoesNotContain(MechanismSimulation.Instances(session.Snapshot), i => i.Path.Equals(pin));
        var selection = new SelectionService();selection.Replace([pinTarget, bracketTarget]);selection.Reconcile(session.Snapshot);
        Assert.Equal([bracketTarget], selection.Items.ToArray());

        await session.UndoAsync();
        Assert.StartsWith("1500", Volume());
        // Hiding only takes it out of sight: it still counts.
        await session.ExecuteAsync(new EditDocumentCommand("Hide", d =>
        {
            var root = (AssemblyDefinition)d.Definitions[d.RootAssemblyId];
            return d with { Definitions = d.Definitions.SetItem(root.Id, root with { Children = [..root.Children.Select(c => c.Id == s2 ? c with { IsVisible = false } : c)] }) };
        }));
        Assert.StartsWith("1500", Volume());
        Assert.Contains(BillOfMaterials.Create(session.Snapshot, visibleOnly: false).Parts, p => p.DefinitionId == p2);
        Assert.Equal(2, InspectionSelection.Resolve(session.Snapshot, [pinTarget, bracketTarget]).Count);
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    /// <summary>"Select other" adds the chosen body to the selection or takes it out (2026-12-14: it replaced the selection).</summary>
    [Fact]
    public async Task SelectOther_TogglesTheChosenBodyInTheSelection()
    {
        var (doc, p1, p2, s1, s2) = TwoPartAssembly();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5, 5, 20, RigidTransform3d.Identity), "PinBody", p2));
        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var pinBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p2);
            var bracketBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p1);
            var pin = new Cadoryx.Rendering.SceneItem(new OccurrencePath(session.Snapshot.Id, [s2]), pinBody.Id, pinBody.Geometry, RigidTransform3d.Identity, 0);
            var bracket = new Cadoryx.Rendering.SceneItem(new OccurrencePath(session.Snapshot.Id, [s1]), bracketBody.Id, bracketBody.Geometry, RigidTransform3d.Identity, 0);
            docVm.Selection.Replace([new SelectionTarget(bracket.Path, bracketBody.Id, bracketBody.Geometry.Revision)]);
            docVm.ToggleInSelection(pin);
            Assert.Equal([bracket.Path, pin.Path], docVm.Selection.Items.Select(i => i.Path).ToArray());
            docVm.ToggleInSelection(bracket);
            Assert.Equal([pin.Path], docVm.Selection.Items.Select(i => i.Path).ToArray());
            // A stale picture of a body (an older revision) changes nothing.
            var stale = pin with { Geometry = bracketBody.Geometry };
            docVm.ToggleInSelection(stale);
            Assert.Equal([pin.Path], docVm.Selection.Items.Select(i => i.Path).ToArray());
        }
        finally { docVm.Detach(); }
    }

    /// <summary>
    /// The exploded view editor (2026-12-14: a multi-step exploded view could be played but not made): views are made, renamed, chosen and
    /// deleted, steps are added by moving the selected component and edited in their rows, each as one undoable step of the document, and
    /// the scene shows them exploded.
    /// </summary>
    [Fact]
    public async Task ExplodedViewEditor_MakesViewsAndStepsAsUndoableSteps_AndShowsThemExploded()
    {
        var (doc, p1, p2, s1, s2) = TwoPartAssembly();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, new MemoryAssetStore(), kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5, 5, 20, RigidTransform3d.Identity), "PinBody", p2));
        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            using var editor = new ExplodedViewEditorViewModel(docVm);
            // The steps are seen only exploded.
            Assert.Equal(1, docVm.ExplodeFactor);Assert.True(editor.IsExploded);
            Assert.Empty(editor.Views);Assert.False(editor.AddStepCommand.CanExecute(null));

            await editor.NewViewCommand.ExecuteAsync(null);
            var view = Assert.Single(session.Snapshot.ExplodedViews.Views);
            Assert.Equal(view.Id, session.Snapshot.ExplodedViews.Active);
            Assert.Equal(view.Id, Assert.Single(editor.Views).Id);Assert.Same(editor.Views[0], editor.SelectedView);
            Assert.Empty(view.Steps);
            // Nothing selected in the 3D view: no component to move.
            Assert.False(editor.AddStepCommand.CanExecute(null));
            var pinBody = session.Snapshot.Bodies.Values.Single(b => b.PartId == p2);
            docVm.Selection.Replace([new SelectionTarget(new OccurrencePath(session.Snapshot.Id, [s2]), pinBody.Id, pinBody.Geometry.Revision)]);
            Assert.Equal(s2, editor.SelectedComponent);Assert.Equal("Pin-1", editor.SelectedComponentText);
            Assert.True(editor.AddStepCommand.CanExecute(null));
            editor.Direction = editor.Directions.Single(d => d.Label == "+Y");
            editor.Distance = 40;
            await editor.AddStepCommand.ExecuteAsync(null);
            var step = Assert.Single(session.Snapshot.ExplodedViews.Views.Single().Steps);
            Assert.Equal(s2, step.Slot);Assert.Equal(new Vector3d(0, 1, 0), step.Direction);Assert.Equal(40, step.DistanceMm);
            Assert.Equal("Pin-1", editor.Steps.Single().Component);Assert.Equal("+Y", editor.Steps.Single().DirectionText);
            // The scene shows the pin moved along +Y; the bracket stays.
            Assert.Equal(40, docVm.Scene.Items.Single(i => i.Path.Slots[0] == s2).WorldTransform.Translation.Y, 6);
            Assert.Equal(0, docVm.Scene.Items.Single(i => i.Path.Slots[0] == s1).WorldTransform.Translation.Y, 6);

            // A step's distance and a view's name are edited in place.
            editor.Steps.Single().Distance = 25;
            await Until(() => session.Snapshot.ExplodedViews.Views.Single().Steps.Single().DistanceMm == 25);
            var name = editor.Views.Single().Name;
            editor.Views.Single().Name = "Service";
            await Until(() => session.Snapshot.ExplodedViews.Views.Single().Name == "Service");
            // An undo goes back one step and the editor shows the document again.
            await session.UndoAsync();
            Assert.Equal(name, session.Snapshot.ExplodedViews.Views.Single().Name);
            await Until(() => editor.Views.Single().Name == name);

            // A second view, without steps; choosing the first again makes it the one the slider plays.
            await editor.NewViewCommand.ExecuteAsync(null);
            Assert.Equal(2, session.Snapshot.ExplodedViews.Views.Length);
            Assert.Equal(editor.SelectedView!.Id, session.Snapshot.ExplodedViews.Active);
            Assert.NotEqual(name, editor.SelectedView.Name);
            Assert.Empty(editor.Steps);
            var first = editor.Views[0];
            editor.SelectedView = first;
            await Until(() => session.Snapshot.ExplodedViews.Active == first.Id);
            Assert.Equal(25, Assert.Single(editor.Steps).Distance);

            editor.SelectedStep = editor.Steps.Single();
            await editor.RemoveStepCommand.ExecuteAsync(null);
            Assert.Empty(session.Snapshot.ExplodedViews.Views.Single(v => v.Id == first.Id).Steps);
            await editor.DeleteViewCommand.ExecuteAsync(null);
            Assert.DoesNotContain(session.Snapshot.ExplodedViews.Views, v => v.Id == first.Id);
            Assert.Single(editor.Views);

            // Shown assembled and exploded again, as the slider at either end.
            editor.IsExploded = false;Assert.Equal(0, docVm.ExplodeFactor);
            editor.IsExploded = true;Assert.Equal(1, docVm.ExplodeFactor);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task ConfigurationEditor_CapturesRealSuppression_AndActivationTreatsEmptyAndNotCapturedApart()
    {
        var (doc, p1, p2, s1, s2) = TwoPartAssembly();
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10, 10, 10, RigidTransform3d.Identity), "BracketBody", p1));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5, 5, 20, RigidTransform3d.Identity), "PinBody", p2));
        await session.ExecuteAsync(new SetParametersCommand(new([new CadParameter(Guid.NewGuid(), "Width", ParameterDimension.Length, "80 mm")], [])));
        var pin = new OccurrencePath(session.Snapshot.Id, [s2]);
        var bracket = new OccurrencePath(session.Snapshot.Id, [s1]);
        bool Suppressed(ComponentSlotId id) => ((AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId]).Children.Single(c => c.Id == id).IsSuppressed;
        // The bracket is only hidden, the pin suppressed.
        await session.ExecuteAsync(new EditDocumentCommand("Hide", d =>
        {
            var root = (AssemblyDefinition)d.Definitions[d.RootAssemblyId];
            return d with { Definitions = d.Definitions.SetItem(root.Id, root with { Children = [..root.Children.Select(c => c.Id == s1 ? c with { IsVisible = false } : c)] }) };
        }));
        await session.ExecuteAsync(AssemblyOccurrenceCommands.SetSuppression(pin, true));

        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            var editor = new ConfigurationEditorViewModel(docVm, kernel, new NoStorage());
            // "New configuration" captures the suppressed pin, not the hidden bracket (2026-12-14: hidden instances were captured as suppressed).
            editor.AddCommand.Execute(null);
            var withPin = editor.SelectedRow!;
            Assert.Equal([s2], withPin.SuppressedSlots.ToArray());
            Assert.True(withPin.HasSuppression);Assert.NotEqual("", withPin.SuppressionSummary);
            // A row that captured nothing suppressed (an empty list) restores everything when activated.
            await session.ExecuteAsync(AssemblyOccurrenceCommands.SetSuppression(pin, false));
            editor.AddCommand.Execute(null);
            var empty = editor.SelectedRow!;
            Assert.False(empty.SuppressedSlots.IsDefault);Assert.Empty(empty.SuppressedSlots);
            // A row that never captured any leaves the suppression as it is.
            var keep = new ParameterConfiguration(Guid.NewGuid(), "Keep", []);
            var book = new ConfigurationBook([withPin.Value, empty.Value, keep], null);
            await session.ExecuteAsync(new SetConfigurationsCommand(book));

            await session.ExecuteAsync(new ActivateConfigurationCommand(withPin.Id));
            Assert.True(Suppressed(s2));Assert.False(Suppressed(s1));
            await session.ExecuteAsync(new ActivateConfigurationCommand(keep.Id));
            Assert.True(Suppressed(s2));
            // Before, an empty list was "leave" or "restore" depending on the other rows; here it restores.
            await session.ExecuteAsync(new ActivateConfigurationCommand(empty.Id));
            Assert.False(Suppressed(s2));
            // Activation never touches visibility: the hidden bracket stays hidden and is not suppressed.
            var bracketSlot = ((AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId]).Children.Single(c => c.Id == s1);
            Assert.False(bracketSlot.IsVisible);Assert.False(bracketSlot.IsSuppressed);

            // The table keeps empty and not captured apart through a save of the configuration section.
            var bytes = Cadoryx.IO.Sections.ConfigurationSectionStorage.Encode(session.Snapshot);
            var read = Cadoryx.IO.Sections.ConfigurationSectionStorage.Read(bytes, "json", 1, session.Snapshot.Parameters);
            Assert.True(read.Configurations.Single(c => c.Id == empty.Id).SetsSlotSuppression);
            Assert.False(read.Configurations.Single(c => c.Id == keep.Id).SetsSlotSuppression);
            Assert.True(read.Configurations.Single(c => c.Id == empty.Id).SameAs(session.Snapshot.Configurations.Configurations.Single(c => c.Id == empty.Id)));
            Assert.False(read.Configurations.Single(c => c.Id == empty.Id).SameAs(read.Configurations.Single(c => c.Id == empty.Id) with { SuppressedSlots = default }));

            // "Capture suppression" captures the state now: nothing suppressed (the bracket is only hidden) is an empty, captured list.
            editor.SelectedRow = withPin;
            editor.CaptureSuppressionCommand.Execute(null);
            Assert.False(withPin.SuppressedSlots.IsDefault);
            Assert.Empty(withPin.SuppressedSlots);
            Assert.NotEqual("", editor.Status);
        }
        finally { docVm.Detach(); }
    }

    [Fact]
    public async Task MechanismEditor_ImportFromMates_CarriersFollowTheMateGraphFromTheFixedBase()
    {
        // A base, a link and a rod chained base–link–rod by revolute mates. Their instance ids are chosen so that their text order is
        // rod < link < base: before, carrier and carried came from that order, so the rod "carried" the link and got no joint.
        var doc = DocumentSnapshot.Create("Chain");
        var part = DefinitionId.New();
        var sBase = new ComponentSlotId(Guid.Parse("ffffffff-0000-0000-0000-000000000001"));
        var sLink = new ComponentSlotId(Guid.Parse("88888888-0000-0000-0000-000000000001"));
        var sRod = new ComponentSlotId(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var root = (AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc = doc with
        {
            Definitions = doc.Definitions.Add(part, new PartDefinition(part, "Bar", [], []))
                .SetItem(root.Id, root with
                {
                    Children = [new(sBase, part, "Base", RigidTransform3d.Identity), new(sLink, part, "Link", RigidTransform3d.Translate(0, 0, 10)),
                        new(sRod, part, "Rod", RigidTransform3d.Translate(0, 0, 20))]
                })
        };
        var assets = new MemoryAssetStore();
        var kernel = new StubKernel();
        await using var session = new CadDocumentSession(doc, assets, kernel, new InlineSessionDispatcher());
        var b = new OccurrencePath(doc.Id, [sBase]);var l = new OccurrencePath(doc.Id, [sLink]);var r = new OccurrencePath(doc.Id, [sRod]);
        AssemblyConstraint Mate(string name, AssemblyConstraintKind kind, OccurrencePath first, OccurrencePath second) =>
            new(AssemblyConstraintId.New(), name, kind, first, part, second, part, Vector3d.Zero, Vector3d.Zero, PrimaryLocalAxis: Vector3d.UnitZ, SecondaryLocalAxis: Vector3d.UnitZ);
        // The link–rod mates name the rod first, the base–link ones the link first: the side a mate names first does not matter.
        var mates = new[]
        {
            Mate("A", AssemblyConstraintKind.Coaxial, l, b), Mate("B", AssemblyConstraintKind.PlanarMate, l, b),
            Mate("C", AssemblyConstraintKind.Coaxial, r, l), Mate("D", AssemblyConstraintKind.PlanarMate, r, l)
        };
        await session.ExecuteAsync(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(), "FixBase", b));
        await session.ExecuteAsync(new EditDocumentCommand("Mates", d => d with { AssemblyConstraints = d.AssemblyConstraints.AddRange(mates.Select(m => KeyValuePair.Create(m.Id, m))) }));

        var tree = MechanismEditorViewModel.MateTree(session.Snapshot, out var fixedPaths);
        Assert.Equal([b], fixedPaths.ToArray());
        Assert.Equal([l, r], tree.Select(t => t.Child).ToArray());
        Assert.Equal([b], tree[0].Carriers.ToArray());Assert.Equal([l], tree[1].Carriers.ToArray());

        var docVm = new CadDocumentViewModel(session, kernel, new CadMessageLog());
        try
        {
            await using var mech = new MechanismEditorViewModel(docVm, kernel);
            mech.ImportFromMatesCommand.Execute(null);
            Assert.Equal(2, mech.Joints.Count);
            var link = mech.Joints.Single(j => j.Path.Equals(l));var rod = mech.Joints.Single(j => j.Path.Equals(r));
            Assert.Equal(MechanismJointKind.Revolute, link.Kind);Assert.Equal(MechanismJointKind.Revolute, rod.Kind);
            // The link turns on the fixed base, i.e. on the assembly; the rod turns on the link.
            Assert.Null(link.Carrier?.Path);
            Assert.Equal(l, rod.Carrier!.Path);
            Assert.DoesNotContain(mech.Joints, j => j.Path.Equals(b));
        }
        finally { docVm.Detach(); }

        // Without a fixed instance the first instance in the tree carries the others.
        var unfixed = session.Snapshot with { AssemblyConstraints = session.Snapshot.AssemblyConstraints.RemoveRange(session.Snapshot.AssemblyConstraints.Values.Where(c => c.Kind == AssemblyConstraintKind.Fixed).Select(c => c.Id)) };
        var free = MechanismEditorViewModel.MateTree(unfixed, out var none);
        Assert.Empty(none);
        Assert.Equal([l, r], free.Select(t => t.Child).ToArray());
        // A suppressed instance is out of the mate graph.
        var assembly = (AssemblyDefinition)unfixed.Definitions[unfixed.RootAssemblyId];
        var suppressed = unfixed with
        {
            Definitions = unfixed.Definitions.SetItem(assembly.Id, assembly with { Children = [..assembly.Children.Select(c => c.Id == sLink ? c with { IsSuppressed = true } : c)] })
        };
        Assert.Empty(MechanismEditorViewModel.MateTree(suppressed, out _));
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
        // 2026-12-14: kept as a language-neutral code, shown in the interface language.
        Assert.Equal(UpdateTechnicalDrawings.DeferredReason, session.Snapshot.DrawingSheets[sheet.Id].Views[0].StaleReason);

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
