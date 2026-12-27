using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsA.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsA;

/// <summary>
/// The sketch editor opened from the main view model (New sketch, Edit sketch), its canvas drawn and clicked with the headless mouse,
/// its keys (Enter solves and previews, Esc steps back and never closes it), and its two dialogs: the edge to project and the new sources
/// of a region offset.
/// </summary>
[Collection(EditorsACollection.Name)]
public sealed class SketchEditorWindowTests
{
    private static async Task<(EditorHarness Harness,SketchEditorWindow Window)> NewSketchAsync(bool inBlockPart=false,Func<EditorHarness,Task>? prepare=null)
    {
        var h=await StartAsync((Block,"Block"));
        try
        {
            if(prepare is not null)await prepare(h);
            if(inBlockPart)h.Document.SelectedTargetPart=h.Document.Session.Snapshot.Features.Values.Single().PartId;
            var window=await h.OpenAsync<SketchEditorWindow>(()=>h.Main.NewSketchCommand.ExecuteAsync(null));
            await Until(()=>!window.Editor.IsWorking,()=>window.Editor.Status);
            return(h,window);
        }
        catch{await h.DisposeAsync();throw;}
    }
    private static Task ClickAt(SketchCanvas canvas,Point2d world,RawInputModifiers modifiers=RawInputModifiers.None)=>Click(canvas,canvas.ToScreen(world),modifiers);
    private static async Task DrawRectangle(SketchEditorWindow window,Point2d a,Point2d b)
    {
        window.Editor.Tool="Rectangle";await Settle();
        await ClickAt(window.Canvas,a);await ClickAt(window.Canvas,b);
    }
    private static IReadOnlyList<GeometryDrawing> Drawn(SketchCanvas canvas)
    {
        var group=new DrawingGroup();
        using(var context=group.Open())canvas.Render(context);
        return group.Children.OfType<GeometryDrawing>().ToArray();
    }
    private static Point2d At(SketchEditorViewModel editor,SketchEntityId id)=>editor.Sketch.Points.Single(p=>p.Id==id).Position;

