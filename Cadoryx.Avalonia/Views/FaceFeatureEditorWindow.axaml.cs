using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.Db.History;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The face features (Cadoryx.wpf/Views/FaceFeatureEditorWindow.xaml.cs): the source body alone in the editor's own 3D view, where the
/// faces are picked. The native view is let go of by taking it out of the window, which destroys it.
/// </summary>
public partial class FaceFeatureEditorWindow : Window
{
    public FaceFeatureEditorViewModel Editor {get;}=null!;
    public OcctViewportHost Host {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public FaceFeatureEditorWindow(){InitializeComponent();}
    public FaceFeatureEditorWindow(FaceFeatureEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Host=new(editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnReady;Host.Error+=OnError;Editor.SceneChanged+=OnScene;Editor.CloseRequested+=OnClose;Closing+=OnClosing;
        AttachControlPoints();
    }
    private void OnReady(object? sender,EventArgs e)
    {Host.Viewport!.LocalTopologySelected+=OnPick;Refresh();Host.Viewport.FitAll();}
    private async void OnPick(object? sender,Cadoryx.Rendering.Occt.LocalTopologyPick pick)
    {if(Editor.IsOffset)return;if(pick.Exact is {} face)await Editor.PickExactAsync(face);else Editor.RejectPick(Strings.AmbiguousSelection);}
    private void OnError(object? sender,Exception e)=>Editor.RejectPick(CadMessageText.Of(e));
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private object? fittedSource;
    private void Refresh()
    {
        if(Host.Viewport is not {} viewport||Editor.Scene is not {} scene)return;
        viewport.SetScene(scene);
        // A newly chosen source is shown whole: it used to keep the camera of the empty view, off to one side and small.
        if(!Equals(fittedSource,Editor.SelectedSource)){fittedSource=Editor.SelectedSource;viewport.FitAll();}
        if(!Editor.IsOffset&&Editor.SelectedSource is {} source)viewport.SetExactSelectionSource(Editor.Snapshot.Id,source.Feature);
        else viewport.ClearExactSelectionSource();
        viewport.SetBoxSelection(null,Editor.IsOffset?null:TopologyKind.Face);
        viewport.HighlightExactSelections(Editor.Faces.Where(f=>f.Asset==Editor.Snapshot.Features[Editor.SelectedSource!.Feature].Result.AssetId));
    }
    private void OnFit(object? sender,RoutedEventArgs e)=>Host.Viewport?.FitAll();
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;
        Editor.SceneChanged-=OnScene;Editor.CloseRequested-=OnClose;ViewportContainer.Child=null;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;Dispatcher.UIThread.Post(Close,DispatcherPriority.Background);}
    }
}

/// <summary>Opens the face features beside the 3D view.</summary>
public sealed class FaceFeatureEditorHost : IFaceFeatureEditorHost
{
    public Task ShowAsync(FaceFeatureEditorViewModel editor)=>EditorWindows.ShowAsync(new FaceFeatureEditorWindow(editor));
}
