using System.Windows;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    private static void PressKey(Window window,Key key)
    {
        var source=PresentationSource.FromVisual(window)!;
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
    }

    /// <summary>
    /// Esc in the sketch editor steps back: the drawing tool, then the selection. Before 2026-11-26 the next Esc
    /// closed the editor and the whole draft was lost; now only the Cancel button discards it.
    /// </summary>
    [Fact]
    public Task EscStepsBackInTheSketchEditorButNeverDiscardsTheDraft()=>Show(async ()=>
    {
        var d=await Document((Block,"Block"));
        var part=d.Session.Snapshot.Features.Values.Single().PartId;var solver=new ManagedSketchConstraintSolver();
        var draft=new SketchDraft(CadSketch.Create(part,"Esc",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(50,40));
        await d.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,solver));
        var editor=new SketchEditorViewModel(d,Kernel,solver,d.Session.Snapshot.Sketches[draft.Value.Id],false);
        return(new SketchEditorWindow(editor),d);
    },async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;
        editor.Tool="Line";
        PressKey(window,Key.Escape);await HiddenDesktop.Settle(50);
        Assert.Equal("Select",editor.Tool);Assert.True(window.IsLoaded);
        editor.SelectedEntities.Add(editor.Entities[0].Id);
        PressKey(window,Key.Escape);await HiddenDesktop.Settle(50);
        Assert.Empty(editor.SelectedEntities);Assert.True(window.IsLoaded);
        PressKey(window,Key.Escape);await HiddenDesktop.Settle(100);
        Assert.True(window.IsLoaded,"Esc closed the sketch editor and discarded the draft.");
    });
}
