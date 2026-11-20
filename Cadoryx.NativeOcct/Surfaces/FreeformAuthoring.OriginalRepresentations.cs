using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public sealed record OriginalSurfaceRepresentationSnapshot(GeomAbs_SurfaceType OriginalKind,
    bool HasAlternateEvaluator, int RectangularTrimDepth, IReadOnlyList<double> OriginalLocation);
public sealed record OriginalFacePCurveRepresentationSnapshot(int WireCount, int EdgeOccurrenceCount, int PCurveBranchCount);

public static partial class FreeformAuthoring
{
    public static OriginalSurfaceRepresentationSnapshot InspectOriginalSurfaceRepresentation(TopoDS_Shape originalFace)
    {
        using var face = OriginalCoefficientFace(originalFace);
        using var location = new TopLoc_Location();
        var surface = BRep_Tool.Surface(face, location);
        var seen = new List<Handle_Geom_Surface>();
        try
        {
            int layers = 0;
            GeomAbs_SurfaceType kind;
            bool alternate;
            while (true)
            {
                Require(!surface.IsNull() && layers <= 8 && !seen.Any(value => value.IsSameHandle(surface)),
                    "Original surface is null/cyclic/excessively nested.");
                seen.Add(surface.Share());
                using var root = surface.Share();
                if (Handle_Geom_RectangularTrimmedSurface.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(surface);
                    var basis = trimmed.BasisSurface();
                    surface?.Dispose();
                    surface = basis;
                    ++layers;
                    continue;
                }
                if (Handle_Geom_BSplineSurface.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var spline = Handle_Geom_BSplineSurface.DownCast(surface);
                    kind = GeomAbs_SurfaceType.GeomAbs_BSplineSurface;
                    alternate = spline.HasEvalRepresentation();
                    break;
                }
                Require(Handle_Geom_BezierSurface.IsExactNativeType(root.AsStandard_Transient()),
                    "Original surface coefficient representation is unproven for this surface type.");
                var bezier = Handle_Geom_BezierSurface.DownCast(surface);
                kind = GeomAbs_SurfaceType.GeomAbs_BezierSurface;
                alternate = bezier.HasEvalRepresentation();
                break;
            }
            using var transform = location.Transformation();
            var matrix = new double[12];
            for (int row = 1; row <= 3; ++row)
                for (int column = 1; column <= 4; ++column)
                {
                    double value = transform.Value(row, column);
                    Require(double.IsFinite(value), "Nonfinite original surface location.");
                    matrix[(row - 1) * 4 + column - 1] = value;
                }
            return new(kind, alternate, layers, Array.AsReadOnly(matrix));
        }
        finally
        {
            surface?.Dispose();
            foreach (var value in seen) value?.Dispose();
        }
    }

    public static OriginalFacePCurveRepresentationSnapshot InspectOriginalFacePCurveRepresentations(TopoDS_Shape originalFace)
    {
        using var face = OriginalCoefficientFace(originalFace);
        using var location = new TopLoc_Location();
        using var surface = BRep_Tool.Surface(face, location);
        Require(!surface.IsNull(), "Original face has no retained supporting surface.");
        int wires = 0, edges = 0, branches = 0;
        long poles = 0;
        using var wireIterator = new TopoDS_Iterator(face, true, true);
        for (; wireIterator.More(); wireIterator.Next())
        {
            using var wire = wireIterator.Value();
            using var wireShape = wire.TShape();
            using var wireRoot = wireShape.Share();
            Require(++wires <= 128 && wire.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE &&
                Handle_TopoDS_TWire.IsExactNativeType(wireRoot.AsStandard_Transient()), "Original pcurve wire child budget/type is unproven.");
            int wireEdges = 0;
            using var child = new TopoDS_Iterator(wire, true, true);
            for (; child.More(); child.Next())
            {
                using var shape = child.Value();
                using var tShape = shape.TShape();
                using var edgeRoot = tShape.Share();
                Require(++edges <= 8192 && shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE &&
                    Handle_BRep_TEdge.IsExactNativeType(edgeRoot.AsStandard_Transient()), "Original pcurve edge child budget/type is unproven.");
                ++wireEdges;
                using var edge = TopoDSFunctions.Edge(shape);
                var data = Handle_BRep_TEdge.DownCast(tShape);
                using var edgeLocation = edge.Location();
                using var relative = location.Predivided(edgeLocation);
                using var representations = data.Curves();
                int current = 0;
                for (int index = 1; index <= representations.Size(); ++index)
                {
                    using var value = representations.Value(index);
                    Require(index <= 3 && !value.IsNull(), "Original pcurve representation budget is unproven.");
                    using var root = value.Share();
                    bool closed = Handle_BRep_CurveOnClosedSurface.IsExactNativeType(root.AsStandard_Transient());
                    if (closed || Handle_BRep_CurveOnSurface.IsExactNativeType(root.AsStandard_Transient()))
                    {
                        if (!value.IsCurveOnSurface(surface, relative)) continue;
                        ++current;
                        using var pcurve = value.PCurve();
                        poles += OriginalPCurveBasisBudget(pcurve);
                        ++branches;
                        if (closed)
                        {
                            using var second = value.PCurve2();
                            poles += OriginalPCurveBasisBudget(second);
                            ++branches;
                        }
                        var range = Handle_BRep_GCurve.DownCast(value);
                        Require(!range.IsNull() && double.IsFinite(range.First()) && double.IsFinite(range.Last()) &&
                            range.First() < range.Last(), "Original pcurve finite range is invalid.");
                    }
                    else
                    {
                        Require(Handle_BRep_Curve3D.IsExactNativeType(root.AsStandard_Transient()) || Handle_BRep_CurveOn2Surfaces.IsExactNativeType(root.AsStandard_Transient()) ||
                            Handle_BRep_Polygon3D.IsExactNativeType(root.AsStandard_Transient()) || Handle_BRep_PolygonOnSurface.IsExactNativeType(root.AsStandard_Transient()) ||
                            Handle_BRep_PolygonOnClosedSurface.IsExactNativeType(root.AsStandard_Transient()) ||
                            Handle_BRep_PolygonOnTriangulation.IsExactNativeType(root.AsStandard_Transient()) ||
                            Handle_BRep_PolygonOnClosedTriangulation.IsExactNativeType(root.AsStandard_Transient()),
                            "Original edge contains an unknown/custom representation.");
                    }
                    Require(poles <= 131072, "Original pcurve aggregate coefficient budget exceeded.");
                }
                Require(current > 0, "Original edge has no retained pcurve on the current supporting surface/location.");
            }
            Require(wireEdges > 0, "Original pcurve wire is empty.");
        }
        Require(wires > 0 && edges > 0 && branches >= edges && branches <= 6 * edges, "Original pcurve graph is empty or invalid.");
        return new(wires, edges, branches);
    }

