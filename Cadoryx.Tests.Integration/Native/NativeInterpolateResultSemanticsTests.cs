using OCCT;
using Xunit;

namespace Cadoryx.Tests.Native;

public sealed class NativeInterpolateResultSemanticsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CurveBeforePerformPreservesNativeFailureAndRetainedResult(bool twoDimensions, bool periodic)
    {
        if (twoDimensions)
        {
            using var points = Handle_NCollection_HArray1_gp_Pnt2d.Create(1, 4);
            double[][] source = [[1, 0], [0, 1], [-1, 0], [0, -1]];
            for (int i = 0; i < source.Length; i++) { using var p = new gp_Pnt2d(source[i][0], source[i][1]); points.SetValue(i + 1, p); }
            var algorithm = new Geom2dAPI_Interpolate(points, periodic, 1e-7);
            Assert.False(algorithm.IsDone());
            AssertNativeFailure(Assert.ThrowsAny<Exception>(() => algorithm.Curve()));
            Assert.False(algorithm.IsDone()); algorithm.Perform(); Assert.True(algorithm.IsDone());
            using var curve = algorithm.Curve(); algorithm?.Dispose();
            Assert.Equal(periodic, curve.IsPeriodic());
            using var first = curve.EvalD0(curve.FirstParameter());
            using var last = curve.EvalD0(curve.LastParameter());
            Near(1, first.X()); Near(0, first.Y()); Near(periodic ? 1 : 0, last.X()); Near(periodic ? 0 : -1, last.Y());
        }
        else
        {
            using var points = Handle_NCollection_HArray1_gp_Pnt.Create(1, 4);
            double[][] source = [[1, 0, 0], [0, 1, 0], [-1, 0, 0], [0, -1, 0]];
            for (int i = 0; i < source.Length; i++) { using var p = new gp_Pnt(source[i][0], source[i][1], source[i][2]); points.SetValue(i + 1, p); }
            var algorithm = new GeomAPI_Interpolate(points, periodic, 1e-7);
            Assert.False(algorithm.IsDone());
            AssertNativeFailure(Assert.ThrowsAny<Exception>(() => algorithm.Curve()));
            Assert.False(algorithm.IsDone()); algorithm.Perform(); Assert.True(algorithm.IsDone());
            var spline = algorithm.Curve(); Assert.Equal(periodic, spline.IsPeriodic());
            double first = spline.FirstParameter(), last = spline.LastParameter();
            using var curve = spline.Share(); spline?.Dispose(); algorithm?.Dispose();
            using (var a = curve.Value(first)) { Near(1, a.X()); Near(0, a.Y()); }
            using (var b = curve.Value(last)) { Near(periodic ? 1 : 0, b.X()); Near(periodic ? 0 : -1, b.Y()); }
        }
    }

    // OCCT.Wrapper p60 keeps its mapped .NET exception type and marks a caught Standard_Failure through
    // Exception.Data: "OCCT.Native.StandardFailure" = true and "OCCT.Native.Type" = the native ExceptionType().
    private static void AssertNativeFailure(Exception error)
    {
        Assert.True(error.Data["OCCT.Native.StandardFailure"] is true, error.ToString());
        Assert.Matches(@"^[A-Za-z]+_[A-Za-z]+$", Assert.IsType<string>(error.Data["OCCT.Native.Type"]));
    }

    private static void Near(double expected, double actual) => Assert.InRange(Math.Abs(expected - actual), 0, 1e-10);
}
