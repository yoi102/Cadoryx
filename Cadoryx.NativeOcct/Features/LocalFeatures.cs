using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum LocalHoleMode { ThroughAll, BetweenBounds, ThroughNext, UntilEnd, Blind }
public sealed record LocalHoleOptions(LocalHoleMode Mode, ModelPoint Origin, ModelPoint Direction,
    double Radius, double First = 0, double Last = 0);

public static class LocalFeatures
{
    public static LocalFeatureResult Hole(TopologySnapshot source, LocalHoleOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Mode)) throw new ArgumentOutOfRangeException(nameof(options));
        Require(double.IsFinite(options.Radius) && options.Radius > 0, "A local-feature value must be finite and positive.");
        using var origin = NativeFeatureGeometry.Point(options.Origin);
        using var direction = NativeFeatureGeometry.Direction(options.Direction);
        Require(double.IsFinite(options.First) && double.IsFinite(options.Last), "Non-finite axial bounds.");
        if (options.Mode == LocalHoleMode.BetweenBounds) Require(options.Last > options.First, "Hole axial bounds must be increasing.");
        if (options.Mode == LocalHoleMode.Blind) Require(options.Last > 0, "A local-feature value must be finite and positive.");
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Hole);
        try
        {
            using var algorithm = new BRepFeat_MakeCylindricalHole();
            using var axis = new gp_Ax1(origin, direction);
            algorithm.Init(graph.At(0), axis);
            result.Ready = true;
            switch (options.Mode)
            {
                case LocalHoleMode.ThroughAll:
                    algorithm.Perform(options.Radius);
                    break;
                case LocalHoleMode.BetweenBounds:
                    algorithm.Perform(options.Radius, options.First, options.Last, true);
                    break;
                case LocalHoleMode.ThroughNext:
                    algorithm.PerformThruNext(options.Radius, true);
                    break;
                case LocalHoleMode.UntilEnd:
                    algorithm.PerformUntilEnd(options.Radius, true);
                    break;
                case LocalHoleMode.Blind:
                    algorithm.PerformBlind(options.Radius, options.Last, true);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(options));
            }
            if (algorithm.Status() == BRepFeat_Status.BRepFeat_NoError && !algorithm.HasErrors()) algorithm.Build();
            result.AlgorithmStatus = (int)algorithm.Status();
            if (algorithm.Status() == BRepFeat_Status.BRepFeat_NoError && !algorithm.HasErrors())
            {
                using var shape = algorithm.Shape();
                if (!shape.IsNull())
                {
                    result.Done = true;
                    result.SetShape(shape);
                    NativeFeatureHistory.Capture(algorithm, graph, result);
                    result.Message = "Local cylindrical hole completed with native result control enabled.";
                }
                else result.Fail("Local-hole placement/bounds or result control failed.", result.AlgorithmStatus);
            }
            else result.Fail("Local-hole placement/bounds or result control failed.", result.AlgorithmStatus);
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { result.Fail(error.Message); }
        return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
    }
}
