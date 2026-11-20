using Cadoryx.NativeOcct;
using OCCT;
using Xunit;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Native;

public sealed class NativeCurveMigrationSemanticsTests
{
    [Fact]
    public void CurvedSweepArcUsesExplicitOriginalStepsAndRetainsItsResult()
    {
        using var p1 = new gp_Pnt(0, 0, 0);
        using var p2 = new gp_Pnt(10 - 10 / Math.Sqrt(2), 0, 10 / Math.Sqrt(2));
        using var p3 = new gp_Pnt(10, 0, 10);
        var maker = new GC_MakeArcOfCircle(p1, p2, p3);
        Assert.True(maker.IsDone());
        var arc = maker.Value(); Assert.False(arc.IsNull());
        double first = arc.FirstParameter(), last = arc.LastParameter();
        using var curve = arc.Share();
        arc?.Dispose(); maker?.Dispose();
        Near(0, 0, 0, curve.Value(first)); Near(10, 0, 10, curve.Value(last));
        var edgeMaker = new BRepBuilderAPI_MakeEdge(curve.AsGeom_Curve());
        Assert.True(edgeMaker.IsDone()); using TopoDS_Shape edge = edgeMaker.Edge();
        curve?.Dispose(); edgeMaker?.Dispose();
        Assert.True(NativeBrep.IsValid(edge)); Assert.Single(edge.GetSubShapes(TopAbs_ShapeEnum.TopAbs_EDGE));
    }

    [Fact]
    public void BezierUsesNativeArrayBoundsAndRetainsSharedGeometryAfterDisposal()
    {
        using var poles = new NCollection_Array1_gp_Pnt(-7, -5);
        double[][] source = [[1, 2, 3], [2, 4, 5], [3, 1, 4]];
        for (int i = 0; i < source.Length; i++) { using var p = new gp_Pnt(source[i][0], source[i][1], source[i][2]); poles.SetValue(-7 + i, p); }
        var bezier = Handle_Geom_BezierCurve.Create(poles);
        using var curve = bezier.Share();
        Assert.Equal(-7, poles.Lower()); Assert.Equal(3, bezier.NbPoles());
        using (var moved = new gp_Pnt(4, 5, 6)) bezier.SetPole(1, moved);
        Near(1, 2, 3, poles.Value(-7));
        Near(4, 5, 6, curve.Value(0));
        bezier?.Dispose(); Near(4, 5, 6, curve.Value(0));
        Near(3, 1, 4, curve.Value(1));
    }

    [Fact]
    public void InterpolationRequiresPerformAndRetainsOriginalDomainAfterDisposal()
    {
        using var points = Handle_NCollection_HArray1_gp_Pnt.Create(1, 3);
        double[][] source = [[0, 0, 1], [1, 1, 2], [2, 0, 3]];
        for (int i = 0; i < source.Length; i++) { using var p = new gp_Pnt(source[i][0], source[i][1], source[i][2]); points.SetValue(i + 1, p); }
        var maker = new GeomAPI_Interpolate(points, false, 1e-7);
        Assert.False(maker.IsDone()); maker.Perform(); Assert.True(maker.IsDone());
        var spline = maker.Curve(); using var curve = spline.Share();
        double first = spline.FirstParameter(), last = spline.LastParameter();
        maker?.Dispose(); spline?.Dispose();
        Near(0, 0, 1, curve.Value(first)); Near(2, 0, 3, curve.Value(last));
        var edgeMaker = new BRepBuilderAPI_MakeEdge(curve.AsGeom_Curve());
        Assert.True(edgeMaker.IsDone()); using TopoDS_Shape edge = edgeMaker.Edge(); Assert.True(NativeBrep.IsValid(edge));
        edgeMaker?.Dispose();
    }

    private static void Near(double x, double y, double z, gp_Pnt actual)
    {
        using (actual)
        {
            Assert.InRange(Math.Abs(x - actual.X()), 0, 1e-10);
            Assert.InRange(Math.Abs(y - actual.Y()), 0, 1e-10);
            Assert.InRange(Math.Abs(z - actual.Z()), 0, 1e-10);
        }
    }
}