    private static TopoDS_Face OriginalCoefficientFace(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        Require(shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE, "Original surface representation requires exactly one original face.");
        using var tShape = shape.TShape();
        using var root = tShape.Share();
        Require(Handle_BRep_TFace.IsExactNativeType(root.AsStandard_Transient()), "Original face implementation has no known retained-surface contract.");
        return TopoDSFunctions.Face(shape);
    }

    private static int OriginalPCurveBasisBudget(Handle_Geom2d_Curve source)
    {
        var curve = source.Share();
        var seen = new List<Handle_Geom2d_Curve>();
        try
        {
            for (int depth = 0; ; ++depth)
            {
                Require(!curve.IsNull() && depth <= 8 && !seen.Any(value => value.IsSameHandle(curve)),
                    "Original pcurve is null/cyclic/excessively nested.");
                seen.Add(curve.Share());
                using var root = curve.Share();
                Handle_Geom2d_Curve basis;
                if (Handle_Geom2d_TrimmedCurve.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve);
                    basis = trimmed.BasisCurve();
                }
                else if (Handle_Geom2d_OffsetCurve.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var offset = Handle_Geom2d_OffsetCurve.DownCast(curve);
                    Require(!offset.HasEvalRepresentation(), "Original offset pcurve has an alternate evaluator.");
                    basis = offset.BasisCurve();
                }
                else if (Handle_Geom2d_BSplineCurve.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var spline = Handle_Geom2d_BSplineCurve.DownCast(curve);
                    Require(!spline.HasEvalRepresentation(), "Original spline pcurve has an alternate evaluator.");
                    Require(spline.NbPoles() <= 4096 && spline.NbKnots() <= 4096, "Original spline pcurve exceeds coefficient budget.");
                    return spline.NbPoles();
                }
                else if (Handle_Geom2d_BezierCurve.IsExactNativeType(root.AsStandard_Transient()))
                {
                    var bezier = Handle_Geom2d_BezierCurve.DownCast(curve);
                    Require(!bezier.HasEvalRepresentation(), "Original Bezier pcurve has an alternate evaluator.");
                    Require(bezier.NbPoles() <= 4096, "Original Bezier pcurve exceeds coefficient budget.");
                    return bezier.NbPoles();
                }
                else
                {
                    Require(Handle_Geom2d_Line.IsExactNativeType(root.AsStandard_Transient()) || Handle_Geom2d_Circle.IsExactNativeType(root.AsStandard_Transient()) ||
                        Handle_Geom2d_Ellipse.IsExactNativeType(root.AsStandard_Transient()) || Handle_Geom2d_Hyperbola.IsExactNativeType(root.AsStandard_Transient()) ||
                        Handle_Geom2d_Parabola.IsExactNativeType(root.AsStandard_Transient()), "Original pcurve has an unknown/custom concrete basis.");
                    return 0;
                }
                curve?.Dispose();
                curve = basis;
            }
        }
        finally
        {
            curve?.Dispose();
            foreach (var value in seen) value?.Dispose();
        }
    }
}
