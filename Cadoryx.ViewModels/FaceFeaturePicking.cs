using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// The control point a move takes is picked in the view: once one face is picked, its control points are shown as markers and a click on one
/// sets <see cref="ControlPoint"/>. The typed number stays and moves the orange marker.
/// </summary>
public partial class FaceFeatureEditorViewModel
{
    private ControlPointGrid? faceGrid;
    private string faceGridProblem="";
    private CancellationTokenSource? faceGridLoad;
    /// <summary>The control points shown are those of another face, or the chosen one changed.</summary>
    public event EventHandler? ControlPointsChanged;
    /// <summary>The reading of the control points of the picked face.</summary>
    public Task ControlPointsLoaded {get;private set;}=Task.CompletedTask;
    /// <summary>The control points of the one picked face while a control point is moved.</summary>
    public ControlPointGrid? ControlPoints=>IsMoveControlPoint&&faceGrid is {} grid&&grid.Points.Length<=SurfaceEditorViewModel.MaxControlPointMarkers?grid:null;
    public int? ChosenControlPoint=>ControlPoints is {} grid&&ControlPoint>=0&&ControlPoint<grid.Points.Length?ControlPoint:null;
    public string ControlPointHint=>faceGridProblem.Length>0?string.Format(Strings.Culture,Strings.PickUnavailableFormat,faceGridProblem):Strings.PickFaceControlPointHint;
    public string ControlPointLabel=>IsMoveControlPoint&&faceGrid is {} grid?SurfaceEditorViewModel.ControlPointText(grid,ControlPoint):"";
    partial void OnControlPointChanged(int value)=>NotifyControlPoints();
    private static readonly string[] ControlPointNotifications=[nameof(ControlPoints),nameof(ChosenControlPoint),nameof(ControlPointLabel),nameof(ControlPointHint)];
    /// <summary>What the view shows changes nothing in the recipe.</summary>
    private static bool IsControlPointNotification(string? name)=>ControlPointNotifications.Contains(name);
    private void NotifyControlPoints()
    {
        foreach(var name in ControlPointNotifications)OnPropertyChanged(name);
        ControlPointsChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Reads the control points of the picked face when a control point is moved and exactly one face is picked.</summary>
    private void LoadControlPoints()
    {
        faceGridLoad?.Cancel();faceGridLoad=null;faceGrid=null;faceGridProblem="";NotifyControlPoints();
        ControlPointsLoaded=disposed?Task.CompletedTask:LoadControlPointsAsync();
    }
    private async Task LoadControlPointsAsync()
    {
        if(!IsMoveControlPoint||ClosingFaces.Count!=1||SelectedSource is not {} source)return;
        if(kernel is not ITopologyPickReader reader){faceGridProblem=Strings.PickUnsupported;NotifyControlPoints();return;}
        var face=ClosingFaces[0];var cancel=new CancellationTokenSource();faceGridLoad=cancel;
        try{faceGrid=await reader.ReadControlPointsAsync(Snapshot.Features[source.Feature].Result,face.FullTopologyIndex,Assets,cancel.Token);}
        catch(OperationCanceledException){return;}
        // Whatever stops the reading only stops picking; the numbers can still be typed.
        catch(Exception e)
        {if(!cancel.IsCancellationRequested)faceGridProblem=CadMessageText.Of(e);}
        finally{if(ReferenceEquals(faceGridLoad,cancel))faceGridLoad=null;cancel.Dispose();}
        if(!disposed&&!cancel.IsCancellationRequested)NotifyControlPoints();
    }
    /// <summary>A control point picked by its marker; a point on the border of the face would move a neighbouring face's edge and is refused.</summary>
    public void PickControlPoint(int index)
    {
        if(!CanEdit||ControlPoints is not {} grid)return;
        if(index<0||index>=grid.Points.Length){Status=SurfaceEditorViewModel.ControlPointText(grid,index);return;}
        if(grid.IsBorder(index)){Status=string.Format(Strings.Culture,Strings.ControlPointBorderFormat,index);return;}
        ControlPoint=index;Status=Hint;
    }
    private void StopControlPoints(){faceGridLoad?.Cancel();faceGridLoad=null;}
}
