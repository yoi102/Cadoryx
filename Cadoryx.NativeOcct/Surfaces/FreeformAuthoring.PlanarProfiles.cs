using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static TopoDS_Shape CreateLocatedPlanarProfile(IReadOnlyList<ModelPoint> localPoints,
        ModelPoint origin, ModelPoint normal, ModelPoint xDirection,
        bool interpolate = false, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(localPoints);
        if (localPoints.Count < 3) throw new ArgumentOutOfRangeException(nameof(localPoints));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        RequireFinite(origin, nameof(origin));
        using var location = new gp_Pnt(origin.X, origin.Y, origin.Z);
        using var normalVector = ProfileVector(normal, nameof(normal));
        using var xVector = ProfileVector(xDirection, nameof(xDirection));
        using var normalDirection = new gp_Dir(normalVector);
        using var xAxisDirection = new gp_Dir(xVector);
        using var plane = new gp_Ax2(location, normalDirection, xAxisDirection);
        using var xAxis = plane.XDirection();
        using var yAxis = plane.YDirection();
        using var xBasis = new gp_Vec(xAxis);
        using var yBasis = new gp_Vec(yAxis);
        using var planeOrigin = plane.Location();

        gp_Pnt Located(ModelPoint value)
        {
            RequireFinite(value, nameof(localPoints));
            if (Math.Abs(value.Z) > tolerance)
                throw new ArgumentException("Located profile points must have zero local Z within tolerance.", nameof(localPoints));
            using var x = xBasis.Multiplied(value.X);
            using var y = yBasis.Multiplied(value.Y);
            using var translation = x.Added(y);
            return planeOrigin.Translated(translation);
        }

        if (interpolate)
        {
            using var points = Handle_NCollection_HArray1_gp_Pnt.Create(1, localPoints.Count);
            for (int index = 0; index < localPoints.Count; ++index)
            {
                using var point = Located(localPoints[index]);
                points.SetValue(index + 1, point);
            }
            using var interpolation = new GeomAPI_Interpolate(points, true, tolerance);
            interpolation.Perform();
            if (!interpolation.IsDone())
                throw new InvalidOperationException("OCCT planar-profile interpolation did not complete.");
            using var spline = interpolation.Curve();
            using var curve = spline.Share();
            using var builder = new BRepBuilderAPI_MakeEdge(curve.AsGeom_Curve());
            using var edge = builder.Edge();
            using var wire = new BRepBuilderAPI_MakeWire(edge);
            if (!wire.IsDone())
                throw new InvalidOperationException("OCCT could not build the interpolated profile wire.");
            return wire.Wire();
        }
        using var polygon = new BRepBuilderAPI_MakePolygon();
        foreach (var value in localPoints)
        {
            using var point = Located(value);
            polygon.Add(point);
        }
        polygon.Close();
        if (!polygon.IsDone())
            throw new InvalidOperationException("OCCT could not build the polygon profile wire.");
        return polygon.Wire();
    }

    private static gp_Vec ProfileVector(ModelPoint value, string name)
    {
        RequireFinite(value, name);
        var result = new gp_Vec(value.X, value.Y, value.Z);
        try
        {
            if (result.SquareMagnitude() <= gp.Resolution())
                throw new ArgumentException("Profile directions must be non-zero.", name);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    public static TopoDS_Shape OffsetPlanarWire(TopoDS_Shape wire, double distance,
        double altitude = 0, PlanarOffsetJoin join = PlanarOffsetJoin.Arc)
    {
        NativeTopology.RequireShape(wire);
        if (!double.IsFinite(distance)) throw new ArgumentOutOfRangeException(nameof(distance));
        if (!double.IsFinite(altitude)) throw new ArgumentOutOfRangeException(nameof(altitude));
        if (!Enum.IsDefined(join)) throw new ArgumentOutOfRangeException(nameof(join));
        using var spine = TopoDSFunctions.Wire(wire);
        using var builder = new BRepOffsetAPI_MakeOffset(spine, (GeomAbs_JoinType)join, false);
        builder.Perform(distance, altitude);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT planar-wire offset did not complete.");
        var result = builder.Shape();
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException("OCCT planar-wire offset did not complete.");
    }
}
