using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct.Features;

internal static class NativeFeatureGeometry
{
    internal static gp_Pnt Point(ModelPoint value)
    {
        Require(double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z), "Non-finite local-feature coordinates.");
        return new(value.X, value.Y, value.Z);
    }

    internal static gp_Dir Direction(ModelPoint value)
    {
        using var point = Point(value);
        using var xyz = point.XYZ();
        Require(xyz.Modulus() > 1e-12, "A direction must be nonzero.");
        return new(xyz);
    }
}