    [AvaloniaFact]
    public async Task TheSketchEditorOpensFromNewSketchAndShowsItsTools()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;
            Assert.Equal(Strings.SketchEditorTitle,window.Title);
            Assert.Same(editor,window.Canvas.Editor);Assert.True(window.Canvas.Bounds.Width>100&&window.Canvas.Bounds.Height>100);
            Assert.NotNull(editor.TextOutlines);Assert.NotNull(editor.NativeProjectionHost);Assert.NotNull(editor.RegionSourceSelectionHost);
            // The tools used most as buttons, every tool in the drop-down (which shows its label), the tool's own options only for it.
            var quick=window.QuickToolBar.GetVisualDescendants().OfType<ToggleButton>().ToArray();
            Assert.Equal(editor.QuickTools.Count,quick.Length);
            Assert.Equal(editor.Tools.Count,window.ToolPicker.ItemCount);Assert.Equal("Select",window.ToolPicker.SelectedValue);
            Assert.True(quick[0].IsChecked);
            quick[3].IsChecked=true;await Settle();
            Assert.Equal(editor.QuickTools[3].Key,editor.Tool);Assert.Equal(editor.Tool,window.ToolPicker.SelectedValue);Assert.False(quick[0].IsChecked);
            var label=editor.Tools.Single(t=>t.Key==editor.Tool).Label;
            Assert.Contains(window.ToolPicker.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==label);
            Assert.False(window.PolygonSidesInput.IsEffectivelyVisible);
            window.ToolPicker.SelectedValue="Polygon";await Settle();
            Assert.Equal("Polygon",editor.Tool);Assert.True(window.PolygonSidesInput.IsEffectivelyVisible);Assert.Equal((decimal)editor.PolygonSides,window.PolygonSidesInput.Value);
            editor.Tool="OffsetLoop";await Settle();
            Assert.True(window.OffsetDistanceInput.IsEffectivelyVisible);Assert.True(window.OffsetJoinPicker.IsEffectivelyVisible);Assert.False(window.ApplyRegionOffsetButton.IsEffectivelyVisible);
            Assert.Equal(editor.LineEditingHint,window.LineEditingHintText.Text);
            // The values of the form are the view model's.
            Assert.Equal(editor.Name,window.SketchName.Text);Assert.Equal(editor.Planes.Count,window.PlanePicker.ItemCount);Assert.Equal(editor.Plane,window.PlanePicker.SelectedItem);
            Assert.Equal(DoubleDecimalConverter.Written(editor.GridStep),window.GridStepInput.Value);Assert.Equal(editor.ConstraintKinds.Count,window.ConstraintKindPicker.ItemCount);
            Assert.True(window.PreviewButton.IsVisible&&window.ConfirmButton.IsVisible&&window.CancelButton.IsVisible);
            Assert.False(window.ConfirmButton.IsEffectivelyEnabled);
            // Its buttons have the WPF editor's looks (2026-12-08; they were Fluent's grey ones): filled, Confirm at 38 % until there is a preview.
            Cadoryx.Tests.Ava.Shell.ButtonLooks.AssertWindowLooks(window,new Dictionary<Cadoryx.Tests.Ava.Shell.ButtonLook,int>{[Cadoryx.Tests.Ava.Shell.ButtonLook.Filled]=7},
                (window.FitButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),(window.ImportDxfButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),
                (window.UndoButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),(window.RedoButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),
                (window.PreviewButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),(window.ConfirmButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled),
                (window.CancelButton,Cadoryx.Tests.Ava.Shell.ButtonLook.Filled));
            // As in the WPF editor the panel's inputs are 25 and 28 high and its "Delete selected" as wide as the panel (2026-12-08: it kept to
            // the left as Fluent's buttons do, and Fluent's 32-high inputs put it half below the scroll area). That it is in view is checked in
            // the published application's pictures (PublishedLook): the headless font is wider, the tools wrap to more rows and the panel is lower.
            Assert.Equal([25d,25,28,28],new Control[]{window.SketchName,window.PlanePicker,window.OriginXInput,window.DimensionInput}.Select(c=>c.Bounds.Height));
            Assert.Equal(((Control)window.DeleteConstraintButton.Parent!).Bounds.Width,window.DeleteConstraintButton.Bounds.Width);
        }
    }

    [AvaloniaFact]
    public async Task TheCanvasDrawsARectangleClickedWithTheMouseAndHitTestsIt()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var canvas=window.Canvas;
            var empty=Drawn(canvas);
            await DrawRectangle(window,new(0,0),new(20,10));
            Assert.True(editor.Sketch.Lines.Length==4&&editor.Sketch.Points.Length==4,$"{editor.Sketch.Lines.Length} lines, {editor.Sketch.Points.Length} points, canvas {canvas.Bounds}, status {editor.Status}");
            Assert.Contains(editor.Sketch.Points,p=>p.Position==new Point2d(20,10));
            // Drawn: the four sides as 2 px lines, the four corners as dots, besides the grid and the axes of the empty sketch.
            var drawn=Drawn(canvas);
            string Kinds()=>string.Join(", ",drawn.GroupBy(d=>$"{d.Geometry?.GetType().Name}/{d.Pen?.Thickness}/{d.Brush is not null}").Select(g=>g.Key+" x"+g.Count()));
            var sides=drawn.Where(d=>d.Pen?.Thickness==2).ToArray();
            Assert.True(sides.Length==4,Kinds());
            var outline=sides.Select(d=>d.Geometry!.Bounds).Aggregate((a,b)=>a.Union(b));
            var expected=new Rect(canvas.ToScreen(new(0,10)),canvas.ToScreen(new(20,0)));
            Assert.True(Math.Abs(outline.X-expected.X)<0.5&&Math.Abs(outline.Y-expected.Y)<0.5&&Math.Abs(outline.Width-expected.Width)<0.5&&Math.Abs(outline.Height-expected.Height)<0.5,$"{outline} is not {expected}.");
            // The background first, then four dots filled and not stroked.
            Assert.True(drawn[0].Brush is ISolidColorBrush {Color:var back}&&back==Color.FromRgb(31,40,54));
            Assert.Equal(5,drawn.Count(d=>d.Brush is not null&&d.Pen is null));
            Assert.Equal(0,empty.Count(d=>d.Pen?.Thickness==2));Assert.Equal(1,empty.Count(d=>d.Brush is not null&&d.Pen is null));

            // Hit tests: a corner within 9 px is the point; the middle of a side is the line; empty space is nothing.
            var bottom=editor.Sketch.Lines.Single(l=>At(editor,l.Start).Y==0&&At(editor,l.End).Y==0);
            var corner=editor.Sketch.Points.Single(p=>p.Position==new Point2d(0,0));
            Assert.Equal(corner.Id,canvas.Hit(canvas.ToScreen(new(0,0))+new Vector(3,3)));
            Assert.Equal(bottom.Id,canvas.Hit(canvas.ToScreen(new(10,0))+new Vector(0,4)));
            Assert.Equal(bottom.Id,canvas.HitLine(canvas.ToScreen(new(10,0))));
            Assert.Null(canvas.Hit(canvas.ToScreen(new(10,5))));
            Assert.NotEqual(corner.Id,canvas.Hit(canvas.ToScreen(new(0,0)),geometryOnly:true));

            // A click with the Select tool selects the side, which is then drawn gold.
            editor.Tool="Select";await Settle();
            await ClickAt(canvas,new(10,0));
            Assert.Equal(new[]{bottom.Id},editor.SelectedEntities);
            Assert.Single(Drawn(canvas),d=>d.Pen?.Thickness==2&&d.Pen.Brush is ISolidColorBrush {Color:var c}&&c==Colors.Gold);
            // Delete on the focused canvas removes it; Ctrl+Z brings it back.
            Assert.Same(canvas,window.FocusManager?.GetFocusedElement());
            await Press(window,Key.Delete);
            Assert.Equal(3,editor.Sketch.Lines.Length);
            await Press(window,Key.Z,RawInputModifiers.Control);
            Assert.Equal(4,editor.Sketch.Lines.Length);

            // The wheel zooms about the pointer; the middle button pans; neither loses the line being drawn.
            editor.Tool="Line";editor.Snap=false;await Settle();
            var start=canvas.ToWorld(canvas.ToScreen(new(24,2)));
            await ClickAt(canvas,new(24,2));
            double scale=canvas.Scale;
            var middle=canvas.TranslatePoint(new Point(canvas.Bounds.Width/2,canvas.Bounds.Height/2),window)!.Value;
            window.MouseWheel(middle,new Vector(0,2),RawInputModifiers.None);await Settle();
            Assert.Equal(scale*1.15*1.15,canvas.Scale,6);
            window.MouseDown(middle,MouseButton.Middle,RawInputModifiers.None);window.MouseMove(middle+new Point(30,10),RawInputModifiers.MiddleMouseButton);
            window.MouseUp(middle+new Point(30,10),MouseButton.Middle,RawInputModifiers.None);await Settle();
            var end=canvas.ToWorld(canvas.ToScreen(new(40,6)));
            await ClickAt(canvas,new(40,6));
            var line=editor.Sketch.Lines[^1];
            Assert.Equal(start.X,At(editor,line.Start).X,6);Assert.Equal(start.Y,At(editor,line.Start).Y,6);
            Assert.Equal(end.X,At(editor,line.End).X,6);Assert.Equal(end.Y,At(editor,line.End).Y,6);
        }
    }

    [AvaloniaFact]
    public async Task OneEnterSolvesAndPreviewsTheSketchAndConfirmKeepsIt()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var baseline=h.Document.Session.Snapshot;
            await DrawRectangle(window,new(0,0),new(30,20));
            Assert.False(editor.CanConfirm);
            await Press(window,Key.Enter);
            await Until(()=>editor.CanConfirm,()=>editor.Status);
            Assert.Same(baseline,h.Document.Session.Snapshot);Assert.NotNull(h.Document.PreviewScene);
            Assert.True(window.ConfirmButton.IsEffectivelyEnabled);
            await Click(window.ConfirmButton,new Point(window.ConfirmButton.Bounds.Width/2,window.ConfirmButton.Bounds.Height/2));
            await h.ClosedAsync(window);
            var sketch=Assert.Single(h.Document.Session.Snapshot.Sketches.Values);
            Assert.Equal(4,sketch.Lines.Length);
        }
    }

    [AvaloniaFact]
    public async Task EnterPreviewsTheValueJustTyped()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;
            await DrawRectangle(window,new(0,0),new(30,20));
            window.OriginZInput.Focus();window.OriginZInput.Text="12";
            await Press(window,Key.Enter);
            await Until(()=>editor.CanConfirm,()=>editor.Status);
            Assert.Equal(12,editor.OriginZ);Assert.Equal(12,editor.Sketch.Plane.Translation.Z);
            // A multi-line box keeps its Enter for a new line.
            foreach(var box in new[]{window.SplineKnotsInput,window.FreeformPolesInput,window.FreeformKnotsInput})
            {Assert.True(box.AcceptsReturn,box.Name);Assert.True(SketchEditorWindow.OwnsKeys(box),box.Name);}
            Assert.False(SketchEditorWindow.OwnsKeys(window.SketchName));
        }
    }

    [AvaloniaFact]
    public async Task EscStepsBackAndNeverClosesTheSketchWhoseCancelDoes()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var baseline=h.Document.Session.Snapshot;
            await DrawRectangle(window,new(0,0),new(20,10));
            editor.Tool="Select";await Settle();
            await ClickAt(window.Canvas,new(0,0));Assert.Single(editor.SelectedEntities);
            editor.Tool="Line";await Settle();
            await ClickAt(window.Canvas,new(5,-4));
            // The line being drawn, then the tool, then the selection.
            await Press(window,Key.Escape);
            Assert.Equal("Line",editor.Tool);Assert.False(window.Canvas.CancelGesture());
            await Press(window,Key.Escape);
            Assert.Equal("Select",editor.Tool);Assert.Single(editor.SelectedEntities);
            await Press(window,Key.Escape);
            Assert.Empty(editor.SelectedEntities);
            await Press(window,Key.Escape);
            Assert.Same(window,EditorWindows.Current);Assert.True(window.IsVisible);Assert.Equal(4,editor.Sketch.Lines.Length);
            // The Cancel button gives the sketch up.
            await Click(window.CancelButton,new Point(window.CancelButton.Bounds.Width/2,window.CancelButton.Bounds.Height/2));
            await h.ClosedAsync(window);
            Assert.Same(baseline,h.Document.Session.Snapshot);
        }
    }

    [AvaloniaFact]
    public async Task TextIsAddedAsItsGlyphOutlines()
    {
        var outlines=SketchTextOutlines.Of("Hi",5);
        Assert.True(outlines.Count>=2,$"{outlines.Count} outlines.");
        Assert.All(outlines,o=>Assert.True(o.Count>=3));
        double top=outlines.SelectMany(o=>o).Max(p=>p.Y),bottom=outlines.SelectMany(o=>o).Min(p=>p.Y);
        // The cap height is about the height asked for, standing on the baseline.
        Assert.InRange(top,3.5,6.5);Assert.InRange(bottom,-0.5,0.5);
        Assert.True(outlines.SelectMany(o=>o).Max(p=>p.X)>outlines.SelectMany(o=>o).Min(p=>p.X)+2);
        // A character the interface's font does not have comes from another font, not as an empty box.
        Assert.NotEmpty(SketchTextOutlines.Of("草图",5));

        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;
            editor.Tool="Text";editor.SketchText="L";await Settle();
            Assert.True(window.SketchTextInput.IsEffectivelyVisible);Assert.Equal("L",window.SketchTextInput.Text);
            await ClickAt(window.Canvas,new(0,0));
            Assert.True(editor.Sketch.Lines.Length>=6,$"{editor.Sketch.Lines.Length} lines: {editor.Status}");
        }
    }

    [AvaloniaFact]
    public async Task TheEdgeToProjectIsChosenInADialogOfTheSketchEditorThatEscCancels()
    {
        var (h,window)=await NewSketchAsync(inBlockPart:true);
        await using(h)
        {
            var editor=window.Editor;
            window.ProjectionSection.IsExpanded=true;await Settle();
            var running=editor.ProjectNativeEdgeCommand.ExecuteAsync(null);
            await Until(()=>window.OwnedWindows.OfType<SketchNativeProjectionWindow>().Any()||running.IsCompleted,()=>editor.Status);
            var picker=window.OwnedWindows.OfType<SketchNativeProjectionWindow>().Single();await Settle();
            Assert.Equal(Strings.NativeEdgeProjection,picker.Title);
            Assert.True(picker.ViewportContainer.Child is OcctViewportHost);
            Assert.Equal(picker.Editor.Sources.Count,picker.NativeSourcePicker.ItemCount);Assert.NotEmpty(picker.Editor.Sources);
            Assert.Same(picker.Editor.SelectedSource,picker.NativeSourcePicker.SelectedItem);
            Assert.Equal(picker.Editor.CurveSummary,picker.CurveSummaryText.Text);
            Assert.False(picker.UseProjectionButton.IsEffectivelyEnabled);
            Assert.True(picker.LinkProjectionInput.IsChecked);
            await Press(picker,Key.Escape);
            await Until(()=>running.IsCompleted&&!picker.IsVisible,()=>picker.Editor.Status);
            Assert.Same(window,EditorWindows.Current);Assert.True(window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task ANewSourceForEachSlotOfARegionOffsetIsChosenPreviewedAndAppliedWithOneEnter()
    {
        await using var h=await StartAsync((new BoxRecipe(1,1,1,RigidTransform3d.Translate(80,0,0)),"Support"));
        var session=h.Document.Session;var part=session.Snapshot.Features.Values.Single().PartId;
        var regions=(IExactSketchExpressionRegions)h.Services.GetRequiredService<IGeometryKernel>();var solver=h.Services.GetRequiredService<ISketchConstraintSolver>();
        var draft=new SketchDraft(CadSketch.Create(part,"Source selection",RigidTransform3d.Identity));
        foreach(double radius in new[]{8d,6,4,2})draft.AddCircle(new(0,0),radius);
        var sources=draft.Value.Circles.Select(c=>c.Id).ToArray();
        foreach(var (a,b) in new[]{(9d,6d),(7d,4.5),(5d,3d),(3d,1.5)})draft.AddEllipse(new(new(20,0),new(a,0),new(0,b),0,Math.Tau));
        var slots=draft.Value.Ellipses.Select(e=>ImmutableArray.Create(e.Id)).ToImmutableArray();
        var created=SketchRegionOffsetAuthoring.Create(draft.Value,sources,.2,SketchRegionAuthorJoin.Miter,regions);
        await session.ExecuteAsync(new UpsertSketchCommand(created.Sketch,solver));

        var window=await h.OpenAsync<SketchEditorWindow>(()=>h.Main.EditSketchCommand.ExecuteAsync(null));
        var editor=window.Editor;await Until(()=>!editor.IsWorking,()=>editor.Status);
        var original=editor.Sketch;
        editor.Select(original.ExpressionCurves[0].Id);await Settle();
        Assert.True(editor.HasSelectedRegion);Assert.True(editor.ReselectRegionSourcesCommand.CanExecute(null));

        async Task<SketchRegionSourceSelectionWindow> Choose()
        {
            _=editor.ReselectRegionSourcesCommand.ExecuteAsync(null);
            await Until(()=>window.OwnedWindows.OfType<SketchRegionSourceSelectionWindow>().Any(w=>w.IsVisible),()=>editor.Status);
            var chooser=window.OwnedWindows.OfType<SketchRegionSourceSelectionWindow>().Single(w=>w.IsVisible);await Settle();
            return chooser;
        }
        var chooser=await Choose();
        Assert.Equal(Strings.RegionReselectSources,chooser.Title);
        AssertKeysButtonsHidden(chooser);
        Assert.Equal(slots.Sum(s=>s.Length),chooser.Editor.Rows.Count);Assert.Equal(chooser.Editor.Rows.Count,chooser.SourceRows.ItemsSource!.Cast<object>().Count());
        Assert.All(chooser.Editor.Rows,r=>Assert.Null(r.Replacement));
        // Esc cancels: the sketch is as it was.
        chooser.Focus();
        await Press(chooser,Key.Escape);
        await Until(()=>!chooser.IsVisible);
        Assert.Same(original,editor.Sketch);

        chooser=await Choose();
        foreach(var row in chooser.Editor.Rows)row.Replacement=row.Choices.Single(c=>c.Id==slots[row.Loop][row.Slot]);
        await Settle();
        // One Enter: the preview of the new sources is calculated, the canvas shows it, and it is applied to the sketch.
        chooser.Focus();
        await Press(chooser,Key.Enter);
        await Until(()=>!chooser.IsVisible,()=>chooser.Editor.Status+" "+chooser.Editor.Details);
        Assert.NotSame(original,editor.Sketch);Assert.Equal(Strings.RegionReselectSuccess,editor.Status);
        Assert.Equal(original.ExpressionCurves.Select(c=>c.Id),editor.Sketch.ExpressionCurves.Select(c=>c.Id));
        Assert.Same(window,EditorWindows.Current);
    }

    /// <summary>The text box of a number box, focused with its text selected, and <paramref name="text"/> typed into it as the keyboard does.</summary>
    private static async Task<TextBox> Typed(Window window,NumericUpDown number,string text)
    {
        var box=Assert.Single(number.GetVisualDescendants().OfType<TextBox>());
        Assert.True(box.Focus());box.SelectAll();window.KeyTextInput(text);await Settle();
        return box;
    }
    // A press of the left button and a move of the pointer at a point of the sketch through the canvas's own gestures (as the WPF tests call
    // the canvas): the points of these tests are not all in the part of the sketch the headless window shows. A click waits for the
    // solve of the one before (the canvas ignores clicks while the editor solves), and for its own.
    private static async Task Put(SketchCanvas canvas,Point2d world)
    {
        var editor=Assert.IsType<SketchEditorViewModel>(canvas.DataContext);
        await Until(()=>editor.CanEdit,()=>editor.Status);
        canvas.Press(canvas.ToScreen(world),MouseButton.Left,KeyModifiers.None);await Settle();
        await Idle(editor);
    }
    private static Task Idle(SketchEditorViewModel editor)=>Until(()=>!editor.IsWorking,()=>editor.Status);
    private static async Task MoveTo(SketchCanvas canvas,Point2d world){canvas.MoveTo(canvas.ToScreen(world));await Settle();}
    private static async Task DrawRectangleAt(SketchEditorWindow window,Point2d a,Point2d b)
    {
        window.Editor.Tool="Rectangle";await Settle();
        await Put(window.Canvas,a);await Put(window.Canvas,b);
    }
    private static bool Near(Point2d p,double x,double y)=>Math.Abs(p.X-x)<1e-6&&Math.Abs(p.Y-y)<1e-6;
    /// <summary>
    /// The texts the canvas draws with their colours (the values beside the pointer, the dimensions, the coordinates), one per place:
    /// the glyph runs of a line of text are drawn from where the line is put, through the transform of the group they are in.
    /// </summary>
    private static IReadOnlyList<(string Text,Color Color)> Texts(SketchCanvas canvas)
    {
        var group=new DrawingGroup();
        using(var context=group.Open())canvas.Render(context);
        static IEnumerable<(GlyphRun Run,IBrush? Foreground,Matrix Place)> Runs(Drawing drawing,Matrix outer)=>drawing switch
        {
            GlyphRunDrawing {GlyphRun:{} run} glyphs=>[(run,glyphs.Foreground,outer)],
            DrawingGroup inner=>inner.Children.SelectMany(child=>Runs(child,(inner.Transform?.Value??Matrix.Identity)*outer)),
            _=>[]
        };
        return [..group.Children.SelectMany(child=>Runs(child,Matrix.Identity)).GroupBy(r=>(Math.Round(r.Place.M31,1),Math.Round(r.Place.M32,1)))
            .Select(text=>(string.Concat(text.OrderBy(r=>r.Run.BaselineOrigin.X).Select(r=>r.Run.Characters.ToString())),
                text.First().Foreground is ISolidColorBrush {Color:var c}?c:default))];
    }

    /// <summary>
    /// A number box takes a formula with units (2026-12-08, Cadoryx.Tests.Window ANumberBoxTakesAFormula): the box keeps it while it is typed,
    /// Enter puts its value in its place before the window previews it, and one that cannot be read marks the box, says why in the status
    /// bar, changes nothing and keeps the editor from going on. Leaving the box does what Enter does.
    /// </summary>
    [AvaloniaFact]
    public async Task ANumberBoxTakesAFormula()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var number=window.OriginZInput;
            await DrawRectangleAt(window,new(0,0),new(50,40));
            async Task Entered(double z)
            {
                await Press(window,Key.Enter);
                await Until(()=>!editor.IsWorking&&editor.Sketch.Plane.Translation.Z==z,()=>$"{editor.OriginZ} {editor.Sketch.Plane.Translation.Z} {editor.Status}");
            }
            var box=await Typed(window,number,"=2*3+1");Assert.Equal("=2*3+1",box.Text);Assert.Equal(0,editor.OriginZ);
            await Entered(7);
            Assert.Equal(7,editor.OriginZ);Assert.Equal("7",box.Text);Assert.Equal(7m,number.Value);
            await Typed(window,number,"1 in + 2 mm");Assert.Equal("1 in + 2 mm",box.Text);
            await Entered(27.4);
            Assert.Equal(27.4,editor.OriginZ,9);Assert.Equal("27.4",box.Text);
            // Not a value: the box is marked, the status bar says why, Enter does nothing else and the text stays selected to be typed over.
            h.Main.StatusText="";
            await Typed(window,number,"2*");await Press(window,Key.Enter);
            Assert.Equal(27.4,editor.OriginZ,9);Assert.Equal("2*",box.Text);Assert.Equal("2*",box.SelectedText);
            Assert.True(NumberBoxExpressions.IsMarked(number));Assert.True(DataValidationErrors.GetHasErrors(number));
            Assert.Equal(string.Format(Strings.NumberExpressionInvalidFormat,"2*"),h.Main.StatusText);
            await Typed(window,number,"5");
            Assert.False(NumberBoxExpressions.IsMarked(number));Assert.False(DataValidationErrors.GetHasErrors(number));
            await Entered(5);
            Assert.Equal(5,editor.OriginZ);
            // Leaving the box turns the formula into its value (the box would otherwise put its old value back); one that is not a value
            // marks the box, and the box shows its value again.
            await Typed(window,number,"=10/4");window.SketchName.Focus();await Settle();
            Assert.Equal(2.5,editor.OriginZ);Assert.Equal("2.5",box.Text);
            await Typed(window,number,"3 parsecs");window.SketchName.Focus();await Settle();
            Assert.Equal(2.5,editor.OriginZ);Assert.True(NumberBoxExpressions.IsMarked(number));Assert.Equal("2.5",box.Text);
        }
    }

    /// <summary>
    /// A box of whole numbers (it reads no decimal point) takes a formula's value rounded, on Enter and when it is left, as WPF's boxes
    /// without decimals do; otherwise it could not read the value and would keep its old one.
    /// </summary>
    [AvaloniaFact]
    public async Task AWholeNumberBoxTakesAFormulasValueRounded()
    {
        var number=new NumericUpDown{ParsingNumberStyle=System.Globalization.NumberStyles.Integer,FormatString="0",Value=1};
        var other=new TextBox();
        var window=new Window{Width=300,Height=200,Content=new StackPanel{Children={number,other}}};
        window.Show();
        try
        {
            await Settle();
            var box=await Typed(window,number,"=2*3.4");await Press(window,Key.Enter);
            Assert.Equal(7m,number.Value);Assert.False(NumberBoxExpressions.IsMarked(number));
            await Typed(window,number,"=10/3");other.Focus();await Settle();
            Assert.Equal(3m,number.Value);Assert.Equal("3",box.Text);
        }
        finally{window.Close();}
    }

    /// <summary>
    /// Values typed on the canvas while drawing (2026-12-08, Cadoryx.Tests.Window ValuesTypedWhileDrawingPlaceTheNextPoint): a line's length
    /// and angle (Tab between them) with its length dimension, a circle's radius as a formula; Enter in the window places the point instead
    /// of previewing, Esc clears what is typed before it steps back, and what is not a value says why and draws nothing. The values are shown
    /// beside the pointer, with how to type them until something is typed.
    /// </summary>
    [AvaloniaFact]
    public async Task ValuesTypedWhileDrawingPlaceTheNextPoint()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var canvas=window.Canvas;
            editor.Snap=false;editor.Tool="Line";await Settle();
            int lines=editor.Sketch.Lines.Length;
            await Put(canvas,new(-20,-20));await MoveTo(canvas,new(-10,-20));
            Assert.Same(canvas,window.FocusManager?.GetFocusedElement());
            // Beside the pointer: the values as the pointer gives them, the one being typed in brackets, and how to type them.
            var shown=Texts(canvas);
            Assert.True(shown.Any(t=>t.Text.StartsWith($"[{Strings.SketchTypedLength} 10 mm|]",StringComparison.Ordinal)&&t.Color==Colors.Gold),string.Join(" / ",shown));
            Assert.Contains(shown,t=>t.Text==Strings.SketchTypedHint&&t.Color==Colors.Gray);

            window.KeyTextInput("25");await Press(window,Key.Tab);window.KeyTextInput("30");await Settle();
            Assert.Same(canvas,window.FocusManager?.GetFocusedElement());
            Assert.Contains(Texts(canvas),t=>t.Text==$"{Strings.SketchTypedLength} 25   [{Strings.SketchTypedAngle} 30|]"&&t.Color==Colors.Gold);
            Assert.DoesNotContain(Texts(canvas),t=>t.Text==Strings.SketchTypedHint);
            await Press(window,Key.Enter);await Idle(editor);
            Assert.Equal(lines+1,editor.Sketch.Lines.Length);Assert.False(editor.CanConfirm);
            var line=editor.Sketch.Lines[^1];
            Assert.Equal(-20+25*Math.Cos(Math.PI/6),At(editor,line.End).X,6);Assert.Equal(-20+25*Math.Sin(Math.PI/6),At(editor,line.End).Y,6);
            Assert.Equal(25,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Line==line.Id).Length,12);
            Assert.DoesNotContain(editor.Sketch.Constraints,c=>c is HorizontalConstraint hc&&hc.Line==line.Id||c is VerticalConstraint vc&&vc.Line==line.Id);
            // The chain goes on from the end, and Backspace takes a character back: "100" becomes "10".
            await MoveTo(canvas,new(50,10));
            window.KeyTextInput("100");await Press(window,Key.Back);await Press(window,Key.Enter);await Idle(editor);
            Assert.Equal(lines+2,editor.Sketch.Lines.Length);Assert.Equal(line.End,editor.Sketch.Lines[^1].Start);
            Assert.Equal(10,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Line==editor.Sketch.Lines[^1].Id).Length,12);
            // Esc clears what is typed and keeps the line being drawn; the next Esc ends it.
            window.KeyTextInput("3");await Press(window,Key.Escape);
            Assert.Equal("Line",editor.Tool);Assert.True(canvas.CancelGesture());

            // Not a length: the reason is shown and nothing is drawn.
            await Put(canvas,new(-60,-60));window.KeyTextInput("5deg");await Settle();
            Assert.Contains(Texts(canvas),t=>t.Text.Contains("5deg",StringComparison.Ordinal)&&t.Color==Colors.OrangeRed);
            await Press(window,Key.Enter);await Idle(editor);
            Assert.Equal(string.Format(Strings.NumberExpressionNotLengthFormat,"5deg"),editor.Status);Assert.Equal(lines+2,editor.Sketch.Lines.Length);
            canvas.CancelGesture();

            // A click with something typed places the point as typed, wherever the pointer is.
            editor.Tool="Circle";await Settle();
            await Put(canvas,new(100,100));await MoveTo(canvas,new(101,100));window.KeyTextInput("=2*4 mm");await Press(window,Key.Enter);await Idle(editor);
            var circle=editor.Sketch.Circles[^1];Assert.Equal(8,circle.Radius,9);Assert.Equal(100,At(editor,circle.Center).X,6);Assert.Equal(100,At(editor,circle.Center).Y,6);
            editor.Tool="Rectangle";await Settle();
            await Put(canvas,new(-100,0));window.KeyTextInput("30");await Press(window,Key.Tab);window.KeyTextInput("12");await Settle();
            await Put(canvas,new(-200,-50));
            Assert.Contains(editor.Sketch.Points,p=>Math.Abs(p.Position.X- -130)<1e-6&&Math.Abs(p.Position.Y- -12)<1e-6);
        }
    }

    /// <summary>
    /// The canvas draws a circle through three clicks and an ellipse from its centre and axes, and moves (here copies) the selection by a
    /// base point and a target (2026-12-08, Cadoryx.Tests.Window CanvasClicksDrawThreePointCirclesAndEllipsesAndCopyTheSelection), each shown
    /// before its last click. Move with nothing selected says what to do instead of collecting clicks; "Keep the original" is shown only
    /// for move, turn and scale; a turn takes its angle typed.
    /// </summary>
    [AvaloniaFact]
    public async Task CanvasClicksDrawThreePointCirclesAndEllipsesAndCopyTheSelection()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var canvas=window.Canvas;
            await DrawRectangleAt(window,new(0,0),new(50,40));Assert.Equal(4,editor.Sketch.Lines.Length);
            editor.Snap=false;Assert.False(window.KeepOriginalInput.IsEffectivelyVisible);
            // What is shown before the last click: thin white dashes (the drawing group keeps the platform's geometry, so by its bounds).
            static bool Preview(GeometryDrawing d)=>d.Pen is {Thickness:1,DashStyle:not null,Brush:ISolidColorBrush {Color:var c}}&&c==Colors.White;

            editor.Tool="ThreePointCircle";await Settle();
            await Put(canvas,new(-30,0));await Put(canvas,new(-10,0));await MoveTo(canvas,new(-20,10));
            var circleBox=new Rect(canvas.ToScreen(new(-30,10)),canvas.ToScreen(new(-10,-10)));
            Assert.Contains(Drawn(canvas),d=>Preview(d)&&d.Geometry is {Bounds:var b}&&Math.Abs(b.Left-circleBox.Left)<1&&Math.Abs(b.Top-circleBox.Top)<1
                &&Math.Abs(b.Width-circleBox.Width)<1&&Math.Abs(b.Height-circleBox.Height)<1);
            await Put(canvas,new(-20,10));
            Assert.Equal(10,Assert.Single(editor.Sketch.Circles).Radius,6);
            editor.Tool="Ellipse";await Settle();
            await Put(canvas,new(80,0));await Put(canvas,new(95,0));await Put(canvas,new(85,6));
            var ellipse=Assert.Single(editor.Sketch.Ellipses).Geometry;Assert.Equal(15,ellipse.Cosine.X,6);Assert.Equal(6,ellipse.Sine.Y,6);

            editor.Tool="MoveEntities";editor.Select(null);await Settle();
            Assert.True(window.KeepOriginalInput.IsEffectivelyVisible);
            await Put(canvas,new(0,0));
            Assert.Equal(CadMessageText.Of(CadMessage.Failure("Commands.SelectSketchGeometryToTransform","")),editor.Status);
            Assert.False(canvas.CancelGesture(),"The click without a selection was kept.");
            foreach(var line in editor.Sketch.Lines)editor.Select(line.Id,true);
            window.KeepOriginalInput.IsChecked=true;await Settle();Assert.True(editor.KeepOriginal);
            await Put(canvas,new(0,0));await MoveTo(canvas,new(0,100));
            // The four sides where they will go, before the second click: white dashed lines between y=100 and y=140 (the line from the
            // base point to the pointer starts at y=0 and the grid is not white).
            double bottom=canvas.ToScreen(new(0,100)).Y,top=canvas.ToScreen(new(0,140)).Y;
            bool AtSide(double y)=>Math.Abs(y-bottom)<0.5||Math.Abs(y-top)<0.5;
            Assert.Equal(4,Drawn(canvas).Count(d=>Preview(d)&&d.Geometry is {Bounds:var b}&&AtSide(b.Top)&&AtSide(b.Bottom)));
            await Put(canvas,new(0,100));
            Assert.Equal(8,editor.Sketch.Lines.Length);
            Assert.Contains(editor.Sketch.Points,p=>Near(p.Position,50,140));Assert.Contains(editor.Sketch.Points,p=>Near(p.Position,50,40));

            // A turn of the copy about the origin by a typed 90°: its corner (50,140) goes to (-140,50), and with Keep the original off
            // nothing is added.
            editor.Tool="RotateEntities";window.KeepOriginalInput.IsChecked=false;editor.Select(null);await Settle();
            foreach(var line in editor.Sketch.Lines.Where(l=>At(editor,l.Start).Y>99&&At(editor,l.End).Y>99))editor.Select(line.Id,true);
            Assert.Equal(4,editor.SelectedEntities.Count);
            await Put(canvas,new(0,0));await Put(canvas,new(50,0));window.KeyTextInput("90");await Press(window,Key.Enter);await Idle(editor);
            Assert.Equal(8,editor.Sketch.Lines.Length);
            Assert.Contains(editor.Sketch.Points,p=>Near(p.Position,-140,50));Assert.DoesNotContain(editor.Sketch.Points,p=>Near(p.Position,50,140));
            Assert.Contains(editor.Sketch.Points,p=>Near(p.Position,50,40));
        }
    }
    /// <summary>
    /// Relations offered for the selection (P4, 2026-12-09), as in WPF: one line selected shows a button for each relation that fits it;
    /// Length adds the dimension with the length the line has and opens its value beside it on the canvas, where a formula and Enter set
    /// it; Esc takes a typed value back; a double click on the value opens it again and a single click selects it.
    /// </summary>
    [AvaloniaFact]
    public async Task TheRelationsOfTheSelectionAreButtonsAndADimensionIsTypedBesideIt()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var canvas=window.Canvas;
            await DrawRectangleAt(window,new(0,0),new(50,40));
            editor.Tool="Select";editor.Select(null);canvas.Fit();await Settle();
            Button? Find(string key)=>window.GetVisualDescendants().OfType<Button>().SingleOrDefault(b=>Avalonia.Automation.AutomationProperties.GetAutomationId(b)=="Relation"+key);
            Assert.Null(Find("Length"));
            var line=editor.Sketch.Lines.Single(l=>Math.Abs(At(editor,l.Start).Y)<1e-9&&Math.Abs(At(editor,l.End).Y)<1e-9);
            // The rectangle's width dimension taken away: a length on a side the rectangle already fixes comes in as a reference (2026-12-09).
            editor.Mutate(d=>d.Change(s=>s with{Constraints=[..s.Constraints.Where(c=>c is not OffsetXConstraint)]}));
            editor.Select(line.Id);await Settle();
            Assert.NotNull(Find("Horizontal"));Assert.NotNull(Find("Vertical"));
            int before=editor.Sketch.Constraints.Length;
            await Click(Assert.IsType<Button>(Find("Length")),new(4,4));
            Assert.Equal(before+1,editor.Sketch.Constraints.Length);
            var length=Assert.IsType<LengthConstraint>(editor.Sketch.Constraints[^1]);Assert.Equal(50,length.Length,9);
            var inline=window.InlineDimensionInput;
            await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"The value box did not open beside the dimension.");
            // Esc takes the typed value back and closes the box.
            await Typed(window,inline,"70");await Press(window,Key.Escape);
            Assert.False(inline.IsVisible);Assert.Equal(50,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==length.Id).Length,9);
            Assert.Same(window,EditorWindows.Current);
            // A double click on the value opens it again; a formula and Enter set it.
            editor.SelectedConstraint=null;Drawn(canvas);
            var label=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
            await DoubleClick(canvas,label);
            await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"A double click did not open the value.");
            await Typed(window,inline,"=50+10");await Press(window,Key.Enter);await Idle(editor);
            Assert.False(inline.IsVisible);
            Assert.Equal(60,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==length.Id).Length,9);
            // A single click selects it, and a click away from any value is not taken.
            editor.SelectedConstraint=null;await Settle();Drawn(canvas);
            var moved=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
            Assert.True(canvas.PressLabel(moved,1));Assert.Equal(length.Id,editor.SelectedConstraint?.Id);Assert.False(inline.IsVisible);
            Assert.False(canvas.PressLabel(new Point(2,2),1));
        }
    }
    /// <summary>
    /// Reference dimensions (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09, as Cadoryx.Tests.Window
    /// AReferenceDimensionShowsItsValueAndIsNotTyped): a length on a side the rectangle already fixes comes in as a reference and opens
    /// no value box; a double click on it says why; Driving / reference makes it drive and back again without moving anything.
    /// </summary>
    [AvaloniaFact]
    public async Task AReferenceDimensionShowsItsValueAndIsNotTyped()
    {
        var (h,window)=await NewSketchAsync();
        await using(h)
        {
            var editor=window.Editor;var canvas=window.Canvas;
            await DrawRectangleAt(window,new(0,0),new(50,40));
            editor.Tool="Select";editor.Select(null);canvas.Fit();await Settle();
            var line=editor.Sketch.Lines.Single(l=>Math.Abs(At(editor,l.Start).Y)<1e-9&&Math.Abs(At(editor,l.End).Y)<1e-9);
            Assert.True(editor.AddDimension([line.Id]));await editor.ReferenceCheck;await Settle();
            var length=editor.Sketch.Constraints.OfType<LengthConstraint>().Single();
            Assert.True(length.IsReference);Assert.False(length.IsEnabled);Assert.Equal(50,length.Length,9);
            Assert.Equal(Strings.SketchDimensionMadeReference,editor.Status);
            var inline=window.InlineDimensionInput;Assert.False(inline.IsVisible);
            editor.SelectedConstraint=null;Drawn(canvas);
            var label=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
            await DoubleClick(canvas,label);await Settle();
            Assert.False(inline.IsVisible);Assert.Equal(Strings.SketchReferenceNotEditable,editor.Status);
            editor.SelectDimension(length.Id);await Settle();
            var toggle=window.ToggleReferenceButton;Assert.True(toggle.IsEffectivelyEnabled);
            var points=editor.Sketch.Points;
            // The button is in the side panel, which scrolls: brought into view before it is clicked.
            toggle.BringIntoView();await Settle();
            await Click(toggle,new Point(toggle.Bounds.Width/2,toggle.Bounds.Height/2));
            var driving=editor.Sketch.Constraints.OfType<LengthConstraint>().Single();
            Assert.True(driving.IsEnabled,editor.Status);Assert.False(driving.IsReference);Assert.Equal(50,driving.Length,9);Assert.Equal(Strings.SketchMadeDriving,editor.Status);
            await Click(toggle,new Point(toggle.Bounds.Width/2,toggle.Bounds.Height/2));
            Assert.True(editor.Sketch.Constraints.OfType<LengthConstraint>().Single().IsReference);Assert.Equal(Strings.SketchMadeReference,editor.Status);
            Assert.True(points.SequenceEqual(editor.Sketch.Points));
        }
    }
    /// <summary>
    /// P12 (2026-12-09, as Cadoryx.Tests.Window AParameterTypedAsTheValueOfADimensionStaysLinked): a parameter's name typed as the value of a
    /// dimension, beside it on the canvas, puts the parameter's value in, shows both value boxes of the dimension in italics (the one in the
    /// panel with the formula as its tip), and keeps the dimension linked to the parameter when the sketch is confirmed.
    /// </summary>
    [AvaloniaFact]
    public async Task AParameterTypedAsTheValueOfADimensionStaysLinked()
    {
        var (h,window)=await NewSketchAsync(prepare:h=>h.Document.Session.ExecuteAsync(new Cadoryx.Commands.SetParametersCommand(
            new([new(Guid.NewGuid(),"Width",ParameterDimension.Length,"60mm")],[]))));
        await using(h)
        {
            var editor=window.Editor;var document=h.Document;
            var before=NumberExpression.Parameters;
            NumberExpression.Parameters=name=>NumberExpression.Lookup(document.Session.Snapshot,name);
            try
            {
                await DrawRectangleAt(window,new(0,0),new(50,40));
                editor.Tool="Select";await Idle(editor);
                var inline=window.InlineDimensionInput;var panel=window.DimensionInput;
                Assert.Same(editor.DimensionLink,NumberBoxExpressions.GetLink(inline));Assert.Same(editor.DimensionLink,NumberBoxExpressions.GetLink(panel));
                var width=editor.Sketch.Constraints.OfType<OffsetXConstraint>().Single().Id;
                editor.SelectDimension(width);editor.EditDimension(width);
                await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"The value box did not open beside the dimension.");
                await Typed(window,inline,"Width");await Press(window,Key.Enter);await Idle(editor);
                Assert.False(inline.IsVisible);
                Assert.Equal(60,editor.Sketch.Constraints.OfType<OffsetXConstraint>().Single().Offset,9);
                Assert.Equal("= Width",ToolTip.GetTip(panel));Assert.Equal(FontStyle.Italic,panel.FontStyle);Assert.Equal(FontStyle.Italic,inline.FontStyle);
                await editor.PreviewCommand.ExecuteAsync(null);await editor.ConfirmCommand.ExecuteAsync(null);
                var book=document.Session.Snapshot.Parameters;var binding=Assert.Single(book.Bindings);
                Assert.Equal((ParameterTarget.Sketch(editor.Sketch.Id,width),"Width"),(binding.Target,book.Parameters.Single(p=>p.Id==binding.Parameter).Name));
            }
            finally{NumberExpression.Parameters=before;}
        }
    }

    private static async Task DoubleClick(Control control,Point at)
    {
        var top=TopLevel.GetTopLevel(control)??throw new InvalidOperationException("The control is not in a window.");
        var point=control.TranslatePoint(at,top)??throw new InvalidOperationException("The point is not in the window.");
        var window=Assert.IsAssignableFrom<Window>(top);
        window.MouseMove(point,RawInputModifiers.None);
        for(int i=0;i<2;i++){window.MouseDown(point,MouseButton.Left,RawInputModifiers.None);window.MouseUp(point,MouseButton.Left,RawInputModifiers.None);}
        await Settle();
    }
}
