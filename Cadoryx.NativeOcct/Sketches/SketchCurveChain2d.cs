using OCCT;
using Shape = OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

public readonly record struct SketchDiagnostic(
    SketchDiagnosticCode Code, string Message, int FirstCurveIndex = -1, int SecondCurveIndex = -1);

public sealed class SketchValidationException : ArgumentException
{
    internal SketchValidationException(IReadOnlyList<SketchDiagnostic> diagnostics)
        : base(string.Join(" ", diagnostics.Select(value => value.Message))) => Diagnostics = diagnostics;
    public IReadOnlyList<SketchDiagnostic> Diagnostics { get; }
}

public readonly record struct SketchBounds2d(SketchPoint2d Minimum, SketchPoint2d Maximum);

public readonly record struct SketchLoopMeasurement(
    double Perimeter, double SignedArea, bool IsCounterClockwise, SketchBounds2d Bounds);

/// <summary>An ordered immutable mixed-curve chain with copied validation diagnostics.</summary>
public sealed class SketchCurveChain2d
{
    private readonly SketchCurve2d[] curves;
    private SketchCurveChain2d(SketchCurve2d[] curves, bool isClosed, double tolerance)
        => (this.curves, IsClosed, Tolerance) = (curves, isClosed, tolerance);

    public IReadOnlyList<SketchCurve2d> Curves => Array.AsReadOnly((SketchCurve2d[])curves.Clone());
    public bool IsClosed { get; }
    public double Tolerance { get; }

    public static SketchCurveChain2d Create(
        IReadOnlyList<SketchCurve2d> curves, bool requireClosed = false, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(curves); SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (curves.Count == 0) throw new ArgumentException("A sketch chain requires at least one curve.", nameof(curves));
        SketchCurve2d[] source = curves.Select(value => value ?? throw new ArgumentException("A sketch curve is null.", nameof(curves))).ToArray();
        List<SketchDiagnostic> diagnostics = FindLocalDefects(source, tolerance);
        if (diagnostics.Count != 0) throw new SketchValidationException(diagnostics);

        List<SketchCurve2d> ordered = [source[0]];
        List<SketchCurve2d> remaining = source.Skip(1).ToList();
        while (remaining.Count > 0)
        {
            SketchPoint2d end = ordered[^1].Evaluate(1.0).Point;
            int match = -1; bool reverse = false;
            for (int index = 0; index < remaining.Count; ++index)
            {
                SketchPoint2d start = remaining[index].Evaluate(0.0).Point;
                SketchPoint2d candidateEnd = remaining[index].Evaluate(1.0).Point;
                if (end.DistanceTo(start) <= tolerance) { match = index; break; }
                if (end.DistanceTo(candidateEnd) <= tolerance) { match = index; reverse = true; break; }
            }
            if (match < 0)
            {
                // A shuffled open chain can start in its interior. Extend the other end
                // before concluding that the input contains a gap.
                SketchPoint2d start = ordered[0].Evaluate(0.0).Point;
                for (int index = 0; index < remaining.Count; ++index)
                {
                    SketchCurve2d candidate = remaining[index];
                    if (start.DistanceTo(candidate.Evaluate(1).Point) <= tolerance)
                    { match = index; reverse = false; break; }
                    if (start.DistanceTo(candidate.Evaluate(0).Point) <= tolerance)
                    { match = index; reverse = true; break; }
                }
                if (match < 0)
                    throw new SketchValidationException([new(SketchDiagnosticCode.Gap, "The mixed sketch curves cannot be ordered into one connected chain.")]);
                SketchCurve2d previous = remaining[match]; remaining.RemoveAt(match);
                ordered.Insert(0, reverse ? previous.Reverse() : previous);
                continue;
            }
            SketchCurve2d next = remaining[match]; remaining.RemoveAt(match);
            ordered.Add(reverse ? next.Reverse() : next);
        }

        bool closed = ordered.Count == 1
            ? ordered[0].Evaluate(0.0).Point.DistanceTo(ordered[0].Evaluate(1.0).Point) <= tolerance
            : ordered[0].Evaluate(0.0).Point.DistanceTo(ordered[^1].Evaluate(1.0).Point) <= tolerance;
        if (requireClosed && !closed)
            throw new SketchValidationException([new(SketchDiagnosticCode.OpenChain, "The ordered sketch chain is not closed.")]);
        diagnostics = FindSelfIntersections(ordered.ToArray(), closed, tolerance);
        if (diagnostics.Count != 0) throw new SketchValidationException(diagnostics);
        return new(ordered.ToArray(), closed, tolerance);
    }

