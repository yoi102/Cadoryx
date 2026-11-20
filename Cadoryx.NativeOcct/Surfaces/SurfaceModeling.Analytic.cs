using OCCT;
using Cadoryx.NativeOcct.Sketches;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static TopoDS_Shape CreateAnalyticFace(AnalyticSurfaceKind kind, SketchPlane frame,
        SurfaceParameterBounds bounds, double radius = 1, double secondary = 0.5,
        double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(frame);
        bounds.Validate(nameof(bounds));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (kind != AnalyticSurfaceKind.Plane && bounds.LastU - bounds.FirstU > 2 * Math.PI + tolerance)
            throw new ArgumentException("Periodic U bounds cannot exceed one period.", nameof(bounds));
        if (kind == AnalyticSurfaceKind.Sphere && (bounds.FirstV < -Math.PI / 2 || bounds.LastV > Math.PI / 2))
            throw new ArgumentException("Sphere V bounds must stay between the poles.", nameof(bounds));
        if (kind == AnalyticSurfaceKind.Torus && bounds.LastV - bounds.FirstV > 2 * Math.PI + tolerance)
            throw new ArgumentException("Torus V bounds cannot exceed one period.", nameof(bounds));
        using var x = new gp_Vec(frame.XDirection.X, frame.XDirection.Y, frame.XDirection.Z);
        using var y = new gp_Vec(frame.YDirection.X, frame.YDirection.Y, frame.YDirection.Z);
        if (x.Magnitude() <= tolerance || y.Magnitude() <= tolerance)
            throw new ArgumentException("Surface frame axes must be nonzero.", nameof(frame));
        x.Normalize();
        y.Normalize();
        if (Math.Abs(x.Dot(y)) > tolerance)
            throw new ArgumentException("Surface frame axes must be orthogonal.", nameof(frame));
        using var cross = x.Crossed(y);
        using var normal = new gp_Dir(cross);
        using var xDirection = new gp_Dir(x);
        using var origin = new gp_Pnt(frame.Origin.X, frame.Origin.Y, frame.Origin.Z);
        using var axes = new gp_Ax3(origin, normal, xDirection);
        using var surface = CreateAnalyticSurface(kind, axes, radius, secondary);
        using var builder = new BRepBuilderAPI_MakeFace(surface,
            bounds.FirstU, bounds.LastU, bounds.FirstV, bounds.LastV, tolerance);
        if (!builder.IsDone()) throw new ArgumentException("Analytic face creation failed.");
        var result = builder.Face();
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException("The surface operation returned null topology.");
    }

    private static Handle_Geom_Surface CreateAnalyticSurface(AnalyticSurfaceKind kind,
        gp_Ax3 frame, double radius, double secondary)
    {
        if (kind != AnalyticSurfaceKind.Plane && (!double.IsFinite(radius) || radius <= 0))
            throw new ArgumentException("The analytic surface radius must be positive and finite.", nameof(radius));
        switch (kind)
        {
            case AnalyticSurfaceKind.Plane:
            {
                using var surface = Handle_Geom_Plane.Create(frame);
                return surface.Share().AsGeom_Surface();
            }
            case AnalyticSurfaceKind.Cylinder:
            {
                using var surface = Handle_Geom_CylindricalSurface.Create(frame, radius);
                return surface.Share().AsGeom_Surface();
            }
            case AnalyticSurfaceKind.Sphere:
            {
                using var surface = Handle_Geom_SphericalSurface.Create(frame, radius);
                return surface.Share().AsGeom_Surface();
            }
            case AnalyticSurfaceKind.Cone:
            {
                if (!double.IsFinite(secondary) || Math.Abs(secondary) <= 1e-9 || Math.Abs(secondary) >= Math.PI / 2)
                    throw new ArgumentException("The cone semi-angle is invalid.", nameof(secondary));
                using var surface = Handle_Geom_ConicalSurface.Create(frame, secondary, radius);
                return surface.Share().AsGeom_Surface();
            }
            case AnalyticSurfaceKind.Torus:
            {
                if (!double.IsFinite(secondary) || secondary <= 0 || secondary >= radius)
                    throw new ArgumentException("The torus minor radius must be smaller than its major radius.", nameof(secondary));
                using var surface = Handle_Geom_ToroidalSurface.Create(frame, radius, secondary);
                return surface.Share().AsGeom_Surface();
            }
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    public static TopoDS_Shape IntersectFaces(TopoDS_Shape first, TopoDS_Shape second,
        double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var a = FaceData.Create(first);
        using var b = FaceData.Create(second);
        using var section = new BRepAlgoAPI_Section(a.Face, b.Face, false);
        section.SetNonDestructive(true);
        section.SetFuzzyValue(tolerance);
        section.Approximation(true);
        section.ComputePCurveOn1(true);
        section.ComputePCurveOn2(true);
        section.Build();
        if (!section.IsDone() || section.HasErrors()) throw new ArgumentException("Surface section failed.");
        var result = section.Shape();
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException("The surface operation returned null topology.");
    }

    public static TopoDS_Shape IntersectPlane(TopoDS_Shape face, SketchPlane plane,
        SurfaceParameterBounds planeBounds, double tolerance = 1e-7)
    {
        using var tool = CreateAnalyticFace(AnalyticSurfaceKind.Plane, plane, planeBounds, tolerance: tolerance);
        return IntersectFaces(face, tool, tolerance);
    }
}
