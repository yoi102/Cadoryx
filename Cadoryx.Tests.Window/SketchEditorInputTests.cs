using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private static async Task<(Window Window,CadDocumentViewModel Document)> SketchWindow(bool isNew)
    {
        var d=await Document((Block,"Block"));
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
}
