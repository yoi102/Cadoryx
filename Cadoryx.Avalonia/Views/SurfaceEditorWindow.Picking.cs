using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Rendering.Occt;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The editor's own 3D view: the chosen body alone, its faces, free boundary edges or control points picked into the numbers
/// (Cadoryx.wpf/Views/SurfaceEditorWindow.Picking.cs). The native view is let go of by taking it out of the window, which destroys it.
/// </summary>
public partial class SurfaceEditorWindow
{
    public OcctViewportHost Host {get;private set;}=null!;
    private Cadoryx.Db.BodyId? fittedBody;
    private void AttachViewport()
    {
        Host=new(Editor.Assets);ViewportContainer.Child=Host;
        Host.Ready+=OnViewportReady;Host.Error+=OnViewportError;Editor.SceneChanged+=OnPickScene;Editor.PicksChanged+=OnPicks;
        // After the editor's own closing handler: only when the window really closes.
        Closing+=OnViewportClosing;
    }
    private void OnViewportReady(object? sender,EventArgs e)
    {
        var viewport=Host.Viewport!;viewport.LocalTopologySelected+=OnTopologyPicked;viewport.ControlPointSelected+=OnControlPointPicked;
        RefreshScene();
    }
    private async void OnTopologyPicked(object? sender,LocalTopologyPick pick)
    {
        try{if(pick.Exact is {} exact)await Editor.PickAsync(exact);else Editor.RejectPick(Strings.AmbiguousSelection);}
        catch(Exception error){Editor.RejectPick(Cadoryx.ViewModels.CadMessageText.Of(error));}
    }
    private void OnControlPointPicked(object? sender,int index)=>Editor.PickControlPoint(index);
    private void OnViewportError(object? sender,Exception e)=>Editor.RejectPick(Cadoryx.ViewModels.CadMessageText.Of(e));
    private void OnPickScene(object? sender,EventArgs e)=>RefreshScene();
    private void OnPicks(object? sender,EventArgs e)=>RefreshPicks();
    private void RefreshScene()
    {
        if(Host.Viewport is not {} viewport)return;
        viewport.SetScene(Editor.Scene);RefreshPicks();
        var body=Editor.Scene.Items.FirstOrDefault()?.BodyId;
        if(body is not null&&body!=fittedBody){viewport.FitAll();fittedBody=body;}
    }
    private void RefreshPicks()
    {
        if(Host.Viewport is not {} viewport)return;
        if(Editor.PickKind is {} kind&&Editor.PickSource is {} source){viewport.SetExactSelectionSource(source.Document,source.Feature);viewport.SetBoxSelection(null,kind);}
        else{viewport.ClearExactSelectionSource();viewport.SetBoxSelection(null,null);}
        viewport.HighlightExactSelections(Editor.PickedMembers);
        if(Editor.ControlPoints is {} grid)viewport.SetControlPoints(grid.Points,grid.VCount,Editor.ChosenControlPoint);
        else viewport.SetControlPoints([],0,null);
    }
    private void OnFit(object? sender,RoutedEventArgs e)=>Host.Viewport?.FitAll();
    private void OnViewportClosing(object? sender,WindowClosingEventArgs e)
    {
        if(e.Cancel)return;
        Editor.SceneChanged-=OnPickScene;Editor.PicksChanged-=OnPicks;ViewportContainer.Child=null;
    }
}
