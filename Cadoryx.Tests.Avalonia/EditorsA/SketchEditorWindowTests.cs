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
    private static async Task<(EditorHarness Harness,SketchEditorWindow Window)> NewSketchAsync(bool inBlockPart=false)
    {
        var h=await StartAsync((Block,"Block"));
        try
        {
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
            Assert.Equal((decimal)editor.GridStep,window.GridStepInput.Value);Assert.Equal(editor.ConstraintKinds.Count,window.ConstraintKindPicker.ItemCount);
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
}
