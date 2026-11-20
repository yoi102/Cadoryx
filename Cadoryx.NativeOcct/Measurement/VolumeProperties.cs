using Cadoryx.NativeOcct;
using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Measurement;

public enum MassPropertyKind { Length = 0, Area = 1, Volume = 2 }

public readonly record struct ModelInertia(double I11, double I12, double I13,
    double I21, double I22, double I23, double I31, double I32, double I33);

/// <summary>Application-owned physical measure, centroid and central inertia; no native lifetime.</summary>
public readonly record struct ModelMassProperties(MassPropertyKind Kind, double Mass, ModelPoint CenterOfMass, ModelInertia Inertia)
{
    public MeasurementUnits Units { get; init; } = new();
    public double DisplayValue => Kind switch
    {
        MassPropertyKind.Length => Units.ConvertLength(Mass),
        MassPropertyKind.Area => Units.ConvertArea(Mass),
        MassPropertyKind.Volume => Units.ConvertVolume(Mass),
        _ => throw new InvalidOperationException("Unknown mass property kind.")
    };
}

public readonly record struct AdaptiveMassProperties(ModelMassProperties Properties,
    double RequestedRelativeTolerance, double EstimatedRelativeError);

public static class NativeVolumeProperties
{
    public static ModelMassProperties InspectVolumeProperties(this TopoDS_Shape shape, MeasurementUnits? units = null)
    {
        RequireVolume(shape);
        if (ExactVolumeIntegrator.HasKnotBreaks(shape))
            return Adaptive(shape, 1e-9).Properties with { Units = units ?? new() };
        using var result = new GProp_GProps();
        BRepGProp.VolumeProperties(shape, result, true);
        return NativePropertyData.Copy(result, MassPropertyKind.Volume) with { Units = units ?? new() };
    }

    public static AdaptiveMassProperties InspectAdaptiveVolumeProperties(this TopoDS_Shape shape,
        double relativeTolerance = 1e-9, MeasurementUnits? units = null)
    {
        if (!double.IsFinite(relativeTolerance) || relativeTolerance is < 1e-12 or > 1e-3)
            throw new ArgumentOutOfRangeException(nameof(relativeTolerance));
        RequireVolume(shape);
        var result = Adaptive(shape, relativeTolerance);
        return result with { Properties = result.Properties with { Units = units ?? new() } };
    }

    private static AdaptiveMassProperties Adaptive(TopoDS_Shape shape, double relativeTolerance)
    {
        // Every broken support or rational/conic/offset boundary uses the ORIGINAL
        // domain with explicit spans. A topology divider can perturb its pcurves.
        if (ExactVolumeIntegrator.RequiresSpanMoments(shape) || ExactVolumeIntegrator.HasKnotBreaks(shape))
            return ExactVolumeIntegrator.Compute(shape, relativeTolerance);
        using var result = new GProp_GProps();
        double error = BRepGProp.VolumeProperties(shape, result, relativeTolerance, true);
        if (!double.IsFinite(error) || error < 0 || !double.IsFinite(result.Mass()))
            throw new InvalidOperationException("Adaptive inspection did not produce finite properties.");
        ModelMassProperties properties = NativePropertyData.Copy(result, MassPropertyKind.Volume);
        NativePropertyData.RequireFinite(properties);
        return new(properties, relativeTolerance, error);
    }

    private static void RequireVolume(TopoDS_Shape shape)
    {
        NativeBrep.RequireExactFaces(shape);
        if (shape.ShapeType() is not (TopAbs_ShapeEnum.TopAbs_SOLID or TopAbs_ShapeEnum.TopAbs_COMPSOLID or TopAbs_ShapeEnum.TopAbs_COMPOUND))
            throw new ArgumentException("Volume inspection requires a solid, compsolid, or compound.", nameof(shape));
    }

}

internal static class NativePropertyData
{
    internal static ModelMassProperties Copy(GProp_GProps source, MassPropertyKind kind)
    {
        using var center = source.CentreOfMass();
        using var inertia = source.MatrixOfInertia();
        return new(kind, source.Mass(), new(center.X(), center.Y(), center.Z()),
            new(inertia.Value(1, 1), inertia.Value(1, 2), inertia.Value(1, 3),
                inertia.Value(2, 1), inertia.Value(2, 2), inertia.Value(2, 3),
                inertia.Value(3, 1), inertia.Value(3, 2), inertia.Value(3, 3)));
    }

    internal static void RequireFinite(ModelMassProperties properties)
    {
        var p = properties.CenterOfMass;
        var m = properties.Inertia;
        foreach (double value in new[] { properties.Mass, p.X, p.Y, p.Z,
            m.I11, m.I12, m.I13, m.I21, m.I22, m.I23, m.I31, m.I32, m.I33 })
            if (!double.IsFinite(value)) throw new InvalidOperationException("Moment inspection produced nonfinite properties.");
    }
}
