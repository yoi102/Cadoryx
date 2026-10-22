using OcctSharp;
using OcctSharp.CopiedCollections;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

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
            using var algorithm = Geom2dAPIInterpolateCollections.Create(new CopiedArray<Point2d>(
                [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)]), periodic, 1e-7);
            Assert.False(algorithm.IsDone());
            Assert.Equal("OcctFailure", Assert.Throws<OcctException>(() => algorithm.Curve()).NativeStatus);
            Assert.False(algorithm.IsDone()); algorithm.Perform(); Assert.True(algorithm.IsDone());
            using var curve = algorithm.Curve(); algorithm.Dispose();
            Assert.Equal(periodic, curve.IsPeriodic());
            var first = curve.EvalD0(curve.FirstParameter());
            var last = curve.EvalD0(curve.LastParameter());
            Near(1, first.X); Near(0, first.Y); Near(periodic ? 1 : 0, last.X); Near(periodic ? 0 : -1, last.Y);
            Assert.Throws<ObjectDisposedException>(() => algorithm.Curve());
        }
        else
        {
            using var algorithm = GeomAPIInterpolateCollections.Create(new CopiedArray<Coordinates3d>(
                [new(1, 0, 0), new(0, 1, 0), new(-1, 0, 0), new(0, -1, 0)]), periodic, 1e-7);
            Assert.False(algorithm.IsDone());
            Assert.Equal("OcctFailure", Assert.Throws<OcctException>(() => algorithm.Curve()).NativeStatus);
            Assert.False(algorithm.IsDone()); algorithm.Perform(); Assert.True(algorithm.IsDone());
            using var spline = algorithm.Curve(); Assert.Equal(periodic, spline.IsPeriodic());
            double first = spline.FirstParameter(), last = spline.LastParameter();
            using var curve = spline.AsGeomCurve(); spline.Dispose(); algorithm.Dispose();
            Near(1, curve.Value(first).X); Near(0, curve.Value(first).Y);
            Near(periodic ? 1 : 0, curve.Value(last).X); Near(periodic ? 0 : -1, curve.Value(last).Y);
            Assert.Throws<ObjectDisposedException>(() => algorithm.Curve());
        }
    }

    private static void Near(double expected, double actual) => Assert.InRange(Math.Abs(expected - actual), 0, 1e-10);
}
