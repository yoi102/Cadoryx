using OCCT;

namespace Cadoryx.NativeOcct.BoundaryProjection;

// Managed port of the retired OcctSharp DirectionalBoundaryProjections (D8 native fragments
// d8_complete_boundary / d8_context / d8_original_local_values / d8_exact_line_projection).
// All geometry is read through OCCT.CSharp.Wrapper; every original guard of the native
// implementation that inspects the original graph is kept. The native SDK additionally
// re-copied the whole face graph and compared the copy with the original; here no copied
// face graph is used for any result (every published curve is an independent Copy() of the
// original geometry), so those copy-integrity comparisons have no counterpart.

public readonly record struct Point3(double X, double Y, double Z);
public readonly record struct Direction3d(double X, double Y, double Z);
public readonly record struct Axis3(Point3 Origin, Direction3d Normal, Direction3d XDirection, Direction3d YDirection);

/// <summary>Exact original occurrence identity local to one source face traversal. Orientation 0/1 is
/// original Forward/Reversed; OriginalLocation is the 3x4 row-major edge location.</summary>
public sealed record DirectionalBoundaryOccurrence(int LoopIndex, int OriginalOrdinal, bool IsOuter, int OriginalOrientation,
    bool IsSeam, bool IsDegenerate, GeomAbs_CurveType OriginalCurveType, double OriginalFirst, double OriginalLast,
    double MaximumPoleProjectionError, IReadOnlyList<double> OriginalLocation, int OriginalFaceOrientation, int OriginalWireOrientation)
{
    /// <summary>Concrete projected family: an original line is published as its exact degree-1 B-spline.</summary>
    public GeomAbs_CurveType ProjectedCurveType =>
        OriginalCurveType == GeomAbs_CurveType.GeomAbs_Line ? GeomAbs_CurveType.GeomAbs_BSplineCurve : OriginalCurveType;
}

public sealed record OriginalLocalTransformState(int NativeForm, double ScaleFactor, IReadOnlyList<double> UnscaledHRowMajor, Point3 Translation);
public sealed record OriginalLocalCurveTrimInterval(double FirstParameter, double LastParameter);

/// <summary>Detached original local coefficients, captured before any copy or transform.</summary>
public sealed record OriginalLocalCurveCoefficients(DirectionalBoundaryOccurrence Occurrence, GeomAbs_CurveType LocalBasisType,
    IReadOnlyList<OriginalLocalCurveTrimInterval> TrimChain, Point3? LineOrigin, Point3? LineDirection, int? Degree,
    bool? NativeClassifiedRational, bool IsPeriodic, IReadOnlyList<Point3> Poles, IReadOnlyList<double> ActualDenseWeights,
    IReadOnlyList<double> Knots, IReadOnlyList<int> Multiplicities, OriginalLocalTransformState OriginalCombinedTransform);

/// <summary>Detached raw ledger of the complete original context closure (paths, aliasing, representations, locations).</summary>
public sealed class DirectionalBoundaryContextSnapshot
{
    internal DirectionalBoundaryContextSnapshot(double[] values)
    {
        if (values.Length < 16 || values.Length > 1048576 || values[0] != 1)
            throw new InvalidDataException("Invalid contextual boundary snapshot.");
        int Integer(int at, int minimum, int maximum)
        {
            double x = values[at];
            if (!double.IsFinite(x) || x < minimum || x > maximum || x != Math.Truncate(x))
                throw new InvalidDataException("Invalid context ledger integer.");
            return (int)x;
        }
        TopologyOccurrenceCount = Integer(1, 1, 32768); UniqueShapeCount = Integer(2, 1, 8192);
        RepresentationCount = Integer(3, 0, 32768); SurfaceCount = Integer(4, 1, 32768);
        Curve3dCount = Integer(5, 0, 32768); Curve2dCount = Integer(6, 0, 32768);
        SelectedTopologyOccurrence = Integer(7, 0, TopologyOccurrenceCount - 1);
        RetainedOnlySupportSurfaceCount = Integer(8, 0, SurfaceCount);
        LocationCount = Integer(9, 0, 32768); DatumCount = Integer(10, 0, 32768);
        int cursor = 11;
        for (int section = 0; section < 5; section++)
        {
            if (cursor >= values.Length) throw new InvalidDataException("Missing context ledger section.");
            int size = Integer(cursor++, 0, 1048576);
            if (size > values.Length - cursor) throw new InvalidDataException("Truncated context ledger section.");
            if (section == 0 && size != TopologyOccurrenceCount * 7 || section == 1 && size % 3 != 0 ||
                section == 2 && size != RepresentationCount * 13 || section == 4 && size != DatumCount * 15)
                throw new InvalidDataException("Invalid context ledger section cardinality.");
            cursor += size;
        }
        if (cursor != values.Length) throw new InvalidDataException("Trailing context ledger values.");
        NativeValues = Array.AsReadOnly((double[])values.Clone());
    }
    public int TopologyOccurrenceCount { get; }
    public int UniqueShapeCount { get; }
    public int RepresentationCount { get; }
    public int SurfaceCount { get; }
    public int Curve3dCount { get; }
    public int Curve2dCount { get; }
    public int SelectedTopologyOccurrence { get; }
    public int RetainedOnlySupportSurfaceCount { get; }
    public int LocationCount { get; }
    public int DatumCount { get; }
    public IReadOnlyList<double> NativeValues { get; }
}

/// <summary>Owns the complete projected original occurrences of one face.</summary>
public sealed class DirectionalBoundaryProjection : IDisposable
{
    private readonly TopoDS_Face face;
    private readonly Entry[] entries;
    private readonly DirectionalBoundaryContextSnapshot? context;
    private bool disposed;

    internal sealed class Entry : IDisposable
    {
        public required DirectionalBoundaryOccurrence Occurrence { get; init; }
        public required Handle_Geom_Curve SourceWorld { get; init; }
        public required Handle_Geom_Curve Projected { get; init; }
        public required double[] OriginalLocal { get; init; }
        public void Dispose() { SourceWorld.Dispose(); Projected.Dispose(); }
    }

    internal DirectionalBoundaryProjection(TopoDS_Face face, Entry[] entries, DirectionalBoundaryContextSnapshot? context)
    {
        this.face = face; this.entries = entries; this.context = context;
        Occurrences = Array.AsReadOnly(entries.Select(e => e.Occurrence).ToArray());
    }

    public IReadOnlyList<DirectionalBoundaryOccurrence> Occurrences { get; }

