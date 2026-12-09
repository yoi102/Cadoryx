using System.Collections.Immutable;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db;

/// <summary>
/// 2026-12-09 (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, how datums attach): what a datum built from references is built on.
/// Datum planes, axes and points and the three base planes are followed through their own revisions, sketch points and curves through
/// their sketch, and model vertices, edges and faces through the exact topology of the feature revision they were picked on.
/// </summary>
public enum DatumRefKind { DatumPoint=0, DatumAxis=1, DatumPlane=2, BasisPlane=3, SketchPoint=4, SketchCurve=5, ModelVertex=6, ModelEdge=7, ModelFace=8, Fixed=9 }

/// <summary>One reference of a datum construction. A fixed point is a point picked on a face (where a tangent plane touches it).</summary>
public sealed record DatumGeometryRef(DatumRefKind Kind,Guid? Datum=null,DocumentWorkPlaneKind Basis=DocumentWorkPlaneKind.XY,
    SketchId? Sketch=null,SketchEntityId? Entity=null,ExactDatumGeometry? Model=null,Vector3d Fixed=default)
{
    public static DatumGeometryRef OfDatum(DatumRefKind kind,Guid id)=>new(kind,Datum:id);
    public static DatumGeometryRef OfBasis(DocumentWorkPlaneKind basis)=>new(DatumRefKind.BasisPlane,Basis:basis);
    public static DatumGeometryRef OfSketch(DatumRefKind kind,SketchId sketch,SketchEntityId entity)=>new(kind,Sketch:sketch,Entity:entity);
    public static DatumGeometryRef OfModel(ExactDatumGeometry model)=>new(model.Kind switch
        {ExactDatumKind.Vertex=>DatumRefKind.ModelVertex,ExactDatumKind.Line or ExactDatumKind.Circle or ExactDatumKind.Curve=>DatumRefKind.ModelEdge,_=>DatumRefKind.ModelFace},Model:model);
    public static DatumGeometryRef At(Vector3d point)=>new(DatumRefKind.Fixed,Fixed:point);
    public void Validate()
    {
        bool datum=Kind is DatumRefKind.DatumPoint or DatumRefKind.DatumAxis or DatumRefKind.DatumPlane,sketch=Kind is DatumRefKind.SketchPoint or DatumRefKind.SketchCurve,
            model=Kind is DatumRefKind.ModelVertex or DatumRefKind.ModelEdge or DatumRefKind.ModelFace;
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Basis)||Basis==DocumentWorkPlaneKind.Custom||datum!=(Datum is not null)||Datum==Guid.Empty||
            sketch!=(Sketch is not null)||sketch!=(Entity is not null)||Sketch?.Value==Guid.Empty||Entity?.Value==Guid.Empty||model!=(Model is not null)||
            Kind!=DatumRefKind.BasisPlane&&Basis!=DocumentWorkPlaneKind.XY||Kind!=DatumRefKind.Fixed&&Fixed!=Vector3d.Zero)
            throw CadMessage.Failure("Db.InvalidDatumReference","Invalid datum reference.");
        DatumConstructions.Coordinate(Fixed);
        if(Model is {} m)
        {
            m.Validate();
            if(!m.Reference||Kind!=OfModel(m).Kind)throw CadMessage.Failure("Db.InvalidDatumReference","Invalid datum reference.");
        }
    }
    /// <summary>A point given by itself (not a curve or a face).</summary>
    public bool IsPoint=>Kind is DatumRefKind.DatumPoint or DatumRefKind.SketchPoint or DatumRefKind.ModelVertex or DatumRefKind.Fixed;
    /// <summary>A plane given by itself: a datum or base plane or a planar model face.</summary>
    public bool IsPlane=>Kind is DatumRefKind.DatumPlane or DatumRefKind.BasisPlane||Kind==DatumRefKind.ModelFace&&Model!.Kind==ExactDatumKind.Plane;
    /// <summary>A model face round an axis (cylinder or cone).</summary>
    public bool IsRoundFace=>Kind==DatumRefKind.ModelFace&&Model!.Kind is ExactDatumKind.Cylinder or ExactDatumKind.Cone;
    public bool IsFace=>Kind==DatumRefKind.ModelFace;
    /// <summary>A straight line given by itself; a sketch curve may be one too, which is known only from the sketch.</summary>
    public bool IsStraight=>Kind==DatumRefKind.DatumAxis||Kind==DatumRefKind.ModelEdge&&Model!.Kind==ExactDatumKind.Line;
    public bool IsCurve=>Kind is DatumRefKind.DatumAxis or DatumRefKind.SketchCurve or DatumRefKind.ModelEdge;
    /// <summary>Model topology the code evaluates only natively (a freeform edge or face).</summary>
    public bool IsFreeform=>Model?.Kind is ExactDatumKind.Curve or ExactDatumKind.Surface;
}

