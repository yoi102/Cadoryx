using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;

namespace Cadoryx.ViewModels;

/// <summary>
/// Picking in the editor's own 3D view: the chosen body is shown alone; a face (replace face, the fixed face of an unfold), an edge of a free
/// boundary (fill) or a control point (deform) is picked there and becomes the number the recipe stores, counted by the kernel as it evaluates the
/// recipe. The typed numbers stay and follow the picks; the member a number names is highlighted.
/// </summary>
public partial class SurfaceEditorViewModel
{
    private PickNumbers? numbers;
    private ControlPointGrid? controlGrid;
    private string pickProblem="";
    private CancellationTokenSource? pickLoad;
    public IAssetStore Assets=>document.Session.Assets;
    public DocumentSnapshot Snapshot=>baseline.Snapshot;
    /// <summary>The body the view shows; empty while sewing, which takes several bodies.</summary>
    public CadScene Scene {get;private set;}=new(default,default,[]);
    /// <summary>The view shows another body (<see cref="SceneChanged"/>) or other picks, highlights or control points (<see cref="PicksChanged"/>).</summary>
    public event EventHandler? SceneChanged,PicksChanged;
    /// <summary>The reading of the numbers of the shown body; a pick waits for it.</summary>
    public Task PicksLoaded {get;private set;}=Task.CompletedTask;
    private PickNumbering? Numbering=>IsReplaceFace?PickNumbering.SolidFaces:IsUnfold?PickNumbering.PlanarFacesByArea:IsFill?PickNumbering.FreeBoundariesByLength:null;
    /// <summary>What a click in the view picks: a face, an edge, or nothing (control points are picked by their markers).</summary>
    public TopologyKind? PickKind=>IsReplaceFace||IsUnfold?TopologyKind.Face:IsFill?TopologyKind.Edge:null;
    public bool PicksControlPoints=>IsDeform;
    private CadBody? ShownBody=>UsesSingleBody&&SelectedBody is {} choice&&Snapshot.Bodies.TryGetValue(choice.Body,out var body)?body:null;
    /// <summary>The feature that made the shown body: the source of its exact picks.</summary>
    public (DocumentId Document,FeatureId Feature)? PickSource=>ShownBody is {Producer:{} producer}?(Snapshot.Id,producer):null;
    /// <summary>The number the current operation takes, or −1.</summary>
    private int PickedNumber=>IsReplaceFace?ReplaceFaceIndex:IsUnfold?UnfoldFixedFace:IsFill?BoundaryIndex:IsDeform?DeformPole:-1;
    /// <summary>The faces or edges the typed or picked number names, to highlight.</summary>
    public IReadOnlyList<ExactTopologySelection> PickedMembers
    {
        get
        {
            if(numbers is not {} n||PickKind is null||ShownBody is not {Producer:{} producer} body)return [];
            int number=PickedNumber;if(number<0||number>=n.Members.Length)return [];
            return [..n.Members[number].Select(i=>new ExactTopologySelection(Snapshot.Id,producer,body.Geometry.Revision,body.Geometry.AssetId,n.Fingerprint,i,n.Kind,n.AdapterVersion))];
        }
    }
    /// <summary>The control points of the face a deform moves, while they can be shown.</summary>
    public ControlPointGrid? ControlPoints=>IsDeform&&controlGrid is {} grid&&grid.Points.Length<=MaxControlPointMarkers?grid:null;
    public int? ChosenControlPoint=>ControlPoints is {} grid&&DeformPole>=0&&DeformPole<grid.Points.Length?DeformPole:null;
    /// <summary>The most control points the view draws as markers.</summary>
    public const int MaxControlPointMarkers=4096;
    /// <summary>How to pick for the current operation, or why the view cannot pick.</summary>
    public string PickHint=>pickProblem.Length>0?string.Format(CultureInfo.CurrentCulture,Strings.PickUnavailableFormat,pickProblem):
        IsReplaceFace?Strings.PickReplaceFaceHint:IsUnfold?Strings.PickFixedFaceHint:IsFill?Strings.PickBoundaryHint:IsDeform?Strings.PickControlPointHint:"";
    /// <summary>Where the chosen control point is in the grid, or the range of the numbers.</summary>
    public string ControlPointLabel=>!IsDeform||controlGrid is not {} grid?"":ControlPointText(grid,DeformPole);
    public static string ControlPointText(ControlPointGrid grid,int index)
    {
        if(grid.Points.Length>MaxControlPointMarkers)return string.Format(CultureInfo.CurrentCulture,Strings.ControlPointTooManyFormat,grid.Points.Length);
        if(index<0||index>=grid.Points.Length)return string.Format(CultureInfo.CurrentCulture,Strings.ControlPointOutOfRangeFormat,grid.UCount,grid.VCount,grid.Points.Length-1);
        return string.Format(CultureInfo.CurrentCulture,Strings.ControlPointPositionFormat,index,index/grid.VCount,index%grid.VCount,grid.UCount,grid.VCount);
    }

