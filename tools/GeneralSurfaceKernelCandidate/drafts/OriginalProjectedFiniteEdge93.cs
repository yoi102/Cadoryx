using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
// Candidate consumer only. Not compiled into the qualified local91 application.
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.ExtremaResults;
using OcctSharp.CopiedCollections;
using OcctSharp.ModelingWorkspaces;
using OcctSharp.RepairWorkspaces;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static class OriginalProjectedFiniteEdge93
{
    public static Shape Create(OriginalAnalyticBoundaryContext source, OriginalAnalyticBoundaryProjection projection,
        int index, Axis3 plane, Direction3d direction, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(projection);
        token.ThrowIfCancellationRequested();
        if (index < 0 || index >= source.Occurrences.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var original = source.Occurrences[index];
        if (original.Identity.NativeEdgeOrientation is not (0 or 1))
            throw new InvalidDataException("A finite projected material edge needs a forward/reversed original occurrence.");
        // Both readers bind the original owner and certify the complete law;
        // neither branch can silently drop an unsupported occurrence.
        switch (original.Curve.PayloadKind)
        {
            case OriginalBoundaryLocalPayloadKind.Line:
                _ = OriginalProjectedLineProofReader.Read(source, projection, index,
                    new(plane.Origin.X, plane.Origin.Y, plane.Origin.Z),
                    new(plane.Normal.X, plane.Normal.Y, plane.Normal.Z),
                    new(direction.X, direction.Y, direction.Z), token: token);
                break;
            case OriginalBoundaryLocalPayloadKind.Conic:
                _ = OriginalProjectedConicProofReader.Read(source, projection, index,
                    new(plane.Origin.X, plane.Origin.Y, plane.Origin.Z),
                    new(plane.Normal.X, plane.Normal.Y, plane.Normal.Z),
                    new(direction.X, direction.Y, direction.Z));
                break;
            default:
                throw new InvalidDataException("No complete projected finite-edge proof for this original occurrence.");
        }
        token.ThrowIfCancellationRequested();
        var row = projection.Occurrences[index];
        using var curve = projection.CopyProjectedCurve(index);
        using var builder = ModelingBuilders.Edge(curve, row.NativeFirst, row.NativeLast);
        if (!builder.IsDone || builder.Error != 0)
            throw new InvalidDataException($"Projected finite edge failed: {builder.Error}.");
        using var built = builder.Shape;
        // OCCT may normalize a periodic range during construction. The current
        // proof has no period-shift transport; reject that change explicitly.
        ConfirmRange(built, row);
        var edge = NativeTopologyEditing.WithOrientation(built, original.Identity.NativeEdgeOrientation);
        try
        {
            Confirm(edge, row);
            if (!edge.GetValidationReport(true, true).IsValid)
                throw new InvalidDataException("Actual finite projected edge is invalid.");
            token.ThrowIfCancellationRequested();
            return edge;
        }
        catch { edge.Dispose(); throw; }
    }

    // Also run this AFTER wire and face construction, which can update edges.
    internal static void Confirm(Shape edge, OriginalProjectedBoundaryOccurrence row)
    {
        ConfirmRange(edge, row);
        if (ActualRepresentation(edge) != CertifiedRepresentation(row))
            throw new InvalidDataException("Finite projected edge changed its complete certified basis or original occurrence orientation.");
    }

    // Wire assembly need not retain every input edge's TShape. Exploring the
    // built graph is not a construction identity map. Compare the ENTIRE basis,
    // finite range and orientation, with a unique exhaustive match per loop.
    // This proves generated geometry only; it does not rebind source history.
    internal static string CertifiedRepresentation(OriginalProjectedBoundaryOccurrence row)
    {
        var values = new List<double> { (int)row.ProjectedKind, row.NativeFirst, row.NativeLast,
            row.Source.Identity.NativeEdgeOrientation, row.NativeBasisFirst, row.NativeBasisLast,
            row.NativeIsPeriodic ? 1 : 0, row.NativeIsClosed ? 1 : 0, row.NativePeriod };
        if (row.Ellipse is { } e && row.Line is null && row.ProjectedKind == global::OCCT.GeomAbs_CurveType.GeomAbs_Ellipse)
            values.AddRange([e.Center.X, e.Center.Y, e.Center.Z,
                e.XDirection.X, e.XDirection.Y, e.XDirection.Z, e.YDirection.X, e.YDirection.Y, e.YDirection.Z,
                e.AxisDirection.X, e.AxisDirection.Y, e.AxisDirection.Z, e.MajorRadius, e.MinorRadius]);
        else if (row.Line is { } line && row.Ellipse is null && row.ProjectedKind == global::OCCT.GeomAbs_CurveType.GeomAbs_BSplineCurve)
            values.AddRange([1, 2, 2, 0, line.KnotFirst, 2, line.KnotLast, 2,
                line.Pole1.X, line.Pole1.Y, line.Pole1.Z, 1, line.Pole2.X, line.Pole2.Y, line.Pole2.Z, 1]);
        else throw new InvalidDataException("No admitted complete representation for the projected edge.");
        return Bits(values);
    }

    internal static string ActualRepresentation(Shape edge)
    {
        if (edge.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE) throw new InvalidDataException("Projected member is not an edge.");
        var range = edge.GetEdgeCurveSnapshot();
        using var curve = FiniteExtremaGeometry.CopyCurve(edge);
        using var adaptor = new GeomAdaptorCurve(curve);
        var kind = (global::OCCT.GeomAbs_CurveType)(int)adaptor.OcctGetType();
        if (range.CurveType != kind) throw new InvalidDataException("Actual copied basis changed the edge family.");
        bool periodic = adaptor.IsPeriodic();
        var values = new List<double> { (int)kind, range.FirstParameter, range.LastParameter,
            (int)edge.Orientation, adaptor.FirstParameter(), adaptor.LastParameter(),
            periodic ? 1 : 0, adaptor.IsClosed() ? 1 : 0, periodic ? adaptor.Period() : 0 };
        if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_Ellipse)
        {
            var e = adaptor.Ellipse(); var p = e.Position;
            values.AddRange([p.Origin.X, p.Origin.Y, p.Origin.Z,
                p.XDirection.X, p.XDirection.Y, p.XDirection.Z, p.YDirection.X, p.YDirection.Y, p.YDirection.Z,
                p.Normal.X, p.Normal.Y, p.Normal.Z, e.MajorRadius, e.MinorRadius]);
        }
        else if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_BSplineCurve)
        {
            using var spline = adaptor.BSpline() ?? throw new InvalidDataException("Actual finite edge spline is absent.");
            if (spline.Degree() != 1 || spline.NbPoles() != 2 || spline.NbKnots() != 2 || spline.IsRational() || spline.IsPeriodic())
                throw new InvalidDataException("Actual projected line changed its whole finite affine basis.");
            var poles = GeomBSplineCurveCollections.Poles(spline);
            if (poles.Lower != 1 || poles.Count != 2) throw new InvalidDataException("Actual finite edge pole inventory changed.");
            values.AddRange([spline.Degree(), spline.NbPoles(), spline.NbKnots(), 0,
                spline.Knot(1), spline.Multiplicity(1), spline.Knot(2), spline.Multiplicity(2),
                poles[1].X, poles[1].Y, poles[1].Z, spline.Weight(1), poles[2].X, poles[2].Y, poles[2].Z, spline.Weight(2)]);
        }
        else throw new InvalidDataException("Actual generated edge has no admitted complete finite basis.");
        return Bits(values);
    }

    private static string Bits(IReadOnlyList<double> values)
    {
        if (values.Any(value => !double.IsFinite(value))) throw new InvalidDataException("Nonfinite native representation value.");
        return string.Join("/", values.Select(value => BitConverter.DoubleToInt64Bits(value).ToString("X16")));
    }

    private static void ConfirmRange(Shape edge, OriginalProjectedBoundaryOccurrence row)
    {
        if (edge.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE) throw new InvalidDataException("A projected finite basis did not produce an edge.");
        var actual = edge.GetEdgeCurveSnapshot();
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        if (!double.IsFinite(row.NativeFirst) || !double.IsFinite(row.NativeLast) || row.NativeFirst >= row.NativeLast ||
            actual.CurveType != row.ProjectedKind ||
            !Same(actual.FirstParameter, row.NativeFirst) || !Same(actual.LastParameter, row.NativeLast))
            throw new InvalidDataException("Actual BRep edge changed the certified native family or finite parameter interval; period shifts are unproved.");
    }
}