    /// <summary>Independent finite copy of the original-world or projected curve on [OriginalFirst, OriginalLast].</summary>
    public Handle_Geom_Curve CopyCurve(int occurrence, bool projected = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (occurrence < 0 || occurrence >= entries.Length) throw new ArgumentOutOfRangeException(nameof(occurrence));
        var entry = entries[occurrence];
        using var source = (projected ? entry.Projected : entry.SourceWorld).Copy();
        using var copy = Handle_Geom_Curve.DownCast(source);
        if (copy.IsNull()) throw new InvalidDataException("Independent finite boundary curve copy failed.");
        var finite = Handle_Geom_TrimmedCurve.Create(copy, entry.Occurrence.OriginalFirst, entry.Occurrence.OriginalLast, true, false);
        if (!SameBits(finite.FirstParameter(), entry.Occurrence.OriginalFirst) || !SameBits(finite.LastParameter(), entry.Occurrence.OriginalLast))
        {
            finite.Dispose();
            throw new InvalidDataException("Finite boundary curve copy changed original range.");
        }
        return finite.AsGeom_Curve();
    }

    /// <summary>Independent copy of the original source face graph.</summary>
    public TopoDS_Shape CopySourceFace()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var copier = new BRepBuilderAPI_Copy(face, true, false);
        if (!copier.IsDone()) throw new InvalidDataException("Independent source face graph copy failed.");
        return copier.Shape();
    }

    public OriginalLocalCurveCoefficients GetOriginalLocalCoefficients(int occurrence)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (occurrence < 0 || occurrence >= entries.Length) throw new ArgumentOutOfRangeException(nameof(occurrence));
        return DirectionalBoundaryProjections.ParseOriginalLocalCoefficients(entries[occurrence].OriginalLocal, entries[occurrence].Occurrence);
    }

    /// <summary>The original context ledger; standalone single-face projections have none.</summary>
    public DirectionalBoundaryContextSnapshot GetContextSnapshot()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return context ?? throw new InvalidOperationException("A standalone face projection has no context ledger.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var entry in entries) entry.Dispose();
        face.Dispose();
    }

    internal static bool SameBits(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
}

public static partial class DirectionalBoundaryProjections
{
    private const int MaxWires = 128, MaxEdges = 8192, MaxPoles = 4096;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static void Finite(double x) => Require(double.IsFinite(x) && Math.Abs(x) <= 1e12, "Nonfinite/excessive original boundary value.");


    /// <summary>Entire original face boundary projected along <paramref name="direction"/> onto <paramref name="plane"/>.
    /// Only B-spline/Bezier 3D boundaries on a plane/B-spline/Bezier support with exactly one 3D curve and one pcurve
    /// per edge are admitted; no fitting or sampling fallback.</summary>
    public static DirectionalBoundaryProjection Project(TopoDS_Shape originalFace, Axis3 plane, Direction3d direction,
        double minimumAbsNormalDotDirection = 1e-6, double coefficientTolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(originalFace);
        var frame = Frame(plane, direction, minimumAbsNormalDotDirection, coefficientTolerance);
        try
        {
            Require(originalFace.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE, "Complete original boundary source must be a face.");
            var face = TopoDSFunctions.Face(originalFace);
            try
            {
                Require(face.Orientation() is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED,
                    "Original face orientation is unproven for material traversal.");
                SurfaceBudget(face);
                RawBoundaryBudget(face);
                var entries = ProjectFace(face, frame, coefficientTolerance, context: false);
                var copy = TopoDSFunctions.Face(face);
                return new DirectionalBoundaryProjection(copy, entries, null);
            }
            finally { face.Dispose(); }
        }
        finally { frame.Dispose(); }
    }

    /// <summary>Projects the complete boundary of an exact oriented face member inside its original graph. The
    /// whole original closure is guarded and recorded in a context ledger; foreign or ambiguous members reject.</summary>
    public static DirectionalBoundaryProjection ProjectInContext(TopoDS_Shape originalGraph, TopoDS_Shape exactFaceMember,
        Axis3 plane, Direction3d direction, double minimumAbsNormalDotDirection = 1e-6, double coefficientTolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(originalGraph); ArgumentNullException.ThrowIfNull(exactFaceMember);
        var frame = Frame(plane, direction, minimumAbsNormalDotDirection, coefficientTolerance);
        try
        {
            Require(exactFaceMember.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE, "Context selection must be an original face member.");
            using var capture = new ContextCapture(originalGraph, exactFaceMember);
            var snapshot = capture.Snapshot();
            var face = capture.Selected();
            try
            {
                Require(face.Orientation() is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED,
                    "Selected context face orientation is unproven.");
                var entries = ProjectFace(face, frame, coefficientTolerance, context: true);
                using (var again = new ContextCapture(originalGraph, exactFaceMember))
                {
                    var after = again.Snapshot();
                    Require(after.Length == snapshot.Length && after.Zip(snapshot).All(p => DirectionalBoundaryProjection.SameBits(p.First, p.Second)),
                        "The original context closure changed during projection.");
                }
                var copy = TopoDSFunctions.Face(face);
                return new DirectionalBoundaryProjection(copy, entries, new DirectionalBoundaryContextSnapshot(snapshot));
            }
            finally { face.Dispose(); }
        }
        finally { frame.Dispose(); }
    }

    private sealed class ProjectionFrame : IDisposable
    {
        public required gp_Ax3 Plane { get; init; }
        public required gp_Dir Direction { get; init; }
        public required gp_Dir Normal { get; init; }
        public required double Dot { get; init; }
        public void Dispose() { Plane.Dispose(); Direction.Dispose(); Normal.Dispose(); }
    }

