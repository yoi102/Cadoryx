using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

/// <summary>
/// Plane, cylinder, cone, sphere and torus evaluated here instead of through a native call per point. The formulas are those of the native elementary
/// surfaces (ElSLib); the caller checks them against the native evaluator before using them.
/// </summary>
internal sealed class ElementarySupport
{
    private readonly GeomAbs_SurfaceType kind;
    private readonly double radius, minor, sine, cosine;
    // The axes and the origin, already shifted, transformed and divided by the scale; derivatives are not divided.
    private readonly double ox, oy, oz, xx, xy, xz, yx, yy, yz, zx, zy, zz, scale;

    private ElementarySupport(GeomAbs_SurfaceType kind, gp_Ax3 axes, gp_Trsf linear, double radius, double minor, double angle, double scale)
    {
        this.kind = kind; this.radius = radius; this.minor = minor; this.scale = scale;
        sine = Math.Sin(angle); cosine = Math.Cos(angle);
        using var location = axes.Location(); using var x = axes.XDirection(); using var y = axes.YDirection(); using var z = axes.Direction();
        using var origin = location.Transformed(linear);
        (ox, oy, oz) = (origin.X(), origin.Y(), origin.Z());
        (double, double, double) Direction(gp_Dir d) { using var v = new gp_Vec(d); v.Transform(linear); return (v.X(), v.Y(), v.Z()); }
        (xx, xy, xz) = Direction(x); (yx, yy, yz) = Direction(y); (zx, zy, zz) = Direction(z);
    }

    /// <summary>Null for any other surface.</summary>
    internal static ElementarySupport? Create(Handle_GeomAdaptor_Surface surface, gp_Trsf linear, double scale)
    {
        switch (surface.GetType())
        {
            case GeomAbs_SurfaceType.GeomAbs_Plane: { using var s = surface.Plane(); using var a = s.Position(); return new(GeomAbs_SurfaceType.GeomAbs_Plane, a, linear, 0, 0, 0, scale); }
            case GeomAbs_SurfaceType.GeomAbs_Cylinder: { using var s = surface.Cylinder(); using var a = s.Position(); return new(GeomAbs_SurfaceType.GeomAbs_Cylinder, a, linear, s.Radius(), 0, 0, scale); }
            case GeomAbs_SurfaceType.GeomAbs_Cone: { using var s = surface.Cone(); using var a = s.Position(); return new(GeomAbs_SurfaceType.GeomAbs_Cone, a, linear, s.RefRadius(), 0, s.SemiAngle(), scale); }
            case GeomAbs_SurfaceType.GeomAbs_Sphere: { using var s = surface.Sphere(); using var a = s.Position(); return new(GeomAbs_SurfaceType.GeomAbs_Sphere, a, linear, s.Radius(), 0, 0, scale); }
            case GeomAbs_SurfaceType.GeomAbs_Torus: { using var s = surface.Torus(); using var a = s.Position(); return new(GeomAbs_SurfaceType.GeomAbs_Torus, a, linear, s.MajorRadius(), s.MinorRadius(), 0, scale); }
            default: return null;
        }
    }

    /// <summary>The scaled point and the (unscaled) cross product of the derivatives.</summary>
    internal void Evaluate(double u, double v, out double px, out double py, out double pz, out double nx, out double ny, out double nz)
    {
        double a, b, c, ua, ub, uc, va, vb, vc;
        if (kind == GeomAbs_SurfaceType.GeomAbs_Plane) { a = u; b = v; c = 0; ua = 1; ub = 0; uc = 0; va = 0; vb = 1; vc = 0; }
        else
        {
            double cu = Math.Cos(u), su = Math.Sin(u);
            switch (kind)
            {
                case GeomAbs_SurfaceType.GeomAbs_Cylinder:
                    a = radius * cu; b = radius * su; c = v; ua = -b; ub = a; uc = 0; va = 0; vb = 0; vc = 1; break;
                case GeomAbs_SurfaceType.GeomAbs_Cone:
                {
                    double r = radius + v * sine; a = r * cu; b = r * su; c = v * cosine; ua = -b; ub = a; uc = 0; va = sine * cu; vb = sine * su; vc = cosine; break;
                }
                case GeomAbs_SurfaceType.GeomAbs_Sphere:
                {
                    double cv = Math.Cos(v), sv = Math.Sin(v), r = radius * cv;
                    a = r * cu; b = r * su; c = radius * sv; ua = -b; ub = a; uc = 0; va = -radius * sv * cu; vb = -radius * sv * su; vc = r; break;
                }
                default:
                {
                    double cv = Math.Cos(v), sv = Math.Sin(v), r = radius + minor * cv;
                    a = r * cu; b = r * su; c = minor * sv; ua = -b; ub = a; uc = 0; va = -minor * sv * cu; vb = -minor * sv * su; vc = minor * cv; break;
                }
            }
        }
        px = (ox + a * xx + b * yx + c * zx) / scale; py = (oy + a * xy + b * yy + c * zy) / scale; pz = (oz + a * xz + b * yz + c * zz) / scale;
        double dux = ua * xx + ub * yx + uc * zx, duy = ua * xy + ub * yy + uc * zy, duz = ua * xz + ub * yz + uc * zz;
        double dvx = va * xx + vb * yx + vc * zx, dvy = va * xy + vb * yy + vc * zy, dvz = va * xz + vb * yz + vc * zz;
        nx = duy * dvz - duz * dvy; ny = duz * dvx - dux * dvz; nz = dux * dvy - duy * dvx;
    }
}
