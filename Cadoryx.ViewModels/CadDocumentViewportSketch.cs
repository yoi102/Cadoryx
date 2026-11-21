using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// Sketching straight in the 3D viewport, as other CAD applications sketch on a plane in place: clicks on the work plane
/// (snapped to the grid like viewport primitives) chain lines; clicking the first point closes the outline. Enter or a
/// double-click keeps the lines as a new sketch of the target part (one undo step), Esc drops them. The sketch opens in the
/// sketch editor like any other for constraints and dimensions.
/// </summary>
public partial class CadDocumentViewModel
{
    public const string ViewportSketchKind="ViewportSketch";
    private readonly List<Vector3d> viewportSketchPoints=[];
    private bool viewportSketchClosed;
    public IReadOnlyList<Vector3d> ViewportSketchPoints=>viewportSketchPoints;
    public bool IsViewportSketching=>IsViewportConstructing&&ToolKind==ViewportSketchKind;
    private static string SketchText(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;

    [RelayCommand] public void StartViewportSketch()
    {
        if(IsReadOnly||IsClosingRequested)return;
        InvalidatePreview();EditingFeature=null;viewportSketchPoints.Clear();viewportSketchClosed=false;constructionStage=0;
        if(Selection.Items.FirstOrDefault() is {} selection)SelectedTargetPart=Session.Snapshot.Bodies[selection.BodyId].PartId;
        ToolKind=ViewportSketchKind;IsViewportConstructing=true;
        ToolStatus=SketchText("ViewportSketchHint","Click points on the work plane; click the first point to close. Enter or double-click keeps the sketch, Esc cancels.");
        OnPropertyChanged(nameof(IsViewportSketching));
    }

    /// <summary>A pointer sample on the work plane: a click adds the point. Returns the polyline to show (placed points, then the pointer).</summary>
    public IReadOnlyList<Vector3d> ViewportSketchPointer(Vector3d point,bool click)
    {
        if(!IsViewportSketching||viewportSketchClosed)return viewportSketchPoints;
        if(click)
        {
            bool closes=viewportSketchPoints.Count>=3&&(point-viewportSketchPoints[0]).Length<Math.Max(1e-6,GridSpacingMm*0.5);
            if(closes){viewportSketchPoints.Add(viewportSketchPoints[0]);viewportSketchClosed=true;return viewportSketchPoints;}
            if(viewportSketchPoints.Count==0||(point-viewportSketchPoints[^1]).Length>1e-6)viewportSketchPoints.Add(point);
            return viewportSketchPoints;
        }
        return [..viewportSketchPoints,point];
    }

    /// <summary>Keeps the clicked lines as a new sketch on the work plane; false (and nothing changes) with fewer than two points.</summary>
    public async Task<bool> FinishViewportSketchAsync()
    {
        if(!IsViewportSketching)return false;
        var points=viewportSketchPoints.ToArray();bool closed=viewportSketchClosed;
        CancelViewportSketch();
        if(points.Length<2){ToolStatus=SketchText("ViewportSketchTooShort","Click at least two points to draw a line.");return false;}
        try
        {
            var snapshot=Session.Snapshot;var plane=WorkPlaneSettings;
            var parts=snapshot.Definitions.Values.OfType<PartDefinition>().ToArray();
            var part=SelectedTargetPart is {} chosen&&snapshot.Definitions.ContainsKey(chosen)?chosen:
                parts.Length==1?parts[0].Id:throw new CadValidationException(Strings.SelectTargetPart);
            var draft=new SketchDraft(CadSketch.Create(part,Strings.Sketch+" "+(snapshot.Sketches.Count+1),new RigidTransform3d(plane.Origin,plane.Rotation)));
            Point2d Local(Vector3d world){var p=plane.ToLocal(world);return new(p.X,p.Y);}
            SketchEntityId? first=null,last=null;
            int count=closed?points.Length-1:points.Length;
            for(int i=1;i<count;i++)
            {
                draft.AddLine(Local(points[i-1]),Local(points[i]),last);
                var line=draft.Value.Lines[^1];first??=line.Start;last=line.End;
            }
            if(closed&&last is {} end&&first is {} start)draft.AddLine(Local(points[count-1]),Local(points[0]),end,start);
            await Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
            ToolStatus=SketchText("ViewportSketchDone","Sketch added. Open it in the sketch editor to add constraints and dimensions.");
            return true;
        }
        catch(Exception ex){Report(ex);return false;}
    }

    public void CancelViewportSketch()
    {
        viewportSketchPoints.Clear();viewportSketchClosed=false;
        if(ToolKind==ViewportSketchKind){CancelViewportConstruction();ToolKind="Box";}
        OnPropertyChanged(nameof(IsViewportSketching));
    }
}
