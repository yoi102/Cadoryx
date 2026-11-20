using OCCT;
using Shape = OCCT.TopoDS_Shape;

namespace Cadoryx.NativeOcct.Sketches;

/// <summary>One closed outer loop and zero or more nested hole loops.</summary>
public sealed class SketchProfile2d
{
    private readonly SketchCurveChain2d[] holes;
    private SketchProfile2d(SketchCurveChain2d outer, SketchCurveChain2d[] holes)
        => (Outer, this.holes) = (outer, holes);
    public SketchCurveChain2d Outer { get; }
    public IReadOnlyList<SketchCurveChain2d> Holes => Array.AsReadOnly((SketchCurveChain2d[])holes.Clone());

    public static SketchProfile2d Create(
        SketchCurveChain2d outer, IReadOnlyList<SketchCurveChain2d>? holes = null,
        double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(outer); SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (!outer.IsClosed) throw new SketchValidationException([new(SketchDiagnosticCode.OpenChain, "The profile outer loop is open.")]);
        SketchCurveChain2d[] copiedHoles = holes?.ToArray() ?? [];
        if (copiedHoles.Any(value => value is null || !value.IsClosed))
            throw new SketchValidationException([new(SketchDiagnosticCode.OpenChain, "Every profile hole must be a closed loop.")]);
        SketchCurveChain2d normalizedOuter = outer.Measure().SignedArea < 0.0 ? outer.Reverse() : outer;
        for (int index = 0; index < copiedHoles.Length; ++index)
            if (copiedHoles[index].Measure().SignedArea > 0.0) copiedHoles[index] = copiedHoles[index].Reverse();
        ValidateNesting(normalizedOuter, copiedHoles, tolerance);
        return new(normalizedOuter, copiedHoles);
    }

    public static SketchProfile2d Classify(
        IReadOnlyList<SketchCurveChain2d> loops, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(loops);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (loops.Count == 0) throw new ArgumentException("At least one loop is required.", nameof(loops));
        if (loops.Any(value => value is null)) throw new ArgumentException("A profile loop is null.", nameof(loops));
        SketchCurveChain2d[] ordered = loops.OrderByDescending(value => Math.Abs(value.Measure().SignedArea)).ToArray();
        return Create(ordered[0], ordered.Skip(1).ToArray(), tolerance);
    }

    public Shape CreateFace(SketchPlane plane)
    {
        ArgumentNullException.ThrowIfNull(plane);
        using var outer = Outer.BuildWire(plane);
        var inner = new List<Shape>();
        try
        {
            foreach (var hole in holes)
            {
                var wire = hole.BuildWire(plane);
                try { inner.Add(wire); }
                catch { wire?.Dispose(); throw; }
            }
            return NativeSketchTopology.CreateFace(outer, inner);
        }
        finally { foreach (var wire in inner) wire?.Dispose(); }
    }

    public Shape Extrude(SketchPlane plane, double distance)
    {
        if (!double.IsFinite(distance) || Math.Abs(distance) <= 1e-12) throw new ArgumentOutOfRangeException(nameof(distance));
        using Shape face = CreateFace(plane);
        using var direction = new gp_Vec(plane.Normal.X * distance, plane.Normal.Y * distance, plane.Normal.Z * distance);
        return face.Extrude(direction);
    }

    public Shape Revolve(
        SketchPlane plane, SketchPoint2d axisOrigin, SketchDirection2d axisDirection,
        double angleRadians = Math.Tau)
    {
        ArgumentNullException.ThrowIfNull(plane); axisDirection.Validate();
        if (!double.IsFinite(angleRadians) || Math.Abs(angleRadians) <= 1e-12 || Math.Abs(angleRadians) > Math.Tau + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(angleRadians));
        ModelPoint origin = plane.ToWorld(axisOrigin); ModelPoint direction = plane.ToWorldDirection(axisDirection);
        using Shape face = CreateFace(plane);
        using var point = new gp_Pnt(origin.X, origin.Y, origin.Z);
        using var unit = new gp_Dir(direction.X, direction.Y, direction.Z);
        using var axis = new gp_Ax1(point, unit);
        return face.Revolve(axis, angleRadians);
    }

    public Shape AddTo(Shape target, SketchPlane plane, double distance)
    {
        ArgumentNullException.ThrowIfNull(target); using Shape feature = Extrude(plane, distance); return target.Fuse(feature);
    }
    public Shape CutFrom(Shape target, SketchPlane plane, double distance)
    {
        ArgumentNullException.ThrowIfNull(target); using Shape feature = Extrude(plane, distance); return target.Cut(feature);
    }

    private static void ValidateNesting(
        SketchCurveChain2d outer, SketchCurveChain2d[] holes, double tolerance)
    {
        for (int index = 0; index < holes.Length; ++index)
        {
            SketchPoint2d testPoint = holes[index].Curves[0].Evaluate(0).Point;
            if (!outer.Contains(testPoint, tolerance))
                throw new SketchValidationException([new(SketchDiagnosticCode.AmbiguousNesting, $"Hole loop {index} is not inside the outer loop.")]);
            for (int other = index + 1; other < holes.Length; ++other)
            {
                foreach (SketchCurve2d firstCurve in holes[index].Curves)
                foreach (SketchCurve2d secondCurve in holes[other].Curves)
                    if (firstCurve.Intersect(secondCurve, tolerance).Count != 0)
                        throw new SketchValidationException([new(SketchDiagnosticCode.AmbiguousNesting, "Hole loops intersect or touch.", index, other)]);
                SketchPoint2d otherPoint = holes[other].Curves[0].Evaluate(0).Point;
                if (holes[index].Contains(otherPoint, tolerance) || holes[other].Contains(testPoint, tolerance))
                    throw new SketchValidationException([new(SketchDiagnosticCode.AmbiguousNesting, "Nested or overlapping hole loops are ambiguous.", index, other)]);
            }
            foreach (SketchCurve2d outerCurve in outer.Curves)
            foreach (SketchCurve2d holeCurve in holes[index].Curves)
                if (outerCurve.Intersect(holeCurve, tolerance).Count != 0)
                    throw new SketchValidationException([new(SketchDiagnosticCode.AmbiguousNesting, $"Hole loop {index} intersects the outer loop.")]);
        }
    }

}
