using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

public enum ModelPairClassification { Separated = 0, Touching = 1, Contained = 2, Interfering = 3 }

public sealed class ModelPairInspection : IDisposable
{
    internal ModelPairInspection(ModelPairClassification classification, double distance, double overlapVolume,
        TopoDS_Shape? overlap, MeasurementUnits units)
    { Classification = classification; Distance = distance; OverlapVolume = overlapVolume; Overlap = overlap; Units = units; }
    public ModelPairClassification Classification { get; }
    public double Distance { get; }
    public double OverlapVolume { get; }
    public TopoDS_Shape? Overlap { get; }
    public MeasurementUnits Units { get; }
    public void Dispose() => Overlap?.Dispose();
}

public static class NativePairInspection
{
    public static ModelPairInspection InspectPair(this TopoDS_Shape first, TopoDS_Shape second,
        double tolerance = 1e-7, MeasurementUnits? units = null)
    {
        if (!double.IsFinite(tolerance) || tolerance < 0) throw new ArgumentOutOfRangeException(nameof(tolerance));
        using var query = NativeDistance.CreateQuery(first, second);
        double distance = query.Distance;
        units ??= new();
        if (distance > tolerance) return new(ModelPairClassification.Separated, distance, 0, null, units);
        using var common = new BRepAlgoAPI_Common(first, second);
        using var progress = new Message_ProgressRange();
        common.Build(progress);
        if (!common.IsDone()) throw new InvalidOperationException("OCCT could not compute the pair overlap.");
        TopoDS_Shape? overlap = common.Shape();
        try
        {
            double volume = 0;
            if (!overlap.IsNull())
            {
                using var overlapProperties = new GProp_GProps();
                BRepGProp.VolumeProperties(overlap, overlapProperties, true);
                volume = Math.Abs(overlapProperties.Mass());
            }
            double volumeTolerance = Math.Max(tolerance * tolerance * tolerance, 1e-18);
            if (volume <= volumeTolerance) return new(ModelPairClassification.Touching, distance, volume, null, units);
            using var firstProperties = new GProp_GProps();
            using var secondProperties = new GProp_GProps();
            BRepGProp.VolumeProperties(first, firstProperties, true);
            BRepGProp.VolumeProperties(second, secondProperties, true);
            double smaller = Math.Min(Math.Abs(firstProperties.Mass()), Math.Abs(secondProperties.Mass()));
            double containmentTolerance = Math.Max(volumeTolerance, smaller * 1e-9);
            var classification = smaller > volumeTolerance && Math.Abs(volume - smaller) <= containmentTolerance
                ? ModelPairClassification.Contained : ModelPairClassification.Interfering;
            var result = new ModelPairInspection(classification, distance, volume, overlap, units);
            overlap = null; return result;
        }
        finally { overlap?.Dispose(); }
    }
}
