using System.ComponentModel;
using System.Windows;
using Cadoryx.Db.History;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.wpf.Views;

/// <summary>The editor's own 3D view of the base plate: a side edge picked there is the outline edge of a flange.</summary>
public partial class SheetMetalEditorWindow
{
    public OcctViewportHost Host {get;private set;}=null!;
    private bool fitted;
    private void AttachViewport()
    {
        Host=new(Editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnViewportReady;Host.Error+=OnViewportError;Editor.SceneChanged+=OnPickScene;Editor.PicksChanged+=OnPicks;
        // After the editor's own closing handler: only when the window really closes.
        Closing+=OnViewportClosing;
    }
    private void OnViewportReady(object? sender,EventArgs e){Host.Viewport!.LocalTopologySelected+=OnTopologyPicked;RefreshScene();}
    private async void OnTopologyPicked(object? sender,LocalTopologyPick pick)
    {
        try{if(pick.Exact is {} exact)await Editor.PickAsync(exact);else Editor.RejectPick(Strings.AmbiguousSelection);}
        catch(Exception error){Editor.RejectPick(Cadoryx.ViewModels.CadMessageText.Of(error));}
    }
    private void OnViewportError(object? sender,Exception e)=>Editor.RejectPick(Cadoryx.ViewModels.CadMessageText.Of(e));
    private void OnPickScene(object? sender,EventArgs e)=>RefreshScene();
    private void OnPicks(object? sender,EventArgs e)=>RefreshPicks();
    private void RefreshScene()
    {
        if(Host.Viewport is not {} viewport)return;
        viewport.SetScene(Editor.Scene);RefreshPicks();
        if(!fitted&&Editor.Scene.Items.Length>0){viewport.FitAll();fitted=true;}
    }
    private void RefreshPicks()
    {
        if(Host.Viewport is not {} viewport)return;
        if(Editor.Scene.Items.Length>0){viewport.SetExactSelectionSource(Editor.PickSource.Document,Editor.PickSource.Feature);viewport.SetBoxSelection(null,TopologyKind.Edge);}
        else{viewport.ClearExactSelectionSource();viewport.SetBoxSelection(null,null);}
        viewport.HighlightExactSelections(Editor.PickedMembers);
    }
    private void OnFit(object sender,RoutedEventArgs e)=>Host.Viewport?.FitAll();
    private void OnViewportClosing(object? sender,CancelEventArgs e)
    {
        if(e.Cancel)return;
        Editor.SceneChanged-=OnPickScene;Editor.PicksChanged-=OnPicks;Host.Dispose();ViewportContainer.Child=null;
    }
}
