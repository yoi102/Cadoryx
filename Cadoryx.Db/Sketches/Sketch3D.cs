using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Sketches;

public enum Sketch3DCurve { Polyline=0, Spline=1 }

/// <summary>A bend of a 3D polyline: the corner at <see cref="Vertex"/> replaced by an arc of the sketch's bend radius.</summary>
public readonly record struct Sketch3DBend(int Vertex,double Angle,double Setback);

/// <summary>
/// A 3D sketch: a path through points in space, evaluated as an exact wire body. A polyline joins the points with lines and,
/// with a bend radius, rounds every corner with a tangent arc (a routing path); a spline interpolates the points
/// (periodically when closed). Other features, such as pipes, use the wire as their path.
/// </summary>
public sealed record Sketch3DRecipe(ImmutableArray<Vector3d> Points,Sketch3DCurve Curve=Sketch3DCurve.Polyline,double BendRadius=0,bool Closed=false):GeometryRecipe
{
    public const int MaxPoints=1024;
    /// <summary>Geometric and dimensional constraints, solved when the sketch is evaluated (see <see cref="Sketch3DSolver"/>).</summary>
    public ImmutableArray<Sketch3DConstraint> Constraints {get;init;}=[];
    /// <summary>The sketch with its points moved to satisfy the constraints (unchanged when there are none).</summary>
    public Sketch3DRecipe Solved(out Sketch3DSolution solution,CancellationToken token=default)
    {
        solution=Sketch3DSolver.Solve(Points,Closed,Constraints,token);
        return Constraints.IsDefaultOrEmpty?this:this with{Points=solution.Points};
    }
    public override void Validate()
    {
        if(Points.IsDefault||Points.Length<2||Points.Length>MaxPoints||Closed&&Points.Length<3||!Enum.IsDefined(Curve))
            throw CadMessage.Failure("Db.Sketch3DPointCount","A 3D sketch needs 2–1024 points (3 when closed).");
        foreach(var p in Points)p.Validate();
        Sketch3DSolver.Validate(Points.Length,Closed,Constraints);
        if(!Constraints.IsDefaultOrEmpty&&Constraints.Where(c=>c.TangentAxis>=0).ToArray() is {Length:>0} tangents&&
            (Curve!=Sketch3DCurve.Spline||Closed||tangents.Any(c=>c.A!=0&&c.A!=Points.Length-1)||tangents.Select(c=>c.A).Distinct().Count()!=tangents.Length))
            throw CadMessage.Failure("Db.EndTangentBelongsFirstLast","An end tangent belongs to the first or the last point of an open spline, once for each.");
        if(!double.IsFinite(BendRadius)||BendRadius<0||BendRadius>100_000||BendRadius>0&&Curve!=Sketch3DCurve.Polyline)
            throw CadMessage.Failure("Db.BendRadiusAppliesPolylinesBetween","A bend radius applies to polylines only and must be between 0 and 100000 mm.");
        // Constrained sketches are checked geometrically after solving, on the solved points.
        if(!Constraints.IsDefaultOrEmpty)return;
        int segments=Closed?Points.Length:Points.Length-1;
        for(int i=0;i<segments;i++)if((Points[(i+1)%Points.Length]-Points[i]).Length<=1e-6)throw CadMessage.Failure("Db.Consecutive3DSketchPointsCoincide","Consecutive 3D sketch points coincide.");
        if(Curve!=Sketch3DCurve.Polyline)return;
        var bends=Bends();
        foreach(var bend in bends)if(bend.Angle>=Math.PI-1e-9)throw CadMessage.Failure("Db.Polyline3DTurnsBackOnItself","A 3D polyline turns back on itself.");
        // Each straight segment must hold the setbacks of the bends at both of its ends.
        var setback=bends.ToDictionary(b=>b.Vertex,b=>b.Setback);
        for(int i=0;i<segments;i++)
        {
            double length=(Points[(i+1)%Points.Length]-Points[i]).Length;
            if(setback.GetValueOrDefault(i)+setback.GetValueOrDefault((i+1)%Points.Length)>length-1e-6)
                throw CadMessage.Failure("Db.BendRadiusTooLargeSegment",$"The bend radius is too large for segment {i+1}.",i+1);
        }
    }
    /// <summary>Turning corners of the polyline (interior vertices, and every vertex when closed) with their setback R·tan(θ/2).</summary>
    public ImmutableArray<Sketch3DBend> Bends()
    {
        if(Curve!=Sketch3DCurve.Polyline)return [];
        var result=ImmutableArray.CreateBuilder<Sketch3DBend>();int n=Points.Length;
        for(int v=Closed?0:1;v<(Closed?n:n-1);v++)
        {
            var d1=(Points[v]-Points[(v-1+n)%n]).Normalized();var d2=(Points[(v+1)%n]-Points[v]).Normalized();
            double angle=Math.Acos(Math.Clamp(d1.Dot(d2),-1,1));
            if(angle<=1e-12)continue;
            result.Add(new(v,angle,BendRadius>0?BendRadius*Math.Tan(angle/2):0));
        }
        return result.ToImmutable();
    }
    /// <summary>Exact length of a polyline path: the straight segments shortened by the setbacks plus the bend arcs.</summary>
    public double PolylineLength
    {
        get
        {
            int segments=Closed?Points.Length:Points.Length-1;
            double straight=Enumerable.Range(0,segments).Sum(i=>(Points[(i+1)%Points.Length]-Points[i]).Length);
            return straight+(BendRadius>0?Bends().Sum(b=>BendRadius*b.Angle-2*b.Setback):0);
        }
    }
}

