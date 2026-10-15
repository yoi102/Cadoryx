// Integration source only: NOT included in the current local91 production build.
// Compile/admit only after the isolated generated OriginalAnalyticContexts API,
// ABI, packages and original-owner contracts have independently qualified.
using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record OriginalAnalyticContextProofInput(OriginalAnalyticSurfaceDescriptor Source,
    DirectionalBoundaryContextSnapshot Context, AnalyticProofSurface Equation);

internal static class OriginalAnalyticContextProofReader
{
    // The material adapter must create this exact owner with Capture(originalGraph,
    // exactFaceMember), keep it for the complete proof, and retain document/member
    // revision, source immutability and cap/trim obligations separately.
    public static OriginalAnalyticContextProofInput Read(OriginalAnalyticContext owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return ReadOwned(owner.SurfaceDescriptor, owner.ContextSnapshot);
    }

    public static OriginalAnalyticContextProofInput Read(OriginalAnalyticBoundaryContext owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return ReadOwned(owner.SurfaceDescriptor, owner.ContextSnapshot);
    }

    private static OriginalAnalyticContextProofInput ReadOwned(OriginalAnalyticSurfaceDescriptor source,
        DirectionalBoundaryContextSnapshot context)
    {
        if (source.SelectedTopologyOccurrence != context.SelectedTopologyOccurrence || source.MemberPath.Count == 0)
            throw new InvalidDataException("The original analytic descriptor belongs to a different retained member.");
        var selected = source.MemberPath[^1];
        if (selected.Occurrence != source.SelectedTopologyOccurrence || selected.ShapeIdentity != source.FaceShapeIdentity ||
            selected.NativeShapeType != 4 || selected.NativeOrientation != source.OriginalFaceOrientation ||
            selected.LocationIdentity != source.MemberLocation.LocationIdentity)
            throw new InvalidDataException("The original analytic face/path identity differs from its owner.");
        var kind = source.Family switch
        {
            OriginalAnalyticSurfaceFamily.Plane => AnalyticProofSurfaceKind.Plane,
            OriginalAnalyticSurfaceFamily.Cylinder => AnalyticProofSurfaceKind.Cylinder,
            OriginalAnalyticSurfaceFamily.Sphere => AnalyticProofSurfaceKind.Sphere,
            _ => throw new InvalidDataException("The retained original family has no analytic graph equation.")
        };
        var stored = source.CombinedSurfaceLocation.StoredTransform;
        if (stored.Value12.Count != 12 || stored.Value12.Any(value => !double.IsFinite(value)))
            throw new InvalidDataException("The owner lacks its original combined transform binding.");
        // Value12 stays in Source as binding evidence. Use Form/Scale/H9/T in
        // the pinned arithmetic order; never reconstruct them from Value12.
        // The combined surface location already includes member placement.
        AnalyticProofSurface equation;
        try
        {
            equation = OriginalAnalyticFrameProof.FromOriginalLocal(kind,
                new(source.LocalCenter.X, source.LocalCenter.Y, source.LocalCenter.Z),
                new(source.LocalXDirection.X, source.LocalXDirection.Y, source.LocalXDirection.Z),
                new(source.LocalYDirection.X, source.LocalYDirection.Y, source.LocalYDirection.Z),
                new(source.LocalAxisDirection.X, source.LocalAxisDirection.Y, source.LocalAxisDirection.Z),
                kind == AnalyticProofSurfaceKind.Plane ? 0 : source.Radius ??
                    throw new InvalidDataException("Original analytic radius is absent."),
                new(stored.NativeForm, stored.ScaleFactor, stored.UnscaledHRowMajor,
                    new(stored.Translation.X, stored.Translation.Y, stored.Translation.Z)));
        }
        catch(Exception error) when(error is ArgumentException or ArithmeticException)
        {
            throw new InvalidDataException("The original analytic frame could not be enclosed from its retained raw values.", error);
        }
        // Finite UV, trim chains, seams/periodicity and source orientation are
        // retained observations. This conversion proves neither trim coverage
        // nor that a native result selected the certified Near/Far root.
        return new(source, context, equation);
    }
}
