using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>A face or circle picked on a line of a drawn view, as an exact datum of the model.</summary>
public sealed record DrawingSheetPick(Guid ViewId,AssemblyDatumReference Datum);

/// <summary>
/// 2026-12-09: dimensions picked on the sheet, as other CAD drawings pick them (comparison D2), instead of in the 3D window. A
/// clicked line of a view is matched, point by point, with the exact geometry of the faces and edges the kernel reports for the
/// view's bodies: a flat face seen edge-on draws a straight line, a round face seen end-on (or a circular edge seen face-on) a
/// circle, a round face seen from the side its two outlines. Only a match of every point of the line is taken, so a line is never
/// guessed: one no face explains (a slanted edge, a curve) and one that two different faces explain are refused.
/// </summary>
public static class DrawingSheetPicks
{
    /// <summary>How near a line a click must be, on paper.</summary>
    public const double ReachMm=2;
    public const int TopologyLimit=2000;

    /// <summary>The view whose drawing (with a margin) holds the page point, the one in front when views overlap; null beside every view.</summary>
    public static TechnicalDrawingView? ViewAt(TechnicalDrawingSheet sheet,Point2d page,double marginMm=3)
    {
        foreach(var view in sheet.Views.Reverse())
        {
            if(DrawingViewMap.Create(view) is not {} map)continue;
            if(view.Kind==DrawingViewKind.Detail)
            {
                if(double.Hypot(page.X-view.CenterMm.X,page.Y-view.CenterMm.Y)<=view.DetailRadius*view.Scale+marginMm)return view;
                continue;
            }
            var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
            if(page.X>=Math.Min(a.X,b.X)-marginMm&&page.X<=Math.Max(a.X,b.X)+marginMm&&page.Y>=Math.Min(a.Y,b.Y)-marginMm&&page.Y<=Math.Max(a.Y,b.Y)+marginMm)return view;
        }
        return null;
    }

    /// <summary>The drawn line nearest the page point within <paramref name="reachMm"/> (a visible line before a hidden one at the same distance), and its view.</summary>
    public static (TechnicalDrawingView View,DrawingStroke Stroke)? StrokeAt(TechnicalDrawingSheet sheet,Point2d page,double reachMm=ReachMm)
    {
        (TechnicalDrawingView View,DrawingStroke Stroke)? best=null;double nearest=reachMm;
        foreach(var view in sheet.Views)
        {
            if(DrawingViewMap.Create(view) is not {} map)continue;
            if(view.Kind==DrawingViewKind.Detail&&view.DetailCenter is {} focus)
            {
                var inside=map.ToView(page);
                if(double.Hypot(inside.X-focus.X,inside.Y-focus.Y)>view.DetailRadius)continue;
            }
            foreach(var stroke in view.Strokes)
            {
                if(stroke.Kind==DrawingLineKind.SectionHatch)continue;
                for(int i=1;i<=stroke.Points.Length;i++)
                {
                    if(i==stroke.Points.Length&&!stroke.Closed)break;
                    var a=map.ToPage(stroke.Points[i-1]);var b=map.ToPage(stroke.Points[i%stroke.Points.Length]);
                    double distance=Distance(page,a,b)+(stroke.Hidden?1e-6:0);
                    if(distance<nearest){nearest=distance;best=(view,stroke);}
                }
            }
        }
        return best;
    }

