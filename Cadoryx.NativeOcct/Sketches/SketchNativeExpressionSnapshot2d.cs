using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

public enum SketchNativeCurveKind { Line = 1, Circle = 2, Ellipse = 3, Bezier = 4, BSpline = 5, Trimmed = 6, Offset = 7 }

/// <summary>Independent values captured from an actual native curve node.</summary>
public sealed class SketchNativeCurveNode2d
{
    internal SketchNativeCurveNode2d() { }

    public SketchNativeCurveKind Kind { get; internal init; }
    public SketchNativeCurveNode2d? Basis { get; internal init; }
    public int Degree { get; internal init; }
    public bool IsRational { get; internal init; }
    public bool IsPeriodic { get; internal init; }
    public double FirstParameter { get; internal init; }
    public double LastParameter { get; internal init; }
    public double SignedOffset { get; internal init; }
    public double MajorRadius { get; internal init; }
    public double MinorRadius { get; internal init; }
    public SketchPoint2d Origin { get; internal init; }
    public SketchVector2d XDirection { get; internal init; }
    public SketchVector2d YDirection { get; internal init; }
    public IReadOnlyList<SketchPoint2d> Poles { get; internal init; } = [];
    public IReadOnlyList<double> Weights { get; internal init; } = [];
    public IReadOnlyList<double> Knots { get; internal init; } = [];
    public IReadOnlyList<int> Multiplicities { get; internal init; } = [];
}

/// <summary>Owns the complete supported native basis tree as copied immutable values.</summary>
public sealed class SketchNativeExpressionSnapshot2d
{
    internal SketchNativeExpressionSnapshot2d(SketchPlane plane, SketchNativeCurveNode2d[] nodes,
        double first, double last, bool reversed)
    {
        Plane = plane;
        Nodes = Array.AsReadOnly(nodes);
        Curve = nodes[^1];
        FirstParameter = first;
        LastParameter = last;
        Reversed = reversed;
    }

    public SketchPlane Plane { get; }
    public SketchNativeCurveNode2d Curve { get; }
    public IReadOnlyList<SketchNativeCurveNode2d> Nodes { get; }
    public double FirstParameter { get; }
    public double LastParameter { get; }
    public bool Reversed { get; }

    public static SketchNativeExpressionSnapshot2d Read(TopoDS_Shape edge, SketchPlane plane, double tolerance = 1e-9)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(plane);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        return NativeSketchReadback.Read(edge, plane, tolerance);
    }

    public SketchEvaluation Evaluate(double parameter, bool normalized = true)
        => NativeSketchReadback.Evaluate(this, NativeParameter(parameter, normalized), 1);

    public SketchVector2d Derivative(double parameter, int order, bool normalized = true)
    {
        if (order is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(order));
        return NativeSketchReadback.Evaluate(this, NativeParameter(parameter, normalized), order).FirstDerivative;
    }

    private double NativeParameter(double parameter, bool normalized)
    {
        if (!double.IsFinite(parameter) || normalized && (parameter < 0 || parameter > 1))
            throw new ArgumentOutOfRangeException(nameof(parameter));
        double native = normalized ? parameter switch
        {
            0 => FirstParameter,
            1 => LastParameter,
            _ => FirstParameter + parameter * (LastParameter - FirstParameter)
        } : parameter;
        if (native < FirstParameter || native > LastParameter) throw new ArgumentOutOfRangeException(nameof(parameter));
        return native;
    }
}
