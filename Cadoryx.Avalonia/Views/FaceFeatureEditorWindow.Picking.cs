using Avalonia.Controls;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The control points of the picked face as markers in the view; clicking one sets the control point a move takes
/// (Cadoryx.wpf/Views/FaceFeatureEditorWindow.Picking.cs).
/// </summary>
public partial class FaceFeatureEditorWindow
{
    private void AttachControlPoints()
    {
        Host.Ready+=OnControlPointsReady;Editor.ControlPointsChanged+=OnControlPointsChanged;Editor.SceneChanged+=OnControlPointsChanged;
        Closing+=OnControlPointsClosing;
    }
    private void OnControlPointsReady(object? sender,EventArgs e){Host.Viewport!.ControlPointSelected+=OnControlPointPicked;RefreshControlPoints();}
    private void OnControlPointPicked(object? sender,int index)=>Editor.PickControlPoint(index);
    private void OnControlPointsChanged(object? sender,EventArgs e)=>RefreshControlPoints();
    private void RefreshControlPoints()
    {
        if(Host.Viewport is not {} viewport)return;
        if(Editor.ControlPoints is {} grid)viewport.SetControlPoints(grid.Points,grid.VCount,Editor.ChosenControlPoint);
        else viewport.SetControlPoints([],0,null);
    }
    private void OnControlPointsClosing(object? sender,WindowClosingEventArgs e)
    {if(e.Cancel)return;Editor.ControlPointsChanged-=OnControlPointsChanged;Editor.SceneChanged-=OnControlPointsChanged;}
}