    /// <summary>
    /// The exact datum drawn by the line at <paramref name="page"/>: for a radius or diameter a round face or circle is taken
    /// first, for any other size a flat face. Refused beside every line, on a pictorial view, and where no face, or two different
    /// ones, explain the line.
    /// </summary>
    public static async Task<DrawingSheetPick> PickAsync(DocumentSnapshot document,IGeometryKernel kernel,IAssetStore assets,
        TechnicalDrawingSheet sheet,Point2d page,DrawingMeasureKind kind,DrawingDatumSlotCache cache,CancellationToken token)
    {
        if(StrokeAt(sheet,page) is not {} hit)throw CadMessage.Failure("Commands.SheetPickNoLine","Click on a line of a view.");
        var view=hit.View;
        var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.FirstOrDefault(v=>v.Id==view.ParentView)??view:view;
        if(projection.Kind==DrawingViewKind.FlatPattern)throw CadMessage.Failure("Db.FlatPatternViewTools","A flat-pattern view takes only its bend table and sizes picked on its blank.");
        if(projection.Kind is DrawingViewKind.Isometric or DrawingViewKind.Detail)
            throw CadMessage.Failure("Commands.SheetPickFlatView","Pick sizes on a flat view (front, top, side, section or auxiliary).");
        if(view.StaleReason is not null)throw CadMessage.Failure("Commands.UpdateDrawingViewDimensioning","Update the drawing view before dimensioning it.");
        var datums=kernel as IDatumGeometryResolver??throw new NotSupportedException("Datum source inspection unavailable.");
        var resolver=kernel as IAssemblyDatumResolver??throw new NotSupportedException("Analytic datum resolver unavailable.");
        var axes=DrawingProjectionAxes.Of(projection);var points=hit.Stroke.Points;
        var all=view.Strokes.SelectMany(s=>s.Points);
        double size=Math.Max(1,all.Max(p=>Math.Max(Math.Abs(p.X),Math.Abs(p.Y)))),tolerance=1e-5*size;
        var matches=new List<(DrawingSource Source,ExactTopologySelection Selection,Shape Shape)>();
        // 2026-12-10: on an aligned section a line on the turned part is drawn by a face turned with it.
        var turn=DrawingSectionPaths.TurnOf(projection)?.Transform();var turnedMatches=new HashSet<(DrawingSource,int)>();
        foreach(var source in view.Sources)
        {
            token.ThrowIfCancellationRequested();
            if(!document.Bodies.TryGetValue(source.Body,out var body)||body.Producer is not {} producer||body.Geometry.Revision!=source.Revision)continue;
            foreach(var slot in await cache.GetAsync(datums,document,producer,source.Revision,assets,token).ConfigureAwait(false))
                if(slot is {Selection:{} selection,Geometry:{} geometry}&&Match(geometry,source.WorldTransform,axes,points,tolerance) is {} shape)
                    matches.Add((source,selection,shape));
                else if(turn is {} turned&&slot is {Selection:{} turnedSelection,Geometry:{} turnedGeometry}&&Match(turnedGeometry,turned*source.WorldTransform,axes,points,tolerance) is {} moved)
                {matches.Add((source,turnedSelection,moved));turnedMatches.Add((source,turnedSelection.FullTopologyIndex));}
        }
        if(matches.Count==0)throw CadMessage.Failure("Commands.SheetPickNoExactDatum","No flat face seen edge-on, round face or circle draws this line; pick another line.");
        // 2026-12-09: an arc length is the length of a circular edge seen along its axis, so only such an edge is taken.
        if(kind==DrawingMeasureKind.ArcLength)
        {
            matches.RemoveAll(m=>m.Shape is not {Kind:ShapeKind.Circle,Face:false});
            if(matches.Count==0)throw CadMessage.Failure("Commands.SheetPickArcNeedsEdge","Click an arc drawn by a circular edge of the model, seen along its axis.");
        }
        bool round=kind is DrawingMeasureKind.Radius or DrawingMeasureKind.Diameter;
        int Rank(Shape shape)=>shape.Kind switch
        {
            ShapeKind.Line=>round?2:0,
            ShapeKind.Outlines or ShapeKind.Circle when shape.Face=>round?0:1,
            _=>round?1:2
        };
        int bestRank=matches.Min(m=>Rank(m.Shape));var best=matches.Where(m=>Rank(m.Shape)==bestRank).ToList();
        if(best.Any(m=>!best[0].Shape.Same(m.Shape,tolerance)))
            throw CadMessage.Failure("Commands.SheetPickAmbiguous","Different faces draw this line; pick a line only one face draws.");
        AssemblyDatumReference datum;
        if(kind==DrawingMeasureKind.ArcLength)datum=await ArcAsync(document,kernel,resolver,assets,best,points,hit.Stroke.Closed,tolerance,token).ConfigureAwait(false);
        else
        {
            var chosen=best.MaxBy(m=>m.Shape.Depth);
            datum=await resolver.ResolveAssemblyDatumAsync(document,chosen.Source.Path,chosen.Source.Body,chosen.Selection.FullTopologyIndex,
                chosen.Selection.Fingerprint,assets,token).ConfigureAwait(false);
        }
        // The face must be drawn here by the part it is measured on (see DrawingSectionPaths.Placement).
        if(DrawingSectionPaths.TurnOf(projection) is {} bend&&best.FirstOrDefault(m=>m.Source.Path.Equals(datum.Path)&&m.Source.Body==datum.BodyId&&m.Selection.FullTopologyIndex==datum.FullTopologyIndex) is {Source:not null} match)
        {
            var side=DrawingSectionPaths.Side(bend,datum,match.Source.WorldTransform);bool here=turnedMatches.Contains((match.Source,match.Selection.FullTopologyIndex));
            if(side==DrawingTurnSide.OnBend||side==DrawingTurnSide.Turned&&!here||side==DrawingTurnSide.Kept&&here)
                throw CadMessage.Failure("Commands.SheetPickTurnedSide","This face is drawn on the other part of the aligned section too; pick it where its own part draws it, or in another view.");
        }
        return new(view.Id,datum);
    }