    private static ProjectionFrame Frame(Axis3 plane, Direction3d direction, double minimumAbsDot, double coefficientTolerance)
    {
        double[] values = [plane.Origin.X, plane.Origin.Y, plane.Origin.Z, plane.Normal.X, plane.Normal.Y, plane.Normal.Z,
            plane.XDirection.X, plane.XDirection.Y, plane.XDirection.Z, plane.YDirection.X, plane.YDirection.Y, plane.YDirection.Z,
            direction.X, direction.Y, direction.Z];
        if (values.Any(v => !double.IsFinite(v)) || !double.IsFinite(minimumAbsDot) || minimumAbsDot <= 0 || minimumAbsDot > 1 ||
            !double.IsFinite(coefficientTolerance) || coefficientTolerance <= 0 || coefficientTolerance > 1)
            throw new ArgumentOutOfRangeException(nameof(plane));
        foreach (var v in values) Finite(v);
        foreach (int start in new[] { 3, 6, 9, 12 })
            Require(Math.Abs(Math.Sqrt(values[start] * values[start] + values[start + 1] * values[start + 1] + values[start + 2] * values[start + 2]) - 1) <= 1e-12,
                "Original projection frame/direction must already be normalized.");
        var normal = new gp_Dir(values[3], values[4], values[5]);
        using var x = new gp_Dir(values[6], values[7], values[8]);
        using var y = new gp_Dir(values[9], values[10], values[11]);
        var d = new gp_Dir(values[12], values[13], values[14]);
        try
        {
            using var crossed = normal.Crossed(x);
            Require(Math.Abs(normal.Dot(x)) <= 1e-12 && Math.Abs(normal.Dot(y)) <= 1e-12 && Math.Abs(x.Dot(y)) <= 1e-12 && crossed.Dot(y) >= 1 - 1e-12,
                "Original plane frame is not orthonormal with preserved handedness.");
            double dot = normal.Dot(d);
            Require(Math.Abs(dot) >= minimumAbsDot, "Projection direction is parallel or insufficiently conditioned.");
            using var origin = new gp_Pnt(values[0], values[1], values[2]);
            return new ProjectionFrame { Plane = new gp_Ax3(origin, normal, x), Direction = d, Normal = normal, Dot = dot };
        }
        catch { normal.Dispose(); d.Dispose(); throw; }
    }

    // ---- original graph guards ---------------------------------------------------------------

    private sealed class WireManifest : IDisposable
    {
        public required TopoDS_Wire Wire { get; init; }
        public bool Outer { get; init; }
        public List<TopoDS_Edge> Direct { get; } = [];
        public List<TopoDS_Edge> Ordered { get; } = [];
        public void Dispose() { Wire.Dispose(); foreach (var e in Direct) e.Dispose(); foreach (var e in Ordered) e.Dispose(); }
    }

    private static List<WireManifest> Manifest(TopoDS_Face face)
    {
        using (var tShape = face.TShape()) Require(Handle_BRep_TFace.IsExactNativeType(tShape.AsStandard_Transient()), "Original face implementation is outside the known graph profile.");
        var result = new List<WireManifest>();
        try
        {
            using var outer = BRepTools.OuterWire(face);
            Require(!outer.IsNull(), "Original face has no proven outer wire.");
            int total = 0, outerCount = 0, faceChildren = 0;
            using (var child = new TopoDS_Iterator(face, true, true))
                for (; child.More(); child.Next())
                {
                    using var value = child.Value();
                    Require(++faceChildren <= MaxWires, "Original face child-wire budget exceeded.");
                    Require(value.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE, "Original face contains an unaccounted non-wire child.");
                }
            using var explorer = new TopExp_Explorer(face, TopAbs_ShapeEnum.TopAbs_WIRE);
            for (; explorer.More(); explorer.Next())
            {
                Require(result.Count < MaxWires, "Original boundary wire budget exceeded.");
                using var current = explorer.Current();
                var wire = TopoDSFunctions.Wire(current);
                var item = new WireManifest { Wire = wire, Outer = wire.IsSame(outer) };
                result.Add(item);
                if (item.Outer) ++outerCount;
                using (var child = new TopoDS_Iterator(wire, true, true))
                    for (; child.More(); child.Next())
                    {
                        using var value = child.Value();
                        Require(value.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE, "Original wire contains an unaccounted non-edge child.");
                        Require(++total <= MaxEdges, "Original boundary edge occurrence budget exceeded.");
                        item.Direct.Add(TopoDSFunctions.Edge(value));
                    }
                Require(item.Direct.Count > 0 && wire.Orientation() is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED,
                    "Original wire has no complete oriented edge occurrence set.");
                using (var ordered = new BRepTools_WireExplorer(wire, face))
                    for (; ordered.More(); ordered.Next())
                    {
                        Require(item.Ordered.Count < item.Direct.Count, "WireExplorer repeats or exceeds original occurrence set.");
                        item.Ordered.Add(ordered.Current());
                    }
                // IsEqual checks TShape identity, location and orientation; each repeated occurrence consumes one match.
                Multiset(item.Direct, item.Ordered);
            }
            Require(result.Count > 0 && outerCount == 1 && result.Count == faceChildren,
                "Original complete boundary needs exactly one outer wire and all direct hole wires.");
            return result;
        }
        catch { foreach (var item in result) item.Dispose(); throw; }
    }

    private static void Multiset(List<TopoDS_Edge> expected, List<TopoDS_Edge> observed)
    {
        Require(expected.Count == observed.Count, "Original wire occurrence cardinality mismatch.");
        var used = new bool[observed.Count];
        foreach (var edge in expected)
        {
            bool found = false;
            for (int i = 0; i < observed.Count; i++)
                if (!used[i] && edge.IsEqual(observed[i])) { used[i] = found = true; break; }
            Require(found, "Original wire orientation/location/identity occurrence multiset mismatch.");
        }
    }

    /// <summary>Walks the trim chain of an original 3D curve; returns pole count (0 for a line).</summary>
    private static int CurveBudget(Handle_Geom_Curve source, bool allowLine)
    {
        var curve = source.Share()!;
        var seen = new List<Handle_Geom_Curve>();
        try
        {
            for (int depth = 0; ; ++depth)
            {
                Require(!curve.IsNull() && depth <= 8 && !seen.Any(v => v.IsSameHandle(curve)), "Null/cyclic/excessively nested original 3D boundary curve.");
                seen.Add(curve.Share()!);
                if (Handle_Geom_TrimmedCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var trimmed = Handle_Geom_TrimmedCurve.DownCast(curve)!;
                    var basis = trimmed.BasisCurve();
                    curve.Dispose(); curve = basis;
                    continue;
                }
                if (Handle_Geom_BSplineCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var value = Handle_Geom_BSplineCurve.DownCast(curve)!;
                    Require(!value.HasEvalRepresentation(), "Original spline has an unproven alternate evaluator.");
                    Require(value.NbPoles() <= MaxPoles && value.NbKnots() <= MaxPoles && value.Degree() <= 25, "Original spline boundary complexity budget exceeded.");
                    return value.NbPoles();
                }
                if (Handle_Geom_BezierCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var value = Handle_Geom_BezierCurve.DownCast(curve)!;
                    Require(!value.HasEvalRepresentation(), "Original Bezier has an unproven alternate evaluator.");
                    Require(value.NbPoles() <= MaxPoles && value.Degree() <= 25, "Original Bezier boundary complexity budget exceeded.");
                    return value.NbPoles();
                }
                Require(allowLine && Handle_Geom_Line.IsExactNativeType(curve.AsStandard_Transient()), "Original analytic/offset/custom boundary curve has no proven no-fitting dispatch.");
                return 0;
            }
        }
        finally { curve?.Dispose(); foreach (var v in seen) v.Dispose(); }
    }