    private void OnPickPropertyChanged(string? name)
    {
        if(name is nameof(Operation) or nameof(SelectedBody)){if(!loading)ShowPickBody();return;}
        if(name is nameof(ReplaceFaceIndex) or nameof(UnfoldFixedFace) or nameof(BoundaryIndex) or nameof(DeformPole))NotifyPicks();
    }
    private static readonly string[] PickNotifications=[nameof(PickedMembers),nameof(ControlPoints),nameof(ChosenControlPoint),nameof(ControlPointLabel),nameof(PickHint)];
    /// <summary>What the view shows changes nothing in the operation.</summary>
    private static bool IsPickNotification(string? name)=>PickNotifications.Contains(name);
    private void NotifyPicks()
    {
        foreach(var name in PickNotifications)OnPropertyChanged(name);
        PicksChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Shows the chosen body alone and reads the numbers of the current operation on it.</summary>
    public void ShowPickBody()
    {
        pickLoad?.Cancel();pickLoad=null;numbers=null;controlGrid=null;pickProblem="";
        Scene=ShownBody is {} body?new(Snapshot.Id,Snapshot.StateId,[new(new OccurrencePath(Snapshot.Id,[]),body.Id,body.Geometry,RigidTransform3d.Identity,0xFF94B8D8)]):new(Snapshot.Id,Snapshot.StateId,[]);
        SceneChanged?.Invoke(this,EventArgs.Empty);NotifyPicks();
        PicksLoaded=disposed?Task.CompletedTask:LoadPicksAsync();
    }
    private async Task LoadPicksAsync()
    {
        if(ShownBody is not {} body||(Numbering is null&&!IsDeform))return;
        if(kernel is not ITopologyPickReader reader){pickProblem=Strings.PickUnsupported;NotifyPicks();return;}
        var cancel=new CancellationTokenSource();pickLoad=cancel;var numbering=Numbering;
        try
        {
            if(numbering is {} kind)numbers=await reader.ReadNumbersAsync(body.Geometry,kind,Assets,cancel.Token);
            else controlGrid=await reader.ReadControlPointsAsync(body.Geometry,null,Assets,cancel.Token);
        }
        catch(OperationCanceledException){return;}
        // Whatever stops the reading only stops picking; the numbers can still be typed.
        catch(Exception e)
        {if(!cancel.IsCancellationRequested)pickProblem=CadMessageText.Of(e);}
        finally{if(ReferenceEquals(pickLoad,cancel))pickLoad=null;cancel.Dispose();}
        if(!disposed)NotifyPicks();
    }
    public void RejectPick(string message)=>Status=message;
    /// <summary>A face or edge picked in the view becomes the number of the current operation; picking the chosen face again for a replace face goes back to −1 (the nearest face).</summary>
    public async Task PickAsync(ExactTopologySelection pick)
    {
        if(!CanEdit||PickKind is not {} kind)return;
        await PicksLoaded;
        if(!CanEdit||PickKind!=kind)return;
        if(numbers is not {} n){if(pickProblem.Length>0)Status=PickHint;return;}
        if(ShownBody is not {} body||pick.DocumentId!=Snapshot.Id||pick.FeatureId!=body.Producer||pick.Asset!=body.Geometry.AssetId||pick.Revision!=body.Geometry.Revision||
           pick.Fingerprint!=n.Fingerprint||pick.Kind!=n.Kind){Status=Strings.WrongReferenceContext;return;}
        int number=n.NumberOf(pick.FullTopologyIndex);
        if(number<0){Status=IsUnfold?Strings.PickNotPlanarFace:IsFill?Strings.PickNotFreeBoundary:Strings.WrongReferenceContext;return;}
        if(IsReplaceFace)ReplaceFaceIndex=ReplaceFaceIndex==number?-1:number;
        else if(IsUnfold)UnfoldFixedFace=number;
        else BoundaryIndex=number;
        Status="";
    }
    /// <summary>A control point picked by its marker.</summary>
    public void PickControlPoint(int index)
    {
        if(!CanEdit||!IsDeform||ControlPoints is not {} grid)return;
        if(index<0||index>=grid.Points.Length){Status=ControlPointText(grid,index);return;}
        DeformPole=index;Status="";
    }
    private void StopPicks(){pickLoad?.Cancel();pickLoad=null;}
}
