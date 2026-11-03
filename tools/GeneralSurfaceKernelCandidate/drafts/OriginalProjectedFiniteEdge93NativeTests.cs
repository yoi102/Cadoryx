using Cadoryx.NativeOcct;
// Future SDK consumer tests. Not included in qualified local91 application tests.
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

[Collection("ModelAgentNativeGates")]
public sealed class OriginalProjectedFiniteEdge93NativeTests
{
    private static Axis3 Plane => new(new(0, 0, 0), new(0, 0, 1), new(1, 0, 0), new(0, 1, 0));
    private static Direction3d Direction => new(1, 0, 2);

    [Fact]
    public void ActualLineAndConicEdgesRetainCompleteNativeRangeAndOriginalOrientation()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        var before = BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        using var source = OriginalAnalyticBoundaryContexts.Capture(face, face);
        using var projection = source.Project(Plane, Direction);
        int lines = 0, conics = 0;
        foreach (int index in Enumerable.Range(0, source.Occurrences.Count))
        {
            using var edge = OriginalProjectedFiniteEdge93.Create(source, projection, index, Plane, Direction);
            var row = projection.Occurrences[index]; var actual = edge.GetEdgeCurveSnapshot();
            Assert.Equal(row.NativeFirst, actual.FirstParameter);
            Assert.Equal(row.NativeLast, actual.LastParameter);
            Assert.Equal(row.Source.Identity.NativeEdgeOrientation, (int)edge.Orientation);
            if (row.Source.Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Line) lines++; else conics++;
        }
        Assert.Equal(2, lines); Assert.Equal(2, conics);
        Assert.Equal(before, BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
    }

    [Fact]
    public void BRepReadbackRejectsPeriodShiftAndOppositeOrientation()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        using var source = OriginalAnalyticBoundaryContexts.Capture(face, face);
        using var projection = source.Project(Plane, Direction);
        int index = Enumerable.Range(0, source.Occurrences.Count).First(i => source.Occurrences[i].Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Conic);
        using var edge = OriginalProjectedFiniteEdge93.Create(source, projection, index, Plane, Direction);
        var row = projection.Occurrences[index];
        Assert.Throws<InvalidDataException>(() => OriginalProjectedFiniteEdge93.Confirm(edge,
            row with { NativeFirst = row.NativeFirst + row.NativePeriod, NativeLast = row.NativeLast + row.NativePeriod }));
        using var reversed = edge.Reversed();
        Assert.Throws<InvalidDataException>(() => OriginalProjectedFiniteEdge93.Confirm(reversed, row));
        Assert.Throws<InvalidDataException>(() => OriginalProjectedFiniteEdge93.Confirm(edge,
            row with { Ellipse = row.Ellipse! with { MinorRadius = row.Ellipse!.MinorRadius + .01 } }));
    }

    [Fact]
    public void ObliqueCanonicalEllipseUsesItsActualNonzeroPhaseAndNativeInterval()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(.6, 0, .8), new(0, 1, 0)), new(2, 3, 1, 3), 5);
        using var source = OriginalAnalyticBoundaryContexts.Capture(face, face);
        using var projection = source.Project(Plane, Direction);
        int checkedConics = 0;
        foreach (int index in Enumerable.Range(0, source.Occurrences.Count)
            .Where(i => source.Occurrences[i].Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Conic))
        {
            var row = projection.Occurrences[index];
            Assert.True(Math.Abs(row.Phase) > .1);
            Assert.NotEqual(row.OriginalFirst, row.NativeFirst);
            using var edge = OriginalProjectedFiniteEdge93.Create(source, projection, index, Plane, Direction);
            OriginalProjectedFiniteEdge93.Confirm(edge, row);
            checkedConics++;
        }
        Assert.Equal(2, checkedConics);
    }

    [Fact]
    public void CompleteOriginalCylinderBoundaryBuildsOneProjectedDomain()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        using var domain = OriginalAnalyticProjectedDomain93.Create(face, face, Plane, Direction);
        Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE, domain.Kind);
        Assert.Equal(1, domain.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE));
        Assert.Equal(4, domain.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));
        Assert.True(domain.GetValidationReport(true, true).IsValid);
    }

    [Fact]
    public void CompletePlanarHoleRemainsOutsideProjectedMaterial()
    {
        static SketchCurveChain2d Rectangle(double first, double last) => SketchCurveChain2d.Create([
            SketchCurve2d.Segment(new(first, first), new(last, first)),
            SketchCurve2d.Segment(new(last, first), new(last, last)),
            SketchCurve2d.Segment(new(last, last), new(first, last)),
            SketchCurve2d.Segment(new(first, last), new(first, first))], true);
        using var face = SketchProfile2d.Create(Rectangle(0, 10), [Rectangle(3, 7)]).CreateFace(
            new(new(0, 0, 4), new(1, 0, 0), new(0, 1, 0)));
        using var domain = OriginalAnalyticProjectedDomain93.Create(face, face, Plane, Direction);
        Assert.Equal(2, domain.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE));
        Assert.Equal(8, domain.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));
        Assert.InRange(domain.InspectProperties(InspectionPropertyKind.Area).Mass, 84 - 1e-7, 84 + 1e-7);
    }

    [Fact]
    public void CancelledProjectionDoesNotChangeOriginalMember()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        var before = BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        Assert.Throws<OperationCanceledException>(() => OriginalAnalyticProjectedDomain93.Create(face, face, Plane, Direction, new(true)));
        Assert.Equal(before, BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
    }
}
