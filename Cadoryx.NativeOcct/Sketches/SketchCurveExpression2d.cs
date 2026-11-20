using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

public enum SketchCurveExpressionKind { Primitive=1,Offset=2,Continuation=3 }

/// <summary>Immutable owned finite curve expression. Offset geometry retains its
/// exact basis and signed right-normal distance; it is never fitted to B-spline.</summary>
public sealed class SketchCurveExpression2d
{
    public const int MaximumDepth=64;
    private SketchCurveExpression2d(SketchCurve2d primitive)
    {
        Kind=SketchCurveExpressionKind.Primitive;Primitive=primitive;FirstParameter=primitive.FirstParameter;LastParameter=primitive.LastParameter;
        Reversed=primitive.Reversed;Depth=1;
    }
    private SketchCurveExpression2d(SketchCurveExpressionKind kind,SketchCurveExpression2d basis,double distance,double first,double last,bool reversed)
    {
        if(!double.IsFinite(distance))throw new ArgumentOutOfRangeException(nameof(distance));
        if(!double.IsFinite(first)||!double.IsFinite(last)||first>=last||kind==SketchCurveExpressionKind.Offset&&(first<basis.FirstParameter||last>basis.LastParameter))
            throw new ArgumentOutOfRangeException(nameof(first),"Curve expression interval is invalid for its finite basis.");
        if(basis.Depth>=MaximumDepth)throw new ArgumentException("Curve expression exceeds its64-node resource bound.",nameof(basis));
        Kind=kind;Basis=basis;SignedOffset=distance;FirstParameter=first;LastParameter=last;Reversed=reversed;Depth=basis.Depth+1;
    }
    public SketchCurveExpressionKind Kind {get;}
    public SketchCurve2d? Primitive {get;}
    public SketchCurveExpression2d? Basis {get;}
    public double SignedOffset {get;}
    public double FirstParameter {get;}
    public double LastParameter {get;}
    public bool Reversed {get;}
    public int Depth {get;}
    public static SketchCurveExpression2d FromCurve(SketchCurve2d primitive)
    {ArgumentNullException.ThrowIfNull(primitive);return new(primitive);}
    /// <summary>Positive distance follows the right normal of the directed basis.</summary>
    public SketchCurveExpression2d Offset(double signedDistance)=>new(SketchCurveExpressionKind.Offset,this,signedDistance,FirstParameter,LastParameter,Reversed);
    public SketchCurveExpression2d Reverse()=>Basis is null?FromCurve(Primitive!.Reverse()):
        new(Kind,Basis,SignedOffset,FirstParameter,LastParameter,!Reversed);
    public SketchCurveExpression2d Trim(double firstNormalized,double lastNormalized)
    {
        if(!double.IsFinite(firstNormalized)||!double.IsFinite(lastNormalized)||firstNormalized<0||lastNormalized>1||firstNormalized>=lastNormalized)
            throw new ArgumentOutOfRangeException(nameof(firstNormalized));
        // Exact selections retain the authored native bounds. Recomputing
        // Last-(Last-First) can fall one ulp outside a finite offset basis.
        if(firstNormalized==0&&lastNormalized==1)return this;
        if(Basis is null)return FromCurve(Primitive!.Trim(firstNormalized,lastNormalized));
        double span=LastParameter-FirstParameter;
        double first=Reversed?(lastNormalized==1?FirstParameter:LastParameter-lastNormalized*span):
            (firstNormalized==0?FirstParameter:FirstParameter+firstNormalized*span);
        double last=Reversed?(firstNormalized==0?LastParameter:LastParameter-firstNormalized*span):
            (lastNormalized==1?LastParameter:FirstParameter+lastNormalized*span);
        return new(Kind,Basis,SignedOffset,first,last,Reversed);
    }
    /// <summary>Owns the exact analytic continuation of this curve into a larger
    /// finite native interval. Primitive author data and parameter units remain
    /// on Basis. Polynomial/rational terminal spans are continued exactly; no
    /// tangent-line extension or curve fitting is used. Singular/invalid rational
    /// continuations and loss of finite C1 continuity are explicit failures.</summary>
    public SketchCurveExpression2d ContinueNativeRange(double first,double last)
    {
        if(!double.IsFinite(first)||!double.IsFinite(last)||first>FirstParameter||last<LastParameter||first>=last)
            throw new ArgumentOutOfRangeException(nameof(first),"Continuation must include the current finite domain.");
        return new(SketchCurveExpressionKind.Continuation,this,0,first,last,Reversed);
    }
    public SketchCurveExpression2d Transform(SketchTransform2d transform)
    {
        if(Basis is null)return FromCurve(Primitive!.Transform(transform));
        var leaf=this;while(leaf.Basis is not null)leaf=leaf.Basis;
        bool paramMirror=(leaf.Primitive!.Kind is SketchCurveKind.Circle or SketchCurveKind.Ellipse)&&transform.ReversesOrientation;
        double parameterScale=leaf.Primitive.Kind==SketchCurveKind.Segment?transform.UniformScale:1;
        double first=(paramMirror?-LastParameter:FirstParameter)*parameterScale;
        double last=(paramMirror?-FirstParameter:LastParameter)*parameterScale;
        return new(Kind,Basis.Transform(transform),SignedOffset*transform.UniformScale*(transform.ReversesOrientation?-1:1),
            first,last,Reversed^paramMirror);
    }
    public SketchEvaluation Evaluate(double parameter, bool normalized = true)
        => NativeSketchExpressions.Evaluate(this, NativeParameter(parameter, normalized));

    public SketchVector2d Derivative(double parameter, int order, bool normalized = true)
    {
        if (order is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(order));
        return NativeSketchExpressions.Derivative(this, NativeParameter(parameter, normalized), order);
    }

    public TopoDS_Shape ToEdge(SketchPlane plane)
    {
        ArgumentNullException.ThrowIfNull(plane);
        return NativeSketchExpressions.CreateEdge(this, plane);
    }

    public IReadOnlyList<SketchProjection> Project(SketchPoint2d point)
    {
        point.Validate(nameof(point));
        return NativeSketchExpressions.Project(this, point);
    }

    public SketchIntersectionInspection InspectIntersections(SketchCurveExpression2d other, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(other);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        return NativeSketchExpressions.Intersect(this, other, tolerance);
    }

    public SketchIntersectionInspection InspectSelfIntersections(double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        return NativeSketchExpressions.Intersect(this, null, tolerance);
    }

    private double NativeParameter(double value,bool normalized)
    {
        if(!double.IsFinite(value)||normalized&&(value<0||value>1))throw new ArgumentOutOfRangeException(nameof(value));
        double native=normalized?(value==0?FirstParameter:value==1?LastParameter:FirstParameter+value*(LastParameter-FirstParameter)):value;
        if(native<FirstParameter||native>LastParameter)throw new ArgumentOutOfRangeException(nameof(value));
        return native;
    }
}