/// <summary>What a datum is built as from its references (SOLIDWORKS' plane, axis and point PropertyManagers).</summary>
public enum DatumConstructionKind
{
    ThreePoints=0, LinePoint=1, ParallelPoint=2, NormalToLine=3, TangentAtPoint=4, TangentParallel=5, TangentAngle=6, NormalToCurve=7,
    AlongLine=20, PointNormal=21,
    OnCurve=40, FaceCenter=41, Projection=42, Intersection=43
}
public enum DatumConstructionTarget { Plane=0, Axis=1, Point=2 }
/// <summary>Where on a curve: an end, a distance from either end, a ratio of its length from the start, or at a point given as the second reference.</summary>
public enum DatumCurvePosition { Start=0, End=1, DistanceFromStart=2, DistanceFromEnd=3, Ratio=4, Point=5 }
/// <summary>The point and direction the kernel found for a construction on freeform or bounded model topology (before Reverse).</summary>
public sealed record DatumNativeEvaluation(Vector3d Point,Vector3d Direction)
{
    public void Validate(){DatumConstructions.Coordinate(Point);Direction.Validate();if(Math.Abs(Direction.Length-1)>1e-9)throw CadMessage.Failure("Db.InvalidDatumReference","Invalid datum reference.");}
}
/// <summary>
/// A datum built from references. <see cref="Value"/> is the angle (radians) of a tangent plane about its axis, or the distance (mm) or
/// ratio along a curve; <see cref="Reverse"/> turns a plane over; <see cref="Alternate"/> takes the other of two tangent planes.
/// </summary>
public sealed record DatumConstruction(DatumConstructionKind Kind,ImmutableArray<DatumGeometryRef> References,double Value=0,
    DatumCurvePosition Position=DatumCurvePosition.Start,bool Reverse=false,bool Alternate=false)
{
    public DatumNativeEvaluation? Native {get;init;}
    public DatumConstructionTarget Target=>DatumReferences.TargetOf(Kind);
    public bool Equals(DatumConstruction? other)=>other is not null&&Kind==other.Kind&&References.SequenceEqual(other.References)&&Value.Equals(other.Value)&&
        Position==other.Position&&Reverse==other.Reverse&&Alternate==other.Alternate&&Equals(Native,other.Native);
    public override int GetHashCode()=>HashCode.Combine(Kind,References.Length,Value,Position,Reverse,Alternate,Native);
    public void Validate()
    {
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Position)||References.IsDefault||References.Length is <1 or >3||!double.IsFinite(Value))
            throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.");
        foreach(var r in References)(r??throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.")).Validate();
        Native?.Validate();
        var refs=References;bool curvePosition=Kind is DatumConstructionKind.NormalToCurve or DatumConstructionKind.OnCurve;
        bool shape=Kind switch
        {
            DatumConstructionKind.ThreePoints=>refs.Length==3&&refs.All(r=>r.IsPoint),
            DatumConstructionKind.LinePoint=>refs.Length==2&&refs[0].IsCurve&&refs[1].IsPoint,
            DatumConstructionKind.ParallelPoint=>refs.Length==2&&refs[0].IsPlane&&refs[1].IsPoint,
            DatumConstructionKind.NormalToLine=>refs.Length is 1 or 2&&refs[0].IsCurve&&(refs.Length==1||refs[1].IsPoint),
            DatumConstructionKind.TangentAtPoint=>refs.Length==2&&refs[0].IsRoundFace&&refs[1].IsPoint,
            DatumConstructionKind.TangentParallel or DatumConstructionKind.TangentAngle=>refs.Length==2&&refs[0].IsRoundFace&&refs[1].IsPlane,
            DatumConstructionKind.NormalToCurve or DatumConstructionKind.OnCurve=>refs[0].IsCurve&&(Position==DatumCurvePosition.Point?refs.Length==2&&refs[1].IsPoint:refs.Length==1),
            DatumConstructionKind.AlongLine=>refs.Length==1&&refs[0].IsCurve,
            DatumConstructionKind.PointNormal=>refs.Length==2&&refs[0].IsPoint&&(refs[1].IsPlane||refs[1].IsFace),
            DatumConstructionKind.FaceCenter=>refs.Length==1&&refs[0].IsFace,
            DatumConstructionKind.Projection=>refs.Length==2&&refs[0].IsPoint&&(refs[1].IsPlane||refs[1].IsFace),
            DatumConstructionKind.Intersection=>refs.Length==2&&refs[0].IsCurve&&(refs[1].IsPlane||refs[1].IsFace),
            _=>false
        };
        bool value=Kind==DatumConstructionKind.TangentAngle?Math.Abs(Value)<=20*Math.PI:
            curvePosition&&Position is DatumCurvePosition.DistanceFromStart or DatumCurvePosition.DistanceFromEnd?Value is >=0 and <=1_000_000:
            curvePosition&&Position==DatumCurvePosition.Ratio?Value is >=0 and <=1:Value==0;
        if(!shape||!value||!curvePosition&&Position!=DatumCurvePosition.Start||Kind==DatumConstructionKind.OnCurve&&Position==DatumCurvePosition.Point||
            Target!=DatumConstructionTarget.Plane&&Reverse||Kind!=DatumConstructionKind.TangentParallel&&Alternate||Kind==DatumConstructionKind.FaceCenter&&Native is null)
            throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.");
        if(DatumReferences.NeedsNative(this)&&!refs.All(r=>r.Kind is DatumRefKind.ModelVertex or DatumRefKind.ModelEdge or DatumRefKind.ModelFace or DatumRefKind.Fixed))
            throw CadMessage.Failure("Db.DatumFreeformNeedsModelOnly","A datum on a freeform or curved model edge or face can only be built with other model vertices, edges and faces: the code cannot follow a moving datum or sketch over such geometry.");
    }
}
/// <summary>A construction worked out: the point, the direction (a plane's normal, an axis' direction) and a plane's in-plane X direction.</summary>
public sealed record DatumConstructionResult(Vector3d Point,Vector3d Direction,Vector3d U,ImmutableArray<Guid> Revisions);

