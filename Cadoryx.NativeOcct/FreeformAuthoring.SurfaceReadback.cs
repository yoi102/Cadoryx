using OCCT;

namespace Cadoryx.NativeOcct;

public sealed class FreeformSurfaceCoefficientSnapshot
{
    internal FreeformSurfaceCoefficientSnapshot(FreeformSurfaceDefinition definition, bool nativeClassifiedRational, double[] nativeWeights)
    {
        Definition = definition;
        NativeClassifiedRational = nativeClassifiedRational;
        NativeWeights = Array.AsReadOnly((double[])nativeWeights.Clone());
    }

    public FreeformSurfaceDefinition Definition { get; }
    public bool NativeClassifiedRational { get; }
    public IReadOnlyList<double> NativeWeights { get; }
}

public static partial class FreeformAuthoring
{
    public static FreeformSurfaceDefinition GetSurfaceDefinition(TopoDS_Shape face)
        => GetSurfaceCoefficientSnapshot(face).Definition;

    public static FreeformSurfaceCoefficientSnapshot GetSurfaceCoefficientSnapshot(TopoDS_Shape face)
    {
        var original = InspectOriginalSurfaceRepresentation(face);
        if (original.HasAlternateEvaluator)
            throw new NotSupportedException("Original surface uses an alternate evaluator; complete pole coefficients cannot certify its geometry.");
        using var nativeFace = TopoDSFunctions.Face(face);
        using var source = GetFaceSurface(face);
        using var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(source);
        using var surface = trimmed.IsNull() ? source.Share() : trimmed.BasisSurface();
        double firstU = 0, lastU = 0, firstV = 0, lastV = 0;
        BRepTools.UVBounds(nativeFace, ref firstU, ref lastU, ref firstV, ref lastV);
        var bounds = new SurfaceParameterBounds(firstU, lastU, firstV, lastV);
        using var bezier = Handle_Geom_BezierSurface.DownCast(surface);
        using var spline = Handle_Geom_BSplineSurface.DownCast(surface);
        if (bezier.IsNull() && spline.IsNull())
            throw new ArgumentException("The face is not backed by a Bezier or B-spline surface.", nameof(face));
        bool isBezier = !bezier.IsNull();
        int uCount = isBezier ? bezier.NbUPoles() : spline.NbUPoles();
        int vCount = isBezier ? bezier.NbVPoles() : spline.NbVPoles();
        int uKnotsCount = isBezier ? 0 : spline.NbUKnots();
        int vKnotsCount = isBezier ? 0 : spline.NbVKnots();
        if (uCount < 2 || vCount < 2 || (long)uCount * vCount > 1048576 ||
            uKnotsCount is < 0 or > 1048576 || vKnotsCount is < 0 or > 1048576)
            throw new InvalidDataException("Invalid or excessive native surface coefficient dimensions.");
        bool rational = isBezier ? bezier.IsURational() || bezier.IsVRational() : spline.IsURational() || spline.IsVRational();
        var poles = new ModelPoint[checked(uCount * vCount)];
        var weights = new double[poles.Length];
        for (int u = 1; u <= uCount; ++u)
            for (int v = 1; v <= vCount; ++v)
            {
                int index = (u - 1) * vCount + v - 1;
                using var point = isBezier ? bezier.Pole(u, v) : spline.Pole(u, v);
                poles[index] = new(point.X(), point.Y(), point.Z());
                weights[index] = isBezier ? bezier.Weight(u, v) : spline.Weight(u, v);
            }
        double[]? definitionWeights = SurfaceDefinitionWeights(weights);
        FreeformSurfaceDefinition definition;
        if (isBezier) definition = FreeformSurfaceDefinition.Bezier(uCount, vCount, poles, definitionWeights, bounds);
        else
        {
            var uKnots = new double[uKnotsCount];
            var vKnots = new double[vKnotsCount];
            var uMultiplicities = new int[uKnotsCount];
            var vMultiplicities = new int[vKnotsCount];
            for (int index = 1; index <= uKnotsCount; ++index)
            {
                uKnots[index - 1] = spline.UKnot(index);
                uMultiplicities[index - 1] = spline.UMultiplicity(index);
            }
            for (int index = 1; index <= vKnotsCount; ++index)
            {
                vKnots[index - 1] = spline.VKnot(index);
                vMultiplicities[index - 1] = spline.VMultiplicity(index);
            }
            definition = FreeformSurfaceDefinition.BSpline(uCount, vCount, poles,
                uKnots, uMultiplicities, vKnots, vMultiplicities, spline.UDegree(), spline.VDegree(),
                spline.IsUPeriodic(), spline.IsVPeriodic(), definitionWeights, bounds);
        }
        return new(definition, rational, weights);
    }

    internal static double[]? SurfaceDefinitionWeights(double[] nativeWeights)
    {
        ArgumentNullException.ThrowIfNull(nativeWeights);
        if (nativeWeights.Length == 0 || nativeWeights.Any(value => !double.IsFinite(value) || value <= 0))
            throw new InvalidDataException("Native surface weights must be finite and positive.");
        return nativeWeights.All(value => value == 1d) ? null : (double[])nativeWeights.Clone();
    }
}