    /// <summary>
    /// Refuses a length between two datums that has no exact meaning: only parallel flat faces, a flat face and a round face along
    /// it, a flat face and a sphere, and parallel round faces have a size square to both (otherwise a horizontal or vertical size
    /// is measured along the page).
    /// </summary>
    public static void CheckLength(DocumentSnapshot document,AssemblyDatumReference first,AssemblyDatumReference second,TechnicalDrawingSheet? sheet=null,Guid? viewId=null)
    {
        var worlds=document.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
        if(!worlds.TryGetValue(first.Path,out var a)||!worlds.TryGetValue(second.Path,out var b))
            throw CadMessage.Failure("Commands.DrawingDatumInstanceMissing","Drawing datum instance is missing.");
        // 2026-12-10: on an aligned section the faces are where the view draws them.
        if(sheet?.Views.FirstOrDefault(v=>v.Id==viewId) is {} view)
        {var projection=DrawingSectionPathChecks.Projection(sheet,view);a=DrawingSectionPaths.Placement(projection,first,a);b=DrawingSectionPaths.Placement(projection,second,b);}
        var u=a.Rotation.Rotate(first.LocalAxis).Normalized();var v=b.Rotation.Rotate(second.LocalAxis).Normalized();double dot=Math.Abs(u.Dot(v));
        bool Plane(AssemblyDatumReference d)=>d.Geometry==AssemblyDatumGeometry.PlaneFace;bool Axis(AssemblyDatumReference d)=>d.Geometry==AssemblyDatumGeometry.CylinderFace;
        bool exact=Plane(first)&&Plane(second)&&dot>1-1e-9||Plane(first)&&Axis(second)&&dot<1e-9||Axis(first)&&Plane(second)&&dot<1e-9||
            Plane(first)&&second.Geometry==AssemblyDatumGeometry.SphereFace||Plane(second)&&first.Geometry==AssemblyDatumGeometry.SphereFace||
            Axis(first)&&Axis(second)&&dot>1-1e-9;
        if(!exact)throw CadMessage.Failure("Commands.SheetPickLengthNotExact","These two have no size square to both; measure them with a horizontal or vertical size.");
    }

    /// <summary>
    /// 2026-12-09: the circular edge an arc is drawn by. Edges on the same circle at different depths draw over each other, so each
    /// one's sweep is read from the BRep: an edge shorter than the drawn arc does not draw it, and of the rest the sweep must be
    /// one, or the arc is refused rather than measured on the edge nearest the viewer.
    /// </summary>
    private static async Task<AssemblyDatumReference> ArcAsync(DocumentSnapshot document,IGeometryKernel kernel,IAssemblyDatumResolver resolver,
        IAssetStore assets,List<(DrawingSource Source,ExactTopologySelection Selection,Shape Shape)> edges,ImmutableArray<Point2d> points,bool closed,
        double tolerance,CancellationToken token)
    {
        var arcs=kernel as IDrawingArcResolver??throw new NotSupportedException("Drawing arc resolver unavailable.");
        var centre=edges[0].Shape.Point;double radius=edges[0].Shape.Radius;
        double Angle(Point2d p)=>Math.Atan2(p.Y-centre.Y,p.X-centre.X);
        double drawn=0;
        for(int i=1;i<points.Length;i++)drawn+=Math.IEEERemainder(Angle(points[i])-Angle(points[i-1]),Math.Tau);
        drawn=closed?Math.Tau:Math.Abs(drawn);
        double slack=Math.Max(1e-7,4*tolerance/radius);
        var found=new List<(double Depth,double Sweep,AssemblyDatumReference Datum)>();
        foreach(var edge in edges)
        {
            var datum=await resolver.ResolveAssemblyDatumAsync(document,edge.Source.Path,edge.Source.Body,edge.Selection.FullTopologyIndex,
                edge.Selection.Fingerprint,assets,token).ConfigureAwait(false);
            double sweep=await arcs.ResolveArcSweepAsync(document,datum,assets,token).ConfigureAwait(false);
            if(sweep>=drawn-slack)found.Add((edge.Shape.Depth,sweep,datum));
        }
        if(found.Count==0)throw CadMessage.Failure("Commands.SheetPickArcNeedsEdge","Click an arc drawn by a circular edge of the model, seen along its axis.");
        if(found.Any(f=>Math.Abs(f.Sweep-found[0].Sweep)>slack))
            throw CadMessage.Failure("Commands.SheetPickArcAmbiguous","Circular edges of different lengths draw this arc; pick an arc only one edge draws.");
        return found.MaxBy(f=>f.Depth).Datum;
    }

