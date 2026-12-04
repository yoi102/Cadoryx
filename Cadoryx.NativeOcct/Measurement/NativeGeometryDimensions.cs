using OCCT;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.NativeOcct;

/// <summary>What kind of curve an edge lies on, or of surface a face lies on, as far as its dimensions go.</summary>
public enum MeasuredGeometryKind { Line, Circle, Ellipse, Curve, Plane, Cylinder, Sphere, Cone, Torus, Surface }

/// <summary>
/// The dimensions of one edge or one face, in model units: the length of an edge or the area of a face, and what its exact
/// curve or surface has besides. <see cref="Radius"/> is the radius of a circle, a cylinder or a sphere, the major radius of
/// an ellipse or a torus; <see cref="SecondRadius"/> the minor radius of an ellipse or a torus; <see cref="AngleDegrees"/> the
/// angle an arc of a circle spans (360 for a whole circle) or a cone's half angle.
/// </summary>
public readonly record struct GeometryDimensions(MeasuredGeometryKind Kind, bool IsEdge, double Size, double? Radius = null,
    double? SecondRadius = null, double? AngleDegrees = null);

public static class NativeGeometryDimensions
{
    /// <summary>
    /// Measures an edge (its length) or a face (its area) with the radii of its exact curve or surface. Rigid placement does
    /// not change any of these, so the shape may be in the part's or in the model's coordinates.
    /// </summary>
    public static GeometryDimensions MeasureDimensions(this TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        switch (shape.ShapeType())
        {
            case TopAbs_ShapeEnum.TopAbs_EDGE: return Edge(shape);
            case TopAbs_ShapeEnum.TopAbs_FACE: return Face(shape);
            default: throw new ArgumentException("Dimensions are measured on one edge or one face.", nameof(shape));
        }
    }

    private static GeometryDimensions Edge(TopoDS_Shape shape)
    {
        double length = shape.GetEdgeLength();
        using var edge = TopoDSFunctions.Edge(shape);
        using var curve = Handle_BRepAdaptor_Curve.Create(edge);
        switch (curve.GetType())
        {
            case GeomAbs_CurveType.GeomAbs_Line:
                return new(MeasuredGeometryKind.Line, true, length);
            case GeomAbs_CurveType.GeomAbs_Circle:
            {
                using var circle = curve.Circle();
                double span = Math.Abs(curve.LastParameter() - curve.FirstParameter()) * 180 / Math.PI;
                return new(MeasuredGeometryKind.Circle, true, length, Finite(circle.Radius()), null, Math.Min(Finite(span), 360));
            }
            case GeomAbs_CurveType.GeomAbs_Ellipse:
            {
                using var ellipse = curve.Ellipse();
                return new(MeasuredGeometryKind.Ellipse, true, length, Finite(ellipse.MajorRadius()), Finite(ellipse.MinorRadius()));
            }
            default:
                return new(MeasuredGeometryKind.Curve, true, length);
        }
    }

    private static GeometryDimensions Face(TopoDS_Shape shape)
    {
        double area = shape.InspectAreaProperties().Mass;
        if (!double.IsFinite(area) || area < 0) throw new GeometryInspectionException("OCCT returned an invalid face area.");
        using var face = TopoDSFunctions.Face(shape);
        using var surface = Handle_BRepAdaptor_Surface.Create(face, true);
        switch (surface.GetType())
        {
            case GeomAbs_SurfaceType.GeomAbs_Plane:
                return new(MeasuredGeometryKind.Plane, false, area);
            case GeomAbs_SurfaceType.GeomAbs_Cylinder:
            { using var cylinder = surface.Cylinder(); return new(MeasuredGeometryKind.Cylinder, false, area, Finite(cylinder.Radius())); }
            case GeomAbs_SurfaceType.GeomAbs_Sphere:
            { using var sphere = surface.Sphere(); return new(MeasuredGeometryKind.Sphere, false, area, Finite(sphere.Radius())); }
            case GeomAbs_SurfaceType.GeomAbs_Cone:
            { using var cone = surface.Cone(); return new(MeasuredGeometryKind.Cone, false, area, null, null, Finite(Math.Abs(cone.SemiAngle()) * 180 / Math.PI)); }
            case GeomAbs_SurfaceType.GeomAbs_Torus:
            { using var torus = surface.Torus(); return new(MeasuredGeometryKind.Torus, false, area, Finite(torus.MajorRadius()), Finite(torus.MinorRadius())); }
            default:
                return new(MeasuredGeometryKind.Surface, false, area);
        }
    }

    private static double Finite(double value) =>
        double.IsFinite(value) ? value : throw new GeometryInspectionException("OCCT returned a dimension that is not a finite number.");
}
