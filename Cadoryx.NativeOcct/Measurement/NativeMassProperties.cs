using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

public static class NativeMassProperties
{
    public static ModelMassProperties InspectProperties(this TopoDS_Shape shape, MassPropertyKind kind, MeasurementUnits? units = null)
        => kind switch
        {
            MassPropertyKind.Length => shape.InspectLengthProperties(units),
            MassPropertyKind.Area => shape.InspectAreaProperties(units),
            MassPropertyKind.Volume => shape.InspectVolumeProperties(units),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    public static AdaptiveMassProperties InspectAdaptiveProperties(this TopoDS_Shape shape, MassPropertyKind kind,
        double relativeTolerance = 1e-9, MeasurementUnits? units = null)
        => kind switch
        {
            MassPropertyKind.Area => shape.InspectAdaptiveAreaProperties(relativeTolerance, units),
            MassPropertyKind.Volume => shape.InspectAdaptiveVolumeProperties(relativeTolerance, units),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
}
