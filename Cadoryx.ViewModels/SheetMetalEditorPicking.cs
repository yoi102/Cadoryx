using System.Collections.Immutable;
using System.Collections.Specialized;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;

namespace Cadoryx.ViewModels;

/// <summary>
/// The edges of the flanges are picked in the editor's own 3D view of the base plate (the outline with its cut-outs and thickness, without
/// flanges): a side edge of the plate is the outline edge it lies on, the number the flange stores. Clicking an edge without a flange adds one
/// there; clicking an edge with a flange selects that flange. The typed edge numbers stay; the edges with flanges are highlighted.
/// </summary>
public partial class SheetMetalEditorViewModel
{
    private static readonly string[] PickNotifications=[nameof(PickedMembers),nameof(PickHint)];
    private static bool IsPickNotification(string? name)=>PickNotifications.Contains(name);
    private GeometryResult? basePlate;
    private SheetMetalRecipe? basePlateRecipe;
    private EdgeMiddles? plateEdges;
    private string pickProblem="";
    private CancellationTokenSource? plateLoad;
    private readonly BodyId plateBody=BodyId.New();
    private readonly FeatureId plateFeature=FeatureId.New();
    public IAssetStore Assets=>document.Session.Assets;
    /// <summary>The base plate alone; empty while the outline cannot be built.</summary>
    public CadScene Scene {get;private set;}=new(default,default,[]);
    public event EventHandler? SceneChanged,PicksChanged;
    /// <summary>The building of the base plate shown, and the reading of its edges.</summary>
    public Task PicksLoaded {get;private set;}=Task.CompletedTask;
    /// <summary>The source of exact picks in the view: the shown base plate, which is not a feature of the document.</summary>
    public (DocumentId Document,FeatureId Feature) PickSource=>(baseline.Snapshot.Id,plateFeature);
    public string PickHint=>pickProblem.Length>0?string.Format(CultureInfo.CurrentCulture,Strings.PickUnavailableFormat,pickProblem):Strings.SheetMetalPickHint;
    /// <summary>The plate edges on outline edges that have a flange.</summary>
    public IReadOnlyList<ExactTopologySelection> PickedMembers
    {
        get
        {
            if(plateEdges is not {} edges||basePlate is not {} plate||basePlateRecipe is not {} recipe)return [];
            var flanged=Flanges.Select(f=>f.Edge).ToHashSet();
            return [..edges.Edges.Where(e=>OutlineEdge(recipe,e.Point) is {} edge&&flanged.Contains(edge))
                .Select(e=>new ExactTopologySelection(PickSource.Document,PickSource.Feature,plate.Geometry.Revision,plate.Geometry.AssetId,edges.Fingerprint,e.FullTopologyIndex,HistoryShapeKind.Edge,edges.AdapterVersion))];
        }
    }
    /// <summary>The outline edge a point of the plate lies on, seen along the plate normal; null at a corner (two edges) or away from the outline.</summary>
    public static int? OutlineEdge(SheetMetalRecipe recipe,Vector3d point)
    {
        var local=recipe.Placement.Inverse().Apply(point);var p=new Point2d(local.X,local.Y);
        double size=recipe.Profile.Max(q=>Math.Max(Math.Abs(q.X),Math.Abs(q.Y)));double tolerance=1e-6*Math.Max(1,size)+1e-7;
        if(local.Z<-recipe.Thickness-tolerance||local.Z>recipe.Thickness+tolerance)return null;
        int? found=null;
        for(int i=0;i<recipe.Profile.Length;i++)
        {
            if(Distance(recipe,i,p)>tolerance)continue;
            if(found is not null)return null;
            found=i;
        }
        return found;
    }
    private static double Distance(SheetMetalRecipe recipe,int edge,Point2d p)
    {
        var a=recipe.Profile[edge];var b=recipe.Profile[(edge+1)%recipe.Profile.Length];
        if(recipe.Arc(edge) is {} arc)
        {
            // On the circle and on the side of the chord where the arc bulges.
            double onCircle=Math.Abs(double.Hypot(p.X-arc.Center.X,p.Y-arc.Center.Y)-arc.Radius);
            double Side(Point2d q)=>(b.X-a.X)*(q.Y-a.Y)-(b.Y-a.Y)*(q.X-a.X);
            double ends=Math.Min(double.Hypot(p.X-a.X,p.Y-a.Y),double.Hypot(p.X-b.X,p.Y-b.Y));
            return Math.Sign(Side(p))==Math.Sign(Side(arc.Middle))?Math.Min(onCircle,ends):ends;
        }
        double dx=b.X-a.X,dy=b.Y-a.Y,length=dx*dx+dy*dy;
        double t=length<=0?0:Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/length,0,1);
        return double.Hypot(p.X-a.X-t*dx,p.Y-a.Y-t*dy);
    }

    private void OnPickPropertyChanged(string? name)
    {
        if(name is nameof(Outline) or nameof(Thickness) or nameof(Cutouts) or nameof(PositionX) or nameof(PositionY) or nameof(PositionZ)){if(!loading)ShowBasePlate();}
    }
    private void OnFlangesChanged(object? sender,NotifyCollectionChangedEventArgs e)=>NotifyPicks();
    private void NotifyPicks()
    {
        foreach(var name in PickNotifications)OnPropertyChanged(name);
        PicksChanged?.Invoke(this,EventArgs.Empty);
    }
    /// <summary>Builds the base plate of the current outline and reads its edges; the view then shows it.</summary>
    public void ShowBasePlate()
    {
        plateLoad?.Cancel();plateLoad=null;
        PicksLoaded=disposed?Task.CompletedTask:LoadBasePlateAsync();
    }
    private async Task LoadBasePlateAsync()
    {
        var cancel=new CancellationTokenSource();plateLoad=cancel;GeometryResult? built=null;
        string problem="";SheetMetalRecipe? recipe=null;EdgeMiddles? edges=null;
        try
        {
            recipe=BuildRecipe([],false,false);
            if(kernel is not ITopologyPickReader reader)throw new NotSupportedException(Strings.PickUnsupported);
            built=await kernel.EvaluateAsync(recipe,Assets,cancel.Token);
            edges=await reader.ReadEdgeMiddlesAsync(built.Geometry,Assets,cancel.Token);
        }
        catch(OperationCanceledException){built?.Dispose();return;}
        // Whatever stops the reading only stops picking; the numbers can still be typed.
        catch(Exception e)
        {problem=CadMessageText.Of(e);built?.Dispose();built=null;edges=null;}
        finally{if(ReferenceEquals(plateLoad,cancel))plateLoad=null;cancel.Dispose();}
        if(cancel.IsCancellationRequested||disposed){built?.Dispose();return;}
        var previous=basePlate;basePlate=built;basePlateRecipe=built is null?null:recipe;plateEdges=edges;pickProblem=problem;
        var doc=baseline.Snapshot;
        Scene=built is null?new(doc.Id,doc.StateId,[]):new(doc.Id,doc.StateId,[new(new OccurrencePath(doc.Id,[]),plateBody,built.Geometry,RigidTransform3d.Identity,0xFF94B8D8)]);
        SceneChanged?.Invoke(this,EventArgs.Empty);NotifyPicks();
        previous?.Dispose();
    }
    public void RejectPick(string message)=>Status=message;
    /// <summary>An edge of the base plate picked in the view: a flange is added on its outline edge, or the flange already there is selected.</summary>
    public async Task PickAsync(ExactTopologySelection pick)
    {
        if(!CanEdit)return;
        await PicksLoaded;
        if(!CanEdit||plateEdges is not {} edges||basePlate is not {} plate||basePlateRecipe is not {} recipe)return;
        if(pick.DocumentId!=PickSource.Document||pick.FeatureId!=PickSource.Feature||pick.Asset!=plate.Geometry.AssetId||pick.Revision!=plate.Geometry.Revision||
           pick.Fingerprint!=edges.Fingerprint||pick.Kind!=HistoryShapeKind.Edge){Status=Strings.WrongReferenceContext;return;}
        if(edges.Edges.FirstOrDefault(e=>e.FullTopologyIndex==pick.FullTopologyIndex) is not {} picked||OutlineEdge(recipe,picked.Point) is not {} edge)
        {Status=Strings.SheetMetalPickNotOutline;return;}
        if(Flanges.FirstOrDefault(f=>f.Edge==edge) is {} existing){SelectedFlange=existing;Status=PickHint;return;}
        if(Flanges.Count>=SheetMetalRecipe.MaxFlanges)return;
        var row=new SheetMetalFlangeViewModel{Edge=edge};AddRow(row);SelectedFlange=row;Status=PickHint;
    }
    private void StopPicks()
    {
        plateLoad?.Cancel();plateLoad=null;
        var plate=basePlate;basePlate=null;basePlateRecipe=null;plateEdges=null;plate?.Dispose();
    }
}