    public IReadOnlyList<SketchDiagnostic> Inspect()
    {
        List<SketchDiagnostic> result = FindLocalDefects(curves, Tolerance);
        if (!IsClosed) result.Add(new(SketchDiagnosticCode.OpenChain, "The sketch chain is open."));
        result.AddRange(FindSelfIntersections(curves, IsClosed, Tolerance));
        return result;
    }

    public Shape BuildWire(SketchPlane plane)
    {
        ArgumentNullException.ThrowIfNull(plane);
        return NativeSketchTopology.BuildWire(curves, plane, Tolerance);
    }

    public Shape Offset(
        SketchPlane plane, double distance, PlanarOffsetJoin join = PlanarOffsetJoin.Arc)
    {
        if (!double.IsFinite(distance) || Math.Abs(distance) <= Tolerance)
            throw new ArgumentOutOfRangeException(nameof(distance));
        using Shape wire = BuildWire(plane);
        return NativeSketchTopology.OffsetPlanarWire(wire, distance, 0.0, join);
    }

    public SketchLoopMeasurement Measure()
    {
        using Shape wire = BuildWire(SketchPlane.XY);
        double perimeter = wire.InspectProperties(MassPropertyKind.Length).Mass;
        ModelBounds bounds = wire.GetBoundingBox();
        double signedArea = IsClosed ? curves.Sum(IntegrateArea) : 0.0;
        return new(perimeter, signedArea, signedArea > 0.0,
            new(new(bounds.Minimum.X, bounds.Minimum.Y), new(bounds.Maximum.X, bounds.Maximum.Y)));
    }

    internal bool Contains(SketchPoint2d point, double tolerance)
    {
        using Shape wire = BuildWire(SketchPlane.XY);
        return NativeSketchTopology.Contains(wire, point, tolerance);
    }

    internal SketchCurveChain2d Reverse()
    {
        SketchCurve2d[] reversed = curves.Reverse().Select(value => value.Reverse()).ToArray();
        return new(reversed, IsClosed, Tolerance);
    }

    private static List<SketchDiagnostic> FindLocalDefects(SketchCurve2d[] curves, double tolerance)
    {
        List<SketchDiagnostic> result = [];
        for (int index = 0; index < curves.Length; ++index)
            if (curves[index].Kind is SketchCurveKind.Bezier or SketchCurveKind.BSpline
                && curves[index].Intersect(curves[index], tolerance).Any(value =>
                    Math.Abs(value.FirstNormalizedParameter - value.SecondNormalizedParameter) > 1e-7
                    && !(Math.Min(value.FirstNormalizedParameter, value.SecondNormalizedParameter) <= 1e-7
                        && Math.Max(value.FirstNormalizedParameter, value.SecondNormalizedParameter) >= 1 - 1e-7)))
                result.Add(new(SketchDiagnosticCode.SelfIntersection, $"Curve {index} intersects itself.", index, index));
        for (int first = 0; first < curves.Length; ++first)
        {
            SketchPoint2d firstStart = curves[first].Evaluate(0.0).Point;
            SketchPoint2d firstEnd = curves[first].Evaluate(1.0).Point;
            if (curves[first].Kind == SketchCurveKind.Segment && firstStart.DistanceTo(firstEnd) <= tolerance)
                result.Add(new(SketchDiagnosticCode.ZeroLength, $"Curve {first} has zero length.", first));
            for (int second = first + 1; second < curves.Length; ++second)
            {
                SketchPoint2d secondStart = curves[second].Evaluate(0.0).Point;
                SketchPoint2d secondEnd = curves[second].Evaluate(1.0).Point;
                bool sameEnds = firstStart.DistanceTo(secondStart) <= tolerance && firstEnd.DistanceTo(secondEnd) <= tolerance;
                bool reversedEnds = firstStart.DistanceTo(secondEnd) <= tolerance && firstEnd.DistanceTo(secondStart) <= tolerance;
                if ((sameEnds || reversedEnds)
                    && curves[first].Evaluate(0.5).Point.DistanceTo(curves[second].Evaluate(0.5).Point) <= tolerance)
                    result.Add(new(SketchDiagnosticCode.DuplicateCurve, $"Curves {first} and {second} are duplicates.", first, second));
            }
        }
        return result;
    }