public static class DatumReferences
{
    public static DatumConstructionTarget TargetOf(DatumConstructionKind kind)=>(int)kind<20?DatumConstructionTarget.Plane:(int)kind<40?DatumConstructionTarget.Axis:DatumConstructionTarget.Point;
    public static IEnumerable<DatumConstructionKind> KindsOf(DatumConstructionTarget target)=>Enum.GetValues<DatumConstructionKind>().Where(k=>TargetOf(k)==target);
    /// <summary>
    /// The kernel works the construction out (and keeps its answer, checked again when the file opens) when it needs the native shape: a
    /// freeform edge or face, the centre of a face, a point projected on or a line meeting a curved face, a round or freeform edge meeting a face.
    /// </summary>
    public static bool NeedsNative(DatumConstruction c)
    {
        var r=c.References;
        if(r.IsDefaultOrEmpty)return false;
        if(r.Any(x=>x.IsFreeform)||c.Kind==DatumConstructionKind.FaceCenter)return true;
        if(r.Length<2)return false;
        return c.Kind switch
        {
            DatumConstructionKind.PointNormal or DatumConstructionKind.Projection=>r[1].IsFace&&!r[1].IsPlane,
            DatumConstructionKind.Intersection=>r[1].IsFace&&!r[1].IsPlane||r[0].Kind==DatumRefKind.ModelEdge&&r[0].Model!.Kind!=ExactDatumKind.Line,
            _=>false
        };
    }
    /// <summary>The kinds that can be built from these references, the most likely first (as SOLIDWORKS infers them from its first, second and third references).</summary>
    public static ImmutableArray<DatumConstructionKind> Infer(DatumConstructionTarget target,IReadOnlyList<DatumGeometryRef> refs)
    {
        var kinds=ImmutableArray.CreateBuilder<DatumConstructionKind>();
        foreach(var kind in Preferred(target))
        {
            var position=kind is DatumConstructionKind.NormalToCurve&&refs.Count==2?DatumCurvePosition.Point:DatumCurvePosition.Start;
            var native=NeedsNative(new DatumConstruction(kind,[..refs]))?new DatumNativeEvaluation(Vector3d.Zero,Vector3d.UnitZ):null;
            try{new DatumConstruction(kind,[..refs],Position:position){Native=native}.Validate();kinds.Add(kind);}
            catch(CadValidationException){}
        }
        return kinds.ToImmutable();
    }
    private static IEnumerable<DatumConstructionKind> Preferred(DatumConstructionTarget target)=>target switch
    {
        DatumConstructionTarget.Plane=>[DatumConstructionKind.ThreePoints,DatumConstructionKind.LinePoint,DatumConstructionKind.ParallelPoint,DatumConstructionKind.TangentAtPoint,
            DatumConstructionKind.TangentParallel,DatumConstructionKind.TangentAngle,DatumConstructionKind.NormalToCurve,DatumConstructionKind.NormalToLine],
        DatumConstructionTarget.Axis=>[DatumConstructionKind.AlongLine,DatumConstructionKind.PointNormal],
        _=>[DatumConstructionKind.Projection,DatumConstructionKind.Intersection,DatumConstructionKind.FaceCenter,DatumConstructionKind.OnCurve]
    };
    /// <summary>Model topology a construction holds, confirmed against its original asset like every exact datum source.</summary>
    public static IEnumerable<ExactDatumGeometry> ModelSources(DatumConstruction? c)=>c is null?[]:c.References.Select(r=>r.Model).OfType<ExactDatumGeometry>();
    public static IEnumerable<DatumConstruction> Constructions(DatumBook book)=>book.Planes.Values.Select(p=>p.Primary.Construction)
        .Concat(book.Axes.Values.Select(a=>a.Construction)).Concat(book.Points.Values.Select(p=>p.Construction)).OfType<DatumConstruction>();
    public static bool UsesConstructions(DatumBook book)=>Constructions(book).Any();
    public static bool UsesSketches(DocumentSnapshot doc)=>Constructions(doc.Datums).Any(c=>c.References.Any(r=>r.Sketch is not null));
    /// <summary>The features built (through datums and sketches) on any of these datums or sketches.</summary>
    public static IReadOnlyList<FeatureId> FeaturesUsing(DocumentSnapshot doc,IReadOnlySet<Guid> datums,IReadOnlySet<SketchId> sketches)
    {
        var nodes=DatumPlanes.DependencyNodes(doc);var memo=new Dictionary<(char,Guid),bool>();
        bool Reaches((char,Guid) key)
        {
            if(memo.TryGetValue(key,out var known))return known;
            memo[key]=false;
            bool hit=key.Item1=='D'&&datums.Contains(key.Item2)||key.Item1=='S'&&sketches.Contains(new(key.Item2))||
                nodes.TryGetValue(key,out var deps)&&deps.Any(Reaches);
            return memo[key]=hit;
        }
        return doc.Features.Keys.Where(id=>nodes.TryGetValue(('F',id.Value),out var deps)&&deps.Any(Reaches)).ToArray();
    }
    internal static void AddDependencies(DocumentSnapshot doc,DefinitionId owner,DatumConstruction c,List<(char,Guid)> deps,Action<Guid,DefinitionId,char> reference)
    {
        foreach(var r in c.References)
        {
            if(r.Datum is {} id){reference(id,owner,r.Kind switch{DatumRefKind.DatumPoint=>'T',DatumRefKind.DatumAxis=>'A',_=>'P'});deps.Add(('D',id));}
            // A deleted sketch or feature leaves the datum frozen (with its reason) instead of breaking the dependency graph.
            if(r.Sketch is {} sketch&&doc.Sketches.ContainsKey(sketch))deps.Add(('S',sketch.Value));
            if(r.Model is {} model&&doc.Features.ContainsKey(model.Selection.FeatureId))deps.Add(('F',model.Selection.FeatureId.Value));
        }
    }

