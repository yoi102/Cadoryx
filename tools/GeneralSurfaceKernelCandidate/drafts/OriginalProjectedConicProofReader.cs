// Future qualified SDK overlay only; excluded from current local91 production.
using Vector3d = Cadoryx.Db.Vector3d;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record OriginalProjectedConicProofInput(OriginalConicBoundaryProofInput Original,
    OriginalProjectedBoundaryOccurrence Published, HarmonicNativeParameterMap ParameterMap,
    HarmonicParameterMapCertificate MapCertificate, HarmonicBoundaryProjectionCertificate ProjectionCertificate);

internal static class OriginalProjectedConicProofReader
{
    public static OriginalProjectedConicProofInput Read(OriginalAnalyticBoundaryContext source,
        OriginalAnalyticBoundaryProjection projection, int index,
        Vector3d requestedPlaneOrigin, Vector3d requestedNormal, Vector3d requestedDirection,
        double tolerance = 1e-7, double minimumAbsNormalDotDirection = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(projection);
        if (index < 0 || index >= source.Occurrences.Count) throw new ArgumentOutOfRangeException(nameof(index));
        // Read rows only from their live-contract owners. The pinned SDK shares
        // these exact detached source objects; a lookalike row from another
        // capture cannot establish a projection/source association.
        if (!ReferenceEquals(source.ContextSnapshot, projection.ContextSnapshot) ||
            !ReferenceEquals(source.SurfaceDescriptor, projection.SurfaceDescriptor) ||
            !ReferenceEquals(source.Occurrences, projection.SourceOccurrences) ||
            source.Occurrences.Count != projection.Occurrences.Count)
            throw new InvalidDataException("The projection belongs to another original boundary context.");
        var row = projection.Occurrences[index];
        if (row.SourceOccurrenceIndex != index || !ReferenceEquals(row.Source, source.Occurrences[index]) ||
            row.ProjectedKind != CurveGeometryType.Ellipse || row.Ellipse is not { } ellipse || row.Line is not null ||
            !row.NativeIsPeriodic || !row.NativeIsClosed || !double.IsFinite(row.NativePeriod) || row.NativePeriod <= 0)
            throw new InvalidDataException("The published projection has no bound canonical ellipse occurrence.");
        var original = OriginalConicBoundaryProofReader.Read(source, index);
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        if (!Same(row.OriginalFirst, original.Source.Curve.First) || !Same(row.OriginalLast, original.Source.Curve.Last))
            throw new InvalidDataException("The projected occurrence changed its complete original raw interval.");
        var map = new HarmonicNativeParameterMap(row.Phase, new(row.OriginalFirst, row.OriginalLast),
            new(row.NativeFirst, row.NativeLast), new(row.ExactMappedFirst.Lower, row.ExactMappedFirst.Upper),
            new(row.ExactMappedLast.Lower, row.ExactMappedLast.Upper), row.MaximumEndpointParameterError,
            row.MaximumEndpointImageError, row.MaximumParameterMapError, row.MaximumMappedImageError);
        HarmonicBoundaryCoefficients native;
        try
        {
            // Actual canonical getter coordinates already are in the projected
            // world frame. Never reapply the original curve/member placement.
            native = HarmonicBoundaryProjectionProof.FromOriginalLocal(
                new(ellipse.Center.X, ellipse.Center.Y, ellipse.Center.Z),
                new(ellipse.XDirection.X, ellipse.XDirection.Y, ellipse.XDirection.Z),
                new(ellipse.YDirection.X, ellipse.YDirection.Y, ellipse.YDirection.Z),
                ellipse.MajorRadius, ellipse.MinorRadius, map.Native,
                new(0, 1, [1, 0, 0, 0, 1, 0, 0, 0, 1], new(0, 0, 0)));
        }
        catch (Exception error) when (error is ArithmeticException or ArgumentException)
        { throw new InvalidDataException("Published native ellipse getters could not be enclosed.", error); }
        var mapped = HarmonicBoundaryParameterMapProof.Certify(native, map);
        if (!mapped.IsProved) throw new InvalidDataException(mapped.Reason);
        if (!HarmonicBoundaryProjectionProof.CertifyRegularity(mapped.OriginalParameterLaw!).IsProved)
            throw new InvalidDataException("The complete mapped ellipse law has no proved regular basis.");
        // Use the caller's requested projection, not a second frame selected by
        // the producer. Retain projection.Frame separately as actual native
        // observations. Passing these equations is not a native evaluator,
        // pcurve, whole trimmed face/material, or native construction proof.
        var proof = HarmonicBoundaryParameterMapProof.CertifyProjection(original.OriginalWorldLaw, native, map,
            requestedPlaneOrigin, requestedNormal, requestedDirection, tolerance, minimumAbsNormalDotDirection);
        if (!proof.IsProved) throw new InvalidDataException(proof.Reason);
        // CopyProjectedCurve returns a full independent BASIS. Edge consumers
        // must use row.NativeFirst/Last and original topological orientation;
        // they must not use the old original-u interval or wrap its periods.
        return new(original, row, map, mapped, proof);
    }
}
