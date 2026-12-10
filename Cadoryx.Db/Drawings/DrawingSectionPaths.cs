using System.Collections.Immutable;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-10: how the cutting line of a section runs when it is not straight (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
public enum DrawingSectionPathKind { Stepped=0,Aligned=1 }

/// <summary>
/// The cutting line of a stepped or an aligned section, drawn on its parent view. <see cref="Points"/> are its corners in model
/// coordinates, on the plane through the origin square to <see cref="Direction"/> (the way the parent is seen), so the cut needs nothing
/// of the parent. A stepped line alternates cutting segments with steps square to them (cut, step, cut, ...); each cutting segment cuts
/// only across its own band and every cut is moved onto the plane of the first. An aligned line is two segments meeting at the centre; the
/// cut along the second is turned about the axis through the centre (along <see cref="Direction"/>) into the plane of the first.
/// </summary>
public sealed record DrawingSectionPath(DrawingSectionPathKind Kind,Vector3d Direction,ImmutableArray<Vector3d> Points)
{
    public const int MaximumPoints=64;
    public bool Equals(DrawingSectionPath? other)=>other is not null&&Kind==other.Kind&&Direction==other.Direction&&
        Points.IsDefault==other.Points.IsDefault&&(Points.IsDefault||Points.SequenceEqual(other.Points));
    public override int GetHashCode()=>HashCode.Combine(Kind,Direction,Points.IsDefault?0:Points.Length);
}

/// <summary>Which part of an aligned section a face is drawn on: the part kept in place, the part turned, both alike (a face the turn
/// does not move), or the bend, where neither can be told.</summary>
public enum DrawingTurnSide { Kept,Invariant,Turned,OnBend }

/// <summary>
/// 2026-12-10: the geometry of stepped and aligned sections (ISO 128-44, ASME Y14.3), shared by the commands, the kernel and the page.
/// A stepped section is the cut of each band moved square to the planes onto the plane of the first cutting segment: all planes are
/// parallel, so the view projects as a straight section does and sizes, picks and annotations need nothing more. An aligned section
/// turns the cut along its second segment about the axis through the centre; a face on the turned part is measured where it is drawn
/// (see <see cref="Placement"/>), annotations and hole tables are kept off it (see <see cref="IsTurned"/>).
/// </summary>
public static class DrawingSectionPaths
{
    /// <summary>How far from square a step may be, and from straight a cutting segment, in radians.</summary>
    private const double Square=1e-6;
    /// <summary>A cutting segment of a stepped line: its plane's offset along the normal and its stretch along the line (infinite at the two ends).</summary>
    public readonly record struct Band(double OffsetMm,double From,double To);
    /// <summary>The turn of an aligned section: about <see cref="Axis"/> through <see cref="Centre"/> by <see cref="AngleRad"/>, taking
    /// <see cref="Turned"/> (the second segment's way from the centre) onto the way opposite <see cref="Kept"/> (the first segment's).</summary>
    public readonly record struct Turn(Vector3d Centre,Vector3d Axis,Vector3d Kept,Vector3d Turned,double AngleRad)
    {
        public RigidTransform3d Transform(){var q=Quaterniond.FromAxisAngle(Axis,AngleRad);return new(Centre-q.Rotate(Centre),q);}
    }

    /// <summary>
    /// The path of <paramref name="corners"/> (projection coordinates of <paramref name="parent"/>), its cutting normal towards
    /// <paramref name="viewer"/> (a way across the first segment, the side the section is seen from) and the offset of the first segment's
    /// plane; refused with the reason when the line cannot cut exactly.
    /// </summary>
    public static (DrawingSectionPath Path,Vector3d Normal,double OffsetMm) Create(TechnicalDrawingView parent,DrawingSectionPathKind kind,
        IReadOnlyList<Point2d> corners,Point2d viewer)
    {
        if(!Enum.IsDefined(kind))throw CadMessage.Failure("Db.InvalidSectionPath","Invalid stepped or aligned cutting line.");
        if(corners.Count<3)throw CadMessage.Failure(kind==DrawingSectionPathKind.Stepped?"Db.SectionPathSteppedShape":"Db.SectionPathAlignedShape",
            kind==DrawingSectionPathKind.Stepped?"A stepped cutting line runs cut, step, cut: it starts and ends with a cutting segment.":
                "An aligned cutting line is two segments meeting at the centre.");
        var (normal,offset)=DrawingSectionLines.Plane(parent,corners[0],corners[1],viewer);
        var axes=DrawingProjectionAxes.Of(parent);
        var path=new DrawingSectionPath(kind,axes.Direction,[..corners.Select(axes.Unproject)]);
        Check(path,normal,offset);
        return(path,normal,offset);
    }

    /// <summary>Refuses, with the reason, a path that does not cut exactly with this normal and offset (the plane of its first segment).</summary>
    public static void Check(DrawingSectionPath path,Vector3d normal,double offset)
    {
        var points=path.Points;var direction=path.Direction;
        if(!Enum.IsDefined(path.Kind)||points.IsDefault||points.Length is <3 or >DrawingSectionPath.MaximumPoints||
           !double.IsFinite(direction.Length)||Math.Abs(direction.Length-1)>1e-8||!double.IsFinite(offset)||Math.Abs(offset)>1e9||
           points.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)||!double.IsFinite(p.Z)||p.Length>1e9||Math.Abs(p.Dot(direction))>1e-6*Math.Max(1,p.Length)))
            throw CadMessage.Failure("Db.InvalidSectionPath","Invalid stepped or aligned cutting line.");
        double size=Math.Max(1,points.Max(p=>p.Length));
        for(int i=1;i<points.Length;i++)
            if((points[i]-points[i-1]).Length<=1e-9*size)
                throw CadMessage.Failure("Db.SectionPathSegmentTooShort","Every segment of the cutting line needs two different points.");
        var along=(points[1]-points[0]).Normalized();
        if(Math.Abs(normal.Length-1)>1e-8||Math.Abs(normal.Dot(direction))>1e-8||Math.Abs(normal.Dot(along))>1e-8||
           Math.Abs(normal.Dot(points[0])-offset)>1e-6*size)
            throw CadMessage.Failure("Db.SectionPathPlaneMismatch","The cutting plane does not run along the first segment of the cutting line.");
        if(path.Kind==DrawingSectionPathKind.Stepped)
        {
            if(points.Length<4||points.Length%2!=0)
                throw CadMessage.Failure("Db.SectionPathSteppedShape","A stepped cutting line runs cut, step, cut: it starts and ends with a cutting segment.");
            for(int i=1;i<points.Length-1;i++)
            {
                var way=(points[i+1]-points[i]).Normalized();double dot=way.Dot(along);
                if(i%2==1)
                {
                    if(Math.Abs(dot)>Square)throw CadMessage.Failure("Db.SectionPathStepNotSquare","Each step of a stepped cutting line must be square to its cutting segments.");
                }
                else if(dot<-1+Square)throw CadMessage.Failure("Db.SectionPathFoldsBack","The segments of the cutting line cross or fold back.");
                else if(dot<1-Square*Square/2)throw CadMessage.Failure("Db.SectionPathStepNotSquare","Each step of a stepped cutting line must be square to its cutting segments.");
            }
        }
        else
        {
            if(points.Length!=3)throw CadMessage.Failure("Db.SectionPathAlignedShape","An aligned cutting line is two segments meeting at the centre.");
            var kept=(points[0]-points[1]).Normalized();var turned=(points[2]-points[1]).Normalized();
            double angle=Math.Acos(Math.Clamp(kept.Dot(turned),-1,1));
            if(angle<Square||angle>Math.PI-Square)
                throw CadMessage.Failure("Db.SectionPathAlignedAngle","The two segments of an aligned cutting line must meet at an angle, not at 0° or 180°.");
        }
    }

    /// <summary>The cutting segments of a stepped path, the first on the plane at <paramref name="offset"/>; each band ends at the middle of its steps.</summary>
    public static ImmutableArray<Band> Bands(DrawingSectionPath path,Vector3d normal,double offset)
    {
        if(path.Kind!=DrawingSectionPathKind.Stepped)throw CadMessage.Failure("Db.InvalidSectionPath","Invalid stepped or aligned cutting line.");
        var points=path.Points;var along=(points[1]-points[0]).Normalized();int cuts=points.Length/2;
        var bands=ImmutableArray.CreateBuilder<Band>(cuts);
        double Step(int k)=>along.Dot(points[2*k+1]+points[2*k+2])/2;
        for(int k=0;k<cuts;k++)
            bands.Add(new(k==0?offset:normal.Dot(points[2*k]+points[2*k+1])/2,k==0?double.NegativeInfinity:Step(k-1),k==cuts-1?double.PositiveInfinity:Step(k)));
        return bands.MoveToImmutable();
    }

    /// <summary>The way along the cutting segments of a stepped path (or the first segment of an aligned one).</summary>
    public static Vector3d Along(DrawingSectionPath path)=>(path.Points[1]-path.Points[0]).Normalized();

    /// <summary>The turn of an aligned path.</summary>
    public static Turn TurnOf(DrawingSectionPath path)
    {
        if(path.Kind!=DrawingSectionPathKind.Aligned)throw CadMessage.Failure("Db.InvalidSectionPath","Invalid stepped or aligned cutting line.");
        var centre=path.Points[1];var axis=path.Direction;
        var kept=(path.Points[0]-centre).Normalized();var turned=(path.Points[2]-centre).Normalized();
        var target=kept*-1;
        return new(centre,axis,kept,turned,Math.Atan2(axis.Dot(turned.Cross(target)),turned.Dot(target)));
    }

    /// <summary>The turn of <paramref name="view"/> when it is an aligned section, else null.</summary>
    public static Turn? TurnOf(TechnicalDrawingView view)=>view.SectionPath is {Kind:DrawingSectionPathKind.Aligned} path?TurnOf(path):null;

    /// <summary>
    /// Where <paramref name="datum"/> is drawn in an aligned section: a face the turn does not move (a plane square to the axis, a round
    /// face about the axis) alike on both parts, any other face on the part its point lies nearer, and on neither when that cannot be told.
    /// </summary>
    public static DrawingTurnSide Side(Turn turn,AssemblyDatumReference datum,RigidTransform3d world)
    {
        var point=world.Apply(datum.LocalPoint);var axis=world.Rotation.Rotate(datum.LocalAxis).Normalized();
        double tolerance=1e-7*Math.Max(1,Math.Max(point.Length,turn.Centre.Length));
        var off=point-turn.Centre;off=off-turn.Axis*off.Dot(turn.Axis);
        bool parallel=Math.Abs(axis.Dot(turn.Axis))>=1-1e-9,onAxis=off.Length<=tolerance;
        bool invariant=datum.Geometry switch
        {
            AssemblyDatumGeometry.PlaneFace=>parallel,
            AssemblyDatumGeometry.SphereFace=>onAxis,
            _=>parallel&&onAxis
        };
        return invariant?DrawingTurnSide.Invariant:Side(turn,off,tolerance);
    }

    private static DrawingTurnSide Side(Turn turn,Vector3d off,double tolerance)
    {
        if(off.Length<=tolerance)return DrawingTurnSide.OnBend;
        var way=off.Normalized();
        double kept=Math.Acos(Math.Clamp(way.Dot(turn.Kept),-1,1)),turned=Math.Acos(Math.Clamp(way.Dot(turn.Turned),-1,1));
        return Math.Abs(kept-turned)<=1e-9?DrawingTurnSide.OnBend:turned<kept?DrawingTurnSide.Turned:DrawingTurnSide.Kept;
    }

    /// <summary>
    /// The placement of <paramref name="datum"/> as <paramref name="view"/> draws it: its occurrence's <paramref name="world"/> placement,
    /// turned on the turned part of an aligned section, so a size is measured where it is drawn. Refused on the bend.
    /// </summary>
    public static RigidTransform3d Placement(TechnicalDrawingView view,AssemblyDatumReference datum,RigidTransform3d world)
    {
        if(TurnOf(view) is not {} turn)return world;
        return Side(turn,datum,world) switch
        {
            DrawingTurnSide.Turned=>turn.Transform()*world,
            DrawingTurnSide.OnBend=>throw CadMessage.Failure("Db.SectionDatumOnBend","This face lies on the bend of the aligned section, where it cannot be told which part draws it; pick it in another view."),
            _=>world
        };
    }

    /// <summary>Where a size's leader or extension line meets <paramref name="datum"/>: as <see cref="Placement"/>, kept in place on the bend (a stale size).</summary>
    public static RigidTransform3d Shown(TechnicalDrawingView view,AssemblyDatumReference datum,RigidTransform3d world)=>
        TurnOf(view) is {} turn&&Side(turn,datum,world)==DrawingTurnSide.Turned?turn.Transform()*world:world;

    /// <summary>
    /// Whether the model point <paramref name="world"/> lies on the turned part of the aligned section <paramref name="view"/> (or on its
    /// bend): annotations and hole tables are not placed there.
    /// </summary>
    public static bool IsTurned(TechnicalDrawingView view,Vector3d world)
    {
        if(TurnOf(view) is not {} turn)return false;
        var off=world-turn.Centre;off=off-turn.Axis*off.Dot(turn.Axis);
        return Side(turn,off,1e-7*Math.Max(1,Math.Max(world.Length,turn.Centre.Length)))!=DrawingTurnSide.Kept;
    }

    /// <summary>
    /// The cutting line of <paramref name="section"/> on <paramref name="parent"/> in the parent's projection coordinates, its two end
    /// segments reaching a little past the parent's drawing, and the way the section is seen at each end (unit steps); null when the
    /// parent no longer looks along the line's direction.
    /// </summary>
    public static (ImmutableArray<Point2d> Points,Point2d FirstSight,Point2d LastSight)? Line(TechnicalDrawingView parent,TechnicalDrawingView section)
    {
        if(section.SectionPath is not {} path||section.SectionNormal is not {} normal||parent.Strokes.IsDefaultOrEmpty||
           parent.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric)return null;
        var axes=DrawingProjectionAxes.Of(parent);
        if(axes.Direction.Dot(path.Direction)<1-1e-9)return null;
        var points=path.Points.Select(axes.Project).ToArray();
        var drawn=parent.Strokes.SelectMany(s=>s.Points).ToArray();double reach=6/Math.Max(parent.Scale,1e-9);
        Point2d Reach(Point2d end,Point2d inner)
        {
            double dx=end.X-inner.X,dy=end.Y-inner.Y,length=double.Hypot(dx,dy);dx/=length;dy/=length;
            double far=Math.Max(length,drawn.Max(p=>(p.X-inner.X)*dx+(p.Y-inner.Y)*dy)+reach);
            return new(inner.X+dx*far,inner.Y+dy*far);
        }
        points[0]=Reach(points[0],points[1]);points[^1]=Reach(points[^1],points[^2]);
        Point2d Sight(Vector3d across){var p=axes.Project(across);double length=double.Hypot(p.X,p.Y);return new(-p.X/length,-p.Y/length);}
        var last=path.Kind==DrawingSectionPathKind.Aligned?Quaterniond.FromAxisAngle(path.Direction,-TurnOf(path).AngleRad).Rotate(normal):normal;
        return([..points],Sight(normal),Sight(last));
    }

    /// <summary>
    /// Draws the cutting line of a stepped or aligned section on its parent (ISO 128-44): a thin chain line along every segment, thick at
    /// the ends and at every bend, arrows square to the end segments the way the section is seen, and the section's letter at both ends.
    /// </summary>
    internal static void AddCuttingLine(TechnicalDrawingView parent,TechnicalDrawingView section,DrawingViewMap map,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        if(Line(parent,section) is not {} line)return;
        var page=line.Points.Select(map.ToPage).ToArray();
        static Point2d Unit(Point2d from,Point2d to){double dx=to.X-from.X,dy=to.Y-from.Y,length=double.Hypot(dx,dy);return length<1e-9?default:new(dx/length,dy/length);}
        for(int i=1;i<page.Length;i++)lines.Add(new(page[i-1],page[i],false,.18,true));
        // Thick at every change of direction, a little along both segments.
        for(int i=1;i<page.Length-1;i++)
            foreach(var next in new[]{page[i-1],page[i+1]})
            {
                var way=Unit(page[i],next);double length=Math.Min(3,double.Hypot(next.X-page[i].X,next.Y-page[i].Y)/2);
                lines.Add(new(page[i],new(page[i].X+way.X*length,page[i].Y+way.Y*length),false,.5));
            }
        string letter=DrawingSectionLines.Letter(section.Name);
        // The page runs down where the projection runs up.
        foreach(var (end,inner,sight) in new[]{(page[0],page[1],line.FirstSight),(page[^1],page[^2],line.LastSight)})
        {
            var inward=Unit(end,inner);var down=new Point2d(sight.X,-sight.Y);
            lines.Add(new(end,new(end.X+inward.X*5,end.Y+inward.Y*5),false,.5));
            var tip=new Point2d(end.X+down.X*7,end.Y+down.Y*7);lines.Add(new(end,tip,false,.25));
            foreach(var turn in new[]{.42,-.42})
            {
                double c=Math.Cos(turn),s=Math.Sin(turn);var back=new Point2d(-down.X,-down.Y);
                lines.Add(new(tip,new(tip.X+(back.X*c-back.Y*s)*2.5,tip.Y+(back.X*s+back.Y*c)*2.5),false,.25));
            }
            labels.Add(new(new(tip.X+down.X*2-1.5,tip.Y+down.Y*2+1.5),letter,3.5));
        }
    }
}