    // --- Evaluation --------------------------------------------------------------------------------------------------------------

    private abstract record Geo;
    private sealed record PointGeo(Vector3d P):Geo;
    private sealed record PlaneGeo(Vector3d O,Vector3d N,Vector3d? U):Geo;
    /// <summary>A straight line from <paramref name="A"/>; an axis has no ends.</summary>
    private sealed record LineGeo(Vector3d A,Vector3d D,double Length,bool Bounded):Geo;
    /// <summary>An arc round <paramref name="N"/> from the direction <paramref name="E1"/> through <paramref name="Sweep"/> radians.</summary>
    private sealed record ArcGeo(Vector3d C,Vector3d N,double R,Vector3d E1,double Sweep):Geo;
    /// <summary>A cylinder (<paramref name="Angle"/> 0) or cone round the axis through <paramref name="A"/>, of radius <paramref name="R"/> there.</summary>
    private sealed record RoundGeo(Vector3d A,Vector3d D,double R,double Angle):Geo;
    private sealed record NativeGeo:Geo;

    private static DatumSourceUnavailableException Unavailable(string key,string text)=>new(key,text);
    /// <summary>Works a construction out from its references now; a reference that has gone or changed, or geometry that gives no answer, freezes the datum with its reason.</summary>
    public static DatumConstructionResult Evaluate(DocumentSnapshot doc,DefinitionId owner,DatumConstruction c)
    {
        c.Validate();var revisions=ImmutableArray.CreateBuilder<Guid>();
        var geos=c.References.Select(r=>Resolve(doc,owner,r,revisions)).ToArray();
        var result=NeedsNative(c)?FromNative(c):Analytic(c,geos);
        var normal=result.Direction.Normalized();if(c.Reverse)normal=normal*-1;
        DatumConstructions.Coordinate(result.Point);
        return result with{Direction=normal,Revisions=[..revisions.Distinct()]};
    }
    private static DatumConstructionResult FromNative(DatumConstruction c)
    {
        var native=c.Native??throw CadMessage.Failure("Db.DatumNativeEvaluationMissing","This datum needs its geometry worked out by the kernel. Build it again with the datum tool.");
        return new(native.Point,native.Direction,Perpendicular(native.Direction),[]);
    }
    private static Geo Resolve(DocumentSnapshot doc,DefinitionId owner,DatumGeometryRef r,ImmutableArray<Guid>.Builder revisions)
    {
        switch(r.Kind)
        {
            case DatumRefKind.BasisPlane:{var basis=new DocumentWorkPlaneSettings(r.Basis);return new PlaneGeo(basis.Origin,basis.Normal,basis.Rotation.Rotate(new(1,0,0)));}
            case DatumRefKind.Fixed:return new PointGeo(r.Fixed);
            case DatumRefKind.DatumPoint:
            {
                if(!doc.Datums.Points.TryGetValue(r.Datum!.Value,out var p)||p.PartId!=owner)throw Unavailable("Db.DatumReferenceDatumGone","A datum this datum is built on has been deleted. Edit the datum and pick another reference.");
                if(p.IsStale)throw Unavailable("Db.DatumReferenceDatumStale","A datum this datum is built on is out of date itself.");
                revisions.Add(p.Revision);return new PointGeo(p.Position);
            }
            case DatumRefKind.DatumAxis:
            {
                if(!doc.Datums.Axes.TryGetValue(r.Datum!.Value,out var a)||a.PartId!=owner)throw Unavailable("Db.DatumReferenceDatumGone","A datum this datum is built on has been deleted. Edit the datum and pick another reference.");
                if(a.IsStale)throw Unavailable("Db.DatumReferenceDatumStale","A datum this datum is built on is out of date itself.");
                revisions.Add(a.Revision);return new LineGeo(a.Frame.Translation,a.Frame.Rotation.Rotate(Vector3d.UnitZ),0,false);
            }
            case DatumRefKind.DatumPlane:
            {
                if(!doc.Datums.Planes.TryGetValue(r.Datum!.Value,out var p)||p.PartId!=owner)throw Unavailable("Db.DatumReferenceDatumGone","A datum this datum is built on has been deleted. Edit the datum and pick another reference.");
                if(p.IsStale)throw Unavailable("Db.DatumReferenceDatumStale","A datum this datum is built on is out of date itself.");
                revisions.Add(p.Revision);return new PlaneGeo(p.Frame.Translation,p.Frame.Rotation.Rotate(Vector3d.UnitZ),p.Frame.Rotation.Rotate(new(1,0,0)));
            }
            case DatumRefKind.SketchPoint:
            case DatumRefKind.SketchCurve:
            {
                if(!doc.Sketches.TryGetValue(r.Sketch!.Value,out var sketch))throw Unavailable("Db.DatumReferenceSketchGone","The sketch this datum is built on has been deleted.");
                if(sketch.PartId!=owner)throw CadMessage.Failure("Db.DatumReferenceForeignSketch","A datum can only be built on a sketch of its own part.");
                var plane=SketchFrame(doc,sketch);revisions.Add(sketch.Revision);var id=r.Entity!.Value;
                Vector3d At2(Point2d p)=>plane.Apply(new(p.X,p.Y,0));
                Vector3d World(SketchEntityId point)=>At2(At(sketch,point));
                var normal=plane.Rotation.Rotate(Vector3d.UnitZ);
                if(r.Kind==DatumRefKind.SketchPoint)
                {
                    if(sketch.Points.FirstOrDefault(p=>p.Id==id) is not {} point)throw Unavailable("Db.DatumReferenceSketchEntityGone","The sketch point, line or curve this datum is built on has been deleted from its sketch.");
                    return new PointGeo(At2(point.Position));
                }
                if(sketch.Lines.FirstOrDefault(l=>l.Id==id) is {} line)
                {
                    var a=World(line.Start);var b=World(line.End);double length=(b-a).Length;
                    if(length<1e-7)throw Unavailable("Db.DatumReferenceDegenerate","The geometry this datum is built on no longer gives a unique answer (points together or in line, lines parallel, or no meeting point).");
                    return new LineGeo(a,(b-a)/length,length,true);
                }
                if(sketch.Circles.FirstOrDefault(x=>x.Id==id) is {} circle)
                    return new ArcGeo(World(circle.Center),normal,circle.Radius,plane.Rotation.Rotate(new(1,0,0)),Math.Tau);
                if(sketch.Arcs.FirstOrDefault(x=>x.Id==id) is {} arc)
                {
                    SketchArcGeometry g;
                    try{g=SketchArcGeometry.Through(At(sketch,arc.Start),At(sketch,arc.Middle),At(sketch,arc.End));}
                    catch(CadValidationException){throw Unavailable("Db.DatumReferenceDegenerate","The geometry this datum is built on no longer gives a unique answer (points together or in line, lines parallel, or no meeting point).");}
                    var start=plane.Rotation.Rotate(new(Math.Cos(g.StartAngle),Math.Sin(g.StartAngle),0));
                    return new ArcGeo(At2(g.Center),g.SweepAngle>=0?normal:normal*-1,g.Radius,start,Math.Abs(g.SweepAngle));
                }
                if(sketch.Points.Any(p=>p.Id==id)||sketch.Beziers.Any(x=>x.Id==id)||sketch.Splines.Any(x=>x.Id==id)||sketch.Ellipses.Any(x=>x.Id==id)||sketch.Freeforms.Any(x=>x.Id==id))
                    throw CadMessage.Failure("Db.DatumSketchCurveUnsupported","Only a sketch line, arc or circle can carry a datum; build it on a model edge for other curves.");
                throw Unavailable("Db.DatumReferenceSketchEntityGone","The sketch point, line or curve this datum is built on has been deleted from its sketch.");
            }
            default:
            {
                var m=r.Model!;var selection=m.Selection;
                if(selection.DocumentId!=doc.Id)throw CadMessage.Failure("Db.ExactDatumSourceForeignMissing","Exact datum source is foreign, missing or belongs to another part.");
                if(!doc.Features.TryGetValue(selection.FeatureId,out var f))throw Unavailable("Db.DatumReferenceFeatureGone","The feature whose face, edge or vertex this datum is built on has been deleted.");
                if(f.PartId!=owner)throw CadMessage.Failure("Db.ExactDatumSourceForeignMissing","Exact datum source is foreign, missing or belongs to another part.");
                if(f.IsSuppressed)throw Unavailable("Db.DatumReferenceFeatureSuppressed","The feature whose face, edge or vertex this datum is built on is suppressed.");
                if(f.IsStale||f.Result!=m.Source)throw Unavailable("Db.DatumReferenceFeatureRebuilt","The feature whose face, edge or vertex this datum is built on was rebuilt, so the picked topology may no longer be the same. Edit the datum and pick it again.");
                revisions.Add(selection.Revision.Value);
                return m.Kind switch
                {
                    ExactDatumKind.Vertex=>new PointGeo(m.Point),
                    ExactDatumKind.Plane=>new PlaneGeo(m.Point,m.Direction,null),
                    ExactDatumKind.Line=>new LineGeo(m.Point,m.Direction,m.Length,true),
                    ExactDatumKind.Circle=>new ArcGeo(m.Point,m.Direction,m.Radius,(m.Start-m.Point).Normalized(),m.Angle),
                    ExactDatumKind.Cylinder=>new RoundGeo(m.Point,m.Direction,m.Radius,0),
                    ExactDatumKind.Cone=>new RoundGeo(m.Point,m.Direction,m.Radius,m.Angle),
                    _=>new NativeGeo()
                };
            }
        }
    }
    private static Point2d At(CadSketch sketch,SketchEntityId point)=>(sketch.Points.FirstOrDefault(p=>p.Id==point)??
        throw Unavailable("Db.DatumReferenceSketchEntityGone","The sketch point, line or curve this datum is built on has been deleted from its sketch.")).Position;
    /// <summary>The place of a sketch as it will be after the datums refresh: the plane it is bound to, when that is current.</summary>
    private static RigidTransform3d SketchFrame(DocumentSnapshot doc,CadSketch sketch)=>
        doc.Datums.SketchBindings.TryGetValue(sketch.Id,out var binding)&&doc.Datums.Planes.TryGetValue(binding.Datum,out var plane)&&!plane.IsStale?plane.Frame:sketch.Plane;
    private static Vector3d Perpendicular(Vector3d n)=>n.Cross(Math.Abs(n.X)<0.9?new Vector3d(1,0,0):new Vector3d(0,1,0)).Cross(n).Normalized();
    private static DatumSourceUnavailableException Degenerate()=>Unavailable("Db.DatumReferenceDegenerate","The geometry this datum is built on no longer gives a unique answer (points together or in line, lines parallel, or no meeting point).");
    private static DatumSourceUnavailableException NotOnCurve()=>Unavailable("Db.DatumPositionOffCurve","The distance along the curve is longer than the curve, or an axis has no end to measure from.");