    private static void SurfaceBudget(TopoDS_Face face)
    {
        using var location = new TopLoc_Location();
        var surface = BRep_Tool.Surface(face, location);
        var seen = new List<Handle_Geom_Surface>();
        try
        {
            for (int depth = 0; ; ++depth)
            {
                Require(!surface.IsNull() && depth <= 8 && !seen.Any(v => v.IsSameHandle(surface)), "Null/cyclic/excessive original face supporting surface.");
                seen.Add(surface.Share()!);
                if (Handle_Geom_RectangularTrimmedSurface.IsExactNativeType(surface.AsStandard_Transient()))
                {
                    using var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(surface)!;
                    var basis = trimmed.BasisSurface();
                    surface.Dispose(); surface = basis;
                    continue;
                }
                if (Handle_Geom_Plane.IsExactNativeType(surface.AsStandard_Transient())) return;
                if (Handle_Geom_BSplineSurface.IsExactNativeType(surface.AsStandard_Transient()))
                {
                    using var value = Handle_Geom_BSplineSurface.DownCast(surface)!;
                    Require(!value.HasEvalRepresentation() && (long)value.NbUPoles() * value.NbVPoles() <= 65536 && value.NbUKnots() <= 4096 && value.NbVKnots() <= 4096,
                        "Original face evaluator/coefficient budget is unproven.");
                    return;
                }
                if (Handle_Geom_BezierSurface.IsExactNativeType(surface.AsStandard_Transient()))
                {
                    using var value = Handle_Geom_BezierSurface.DownCast(surface)!;
                    Require(!value.HasEvalRepresentation() && (long)value.NbUPoles() * value.NbVPoles() <= 65536,
                        "Original face evaluator/coefficient budget is unproven.");
                    return;
                }
                Require(false, "Original supporting surface implementation requires separate geometry-copy qualification.");
            }
        }
        finally { surface?.Dispose(); foreach (var v in seen) v.Dispose(); }
    }