    private static double Distance(Point2d p,Point2d a,Point2d b)
    {
        double dx=b.X-a.X,dy=b.Y-a.Y,length=dx*dx+dy*dy;
        double t=length<1e-24?0:Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/length,0,1);
        return double.Hypot(a.X+dx*t-p.X,a.Y+dy*t-p.Y);
    }

    private enum ShapeKind { Line,Circle,Outlines,Segment }
    /// <summary>What a face or edge draws in the view: its 2D line, circle, pair of outlines or segment, and how near the viewer it lies.</summary>
    private sealed record Shape(ShapeKind Kind,bool Face,Point2d Point,Point2d Direction,double Radius,double Depth)
    {
        public bool Same(Shape other,double tolerance)
        {
            if(Kind!=other.Kind||Face!=other.Face||Math.Abs(Radius-other.Radius)>tolerance)return false;
            var d=new Point2d(other.Point.X-Point.X,other.Point.Y-Point.Y);
            return Kind==ShapeKind.Circle?double.Hypot(d.X,d.Y)<=tolerance:
                Math.Abs(Direction.X*other.Direction.Y-Direction.Y*other.Direction.X)<1e-9&&Math.Abs(d.X*Direction.Y-d.Y*Direction.X)<=tolerance&&
                (Kind!=ShapeKind.Segment||Math.Abs(d.X*Direction.X+d.Y*Direction.Y)<=tolerance);
        }
    }

    private static Shape? Match(ExactDatumGeometry geometry,RigidTransform3d world,DrawingProjectionAxes axes,ImmutableArray<Point2d> points,double tolerance)
    {
        var p=world.Apply(geometry.Point);var axis=world.Rotation.Rotate(geometry.Direction).Normalized();
        double along=Math.Abs(axis.Dot(axes.Direction)),depth=p.Dot(axes.Direction),r=geometry.Radius;
        var c=axes.Project(p);var a=axes.Project(axis);double length=double.Hypot(a.X,a.Y);
        var a2=length<1e-12?new Point2d(1,0):new Point2d(a.X/length,a.Y/length);var n2=new Point2d(-a2.Y,a2.X);
        double Across(Point2d s)=>(s.X-c.X)*n2.X+(s.Y-c.Y)*n2.Y;double Along(Point2d s)=>(s.X-c.X)*a2.X+(s.Y-c.Y)*a2.Y;
        bool OnCircle()=>points.Length>=3&&points.All(s=>Math.Abs(double.Hypot(s.X-c.X,s.Y-c.Y)-r)<=tolerance);
        switch(geometry.Kind)
        {
            case ExactDatumKind.Plane:
                // The plane's normal lies in the page: the plane is the line square to it.
                if(along>1e-6||!points.All(s=>Math.Abs(Along(s))<=tolerance))return null;
                return new(ShapeKind.Line,true,c,n2,0,depth);
            case ExactDatumKind.Cylinder:
                if(along>1-1e-9)return OnCircle()?new(ShapeKind.Circle,true,c,default,r,depth):null;
                if(along>1e-9)return null;
                double side=Math.Sign(Across(points[0]));
                return side!=0&&points.All(s=>Math.Abs(Math.Abs(Across(s))-r)<=tolerance&&Math.Sign(Across(s))==side)?new(ShapeKind.Outlines,true,c,a2,r,depth):null;
            case ExactDatumKind.Circle:
                if(along>1-1e-9)return OnCircle()?new(ShapeKind.Circle,false,c,default,r,depth):null;
                if(along>1e-9)return null;
                // Seen from the side a circle is the segment square to its axis, as wide as the circle.
                return points.All(s=>Math.Abs(Along(s))<=tolerance&&Math.Abs(Across(s))<=r+tolerance)?new(ShapeKind.Segment,false,c,n2,r,depth):null;
            default:return null;
        }
    }
}

/// <summary>The analytic faces and circles of each body revision, asked of the kernel once while picks are made on a sheet.</summary>
public sealed class DrawingDatumSlotCache
{
    private readonly Dictionary<(FeatureId,GeometryRevisionId),IReadOnlyList<DatumSourceSlot>> slots=[];
    public async Task<IReadOnlyList<DatumSourceSlot>> GetAsync(IDatumGeometryResolver resolver,DocumentSnapshot document,FeatureId feature,
        GeometryRevisionId revision,IAssetStore assets,CancellationToken token)
    {
        if(slots.TryGetValue((feature,revision),out var known))return known;
        var found=new List<DatumSourceSlot>();
        for(int offset=0,total=1;offset<total&&offset<DrawingSheetPicks.TopologyLimit;offset+=50)
        {
            var page=await resolver.InspectDatumSourcesAsync(document,feature,revision,assets,offset,50,token).ConfigureAwait(false);
            total=page.Total;found.AddRange(page.Items);
        }
        if(slots.Count>=64)slots.Clear();
        return slots[(feature,revision)]=found;
    }
}
