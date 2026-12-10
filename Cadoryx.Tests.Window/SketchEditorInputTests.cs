using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    private static async Task<(Window Window,CadDocumentViewModel Document)> SketchWindow(bool isNew,Func<CadDocumentViewModel,Task>? prepare=null)
    {
        var d=await Document((Block,"Block"));
        if(prepare is not null)await prepare(d);
        var part=d.Session.Snapshot.Features.Values.Single().PartId;var solver=new ManagedSketchConstraintSolver();
        var draft=new SketchDraft(CadSketch.Create(part,"Input",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(50,40));
        if(isNew)return(new SketchEditorWindow(new SketchEditorViewModel(d,Kernel,solver,draft.Value,true)),d);
        await d.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,solver));
        return(new SketchEditorWindow(new SketchEditorViewModel(d,Kernel,solver,d.Session.Snapshot.Sketches[draft.Value.Id],false)),d);
    }
    private static TextBox Typed(NumericUpDown number,string text)
    {
        var box=Assert.IsType<TextBox>(number.Template.FindName("PART_TextBox",number));
        // Typed as the keyboard would: the text goes through the input of the box, which the number box watches.
        Assert.True(box.Focus());box.SelectAll();TextCompositionManager.StartComposition(new TextComposition(InputManager.Current,box,text));return box;
    }

    /// <summary>
    /// Enter previews what was just typed. A number box hands each typed change to the view model at once, so the Enter the window takes
    /// before the box sees it does not preview the old value (the review of 2026-11-26 expected it to).
    /// </summary>
    [Fact]
    public Task EnterInTheSketchEditorPreviewsTheValueJustTyped()=>Show(()=>SketchWindow(true),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;await Until(()=>!editor.IsWorking,()=>editor.Status);
        Typed(Find<NumericUpDown>(window,"OriginZInput"),"12");
        PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Equal(12,editor.OriginZ);Assert.Equal(12,editor.Sketch.Plane.Translation.Z);
    });

    /// <summary>
    /// A number box takes a formula with units (2026-12-08): the number box keeps it while it is typed, Enter puts its value in its place
    /// before the window previews it, and one that cannot be read marks the box, changes nothing and keeps the editor from going on.
    /// </summary>
    [Fact]
    public Task ANumberBoxTakesAFormula()=>Show(()=>SketchWindow(true),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;await Until(()=>!editor.IsWorking,()=>editor.Status);
        var number=Find<NumericUpDown>(window,"OriginZInput");
        var box=Typed(number,"=2*3+1");Assert.Equal("=2*3+1",box.Text);
        PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Equal(7,editor.OriginZ);Assert.Equal(7,editor.Sketch.Plane.Translation.Z);Assert.Equal("7",box.Text);
        Typed(number,"1 in + 2 mm");Assert.Equal("1 in + 2 mm",box.Text);
        PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Equal(27.4,editor.OriginZ,9);
        Typed(number,"2*");PressKey(window,Key.Enter);await HiddenDesktop.Settle();
        Assert.Equal(27.4,editor.OriginZ,9);Assert.True(Validation.GetHasError(number));Assert.Equal("2*",box.SelectedText);
        Typed(number,"5");Assert.False(Validation.GetHasError(number));
        PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Equal(5,editor.OriginZ);
    });

    /// <summary>The multi-line boxes keep their Enter for a new line; the window does not take it for a preview.</summary>
    [Fact]
    public Task EnterInAMultiLineSketchBoxIsANewLine()=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        await HiddenDesktop.Settle();
        foreach(var name in new[]{"SplineKnotsInput","FreeformPolesInput","FreeformKnotsInput"})
        {
            var box=Find<TextBox>(window,name);Assert.True(box.AcceptsReturn,name);Assert.True(SketchEditorWindow.OwnsKeys(box),name);
        }
    });

    /// <summary>The plane list speaks the language of the window; its first entry still puts the sketch on the work plane of the document.</summary>
    [Fact]
    public Task TheWorkPlaneOfTheDocumentIsOfferedInTheWindowLanguage()=>Show(()=>SketchWindow(true),async (window,document)=>
    {
        var editor=((SketchEditorWindow)window).Editor;await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Equal(Strings.SketchPlaneDocument,editor.Planes[0]);Assert.DoesNotContain("Document",editor.Planes);
        editor.Plane="XZ";editor.Plane=editor.Planes[0];await editor.PreviewCommand.ExecuteAsync(null);
        Assert.Equal(document.WorkPlaneSettings.Rotation,editor.Sketch.Plane.Rotation);
    });

    /// <summary>Zooming with the wheel or panning with the middle button in the middle of a line keeps its first click.</summary>
    [Theory][InlineData(false)][InlineData(true)]
    public Task ZoomingOrPanningKeepsTheLineBeingDrawn(bool pan)=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        editor.Snap=false;editor.Tool="Line";int lines=editor.Sketch.Lines.Length;
        // Clicks away from the rectangle, so that nothing of it is snapped to.
        var first=canvas.ToScreen(new(-20,-15));var start=canvas.ToWorld(first);
        canvas.PointerPressed(first,MouseButton.Left,ModifierKeys.None);
        if(pan)
        {
            canvas.PointerPressed(new(10,10),MouseButton.Middle,ModifierKeys.None);
            canvas.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Middle){RoutedEvent=UIElement.MouseUpEvent});
        }
        else canvas.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,240){RoutedEvent=UIElement.MouseWheelEvent});
        await HiddenDesktop.Settle();
        var second=canvas.ToScreen(new(-45,-32));var end=canvas.ToWorld(second);
        canvas.PointerPressed(second,MouseButton.Left,ModifierKeys.None);await HiddenDesktop.Settle();
        Assert.Equal(lines+1,editor.Sketch.Lines.Length);
        var line=editor.Sketch.Lines[^1];Point2d At(SketchEntityId id)=>editor.Sketch.Points.Single(p=>p.Id==id).Position;
        Assert.Equal(start.X,At(line.Start).X,6);Assert.Equal(start.Y,At(line.Start).Y,6);
        Assert.Equal(end.X,At(line.End).X,6);Assert.Equal(end.Y,At(line.End).Y,6);
    });

    /// <summary>
    /// The canvas draws a circle through three clicks and an ellipse from its centre and axes, and moves (here copies) the selection by a
    /// base point and a target (2026-12-08). Move with nothing selected says what to do instead of collecting clicks.
    /// </summary>
    [Fact]
    public Task CanvasClicksDrawThreePointCirclesAndEllipsesAndCopyTheSelection()=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        await Until(()=>!editor.IsWorking,()=>editor.Status);editor.Snap=false;
        void Click(double x,double y)=>canvas.PointerPressed(canvas.ToScreen(new(x,y)),MouseButton.Left,ModifierKeys.None);
        editor.Tool="ThreePointCircle";Click(-30,0);Click(-10,0);Click(-20,10);
        Assert.Equal(10,Assert.Single(editor.Sketch.Circles).Radius,6);
        editor.Tool="Ellipse";Click(80,0);Click(95,0);Click(85,6);
        var ellipse=Assert.Single(editor.Sketch.Ellipses).Geometry;Assert.Equal(15,ellipse.Cosine.X,6);Assert.Equal(6,ellipse.Sine.Y,6);

        editor.Tool="MoveEntities";editor.Select(null);Click(0,0);
        Assert.Equal(CadMessageText.Of(CadMessage.Failure("Commands.SelectSketchGeometryToTransform","")),editor.Status);
        Assert.False(canvas.CancelGesture(),"The click without a selection was kept.");
        foreach(var line in editor.Sketch.Lines)editor.Select(line.Id,true);
        Assert.True(Find<CheckBox>(window,"KeepOriginalInput").IsVisible);
        editor.KeepOriginal=true;Click(0,0);Click(0,100);await HiddenDesktop.Settle();
        Assert.Equal(8,editor.Sketch.Lines.Length);
        Assert.Contains(editor.Sketch.Points,p=>Math.Abs(p.Position.X-50)<1e-6&&Math.Abs(p.Position.Y-140)<1e-6);
        Assert.Contains(editor.Sketch.Points,p=>Math.Abs(p.Position.X-50)<1e-6&&Math.Abs(p.Position.Y-40)<1e-6);
    });

    /// <summary>
    /// Values typed on the canvas while drawing (2026-12-08): a line's length and angle (Tab between them) with its length dimension, a
    /// circle's radius as a formula; Enter in the window places the point instead of previewing, Esc clears what is typed before it steps
    /// back, and what is not a value says why and draws nothing.
    /// </summary>
    [Fact]
    public Task ValuesTypedWhileDrawingPlaceTheNextPoint()=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        await Until(()=>!editor.IsWorking,()=>editor.Status);editor.Snap=false;
        void Click(double x,double y)=>canvas.PointerPressed(canvas.ToScreen(new(x,y)),MouseButton.Left,ModifierKeys.None);
        Point2d At(SketchEntityId id)=>editor.Sketch.Points.Single(p=>p.Id==id).Position;

        editor.Tool="Line";int lines=editor.Sketch.Lines.Length;Click(-20,-20);canvas.PointerMoved(canvas.ToScreen(new(-10,-20)));
        Assert.True(canvas.TypeText("25"));Assert.True(canvas.TypedKey(Key.Tab));Assert.True(canvas.TypeText("30"));
        Assert.True(canvas.TypedKey(Key.Enter));
        Assert.Equal(lines+1,editor.Sketch.Lines.Length);var line=editor.Sketch.Lines[^1];
        Assert.Equal(-20+25*Math.Cos(Math.PI/6),At(line.End).X,6);Assert.Equal(-20+25*Math.Sin(Math.PI/6),At(line.End).Y,6);
        Assert.Equal(25,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Line==line.Id).Length,12);
        Assert.DoesNotContain(editor.Sketch.Constraints,c=>c is HorizontalConstraint h&&h.Line==line.Id||c is VerticalConstraint v&&v.Line==line.Id);
        // The chain goes on from the end: Enter in the window places the next point as typed (it does not preview).
        Assert.Same(canvas,Keyboard.FocusedElement);canvas.PointerMoved(canvas.ToScreen(new(50,10)));
        canvas.TypeText("10");PressKey(window,Key.Enter);await HiddenDesktop.Settle();
        Assert.Equal(lines+2,editor.Sketch.Lines.Length);Assert.Equal(line.End,editor.Sketch.Lines[^1].Start);
        Assert.Equal(10,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Line==editor.Sketch.Lines[^1].Id).Length,12);
        // Esc clears what is typed and keeps the line being drawn; the next Esc ends it.
        canvas.TypeText("3");PressKey(window,Key.Escape);await HiddenDesktop.Settle();
        Assert.Equal("Line",editor.Tool);Assert.True(canvas.CancelGesture());

        // Not a length: the reason is shown and nothing is drawn.
        Click(-60,-60);canvas.TypeText("5deg");Assert.True(canvas.TypedKey(Key.Enter));
        Assert.Equal(string.Format(Strings.NumberExpressionNotLengthFormat,"5deg"),editor.Status);Assert.Equal(lines+2,editor.Sketch.Lines.Length);
        canvas.CancelGesture();

        editor.Tool="Circle";Click(100,100);canvas.PointerMoved(canvas.ToScreen(new(101,100)));canvas.TypeText("=2*4 mm");Assert.True(canvas.TypedKey(Key.Enter));
        var circle=editor.Sketch.Circles[^1];Assert.Equal(8,circle.Radius,9);Assert.Equal(100,At(circle.Center).X,6);Assert.Equal(100,At(circle.Center).Y,6);
    });
    /// <summary>
    /// Relations offered for the selection (P4, 2026-12-09): with one line selected the editor shows a button for each relation that fits
    /// it; Length adds the dimension with the length the line has and opens its value beside it on the canvas, where a formula and Enter
    /// set it; Esc in that box takes a typed value back; a double click on the value opens it again and a single click selects it.
    /// </summary>
    [Fact]
    public Task TheRelationsOfTheSelectionAreButtonsAndADimensionIsTypedBesideIt()=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        await Until(()=>!editor.IsWorking,()=>editor.Status);editor.Tool="Select";
        Point2d At(SketchEntityId id)=>editor.Sketch.Points.Single(p=>p.Id==id).Position;
        Button Relation(string key)=>Tree(window).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="Relation"+key);
        Assert.DoesNotContain(Tree(window).OfType<Button>(),b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)?.StartsWith("Relation",StringComparison.Ordinal)==true);
        var line=editor.Sketch.Lines.Single(l=>Math.Abs(At(l.Start).Y)<1e-9&&Math.Abs(At(l.End).Y)<1e-9);
        // The rectangle's width dimension taken away: a length on a side the rectangle already fixes comes in as a reference (2026-12-09).
        editor.Mutate(d=>d.Change(s=>s with{Constraints=[..s.Constraints.Where(c=>c is not OffsetXConstraint)]}));
        editor.Select(line.Id);await HiddenDesktop.Settle();
        Relation("Horizontal");Relation("Vertical");
        int before=editor.Sketch.Constraints.Length;
        await Press(Relation("Length"));
        Assert.Equal(before+1,editor.Sketch.Constraints.Length);
        var length=Assert.IsType<LengthConstraint>(editor.Sketch.Constraints[^1]);Assert.Equal(50,length.Length,9);
        var inline=Find<NumericUpDown>(window,"InlineDimensionInput");
        await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"The value box did not open beside the dimension.");
        // Esc takes the typed value back and closes the box.
        Typed(inline,"70");PressKey(window,Key.Escape);await HiddenDesktop.Settle();
        Assert.False(inline.IsVisible);Assert.Equal(50,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==length.Id).Length,9);
        // A double click on the value opens it again; a formula and Enter set it.
        var label=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
        editor.SelectedConstraint=null;Assert.True(canvas.PressLabel(label,2));
        await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"A double click did not open the value.");
        Typed(inline,"=50+10");PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.False(inline.IsVisible);
        Assert.Equal(60,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==length.Id).Length,9);
        // A single click selects it, and a click away from any value is not taken.
        editor.SelectedConstraint=null;await HiddenDesktop.Settle();
        var moved=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
        Assert.True(canvas.PressLabel(moved,1));Assert.Equal(length.Id,editor.SelectedConstraint?.Id);Assert.False(inline.IsVisible);
        Assert.False(canvas.PressLabel(new Point(2,2),1));
    });
    /// <summary>
    /// Reference dimensions (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): a length on a side the rectangle already fixes
    /// comes in as a reference, with the length the side has, and opens no value box; a double click on it says why. Driving / reference
    /// makes it drive and back again without moving anything.
    /// </summary>
    [Fact]
    public Task AReferenceDimensionShowsItsValueAndIsNotTyped()=>Show(()=>SketchWindow(false),async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        await Until(()=>!editor.IsWorking,()=>editor.Status);editor.Tool="Select";
        Point2d At(SketchEntityId id)=>editor.Sketch.Points.Single(p=>p.Id==id).Position;
        var line=editor.Sketch.Lines.Single(l=>Math.Abs(At(l.Start).Y)<1e-9&&Math.Abs(At(l.End).Y)<1e-9);
        Assert.True(editor.AddDimension([line.Id]));await editor.ReferenceCheck;await HiddenDesktop.Settle();
        var length=editor.Sketch.Constraints.OfType<LengthConstraint>().Single();
        Assert.True(length.IsReference);Assert.False(length.IsEnabled);Assert.Equal(50,length.Length,9);
        Assert.Equal(Strings.SketchDimensionMadeReference,editor.Status);
        var inline=Find<NumericUpDown>(window,"InlineDimensionInput");Assert.False(inline.IsVisible);
        var label=Assert.IsType<Point>(canvas.DimensionLabelPoint(length.Id))+new Vector(4,6);
        editor.SelectedConstraint=null;Assert.True(canvas.PressLabel(label,2));await HiddenDesktop.Settle();
        Assert.False(inline.IsVisible);Assert.Equal(Strings.SketchReferenceNotEditable,editor.Status);
        editor.SelectDimension(length.Id);await HiddenDesktop.Settle();
        var toggle=Tree(window).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ToggleReferenceButton");
        Assert.True(toggle.IsEnabled);
        var points=editor.Sketch.Points;
        await Press(toggle);
        var driving=editor.Sketch.Constraints.OfType<LengthConstraint>().Single();
        Assert.True(driving.IsEnabled);Assert.False(driving.IsReference);Assert.Equal(50,driving.Length,9);Assert.Equal(Strings.SketchMadeDriving,editor.Status);
        await Press(toggle);
        Assert.True(editor.Sketch.Constraints.OfType<LengthConstraint>().Single().IsReference);Assert.Equal(Strings.SketchMadeReference,editor.Status);
        Assert.True(points.SequenceEqual(editor.Sketch.Points));
    });
    /// <summary>
    /// P12 (2026-12-09): a parameter's name typed as the value of a dimension, beside it on the canvas, puts the parameter's value in, shows
    /// both value boxes of the dimension in italics (the one in the panel with the formula as its tip), and keeps the dimension linked to
    /// the parameter when the sketch is confirmed.
    /// </summary>
    [Fact]
    public Task AParameterTypedAsTheValueOfADimensionStaysLinked()=>Show(()=>SketchWindow(false,
        d=>d.Session.ExecuteAsync(new SetParametersCommand(new([new(Guid.NewGuid(),"Width",ParameterDimension.Length,"60mm")],[])))),async (window,document)=>
    {
        var editor=((SketchEditorWindow)window).Editor;
        await Until(()=>!editor.IsWorking,()=>editor.Status);
        var before=NumberExpression.Parameters;
        NumberExpression.Parameters=name=>NumberExpression.Lookup(document.Session.Snapshot,name);
        try
        {
            var inline=Find<NumericUpDown>(window,"InlineDimensionInput");var panel=Find<NumericUpDown>(window,"DimensionInput");
            Assert.Same(editor.DimensionLink,NumberBoxExpressions.GetLink(inline));Assert.Same(editor.DimensionLink,NumberBoxExpressions.GetLink(panel));
            var width=editor.Sketch.Constraints.OfType<OffsetXConstraint>().Single().Id;
            editor.SelectDimension(width);editor.EditDimension(width);
            await Until(()=>inline.IsVisible&&inline.IsKeyboardFocusWithin,()=>"The value box did not open beside the dimension.");
            Typed(inline,"Width");PressKey(window,Key.Enter);await Until(()=>!editor.IsWorking,()=>editor.Status);
            Assert.False(inline.IsVisible);
            Assert.Equal(60,editor.Sketch.Constraints.OfType<OffsetXConstraint>().Single().Offset,9);
            Assert.Equal("= Width",panel.ToolTip);Assert.Equal(FontStyles.Italic,panel.FontStyle);Assert.Equal(FontStyles.Italic,inline.FontStyle);
            await editor.PreviewCommand.ExecuteAsync(null);await editor.ConfirmCommand.ExecuteAsync(null);
            var book=document.Session.Snapshot.Parameters;var binding=Assert.Single(book.Bindings);
            Assert.Equal((ParameterTarget.Sketch(editor.Sketch.Id,width),"Width"),(binding.Target,book.Parameters.Single(p=>p.Id==binding.Parameter).Name));
        }
        finally{NumberExpression.Parameters=before;}
    });

    /// <summary>
    /// The sketch editor's panel shows "Delete selected" whole in a window 900 px wide, as it opens beside the main window, in the three languages
    /// (2026-12-11: the relation buttons and Driving / reference of 12-09 had pushed it under the panel's edge; the published Avalonia
    /// application's pictures check the same in PublishedLook).
    /// </summary>
    [ViewportFact]
    public Task TheSketchPanelShowsDeleteSelectedInTheThreeLanguages()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (_,main,_)=>
    {
        var problems=new List<string>();
        foreach(var lcid in new[]{"2052","1033","1041"})
        {
            main.ChangeCultureCommand.Execute(lcid);await HiddenDesktop.Settle(100);
            var running=main.NewSketchCommand.ExecuteAsync(null);SketchEditorWindow? editor=null;
            await Until(()=>(editor=EditorWindows.Current as SketchEditorWindow) is {IsLoaded:true,ActualWidth:>0},()=>"The sketch editor did not open.");
            editor!.Width=900;editor.Height=790;await HiddenDesktop.Settle(100);
            DependencyObject parent=editor.DeleteConstraintButton;while(parent is not ScrollViewer)parent=VisualTreeHelper.GetParent(parent);
            var panel=(ScrollViewer)parent;var delete=Bounds(editor.DeleteConstraintButton,panel);
            if(delete.Top<0||delete.Bottom>panel.ViewportHeight+0.5)problems.Add($"{lcid}: Delete selected at {delete.Top:0}..{delete.Bottom:0} of {panel.ViewportHeight:0} px");
            editor.Close();await Until(()=>EditorWindows.Current is null,()=>"The sketch editor did not close.");await running;
        }
        main.ChangeCultureCommand.Execute("2052");await HiddenDesktop.Settle(50);
        Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
    });
}
