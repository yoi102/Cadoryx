using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record SurfaceData(FreeformSurfaceDefinition Definition, IReadOnlyList<SurfaceBoundaryLoop> Boundaries,
    ModelPoint RawDirection, ModelPoint NativeNormalizedDirection, string NativeFaceFingerprint,
    TensorProjection Projection, ProjectionCertificate ProjectionCertificate)
{
    public bool EveryBoundaryDefinitionExact => Boundaries.Count > 0 &&
        Boundaries.SelectMany(loop => loop.Segments).All(segment => segment.Definition.IsExactGeometry);
    public bool EveryBoundaryPreservesParameters => Boundaries.Count > 0 &&
        Boundaries.SelectMany(loop => loop.Segments).All(segment => segment.Definition.PreservesSourceParameterization);
    public bool HasAmbiguousUvArea => Boundaries.Any(loop => loop.SignedUvArea is null);
    public bool WholeFiniteTrimCoverageProved => false;
}

internal static class SurfaceDataReader
{
    // Compilation of this reader is not a native run. Caller must establish the
    // original document/member identity and the same raw direction for its plan.
    public static SurfaceData ReadNative(Shape face, ModelPoint rawDirection)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (face.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE) throw new ArgumentException("Expected one original finite face.");
        // Both inspections apply to the retained original geometry. A copied
        // surface may clear its evaluator, so no copy or world reader precedes them.
        var originalRepresentation = FreeformAuthoring.InspectOriginalSurfaceRepresentation(face);
        if (originalRepresentation.HasAlternateEvaluator)
            throw new ArgumentException("Original surface uses an alternate evaluator; its pole array cannot certify the actual geometry.");
        _ = FreeformAuthoring.InspectOriginalFacePCurveRepresentations(face);
        var nativeCoefficients = FreeformAuthoring.GetSurfaceCoefficientSnapshot(face);
        var definition = nativeCoefficients.Definition;
        var expectedKind = originalRepresentation.OriginalKind switch
        {
            global::OCCT.GeomAbs_SurfaceType.GeomAbs_BezierSurface => FreeformGeometryKind.Bezier,
            global::OCCT.GeomAbs_SurfaceType.GeomAbs_BSplineSurface => FreeformGeometryKind.BSpline,
            _ => throw new ArgumentException("Unsupported original coefficient surface family.")
        };
        if (definition.Kind != expectedKind ||
            nativeCoefficients.NativeWeights.Count != checked(definition.UPoleCount * definition.VPoleCount) ||
            nativeCoefficients.NativeWeights.Any(weight => !double.IsFinite(weight) || weight <= 0) ||
            (definition.Weights.Count == 0
                ? nativeCoefficients.NativeWeights.Any(weight => weight != 1d)
                : !definition.Weights.SequenceEqual(nativeCoefficients.NativeWeights)))
            throw new InvalidDataException("The native dense coefficients and exact surface definition disagree.");
        using var snapshot = TopologySnapshot.Create(face);
        using var ownedFace = snapshot.CopyShape();
        using var direction = new global::OCCT.gp_Dir(rawDirection.X, rawDirection.Y, rawDirection.Z);
        var xyz = (X: direction.X(), Y: direction.Y(), Z: direction.Z());
        var normalized = new ModelPoint(xyz.X, xyz.Y, xyz.Z);
        var boundaries = SurfaceModeling.GetBoundaryLoops(ownedFace, 1e-7);
        TensorProjection projection = FromDefinition(definition, normalized);
        return new(definition, boundaries, rawDirection, normalized, snapshot.Fingerprint,
            projection, SurfaceProjectionProof.Certify(projection));
    }

    public static TensorProjection FromDefinition(FreeformSurfaceDefinition definition, ModelPoint direction)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if ((long)definition.UPoleCount * definition.VPoleCount > 4096)
            throw new ArgumentException("Complete surface coefficient proof exceeds its pole budget.");
        double[] components = [direction.X, direction.Y, direction.Z];
        if (components.Any(value => !double.IsFinite(value))) throw new ArgumentException("Direction must be finite.");
        int pivot = Enumerable.Range(0, 3).MaxBy(index => Math.Abs(components[index]));
        if (components[pivot] == 0) throw new ArgumentException("Nonzero direction required.");
        int[] other = Enumerable.Range(0, 3).Where(index => index != pivot).ToArray();
        var poles = definition.Poles.ToArray();
        var weights = definition.Weights.ToArray(); // Never replace near-uniform weights using IsRational.
        var projected = new ProjectedPole[poles.Length];
        for (int index = 0; index < poles.Length; index++)
        {
            ModelPoint pole = poles[index];
            double[] point = [pole.X, pole.Y, pole.Z];
            Interval Project(int axis) => Interval.Point(components[pivot]) * Interval.Point(point[axis]) -
                Interval.Point(components[axis]) * Interval.Point(point[pivot]);
            Interval x = Project(other[0]), y = Project(other[1]);
            // The representative chooses only a conditioning map. The proof
            // consumes the full outward-rounded bounds, not the representative.
            double representativeX = x.Low / 2 + x.High / 2;
            double representativeY = y.Low / 2 + y.High / 2;
            projected[index] = new(representativeX, representativeY, weights.Length == 0 ? 1 : weights[index], x, y);
        }
        bool bezier = definition.Kind == FreeformGeometryKind.Bezier;
        double[] u = bezier ? BezierKnots(definition.UPoleCount) : Expand(definition.UKnots, definition.UMultiplicities);
        double[] v = bezier ? BezierKnots(definition.VPoleCount) : Expand(definition.VKnots, definition.VMultiplicities);
        return new(definition.UPoleCount, definition.VPoleCount, definition.UDegree, definition.VDegree,
            u, v, Array.AsReadOnly(projected), definition.UPeriodic, definition.VPeriodic);
    }

    private static double[] BezierKnots(int count) => Enumerable.Repeat(0d, count).Concat(Enumerable.Repeat(1d, count)).ToArray();
    private static double[] Expand(IReadOnlyList<double> knots, IReadOnlyList<int> multiplicities)
    {
        if (knots.Count != multiplicities.Count || multiplicities.Any(value => value < 1) ||
            multiplicities.Sum(value => (long)value) > 8192)
            throw new ArgumentException("Invalid or oversized complete knot/multiplicity list.");
        return knots.SelectMany((value, index) => Enumerable.Repeat(value, multiplicities[index])).ToArray();
    }
}
