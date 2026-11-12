// Future qualified SDK overlay only. No new API is enabled in local91.
using OcctSharp;
using OcctSharp.CopiedCollections;
using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record OriginalProjectedLineProofInput(OriginalBoundaryOccurrence Source,
    OriginalProjectedBoundaryOccurrence Published, BoundaryCurveCoefficients OriginalWorldLaw,
    BoundaryCurveCoefficients ActualProjectedBasis, BoundaryProjectionCoefficientCertificate Certificate);

internal static class OriginalProjectedLineProofReader
{
    public static OriginalProjectedLineProofInput Read(OriginalAnalyticBoundaryContext source,
        OriginalAnalyticBoundaryProjection projection, int index,
        BoundaryVector3 requestedOrigin, BoundaryVector3 requestedNormal, BoundaryVector3 requestedDirection,
        double tolerance = 1e-7, double minimumAbsNormalDotDirection = 1e-6,
        double minimumProjectedSpeed = 1e-7, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(projection);
        token.ThrowIfCancellationRequested();
        if (index < 0 || index >= source.Occurrences.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (!ReferenceEquals(source.ContextSnapshot, projection.ContextSnapshot) ||
            !ReferenceEquals(source.SurfaceDescriptor, projection.SurfaceDescriptor) ||
            !ReferenceEquals(source.Occurrences, projection.SourceOccurrences) ||
            source.Occurrences.Count != projection.Occurrences.Count)
            throw new InvalidDataException("Projected line belongs to another retained original context.");
        var original = source.Occurrences[index]; var row = projection.Occurrences[index];
        var curve = original.Curve; var id = original.Identity;
        var surface = source.SurfaceDescriptor;
        if (row.SourceOccurrenceIndex != index || !ReferenceEquals(row.Source, original) ||
            id.FacePath != source.ContextSnapshot.SelectedTopologyOccurrence || id.FacePath != surface.SelectedTopologyOccurrence ||
            id.FaceShapeIdentity != surface.FaceShapeIdentity || id.NativeFaceOrientation != surface.OriginalFaceOrientation ||
            id.IsSeam || id.IsDegenerate || !curve.HasCurve3d || curve.NativeBasisKind != 0 ||
            curve.PayloadKind != OriginalBoundaryLocalPayloadKind.Line || original.LineParameters is not { } local ||
            original.ConicParameters is not null || original.CombinedCurveLocation is not { } location ||
            row.ProjectedKind != global::OCCT.GeomAbs_CurveType.GeomAbs_BSplineCurve || row.Line is not { } line || row.Ellipse is not null ||
            row.NativeIsPeriodic || row.NativeIsClosed || row.NativePeriod != 0)
            throw new InvalidDataException("This row has no admitted complete original line/projected affine basis.");
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        if (!double.IsFinite(curve.First) || !double.IsFinite(curve.Last) || curve.First >= curve.Last ||
            !Same(row.OriginalFirst, curve.First) || !Same(row.OriginalLast, curve.Last) ||
            !Same(row.NativeFirst, curve.First) || !Same(row.NativeLast, curve.Last) || row.Phase != 0 ||
            !Same(row.ExactMappedFirst.Lower, curve.First) || !Same(row.ExactMappedFirst.Upper, curve.First) ||
            !Same(row.ExactMappedLast.Lower, curve.Last) || !Same(row.ExactMappedLast.Upper, curve.Last) ||
            !Same(line.KnotFirst, curve.First) || !Same(line.KnotLast, curve.Last) ||
            row.MaximumEndpointParameterError != 0 || row.MaximumEndpointImageError != 0 ||
            row.MaximumParameterMapError != 0 || row.MaximumMappedImageError != 0 ||
            curve.OriginalCurveChainIdentities.Count != local.TrimChain.Count + 1 ||
            curve.OriginalCurveChainIdentities[0] != curve.CurveGeometryIdentity ||
            curve.OriginalCurveChainIdentities[^1] != curve.BasisGeometryIdentity)
            throw new InvalidDataException("Projected line changed its original affine parameter or trim identity.");
        foreach (var trim in local.TrimChain)
            if (!double.IsFinite(trim.FirstParameter) || !double.IsFinite(trim.LastParameter) ||
                trim.FirstParameter >= trim.LastParameter || curve.First < trim.FirstParameter || curve.Last > trim.LastParameter)
                throw new InvalidDataException("Original line trim does not cover the complete raw interval.");
        BoundaryCurveCoefficients world;
        try
        {
            var raw = ProjectedBoundaryCoefficientProof.FromAffineLine(
                new(local.LocalOrigin.X, local.LocalOrigin.Y, local.LocalOrigin.Z),
                new(local.LocalDirection.X, local.LocalDirection.Y, local.LocalDirection.Z), curve.First, curve.Last);
            var stored = location.StoredTransform;
            if (stored.Value12.Count != 12 || stored.Value12.Any(value => !double.IsFinite(value)))
                throw new InvalidDataException("Original line lacks its combined transform binding.");
            // Original location observations may rescale a Geom_Line copy's u.
            // That is not this projection's parameter map. Transform the actual
            // original affine law once, retaining the original raw u interval.
            world = ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(raw,
                new(stored.NativeForm, stored.ScaleFactor, stored.UnscaledHRowMajor,
                    new(stored.Translation.X, stored.Translation.Y, stored.Translation.Z)));
        }
        catch (Exception error) when (error is ArithmeticException or ArgumentException)
        { throw new InvalidDataException("Original affine line coefficients could not be enclosed.", error); }

        token.ThrowIfCancellationRequested();
        using var copy = projection.CopyProjectedCurve(index);
        using var adaptor = new GeomAdaptorCurve(copy);
        if ((int)adaptor.OcctGetType() != 6) throw new InvalidDataException("Actual line projection copy changed its declared BSpline family.");
        using var spline = adaptor.BSpline() ?? throw new InvalidDataException("Actual projected affine BSpline is absent.");
        if (spline.IsPeriodic() || spline.IsRational() || spline.Degree() != 1 || spline.NbPoles() != 2 || spline.NbKnots() != 2 ||
            spline.Multiplicity(1) != 2 || spline.Multiplicity(2) != 2 ||
            !Same(spline.Knot(1), curve.First) || !Same(spline.Knot(2), curve.Last) ||
            !Same(row.NativeBasisFirst, curve.First) || !Same(row.NativeBasisLast, curve.Last) ||
            spline.Weight(1) != 1 || spline.Weight(2) != 1)
            throw new InvalidDataException("Actual projected line copy changed its complete finite polynomial basis.");
        var poles = GeomBSplineCurveCollections.Poles(spline);
        if (poles.Lower != 1 || poles.Count != 2) throw new InvalidDataException("Actual affine pole collection is incomplete.");
        var a = poles[1]; var b = poles[2];
        if (!Same(a.X, line.Pole1.X) || !Same(a.Y, line.Pole1.Y) || !Same(a.Z, line.Pole1.Z) ||
            !Same(b.X, line.Pole2.X) || !Same(b.Y, line.Pole2.Y) || !Same(b.Z, line.Pole2.Z))
            throw new InvalidDataException("Actual projected line copy differs from its retained owner getters.");
        try
        {
            if (!double.IsFinite(minimumProjectedSpeed) || minimumProjectedSpeed <= 0)
                throw new InvalidDataException("A positive finite projected-line speed threshold is required.");
            static double AbsLower(Interval value) => value.Low > 0 ? value.Low : value.High < 0 ? -value.High : 0;
            double spanLower = Math.Max(AbsLower(Interval.Point(b.X) - Interval.Point(a.X)),
                Math.Max(AbsLower(Interval.Point(b.Y) - Interval.Point(a.Y)), AbsLower(Interval.Point(b.Z) - Interval.Point(a.Z))));
            var duration = Interval.Point(curve.Last) - Interval.Point(curve.First);
            if (duration.Low <= 0 || spanLower <= 0 ||
                (Interval.Point(spanLower) / Interval.Point(duration.High)).Low <= minimumProjectedSpeed)
                throw new InvalidDataException("The complete actual affine basis has no proved regular projected speed.");
        }
        catch (ArithmeticException error) { throw new InvalidDataException("Projected line regularity could not be enclosed.", error); }
        var projected = new BoundaryCurveCoefficients(1, [curve.First, curve.First, curve.Last, curve.Last],
            [new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z)]);
        var proof = ProjectedBoundaryCoefficientProof.Certify(world, projected, requestedOrigin, requestedNormal,
            requestedDirection, curve.First, curve.Last, tolerance, minimumAbsNormalDotDirection);
        if (!proof.IsProved) throw new InvalidDataException(proof.Reason);
        token.ThrowIfCancellationRequested();
        // Mathematical affine/basis proof only. Final BRep range/orientation,
        // native evaluation rounding and complete material still need proof.
        return new(original, row, world, projected, proof);
    }
}
