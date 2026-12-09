using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Sketches;

/// <summary>
/// Reference (driven) dimensions, as SOLIDWORKS' driven dimensions and FreeCAD's reference constraints (step 2 of
/// docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09). A reference dimension is a disabled dimension marked
/// <see cref="SketchConstraint.IsReference"/>: the solver leaves it out like any disabled relation, and the value it keeps
/// is the one the geometry has, measured with the same definition the solver uses for the driving kind.
/// </summary>
public static class SketchReferenceDimensions
{
    /// <summary>The kinds that can be reference dimensions: those with a length or an angle (a fixed point is a position).</summary>
    public static bool Applies(SketchConstraint c)=>c is DistanceConstraint or OffsetXConstraint or OffsetYConstraint or LengthConstraint or
        RadiusConstraint or AngleConstraint or PointLineDistanceConstraint or EllipseAxisConstraint;
    public static bool Uses(CadSketch sketch)=>sketch.Constraints.Any(c=>c.IsReference);

    /// <summary>
    /// The value <paramref name="c"/> has in the geometry of <paramref name="sketch"/>, in the units it stores (mm, radians), or null
    /// when it cannot be measured there or the measure would not be a valid value of its kind (two points on each other, a point on
    /// the line, lines parallel for an angle).
    /// </summary>
    public static double? Measured(CadSketch sketch,SketchConstraint c)
    {
        Point2d? P(SketchEntityId id)=>sketch.Points.FirstOrDefault(p=>p.Id==id)?.Position;
        double? Length(SketchEntityId id)=>sketch.Lines.FirstOrDefault(l=>l.Id==id) is {} line&&P(line.Start) is {} a&&P(line.End) is {} b?Distance(a,b):null;
        double? value=c switch
        {
            DistanceConstraint d when P(d.A) is {} a&&P(d.B) is {} b=>Distance(a,b),
            OffsetXConstraint x when P(x.A) is {} a&&P(x.B) is {} b=>b.X-a.X,
            OffsetYConstraint y when P(y.A) is {} a&&P(y.B) is {} b=>b.Y-a.Y,
            LengthConstraint l=>Length(l.Line),
            RadiusConstraint r=>Radius(sketch,r.Circle,P),
            AngleConstraint a=>Angle(sketch,a.A,a.B,P),
            PointLineDistanceConstraint d when P(d.Point) is {} point&&sketch.Lines.FirstOrDefault(l=>l.Id==d.Line) is {} line&&P(line.Start) is {} s&&P(line.End) is {} e=>
                LineDistance(point,s,e),
            EllipseAxisConstraint e when sketch.Ellipses.FirstOrDefault(x=>x.Id==e.Ellipse) is {} ellipse=>
                e.Axis==EllipseAxis.Major?ellipse.Geometry.Principal().MajorRadius:ellipse.Geometry.Principal().MinorRadius,
            _=>null
        };
        if(value is not {} v||!double.IsFinite(v))return null;
        return c switch
        {
            OffsetXConstraint or OffsetYConstraint=>v,
            AngleConstraint=>v is >1e-6 and <Math.PI-1e-6?v:null,
            _=>v>1e-9?v:null
        };
    }
    /// <summary><paramref name="c"/> with <paramref name="value"/> in the units it stores.</summary>
    public static SketchConstraint WithValue(SketchConstraint c,double value)=>c switch
    {
        DistanceConstraint d=>d with{Distance=value},OffsetXConstraint x=>x with{Offset=value},OffsetYConstraint y=>y with{Offset=value},
        LengthConstraint l=>l with{Length=value},RadiusConstraint r=>r with{Radius=value},AngleConstraint a=>a with{AngleRadians=value},
        PointLineDistanceConstraint d=>d with{Distance=value},EllipseAxisConstraint e=>e with{Radius=value},
        _=>throw CadMessage.Failure("Db.OnlyDimensionsCanBeReference","Only a dimension can be a reference dimension.")
    };
    /// <summary>A reference dimension with the value the geometry has now; any other constraint as it is.</summary>
    public static SketchConstraint Current(CadSketch sketch,SketchConstraint c)=>
        c.IsReference&&Measured(sketch,c) is {} value?WithValue(c,value):c;
    /// <summary>The sketch with every reference dimension measured again (the same instance when none changed).</summary>
    public static CadSketch Measure(CadSketch sketch)
    {
        if(sketch.Constraints.IsDefault||!Uses(sketch))return sketch;
        bool changed=false;
        var constraints=sketch.Constraints.Select(c=>
        {
            var current=Current(sketch,c);changed|=!ReferenceEquals(current,c)&&current!=c;return current;
        }).ToImmutableArray();
        return changed?sketch with{Constraints=constraints}:sketch;
    }
    /// <summary>
    /// Makes a dimension a reference dimension, or driving again; either way with the value the geometry has, so nothing moves.
    /// A driving dimension is enabled.
    /// </summary>
    public static SketchConstraint SetReference(CadSketch sketch,SketchConstraint c,bool reference)
    {
        if(!Applies(c))throw CadMessage.Failure("Db.OnlyDimensionsCanBeReference","Only a dimension can be a reference dimension.");
        var measured=Measured(sketch,c) is {} value?WithValue(c,value):c;
        return measured with{IsEnabled=!reference,IsReference=reference};
    }

    private static double Distance(Point2d a,Point2d b)=>double.Hypot(b.X-a.X,b.Y-a.Y);
    private static double? Radius(CadSketch sketch,SketchEntityId id,Func<SketchEntityId,Point2d?> point)
    {
        if(sketch.Circles.FirstOrDefault(c=>c.Id==id) is {} circle)return circle.Radius;
        if(sketch.Arcs.FirstOrDefault(a=>a.Id==id) is not {} arc||point(arc.Start) is not {} s||point(arc.Middle) is not {} m||point(arc.End) is not {} e)return null;
        try{return SketchArcGeometry.Through(s,m,e).Radius;}
        catch(CadValidationException){return null;}
    }
    // The solver's angle is the one between the two lines' directions, 0..π (SketchEquationSystem: cos of the angle).
    private static double? Angle(CadSketch sketch,SketchEntityId first,SketchEntityId second,Func<SketchEntityId,Point2d?> point)
    {
        if(sketch.Lines.FirstOrDefault(l=>l.Id==first) is not {} a||sketch.Lines.FirstOrDefault(l=>l.Id==second) is not {} b||
            point(a.Start) is not {} a0||point(a.End) is not {} a1||point(b.Start) is not {} b0||point(b.End) is not {} b1)return null;
        double ux=a1.X-a0.X,uy=a1.Y-a0.Y,wx=b1.X-b0.X,wy=b1.Y-b0.Y,lu=double.Hypot(ux,uy),lw=double.Hypot(wx,wy);
        if(lu<1e-12||lw<1e-12)return null;
        return Math.Acos(Math.Clamp((ux*wx+uy*wy)/(lu*lw),-1,1));
    }
    // Unsigned: the solver keeps the side the point is on and the dimension stores the distance.
    private static double? LineDistance(Point2d p,Point2d s,Point2d e)
    {
        double dx=e.X-s.X,dy=e.Y-s.Y,length=double.Hypot(dx,dy);
        return length<1e-12?null:Math.Abs((p.X-s.X)*dy-(p.Y-s.Y)*dx)/length;
    }
}
