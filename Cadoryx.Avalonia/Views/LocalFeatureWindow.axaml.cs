using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The local features of a box body (Cadoryx.wpf/Views/LocalFeatureWindow.xaml.cs): the body alone in the editor's own 3D view, where the
/// edges, or a chamfer's face, are picked. The native view is let go of by taking it out of the window, which destroys it.
/// </summary>
public partial class LocalFeatureWindow : Window
{
    public LocalFeatureViewModel Editor {get;}=null!;
    public OcctViewportHost Host {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public LocalFeatureWindow(){InitializeComponent();}
    public LocalFeatureWindow(LocalFeatureViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Host=new(editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnReady;Host.Error+=OnError;Editor.SceneChanged+=OnScene;Editor.CloseRequested+=OnClose;Closing+=OnClosing;
    }
    private void OnReady(object? sender,EventArgs e)
    {
        Host.Viewport!.BoxSubshapeSelected+=OnPick;
        Host.Viewport.LocalTopologySelected+=OnLocalPick;
        Refresh();Host.Viewport.FitAll();
    }
    private void OnPick(object? sender,(Cadoryx.Db.History.BoxBoundary First,Cadoryx.Db.History.BoxBoundary? Second)? value)
    {if(Editor.HasCandidate)return;if(value is {} selected)Editor.Pick(selected.First,selected.Second);else Editor.RejectPick(Strings.AmbiguousSelection);}
    private void OnLocalPick(object? sender,Cadoryx.Rendering.Occt.LocalTopologyPick value)
    {
        if(Editor.HasCandidate)return;
        if(Editor.SelectionKind==Cadoryx.Db.History.TopologyKind.Face&&Editor.IsChamfer)
        {
            if(value.Exact is {} face)Editor.PickExact(face);else Editor.RejectPick(Strings.AmbiguousSelection);
        }
        else if(Editor.IsReselecting&&value.Exact is {} reselected)Editor.PickExact(reselected);
        else if(value.Box is {} semantic)Editor.Pick(semantic.First,semantic.Second);
        else if(value.Exact is {} exact)Editor.PickExact(exact);
        else Editor.RejectPick(Strings.AmbiguousSelection);
    }
    private void OnError(object? sender,Exception e)=>Editor.RejectPick(CadMessageText.Of(e));
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private void Refresh()
    {
        if(Host.Viewport is not {} viewport||Editor.Scene is not {} scene)return;
        viewport.SetScene(scene);
        if(Editor.ReselectSourceFeatureId is {} source)viewport.SetExactSelectionSource(Editor.Snapshot.Id,source);
        else if(Editor.IsChainedSource&&Editor.SelectedBox is {} selected)viewport.SetExactSelectionSource(Editor.Snapshot.Id,selected.FeatureId);
        else viewport.ClearExactSelectionSource();
        viewport.SetBoxSelection(Editor.HasCandidate?null:Editor.Box,Editor.HasCandidate?null:Editor.SelectionKind);
        viewport.HighlightBoxSelections(Editor.HasCandidate?[]:Editor.HighlightEdges());
        if(!Editor.HasCandidate)viewport.HighlightExactSelections(new[]{Editor.ExactEdge,Editor.SupportFace}.OfType<Cadoryx.Db.History.ExactTopologySelection>());
    }
    private void OnFit(object? sender,RoutedEventArgs e)=>Host.Viewport?.FitAll();
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;
        Editor.SceneChanged-=OnScene;Editor.CloseRequested-=OnClose;
        ViewportContainer.Child=null;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;Dispatcher.UIThread.Post(Close,DispatcherPriority.Background);}
    }
}

/// <summary>Opens the local features beside the 3D view.</summary>
public sealed class LocalFeatureHost : ILocalFeatureHost
{
    public Task ShowAsync(LocalFeatureViewModel editor)=>EditorWindows.ShowAsync(new LocalFeatureWindow(editor));
}
