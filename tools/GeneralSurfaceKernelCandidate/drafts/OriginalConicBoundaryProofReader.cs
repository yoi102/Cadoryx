// Qualified API integration source only. Excluded from current local91 builds.
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record OriginalConicBoundaryProofInput(int Index, OriginalBoundaryOccurrence Source,
    DirectionalBoundaryContextSnapshot Context, HarmonicBoundaryCoefficients OriginalWorldLaw);

internal static class OriginalConicBoundaryProofReader
{
    public static OriginalConicBoundaryProofInput Read(OriginalAnalyticBoundaryContext owner, int index)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (index < 0 || index >= owner.Occurrences.Count) throw new ArgumentOutOfRangeException(nameof(index));
        // Always obtain this row from this exact owner, not a caller-supplied
        // detached record or a match on nearest geometry/first equal edge.
        var source = owner.Occurrences[index];
        var id = source.Identity; var curve = source.Curve;
        var surface = owner.SurfaceDescriptor; var context = owner.ContextSnapshot;
        if (id.FacePath != context.SelectedTopologyOccurrence || id.FacePath != surface.SelectedTopologyOccurrence ||
            id.FaceShapeIdentity != surface.FaceShapeIdentity || id.NativeFaceOrientation != surface.OriginalFaceOrientation)
            throw new InvalidDataException("The original conic occurrence belongs to another retained face.");
        if (id.IsSeam || id.IsDegenerate || !curve.HasCurve3d ||
            curve.PayloadKind != OriginalBoundaryLocalPayloadKind.Conic || curve.NativeBasisKind is not (1 or 2) ||
            source.ConicParameters is not { } local || source.LineParameters is not null ||
            (int)local.BasisType != curve.NativeBasisKind || source.CombinedCurveLocation is not { } location)
            throw new InvalidDataException("This occurrence has no admitted regular non-seam original conic law.");
        if (curve.OriginalCurveChainIdentities.Count != local.TrimChain.Count + 1 ||
            curve.OriginalCurveChainIdentities[0] != curve.CurveGeometryIdentity ||
            curve.OriginalCurveChainIdentities[^1] != curve.BasisGeometryIdentity ||
            !double.IsFinite(curve.First) || !double.IsFinite(curve.Last) || curve.First >= curve.Last ||
            !local.IsPeriodic || !double.IsFinite(local.Period) || local.Period <= 0 ||
            !double.IsFinite(local.MajorRadius) || !double.IsFinite(local.MinorRadius) ||
            local.MinorRadius <= 0 || local.MajorRadius < local.MinorRadius)
            throw new InvalidDataException("The retained original conic basis, range or trim identity differs.");
        foreach (var trim in local.TrimChain)
            if (!double.IsFinite(trim.FirstParameter) || !double.IsFinite(trim.LastParameter) ||
                trim.FirstParameter >= trim.LastParameter || curve.First < trim.FirstParameter || curve.Last > trim.LastParameter)
                throw new InvalidDataException("The raw conic interval needs a separate trim/period mapping proof; it is not unwrapped.");
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        if (curve.LocationParameterObservation is not { } observed || !Same(observed.NativeScale, 1) ||
            !Same(observed.NativeLocatedFirst, curve.First) || !Same(observed.NativeLocatedLast, curve.Last))
            throw new InvalidDataException("The original stored location does not retain this exact raw conic parameter interval.");

        // A null ledger ID is an unregistered COMBINED location, not identity.
        // Use its actual raw fields exactly once; member/representation/datum
        // locations are retained in Source and must not be applied a second time.
        var stored = location.StoredTransform;
        if (stored.Value12.Count != 12 || stored.Value12.Any(value => !double.IsFinite(value)))
            throw new InvalidDataException("The original combined curve location binding is incomplete.");
        HarmonicBoundaryCoefficients law;
        try
        {
            law = HarmonicBoundaryProjectionProof.FromOriginalLocal(
                new(local.LocalCenter.X, local.LocalCenter.Y, local.LocalCenter.Z),
                new(local.LocalXDirection.X, local.LocalXDirection.Y, local.LocalXDirection.Z),
                new(local.LocalYDirection.X, local.LocalYDirection.Y, local.LocalYDirection.Z),
                local.MajorRadius, local.MinorRadius, new(curve.First, curve.Last),
                new(stored.NativeForm, stored.ScaleFactor, stored.UnscaledHRowMajor,
                    new(stored.Translation.X, stored.Translation.Y, stored.Translation.Z)));
        }
        catch(Exception error) when(error is ArgumentException or ArithmeticException)
        {
            throw new InvalidDataException("The original conic law could not be enclosed from its retained raw values.", error);
        }
        // NativeLocatedFirst/Last above are ORIGINAL location observations,
        // never projected parameters. No projected curve, fit, traversal or
        // native evaluator rounding certificate is created by this conversion.
        return new(index, source, context, law);
    }
}