/// <summary>A round tube (or a rod when <see cref="Wall"/> is 0) swept along a wire body such as a 3D sketch.
/// Tangent paths (bends, splines) are swept smoothly; sharp polyline corners are mitred.</summary>
public sealed record PipeRecipe(GeometryAssetRef Path,double OuterDiameter,double Wall=0):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Path];
    public override void Validate()
    {
        Path.Validate();
        if(Path.Kind!=BodyKind.Wire)throw CadMessage.Failure("Db.PipeFollowsWireBodySuch","A pipe follows a wire body such as a 3D sketch.");
        if(!double.IsFinite(OuterDiameter)||!double.IsFinite(Wall)||OuterDiameter is <= 1e-3 or > 10_000||Wall<0||2*Wall>=OuterDiameter)
            throw CadMessage.Failure("Db.PipeDiameterWallThicknessOut","The pipe diameter or wall thickness is out of range.");
    }
    public double SectionArea=>Math.PI/4*(OuterDiameter*OuterDiameter-(Wall==0?0:(OuterDiameter-2*Wall)*(OuterDiameter-2*Wall)));
}

/// <summary>
/// Parameter fields of weldment and routing features: member Width/Height/Wall/Rotation, pipe OuterDiameter/Wall, weld Leg,
/// 3D sketch BendRadius and ConstraintN.Value (length or angle constraints). Angles are read and written in radians.
/// </summary>
public static class RoutingParameters
{
    public static IEnumerable<string> Keys(GeometryRecipe recipe)=>recipe switch
    {
        StructuralMemberRecipe m=>new[]{"Width",m.Height!=0?"Height":null,m.Wall!=0?"Wall":null,"Rotation"}.OfType<string>(),
        PipeRecipe p=>p.Wall!=0?["OuterDiameter","Wall"]:["OuterDiameter"],
        FilletWeldRecipe=>["Leg"],
        Sketch3DRecipe s=>(s.BendRadius>0?new[]{"BendRadius"}:[]).Concat(s.Constraints.Select((c,i)=>(c,i)).Where(x=>x.c.HasValue).Select(x=>$"Constraint{x.i}.Value")),
        _=>[]
    };
    public static bool Has(GeometryRecipe recipe,string property)=>Keys(recipe).Contains(property);
    public static bool IsAngle(GeometryRecipe recipe,string property)=>recipe is StructuralMemberRecipe&&property=="Rotation"||
        recipe is Sketch3DRecipe s&&Constraint(property) is int i&&i<s.Constraints.Length&&s.Constraints[i].Kind==Sketch3DConstraintKind.Angle;
    private static int? Constraint(string property)=>property.StartsWith("Constraint",StringComparison.Ordinal)&&property.EndsWith(".Value",StringComparison.Ordinal)&&
        int.TryParse(property.AsSpan(10,property.Length-16),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int i)?i:null;
    private static double Radians(double degrees)=>degrees*Math.PI/180;
    private static double Degrees(double radians)=>radians*180/Math.PI;
    public static double Read(GeometryRecipe recipe,string property)=>(recipe,property) switch
    {
        (StructuralMemberRecipe m,"Width")=>m.Width,(StructuralMemberRecipe m,"Height")=>m.Height,(StructuralMemberRecipe m,"Wall")=>m.Wall,
        (StructuralMemberRecipe m,"Rotation")=>Radians(m.RotationDegrees),
        (PipeRecipe p,"OuterDiameter")=>p.OuterDiameter,(PipeRecipe p,"Wall")=>p.Wall,(FilletWeldRecipe w,"Leg")=>w.Leg,
        (Sketch3DRecipe s,"BendRadius")=>s.BendRadius,
        (Sketch3DRecipe s,_) when Constraint(property) is int i=>s.Constraints[i].Kind==Sketch3DConstraintKind.Angle?Radians(s.Constraints[i].Value):s.Constraints[i].Value,
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
    public static GeometryRecipe Write(GeometryRecipe recipe,string property,double value)=>(recipe,property) switch
    {
        (StructuralMemberRecipe m,"Width")=>m with{Width=value},(StructuralMemberRecipe m,"Height")=>m with{Height=value},(StructuralMemberRecipe m,"Wall")=>m with{Wall=value},
        (StructuralMemberRecipe m,"Rotation")=>m with{RotationDegrees=Degrees(value)},
        (PipeRecipe p,"OuterDiameter")=>p with{OuterDiameter=value},(PipeRecipe p,"Wall")=>p with{Wall=value},(FilletWeldRecipe w,"Leg")=>w with{Leg=value},
        (Sketch3DRecipe s,"BendRadius")=>s with{BendRadius=value},
        (Sketch3DRecipe s,_) when Constraint(property) is int i=>s with{Constraints=s.Constraints.SetItem(i,s.Constraints[i] with
            {Value=s.Constraints[i].Kind==Sketch3DConstraintKind.Angle?Degrees(value):value})},
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
}