    private static int PCurveBudget(Handle_Geom2d_Curve? source)
    {
        Require(source is not null && !source.IsNull(), "Original pcurve is null.");
        var curve = source!.Share()!;
        var seen = new List<Handle_Geom2d_Curve>();
        try
        {
            for (int depth = 0; ; ++depth)
            {
                Require(!curve.IsNull() && depth <= 8 && !seen.Any(v => v.IsSameHandle(curve)), "Original pcurve is null/cyclic/excessively nested.");
                seen.Add(curve.Share()!);
                if (Handle_Geom2d_TrimmedCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve)!;
                    var basis = trimmed.BasisCurve();
                    curve.Dispose(); curve = basis;
                    continue;
                }
                if (Handle_Geom2d_BSplineCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var value = Handle_Geom2d_BSplineCurve.DownCast(curve)!;
                    Require(!value.HasEvalRepresentation() && value.NbPoles() <= 4096 && value.NbKnots() <= 4096, "Original pcurve evaluator/complexity budget is unproven.");
                    return value.NbPoles();
                }
                if (Handle_Geom2d_BezierCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var value = Handle_Geom2d_BezierCurve.DownCast(curve)!;
                    Require(!value.HasEvalRepresentation() && value.NbPoles() <= 4096, "Original pcurve evaluator/complexity budget is unproven.");
                    return value.NbPoles();
                }
                Require(Handle_Geom2d_Line.IsExactNativeType(curve.AsStandard_Transient()) || Handle_Geom2d_Circle.IsExactNativeType(curve.AsStandard_Transient()) || Handle_Geom2d_Ellipse.IsExactNativeType(curve.AsStandard_Transient()) ||
                    Handle_Geom2d_Hyperbola.IsExactNativeType(curve.AsStandard_Transient()) || Handle_Geom2d_Parabola.IsExactNativeType(curve.AsStandard_Transient()), "Original pcurve implementation has no bounded copy contract.");
                return 0;
            }
        }
        finally { curve?.Dispose(); foreach (var v in seen) v.Dispose(); }
    }

    /// <summary>Standalone profile: every edge has exactly one 3D curve and one pcurve on this face's surface.</summary>
    private static void RepresentationBudget(TopoDS_Edge edge, TopoDS_Face face, ref long total3d, ref long total2d)
    {
        using (var tShape = edge.TShape()) Require(Handle_BRep_TEdge.IsExactNativeType(tShape.AsStandard_Transient()), "Original edge implementation is outside the known graph profile.");
        int vertices = 0;
        using (var it = new TopoDS_Iterator(edge, true, true))
            for (; it.More(); it.Next())
            {
                using var value = it.Value();
                using var vt = value.TShape();
                Require(++vertices <= 2 && value.ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX && Handle_BRep_TVertex.IsExactNativeType(vt.AsStandard_Transient()),
                    "Original edge has an unbounded or unknown vertex graph.");
                using var vertex = TopoDSFunctions.Vertex(value);
                using (var nested = new TopoDS_Iterator(vertex)) Require(!nested.More(), "Original vertex has unexpected nested topology.");
                using var point = BRep_Tool.Pnt(vertex);
                Finite(point.X()); Finite(point.Y()); Finite(point.Z()); Finite(BRep_Tool.Tolerance(vertex)); Finite(BRep_Tool.Parameter(vertex, edge));
            }
        Require(vertices > 0, "Finite original boundary edge has no vertex occurrences.");
        using var location = new TopLoc_Location();
        using var surface = BRep_Tool.Surface(face, location);
        using var edgeShape = edge.TShape();
        using var data = Handle_BRep_TEdge.DownCast(edgeShape)!;
        using var list = data.Curves();
        int representations = 0, curves3d = 0, curves2d = 0;
        int iteratorCount = list.Size();
        for (int iteratorIndex = 1; iteratorIndex <= iteratorCount; ++iteratorIndex)
        {
            using var value = list.Value(iteratorIndex);
            Require(++representations <= 3 && !value.IsNull(), "Original edge representation list exceeds complete known copy profile.");
            using (var repLocation = value.Location())
            using (var t = repLocation.Transformation())
                for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 4; ++c) Finite(t.Value(r, c));
            if (Handle_BRep_Curve3D.IsExactNativeType(value.AsStandard_Transient()))
            {
                ++curves3d;
                using var c3 = value.Curve3D();
                total3d += CurveBudget(c3, allowLine: false);
            }
            else
            {
                bool closed = Handle_BRep_CurveOnClosedSurface.IsExactNativeType(value.AsStandard_Transient());
                Require(closed || Handle_BRep_CurveOnSurface.IsExactNativeType(value.AsStandard_Transient()), "Original graph has polygon/regularity/custom/unaccounted geometry representation.");
                using var support = value.Surface();
                Require(support.IsSameHandle(surface), "Original edge has geometry on an unaccounted supporting surface.");
                ++curves2d;
                using (var p = value.PCurve()) total2d += PCurveBudget(p);
                if (closed) using (var p2 = value.PCurve2()) total2d += PCurveBudget(p2);
            }
            using var range = Handle_BRep_GCurve.DownCast(value);
            Require(!range.IsNull(), "Original geometric range is unavailable.");
            Finite(range!.First()); Finite(range.Last());
            Require(range.First() < range.Last(), "Original geometric representation has an invalid finite range.");
        }
        Require(curves3d == 1 && curves2d == 1 && total3d <= 65536 && total2d <= 131072, "Original complete curve representation set or coefficient budget is unproven.");
    }

    private static void RawBoundaryBudget(TopoDS_Face face)
    {
        using (var tShape = face.TShape()) Require(Handle_BRep_TFace.IsExactNativeType(tShape.AsStandard_Transient()), "Original face implementation is outside the known raw graph profile.");
        int wires = 0, edges = 0; long total3d = 0, total2d = 0;
        using var wireIt = new TopoDS_Iterator(face, true, true);
        for (; wireIt.More(); wireIt.Next())
        {
            using var wire = wireIt.Value();
            using var wt = wire.TShape();
            Require(++wires <= MaxWires && wire.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE && Handle_TopoDS_TWire.IsExactNativeType(wt.AsStandard_Transient()), "Original raw wire child budget/type is unproven.");
            using var item = new TopoDS_Iterator(wire, true, true);
            for (; item.More(); item.Next())
            {
                using var value = item.Value();
                Require(++edges <= MaxEdges && value.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE, "Original raw edge child budget/type is unproven.");
                using var edge = TopoDSFunctions.Edge(value);
                Require(!BRep_Tool.Degenerated(edge), "Original raw degenerate boundary is outside the exact profile.");
                RepresentationBudget(edge, face, ref total3d, ref total2d);
            }
        }
        Require(wires > 0 && edges > 0, "Original raw boundary graph is empty.");
    }

    // ---- projection ----------------------------------------------------------------------------

    private static DirectionalBoundaryProjection.Entry[] ProjectFace(TopoDS_Face face, ProjectionFrame frame, double tolerance, bool context)
    {
        var manifest = Manifest(face);
        var entries = new List<DirectionalBoundaryProjection.Entry>();
        try
        {
            long total3d = 0, total2d = 0;
            using var faceLocation = new TopLoc_Location();
            using var support = BRep_Tool.Surface(face, faceLocation);
            for (int loop = 0; loop < manifest.Count; loop++)
            {
                var wire = manifest[loop];
                for (int ordinal = 0; ordinal < wire.Ordered.Count; ordinal++)
                {
                    var edge = wire.Ordered[ordinal];
                    Require(edge.Orientation() is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED, "Original edge orientation is unproven.");
                    Require(!BRep_Tool.Degenerated(edge), "Original degenerate boundary occurrence requires separate exact-domain proof.");
                    using var location = new TopLoc_Location();
                    double first = 0, last = 0;
                    using var curve = BRep_Tool.Curve(edge, location, ref first, ref last);
                    Require(!curve.IsNull(), "Original boundary occurrence has no 3D curve; no fitting fallback allowed.");
                    Finite(first); Finite(last);
                    Require(first < last, "Original finite edge range is empty/reversed/invalid.");
                    CurveBudget(curve!, allowLine: context);
                    if (context)
                    {
                        LineParameterLocation(curve!, location, first, last);
                        using var relative = faceLocation.Predivided(edge.Location());
                        using var edgeShape = edge.TShape();
                        using var data = Handle_BRep_TEdge.DownCast(edgeShape);
                        Require(!data.IsNull(), "Selected context edge implementation is unknown.");
                        using var list = data!.Curves();
                        int primary = 0, current = 0;
                        int itCount = list.Size();
                        for (int itIndex = 1; itIndex <= itCount; ++itIndex)
                        {
                            using var r = list.Value(itIndex);
                            if (Handle_BRep_Curve3D.IsExactNativeType(r.AsStandard_Transient())) ++primary;
                            if (r.IsCurveOnSurface(support, relative)) ++current;
                        }
                        Require(primary == 1 && current == 1, "Selected context edge needs one original 3D and one exact current-support representation.");
                    }
                    else RepresentationBudget(edge, face, ref total3d, ref total2d);
                    double f = 0, l = 0;
                    using (var pcurve = BRep_Tool.CurveOnSurface(edge, face, ref f, ref l)) PCurveBudget(pcurve);
                    Finite(f); Finite(l);
                    Require(f < l, "Original face pcurve interval is invalid.");
                    bool seam = BRep_Tool.IsClosed(edge, face);
                    if (seam)
                    {
                        using var reversedShape = edge.Reversed();
                        using var reversed = TopoDSFunctions.Edge(reversedShape);
                        using (var second = BRep_Tool.CurveOnSurface(reversed, face, ref f, ref l)) PCurveBudget(second);
                        Finite(f); Finite(l);
                        Require(f < l, "Original second seam pcurve interval is invalid.");
                    }
                    var originalLocal = CaptureOriginalLocal(edge, face, wire.Wire, wire.Outer, loop, ordinal);
                    var matrix = new double[12];
                    using (var t = location.Transformation())
                        for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 4; ++c) { double v = t.Value(r, c); Finite(v); matrix[(r - 1) * 4 + c - 1] = v; }
                    // Independent world copy of the original curve (the native owner transformed its copied-graph curve).
                    using var copiedRoot = curve!.Copy();
                    var sourceWorld = Handle_Geom_Curve.DownCast(copiedRoot);
                    Require(!sourceWorld.IsNull(), "Independent original world curve copy failed.");
                    Handle_Geom_Curve? projected = null;
                    try
                    {
                        using (var t = location.Transformation()) sourceWorld!.Transform(t);
                        using var view = Handle_GeomAdaptor_Curve.Create(sourceWorld, first, last);
                        var type = view.GetType();
                        double maxError;
                        if (type == GeomAbs_CurveType.GeomAbs_Line)
                        {
                            Require(context, "Original 3D effective type lacks a proven no-fitting branch.");
                            using var line = view.Line();
                            projected = ProjectExactLine(line, first, last, frame, tolerance, out maxError).AsGeom_Curve();
                        }
                        else
                        {
                            Require(type is GeomAbs_CurveType.GeomAbs_BezierCurve or GeomAbs_CurveType.GeomAbs_BSplineCurve,
                                "Original 3D effective type lacks a proven no-fitting branch.");
                            using var projector = Handle_ProjLib_ProjectOnPlane.Create(frame.Plane, frame.Direction);
                            projector.Load(view.AsAdaptor3d_Curve(), Precision.Approximation(), true);
                            Require(projector.GetType() == type && DirectionalBoundaryProjection.SameBits(projector.FirstParameter(), first) &&
                                DirectionalBoundaryProjection.SameBits(projector.LastParameter(), last), "Original projected type/finite parameter identity changed.");
                            if (type == GeomAbs_CurveType.GeomAbs_BSplineCurve)
                            {
                                using var before = view.BSpline();
                                var after = projector.BSpline();
                                projected = after.AsGeom_Curve();
                                Require(before.NbKnots() == after.NbKnots() && before.IsPeriodic() == after.IsPeriodic(), "Original knot/periodic structure changed.");
                                for (int i = 1; i <= before.NbKnots(); ++i)
                                    Require(DirectionalBoundaryProjection.SameBits(before.Knot(i), after.Knot(i)) && before.Multiplicity(i) == after.Multiplicity(i),
                                        "Original knot/multiplicity changed.");
                                maxError = CoefficientCheck(before.NbPoles(), before.Degree(), after.NbPoles(), after.Degree(),
                                    before.HasEvalRepresentation() || after.HasEvalRepresentation(), before.Weight, after.Weight, before.Pole, after.Pole, frame);
                            }
                            else
                            {
                                using var before = view.Bezier();
                                var after = projector.Bezier();
                                projected = after.AsGeom_Curve();
                                maxError = CoefficientCheck(before.NbPoles(), before.Degree(), after.NbPoles(), after.Degree(),
                                    before.HasEvalRepresentation() || after.HasEvalRepresentation(), before.Weight, after.Weight, before.Pole, after.Pole, frame);
                            }
                        }
                        Require(maxError <= tolerance, "Complete original pole projection exceeds explicit coefficient tolerance.");
                        var occurrence = new DirectionalBoundaryOccurrence(loop, ordinal, wire.Outer, (int)edge.Orientation(), seam, false, type,
                            first, last, maxError, Array.AsReadOnly(matrix), (int)face.Orientation(), (int)wire.Wire.Orientation());
                        entries.Add(new DirectionalBoundaryProjection.Entry { Occurrence = occurrence, SourceWorld = sourceWorld!, Projected = projected!, OriginalLocal = originalLocal });
                        projected = null; sourceWorld = null;
                    }
                    finally { projected?.Dispose(); sourceWorld?.Dispose(); }
                }
            }
            Require(entries.Count > 0, "No complete original boundary occurrences.");
            return entries.ToArray();
        }
        catch { foreach (var e in entries) e.Dispose(); throw; }
        finally { foreach (var item in manifest) item.Dispose(); }
    }

    private static double CoefficientCheck(int sourcePoles, int sourceDegree, int resultPoles, int resultDegree, bool evaluator,
        Func<int, double> sourceWeight, Func<int, double> resultWeight, Func<int, gp_Pnt> sourcePole, Func<int, gp_Pnt> resultPole, ProjectionFrame frame)
    {
        Require(!evaluator && sourceDegree == resultDegree && sourcePoles == resultPoles, "Original projected curve coefficient/evaluator structure changed.");
        double maximum = 0;
        for (int i = 1; i <= sourcePoles; ++i)
        {
            double weight = sourceWeight(i);
            Finite(weight);
            Require(weight > 0 && DirectionalBoundaryProjection.SameBits(weight, resultWeight(i)), "Original positive weight changed during projection.");
            using var input = sourcePole(i);
            using var output = resultPole(i);
            Finite(input.X()); Finite(input.Y()); Finite(input.Z()); Finite(output.X()); Finite(output.Y()); Finite(output.Z());
            using var exact = ProjectPoint(input, frame);
            double error = exact.Distance(output);
            Require(double.IsFinite(error), "Nonfinite original projected pole error.");
            maximum = Math.Max(maximum, error);
        }
        return maximum;
    }

    private static gp_Pnt ProjectPoint(gp_Pnt point, ProjectionFrame frame)
    {
        using var location = frame.Plane.Location();
        using var toPlane = new gp_Vec(point, location);
        using var normal = new gp_Vec(frame.Normal);
        double alpha = toPlane.Dot(normal) / frame.Dot;
        using var shift = new gp_Vec(frame.Direction);
        using var scaled = shift.Multiplied(alpha);
        return point.Translated(scaled);
    }

    private static Handle_Geom_BSplineCurve ProjectExactLine(gp_Lin line, double first, double last, ProjectionFrame frame, double tolerance, out double maximum)
    {
        Finite(first); Finite(last);
        Require(first < last, "Line has no finite increasing original interval.");
        using var lineDirection = line.Direction();
        using var sourceTangent = new gp_Vec(lineDirection);
        using var normal = new gp_Vec(frame.Normal);
        using var dir = new gp_Vec(frame.Direction);
        using var correction = dir.Multiplied(sourceTangent.Dot(normal) / frame.Dot);
        using var tangent = sourceTangent.Subtracted(correction);
        Finite(tangent.X()); Finite(tangent.Y()); Finite(tangent.Z());
        Require(tangent.Magnitude() > Precision.Confusion(), "Projected line is collapsed or below the explicit stock Precision::Confusion speed threshold.");
        using var lineLocation = line.Location();
        using var origin = ProjectPoint(lineLocation, frame);
        Finite(origin.X()); Finite(origin.Y()); Finite(origin.Z());
        using var poles = new NCollection_Array1_gp_Pnt(1, 2);
        using (var a = tangent.Multiplied(first)) using (var p = origin.Translated(a)) poles.SetValue(1, p);
        using (var b = tangent.Multiplied(last)) using (var p = origin.Translated(b)) poles.SetValue(2, p);
        maximum = 0;
        for (int i = 1; i <= 2; ++i)
        {
            double u = i == 1 ? first : last;
            using var pole = poles.Value(i);
            Finite(pole.X()); Finite(pole.Y()); Finite(pole.Z());
            using var step = sourceTangent.Multiplied(u);
            using var source = lineLocation.Translated(step);
            Finite(source.X()); Finite(source.Y()); Finite(source.Z());
            using var independent = ProjectPoint(source, frame);
            double error = independent.Distance(pole);
            Require(double.IsFinite(error), "Nonfinite affine line coefficient residual.");
            maximum = Math.Max(maximum, error);
        }
        using (var p1 = poles.Value(1)) using (var p2 = poles.Value(2))
            Require(p1.Distance(p2) > Precision.Confusion(), "Projected finite line span is collapsed or below the explicit stock confusion threshold.");
        Require(maximum <= tolerance, "Original line affine coefficient residual exceeds explicit tolerance.");
        using var knots = new NCollection_Array1_double(1, 2);
        knots.SetValue(1, first); knots.SetValue(2, last);
        using var multiplicities = new NCollection_Array1_int(1, 2);
        multiplicities.SetValue(1, 2); multiplicities.SetValue(2, 2);
        var result = Handle_Geom_BSplineCurve.Create(poles, knots, multiplicities, 1, false);
        Require(!result.HasEvalRepresentation() && !result.IsPeriodic() && !result.IsRational() && result.Degree() == 1 && result.NbPoles() == 2 &&
            result.NbKnots() == 2 && result.Multiplicity(1) == 2 && result.Multiplicity(2) == 2 &&
            DirectionalBoundaryProjection.SameBits(result.Knot(1), first) && DirectionalBoundaryProjection.SameBits(result.Knot(2), last),
            "Constructed line coefficients changed original parameter interval.");
        return result;
    }

    /// <summary>A located line keeps its stock parameterization only for a unit-scale transform; otherwise reject.</summary>
    private static void LineParameterLocation(Handle_Geom_Curve curve, TopLoc_Location location, double first, double last)
    {
        if (!HasLineBasis(curve)) return;
        using var transform = location.Transformation();
        for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 4; ++c) Finite(transform.Value(r, c));
        Require(DirectionalBoundaryProjection.SameBits(curve.ParametricTransformation(transform), 1.0) &&
            DirectionalBoundaryProjection.SameBits(curve.TransformedParameter(first, transform), first) &&
            DirectionalBoundaryProjection.SameBits(curve.TransformedParameter(last, transform), last),
            "Line location changes original parameter scale; separate affine-world source contract required.");
    }

    private static bool HasLineBasis(Handle_Geom_Curve source)
    {
        var curve = source.Share()!;
        try
        {
            for (int depth = 0; depth <= 8; ++depth)
            {
                if (Handle_Geom_TrimmedCurve.IsExactNativeType(curve.AsStandard_Transient()))
                {
                    using var trimmed = Handle_Geom_TrimmedCurve.DownCast(curve)!;
                    var basis = trimmed.BasisCurve();
                    curve.Dispose(); curve = basis;
                    continue;
                }
                return Handle_Geom_Line.IsExactNativeType(curve.AsStandard_Transient());
            }
            throw new InvalidDataException("Unknown/cyclic line trim basis.");
        }
        finally { curve?.Dispose(); }
    }

    // ---- original local coefficients -----------------------------------------------------------

    private static double[] CaptureOriginalLocal(TopoDS_Edge edge, TopoDS_Face face, TopoDS_Wire wire, bool outer, int loop, int ordinal)
    {
        using var location = new TopLoc_Location();
        double first = 0, last = 0;
        var curve = BRep_Tool.Curve(edge, location, ref first, ref last);
        Require(!curve.IsNull(), "Original local curve disappeared after complete guards.");
        try
        {
            var trims = new List<double>();
            int trimDepth = 0;
            while (Handle_Geom_TrimmedCurve.IsExactNativeType(curve.AsStandard_Transient()))
            {
                Require(trimDepth < 8, "Original local trim count differs from validated profile.");
                using var trim = Handle_Geom_TrimmedCurve.DownCast(curve)!;
                trims.Add(trim.FirstParameter()); trims.Add(trim.LastParameter());
                ++trimDepth;
                var basis = trim.BasisCurve();
                curve!.Dispose(); curve = basis;
            }
            int kind = -1, degree = -1, rational = -1, periodic = 0, poles = 0, knots = 0;
            using var bspline = Handle_Geom_BSplineCurve.DownCast(curve);
            using var bezier = Handle_Geom_BezierCurve.DownCast(curve);
            if (Handle_Geom_Line.IsExactNativeType(curve.AsStandard_Transient())) kind = (int)GeomAbs_CurveType.GeomAbs_Line;
            else if (Handle_Geom_BezierCurve.IsExactNativeType(curve.AsStandard_Transient())) { kind = (int)GeomAbs_CurveType.GeomAbs_BezierCurve; degree = bezier!.Degree(); rational = bezier.IsRational() ? 1 : 0; periodic = bezier.IsPeriodic() ? 1 : 0; poles = bezier.NbPoles(); }
            else if (Handle_Geom_BSplineCurve.IsExactNativeType(curve.AsStandard_Transient())) { kind = (int)GeomAbs_CurveType.GeomAbs_BSplineCurve; degree = bspline!.Degree(); rational = bspline.IsRational() ? 1 : 0; periodic = bspline.IsPeriodic() ? 1 : 0; poles = bspline.NbPoles(); knots = bspline.NbKnots(); }
            Require(kind >= 0 && poles <= MaxPoles && knots <= MaxPoles, "Original local descriptor differs from validated profile.");
            int length = 43 + 2 * trimDepth + (kind == 0 ? 6 : 4 * poles + 2 * knots);
            var values = new List<double>(length);
            values.AddRange(new double[43]);
            values[0] = 2; values[1] = kind; values[2] = trimDepth; values[3] = degree; values[4] = rational; values[5] = periodic; values[6] = poles; values[7] = knots;
            values[8] = loop; values[9] = ordinal; values[10] = (int)edge.Orientation(); values[11] = (int)face.Orientation(); values[12] = (int)wire.Orientation();
            values[13] = outer ? 1 : 0; values[14] = BRep_Tool.IsClosed(edge, face) ? 1 : 0; values[15] = first; values[16] = last;
            using (var transform = location.Transformation())
            {
                for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 4; ++c) values[17 + (r - 1) * 4 + c - 1] = transform.Value(r, c);
                // The actual combined stored decomposition, not a reconstruction from the 3x4 values.
                values[29] = (int)transform.Form(); values[30] = transform.ScaleFactor();
                using var h = transform.HVectorialPart();
                for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 3; ++c) values[31 + (r - 1) * 3 + c - 1] = h.Value(r, c);
                using var translation = transform.TranslationPart();
                values[40] = translation.X(); values[41] = translation.Y(); values[42] = translation.Z();
            }
            values.AddRange(trims);
            if (kind == 0)
            {
                using var geomLine = Handle_Geom_Line.DownCast(curve)!;
                using var lin = geomLine.Lin();
                using var o = lin.Location();
                using var d = lin.Direction();
                values.AddRange([o.X(), o.Y(), o.Z(), d.X(), d.Y(), d.Z()]);
            }
            else
            {
                for (int i = 1; i <= poles; ++i)
                {
                    using var point = kind == (int)GeomAbs_CurveType.GeomAbs_BSplineCurve ? bspline!.Pole(i) : bezier!.Pole(i);
                    double weight = kind == (int)GeomAbs_CurveType.GeomAbs_BSplineCurve ? bspline!.Weight(i) : bezier!.Weight(i);
                    values.AddRange([point.X(), point.Y(), point.Z(), weight]);
                }
                for (int i = 1; i <= knots; ++i) { values.Add(bspline!.Knot(i)); values.Add(bspline.Multiplicity(i)); }
            }
            Require(values.Count == length, "Original local descriptor size changed.");
            return values.ToArray();
        }
        finally { curve?.Dispose(); }
    }

    private static int LocalInteger(double value, int minimum, int maximum)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum || value != Math.Truncate(value))
            throw new InvalidDataException("Invalid original local integer metadata.");
        return (int)value;
    }

    internal static OriginalLocalCurveCoefficients ParseOriginalLocalCoefficients(double[] values, DirectionalBoundaryOccurrence occurrence)
    {
        if (values.Length < 43 || values.Length > 24635 || values[0] != 2) throw new InvalidDataException("Invalid original local schema/version.");
        int kind = LocalInteger(values[1], 0, 6), depth = LocalInteger(values[2], 0, 8), degree = LocalInteger(values[3], -1, 25),
            rational = LocalInteger(values[4], -1, 1), periodic = LocalInteger(values[5], 0, 1), poles = LocalInteger(values[6], 0, 4096), knots = LocalInteger(values[7], 0, 4096);
        if (kind is not (0 or 5 or 6) || kind == 0 && (degree != -1 || rational != -1 || periodic != 0 || poles != 0 || knots != 0) ||
            kind != 0 && (degree < 0 || rational < 0) || kind == 5 && knots != 0)
            throw new InvalidDataException("Invalid original local kind/structure.");
        // The occurrence type is the effective world type; a trimmed basis keeps its family.
        if (kind != (int)occurrence.OriginalCurveType) throw new InvalidDataException("Invalid original local kind/structure.");
        int[] expected = [occurrence.LoopIndex, occurrence.OriginalOrdinal, occurrence.OriginalOrientation, occurrence.OriginalFaceOrientation,
            occurrence.OriginalWireOrientation, occurrence.IsOuter ? 1 : 0, occurrence.IsSeam ? 1 : 0];
        for (int i = 0; i < 7; ++i)
            if (LocalInteger(values[8 + i], 0, i == 0 ? 127 : i == 1 ? 8191 : 1) != expected[i])
                throw new InvalidDataException("Original local occurrence identity differs.");
        if (occurrence.OriginalLocation.Count != 12 || !DirectionalBoundaryProjection.SameBits(values[15], occurrence.OriginalFirst) ||
            !DirectionalBoundaryProjection.SameBits(values[16], occurrence.OriginalLast))
            throw new InvalidDataException("Original local edge interval differs.");
        for (int i = 0; i < 12; ++i)
            if (!DirectionalBoundaryProjection.SameBits(values[17 + i], occurrence.OriginalLocation[i]))
                throw new InvalidDataException("Original local location differs.");
        int length = 43 + 2 * depth + (kind == 0 ? 6 : 4 * poles + 2 * knots);
        if (values.Length != length) throw new InvalidDataException("Truncated/trailing original local values.");
        int nativeForm = LocalInteger(values[29], 0, 8);
        var unscaledH = new double[9];
        Array.Copy(values, 31, unscaledH, 0, 9);
        var transform = new OriginalLocalTransformState(nativeForm, values[30], Array.AsReadOnly(unscaledH), new(values[40], values[41], values[42]));
        int at = 43;
        var trims = new OriginalLocalCurveTrimInterval[depth];
        for (int i = 0; i < depth; ++i) { trims[i] = new(values[at], values[at + 1]); at += 2; }
        Point3? origin = null, direction = null;
        var points = new Point3[poles]; var weights = new double[poles]; var knotValues = new double[knots]; var multiplicities = new int[knots];
        if (kind == 0) { origin = new(values[at], values[at + 1], values[at + 2]); direction = new(values[at + 3], values[at + 4], values[at + 5]); at += 6; }
        else
        {
            for (int i = 0; i < poles; ++i) { points[i] = new(values[at], values[at + 1], values[at + 2]); weights[i] = values[at + 3]; at += 4; }
            for (int i = 0; i < knots; ++i) { knotValues[i] = values[at++]; multiplicities[i] = LocalInteger(values[at++], 0, int.MaxValue); }
        }
        if (at != values.Length) throw new InvalidDataException("Original local schema did not consume every value.");
        return new(occurrence, (GeomAbs_CurveType)kind, Array.AsReadOnly(trims), origin, direction, kind == 0 ? null : degree,
            kind == 0 ? null : rational != 0, periodic != 0, Array.AsReadOnly(points), Array.AsReadOnly(weights),
            Array.AsReadOnly(knotValues), Array.AsReadOnly(multiplicities), transform);
    }
}
