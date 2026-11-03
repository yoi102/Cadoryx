using OcctSharp;
using OcctSharp.CopiedCollections;
using OcctSharp.OwnedValues;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

public sealed class NativeCurveMigrationSemanticsTests
{
    [Fact]
    public void CurvedSweepArcUsesExplicitOriginalStepsAndRetainsItsResult()
    {
        using var maker = GCMakeArcOfCircle.Create(new Point3d(0, 0, 0),
            new Point3d(10 - 10 / Math.Sqrt(2), 0, 10 / Math.Sqrt(2)), new Point3d(10, 0, 10));
        Assert.True(maker.IsDone());
        using var arc = maker.Value(); Assert.NotNull(arc);
        double first = arc.FirstParameter(), last = arc.LastParameter();
        using var curve = arc.AsGeomCurve();
        arc.Dispose(); maker.Dispose();
        Near(new(0, 0, 0), curve.Value(first)); Near(new(10, 0, 10), curve.Value(last));
        using var edgeMaker = new global::OCCT.BRepBuilderAPI_MakeEdge(curve);
        Assert.True(edgeMaker.IsDone()); using var edge = edgeMaker.Edge();
        curve.Dispose(); edgeMaker.Dispose();
        Assert.True(edge.IsValid); Assert.Equal(1, edge.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));
    }

    [Fact]
    public void BezierUsesNativeArrayBoundsAndRetainsSharedGeometryAfterDisposal()
    {
        Coordinates3d[] source = [new(1, 2, 3), new(2, 4, 5), new(3, 1, 4)];
        var poles = new CopiedArray<Coordinates3d>(source, -7);
        using var bezier = GeomBezierCurveCollections.Create(poles);
        using var curve = bezier.AsGeomCurve();
        Assert.Equal(-7, poles.Lower); Assert.Equal(3, bezier.NbPoles());
        bezier.SetPole(1, new Point3d(4, 5, 6));
        Assert.Equal(new Coordinates3d(1, 2, 3), source[0]);
        Near(new(4, 5, 6), curve.Value(0));
        bezier.Dispose(); Near(new(4, 5, 6), curve.Value(0));
        Near(new(3, 1, 4), curve.Value(1));
    }

    [Fact]
    public void InterpolationRequiresPerformAndRetainsOriginalDomainAfterDisposal()
    {
        using var maker = GeomAPIInterpolateCollections.Create(
            new CopiedArray<Coordinates3d>([new(0, 0, 1), new(1, 1, 2), new(2, 0, 3)]), false, 1e-7);
        Assert.False(maker.IsDone()); maker.Perform(); Assert.True(maker.IsDone());
        using var spline = maker.Curve(); using var curve = spline.AsGeomCurve();
        double first = spline.FirstParameter(), last = spline.LastParameter();
        maker.Dispose(); spline.Dispose();
        Near(new(0, 0, 1), curve.Value(first)); Near(new(2, 0, 3), curve.Value(last));
        using var edgeMaker = new global::OCCT.BRepBuilderAPI_MakeEdge(curve);
        Assert.True(edgeMaker.IsDone()); using var edge = edgeMaker.Edge(); Assert.True(edge.IsValid);
    }

    private static void Near(Point3d expected, Point3d actual)
    {
        Assert.InRange(Math.Abs(expected.X - actual.X), 0, 1e-10);
        Assert.InRange(Math.Abs(expected.Y - actual.Y), 0, 1e-10);
        Assert.InRange(Math.Abs(expected.Z - actual.Z), 0, 1e-10);
    }
}