    private static List<SketchDiagnostic> FindSelfIntersections(
        SketchCurve2d[] curves, bool closed, double tolerance)
    {
        List<SketchDiagnostic> result = [];
        for (int first = 0; first < curves.Length; ++first)
        for (int second = first + 1; second < curves.Length; ++second)
        {
            bool adjacent = second == first + 1 || closed && first == 0 && second == curves.Length - 1;
            foreach (SketchIntersection intersection in curves[first].Intersect(curves[second], tolerance))
            {
                bool sharedEnd = adjacent &&
                    (intersection.FirstNormalizedParameter <= 1e-7 || intersection.FirstNormalizedParameter >= 1.0 - 1e-7) &&
                    (intersection.SecondNormalizedParameter <= 1e-7 || intersection.SecondNormalizedParameter >= 1.0 - 1e-7);
                if (!sharedEnd)
                {
                    result.Add(new(SketchDiagnosticCode.SelfIntersection,
                        $"Curves {first} and {second} intersect inside the chain.", first, second));
                    break;
                }
            }
        }
        return result;
    }

    private static double IntegrateArea(SketchCurve2d curve)
    {
        // Green's theorem on the curve, subdivided at every B-spline knot. Fixed
        // display tessellation is not an area measurement or a nesting classifier.
        double[] breaks = curve.Knots.Select(curve.ToNormalized)
            .Select(value => curve.Reversed ? 1 - value : value)
            .Where(value => value > 0 && value < 1).Append(0).Append(1).Order().Distinct().ToArray();
        double total = 0;
        for (int index = 0; index + 1 < breaks.Length; ++index)
        {
            double a = breaks[index], b = breaks[index + 1];
            double whole = Gauss(a, b, true);
            total += Integrate(a, b, 1e-10 * Math.Max(1, Math.Abs(whole)), 20);
        }
        return total;

        double Value(double parameter)
        {
            SketchEvaluation value = curve.Evaluate(parameter);
            return 0.5 * (value.Point.X * value.FirstDerivative.Y - value.Point.Y * value.FirstDerivative.X)
                * (curve.LastParameter - curve.FirstParameter);
        }

        double Gauss(double a, double b, bool high)
        {
            // Interior Gauss nodes avoid C0 knot derivatives entirely. A one-ULP
            // normalized nudge can round back onto the native knot, so Simpson
            // endpoints do not reliably select a one-sided native derivative.
            ReadOnlySpan<double> nodes = high
                ? [.9894009349916499,.9445750230732326,.8656312023878318,.7554044083550030,
                   .6178762444026438,.4580167776572274,.2816035507792589,.0950125098376374]
                : [.9602898564975363,.7966664774136267,.5255324099163290,.1834346424956498];
            ReadOnlySpan<double> weights = high
                ? [.02715245941175409,.06225352393864789,.09515851168249278,.12462897125553387,
                   .14959598881657673,.16915651939500254,.18260341504492359,.18945061045506850]
                : [.1012285362903763,.2223810344533745,.3137066458778873,.3626837833783620];
            double middle = (a + b) / 2, half = (b - a) / 2, sum = 0;
            for (int i = 0; i < nodes.Length; ++i)
                sum += weights[i] * (Value(middle - half * nodes[i]) + Value(middle + half * nodes[i]));
            return half * sum;
        }

        double Integrate(double a, double b, double tolerance, int depth)
        {
            double lower = Gauss(a, b, false), higher = Gauss(a, b, true);
            if (Math.Abs(higher - lower) <= tolerance) return higher;
            if (depth == 0) throw new InvalidOperationException("Sketch area integration did not converge.");
            double middle = (a + b) / 2;
            if (middle == a || middle == b) throw new InvalidOperationException("Sketch area integration exhausted parameter precision.");
            return Integrate(a, middle, tolerance / 2, depth - 1)
                + Integrate(middle, b, tolerance / 2, depth - 1);
        }
    }
}
