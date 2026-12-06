using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.Db.History;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The choice of a model edge to project into the sketch (Cadoryx.wpf/Views/SketchNativeProjectionWindow.xaml.cs), a modal dialog of the
/// sketch editor. Its 3D view is a native OCCT view of its own; the view goes with the window.
/// </summary>
public partial class SketchNativeProjectionWindow : Window
{
    private readonly EditorClosing closing;
    public SketchNativeProjectionPickerViewModel Editor {get;}
    public OcctViewportHost Host {get;}
    /// <summary>For the XAML previewer only.</summary>
    public SketchNativeProjectionWindow(){InitializeComponent();Editor=null!;Host=null!;closing=null!;}
    public SketchNativeProjectionWindow(SketchNativeProjectionPickerViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Host=new(editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnReady;Host.Error+=OnError;Editor.SceneChanged+=OnScene;Editor.CloseRequested+=OnClose;
        // The native view is destroyed when it leaves the window (WPF: Host.Dispose()).
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>
        {
            Editor.SceneChanged-=OnScene;Editor.CloseRequested-=OnClose;
            if(Host.Viewport is {} viewport)viewport.LocalTopologySelected-=OnPick;
            ViewportContainer.Child=null;
        });
    }
    /// <summary>At most as high as the work area of <paramref name="owner"/>'s screen leaves (WPF: the work area less 32).</summary>
    internal void FitHeight(Window owner)
    {
        if((owner.Screens.ScreenFromWindow(owner)??owner.Screens.Primary) is not {} screen)return;
        Height=Math.Min(Height,screen.WorkingArea.Height/screen.Scaling-32);MinHeight=Math.Min(MinHeight,Height);
    }
    private void OnReady(object? sender,EventArgs e)
    {
        if(Host.Viewport is not {} viewport)return;
        viewport.LocalTopologySelected+=OnPick;Refresh();viewport.FitAll();
    }
    private async void OnPick(object? sender,Cadoryx.Rendering.Occt.LocalTopologyPick pick)
    {if(pick.Exact is {} edge)await Editor.PickExactAsync(edge);else Editor.RejectPick(Strings.AmbiguousSelection);}
    private void OnError(object? sender,Exception error)=>Editor.RejectPick(CadMessageText.Of(error));
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private void Refresh()
    {
        if(Host.Viewport is not {} viewport)return;viewport.SetScene(Editor.Scene);
        if(Editor.SelectedSource is {} source)viewport.SetExactSelectionSource(Editor.Snapshot.Id,source.Feature);else viewport.ClearExactSelectionSource();
        viewport.SetBoxSelection(null,TopologyKind.Edge);viewport.HighlightExactSelections(Editor.SelectedEdge is {} selected?[selected]:[]);
    }
    private void OnFit(object? sender,RoutedEventArgs e)=>Host.Viewport?.FitAll();
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Shows the edge choice as a modal dialog of the sketch editor (WPF: ShowDialog with the editor as owner).</summary>
public sealed class SketchNativeProjectionHost(Window owner) : ISketchNativeProjectionHost
{
    public Task ShowAsync(SketchNativeProjectionPickerViewModel picker)
    {
        var window=new SketchNativeProjectionWindow(picker);window.FitHeight(owner);
        return window.ShowDialog(owner);
    }
}