    private static DatumConstructionResult Analytic(DatumConstruction c,Geo[] g)
    {
        Vector3d point,direction;Vector3d? u=null;
        switch(c.Kind)
        {
            case DatumConstructionKind.ThreePoints:
            {
                var a=P(g[0]);var b=P(g[1]);var d=P(g[2]);var n=(b-a).Cross(d-a);double scale=Math.Max((b-a).Length*(d-a).Length,1e-12);
                if((b-a).Length<1e-7||(d-a).Length<1e-7||n.Length<1e-9*scale)throw Degenerate();
                point=a;direction=n;u=b-a;break;
            }
            case DatumConstructionKind.LinePoint:
            {
                var line=Straight(g[0]);var p=P(g[1]);var n=line.D.Cross(p-line.A);
                if(n.Length<1e-7)throw Degenerate();
                point=line.A;direction=n;u=line.D;break;
            }
            case DatumConstructionKind.ParallelPoint:{var plane=(PlaneGeo)g[0];point=P(g[1]);direction=plane.N;u=plane.U;break;}
            case DatumConstructionKind.NormalToLine:{var line=Straight(g[0]);point=g.Length>1?P(g[1]):line.A;direction=line.D;break;}
            case DatumConstructionKind.TangentAtPoint:
            case DatumConstructionKind.TangentParallel:
            case DatumConstructionKind.TangentAngle:
            {
                var round=(RoundGeo)g[0];Vector3d r;
                if(c.Kind==DatumConstructionKind.TangentAtPoint)r=Radial(round,P(g[1])-round.A);
                else
                {
                    var n=((PlaneGeo)g[1]).N.Normalized();r=Radial(round,n);
                    if(c.Kind==DatumConstructionKind.TangentAngle)r=Quaterniond.FromAxisAngle(round.D,c.Value).Rotate(r);
                    if(c.Alternate)r=r*-1;
                }
                var normal=r*Math.Cos(round.Angle)-round.D*Math.Sin(round.Angle);
                if(c.Kind==DatumConstructionKind.TangentParallel&&Math.Abs(Math.Abs(normal.Dot(((PlaneGeo)g[1]).N.Normalized()))-1)>1e-9)
                    throw Unavailable("Db.DatumNoTangentPlaneParallel","No plane parallel to that plane touches this face: for a cylinder the plane must be parallel to its axis.");
                point=round.A+r*round.R;direction=normal;u=round.D+r*Math.Tan(round.Angle);break;
            }
            case DatumConstructionKind.NormalToCurve:
            {
                var (at,tangent)=OnCurve(g[0],c.Position,c.Value,g.Length>1?P(g[1]):null);
                point=c.Position==DatumCurvePosition.Point?P(g[1]):at;direction=tangent;break;
            }
            case DatumConstructionKind.AlongLine:{var line=Straight(g[0]);point=line.A;direction=line.D;break;}
            case DatumConstructionKind.PointNormal:{point=P(g[0]);direction=((PlaneGeo)g[1]).N;break;}
            case DatumConstructionKind.OnCurve:{var (at,tangent)=OnCurve(g[0],c.Position,c.Value,null);point=at;direction=tangent;break;}
            case DatumConstructionKind.Projection:{var plane=(PlaneGeo)g[1];var n=plane.N.Normalized();var p=P(g[0]);point=p-n*(p-plane.O).Dot(n);direction=n;break;}
            case DatumConstructionKind.Intersection:
            {
                var line=Straight(g[0]);var plane=(PlaneGeo)g[1];var n=plane.N.Normalized();double dot=line.D.Dot(n);
                if(Math.Abs(dot)<1e-9)throw Degenerate();
                double t=(plane.O-line.A).Dot(n)/dot;
                if(line.Bounded&&(t<-1e-7||t>line.Length+1e-7))throw Unavailable("Db.DatumEdgeMissesPlane","The edge or sketch line does not reach the plane.");
                point=line.A+line.D*t;direction=line.D;break;
            }
            default:throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.");
        }
        direction=direction.Normalized();
        var x=u is {} given&&(given-direction*given.Dot(direction)).Length>1e-8?(given-direction*given.Dot(direction)).Normalized():Perpendicular(direction);
        return new(point,direction,x,[]);
    }
    private static Vector3d P(Geo g)=>g is PointGeo p?p.P:throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.");
    private static LineGeo Straight(Geo g)=>g as LineGeo??throw CadMessage.Failure("Db.DatumNeedsStraightLine","Pick a straight edge, a sketch line or an axis.");
    private static Vector3d Radial(RoundGeo round,Vector3d v)
    {
        var d=round.D.Normalized();var r=v-d*v.Dot(d);
        if(r.Length<1e-7)throw Unavailable("Db.DatumPointOnAxis","The point or plane gives no side of the round face (it lies on the axis or across it).");
        return r.Normalized();
    }
    private static (Vector3d Point,Vector3d Tangent) OnCurve(Geo g,DatumCurvePosition position,double value,Vector3d? at)
    {
        if(g is LineGeo line)
        {
            if(position==DatumCurvePosition.Point)return(line.A+line.D*(at!.Value-line.A).Dot(line.D),line.D);
            if(!line.Bounded&&position!=DatumCurvePosition.Start&&position!=DatumCurvePosition.DistanceFromStart)throw NotOnCurve();
            double t=position switch{DatumCurvePosition.Start=>0,DatumCurvePosition.End=>line.Length,DatumCurvePosition.DistanceFromStart=>value,
                DatumCurvePosition.DistanceFromEnd=>line.Length-value,_=>line.Length*value};
            if(line.Bounded&&(t<-1e-9||t>line.Length+1e-9))throw NotOnCurve();
            return(line.A+line.D*t,line.D);
        }
        if(g is ArcGeo arc)
        {
            var n=arc.N.Normalized();var e1=arc.E1.Normalized();var e2=n.Cross(e1);double s;
            if(position==DatumCurvePosition.Point)
            {
                var v=at!.Value-arc.C;v=v-n*v.Dot(n);if(v.Length<1e-7)throw Degenerate();
                s=Math.Atan2(v.Dot(e2),v.Dot(e1));if(s<0)s+=Math.Tau;
            }
            else
            {
                double length=arc.R*arc.Sweep;
                double d=position switch{DatumCurvePosition.Start=>0,DatumCurvePosition.End=>length,DatumCurvePosition.DistanceFromStart=>value,
                    DatumCurvePosition.DistanceFromEnd=>length-value,_=>length*value};
                if(d<-1e-9||d>length+1e-9)throw NotOnCurve();
                s=d/arc.R;
            }
            return(arc.C+(e1*Math.Cos(s)+e2*Math.Sin(s))*arc.R,e2*Math.Cos(s)-e1*Math.Sin(s));
        }
        throw CadMessage.Failure("Db.InvalidDatumConstruction","Invalid datum construction.");
    }

    /// <summary>Why a datum is out of date (to be translated by the interface); null when it is current.</summary>
    public static CadMessage? StaleReason(DocumentSnapshot doc,Guid id)
    {
        if(!DatumConstructions.IsStale(doc.Datums,id))return null;
        try
        {
            if(doc.Datums.Planes.TryGetValue(id,out var plane))DatumPlanes.Resolve(doc,plane);
            else if(doc.Datums.Axes.TryGetValue(id,out var axis))DatumConstructions.Resolve(doc,axis);
            else DatumConstructions.Resolve(doc,doc.Datums.Points[id]);
            return new CadMessage("Db.DatumSourceUnavailable","Datum source changed or is suppressed. Reselect or detach explicitly.");
        }
        catch(Exception e) when(e is DatumSourceUnavailableException or CadValidationException){return e.Data[CadMessage.DataKey] as CadMessage??new CadMessage("Db.DatumSourceUnavailable",e.Message);}
    }
}
