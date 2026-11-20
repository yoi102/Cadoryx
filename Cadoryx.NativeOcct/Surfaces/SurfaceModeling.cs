using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    private sealed class FaceData : IDisposable
    {
        internal TopoDS_Face Face { get; }
        internal TopLoc_Location Location { get; }
        internal Handle_Geom_Surface Surface { get; }
        internal SurfaceParameterBounds Bounds { get; }

        private FaceData(TopoDS_Face face, TopLoc_Location location,
            Handle_Geom_Surface surface, SurfaceParameterBounds bounds)
            => (Face, Location, Surface, Bounds) = (face, location, surface, bounds);

        internal static FaceData Create(TopoDS_Shape shape)
        {
            NativeTopology.RequireShape(shape);
            var face = TopoDSFunctions.Face(shape);
            TopLoc_Location? location = null;
            Handle_Geom_Surface? surface = null;
            try
            {
                location = new TopLoc_Location();
                surface = BRep_Tool.Surface(face, location);
                if (surface.IsNull()) throw new ArgumentException("The face has no surface.", nameof(shape));
                double firstU = 0, lastU = 0, firstV = 0, lastV = 0;
                BRepTools.UVBounds(face, ref firstU, ref lastU, ref firstV, ref lastV);
                var bounds = new SurfaceParameterBounds(firstU, lastU, firstV, lastV);
                bounds.Validate(nameof(shape));
                return new(face, location, surface, bounds);
            }
            catch
            {
                surface?.Dispose();
                location?.Dispose();
                face?.Dispose();
                throw;
            }
        }

        internal SurfaceDomainState State(SketchPoint2d uv, double tolerance)
        {
            uv.Validate(nameof(uv));
            using var point = new gp_Pnt2d(uv.X, uv.Y);
            using var classifier = new BRepClass_FaceClassifier(Face, point, tolerance);
            return (SurfaceDomainState)classifier.State();
        }

        public void Dispose()
        {
            Surface.Dispose();
            Location.Dispose();
            Face.Dispose();
        }
    }

    public static SurfaceDescriptor Describe(TopoDS_Shape face)
    {
        using var data = FaceData.Create(face);
        using var adaptor = Handle_BRepAdaptor_Surface.Create(data.Face, true);
        bool periodicU = data.Surface.IsUPeriodic(), periodicV = data.Surface.IsVPeriodic();
        return new(adaptor.GetType(), data.Bounds,
            data.Face.Orientation() == TopAbs_Orientation.TopAbs_REVERSED,
            data.Surface.IsUClosed(), data.Surface.IsVClosed(), periodicU, periodicV,
            periodicU ? data.Surface.UPeriod() : 0, periodicV ? data.Surface.VPeriod() : 0);
    }

    public static SurfaceDomainState Classify(TopoDS_Shape face, SketchPoint2d uv, double tolerance = 1e-7)
        => ClassifyMany(face, [uv], tolerance)[0];

    public static IReadOnlyList<SurfaceDomainState> ClassifyMany(TopoDS_Shape face,
        IReadOnlyList<SketchPoint2d> points, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count > 1000000) throw new ArgumentOutOfRangeException(nameof(points));
        var values = points.ToArray();
        foreach (var value in values) value.Validate(nameof(points));
        using var data = FaceData.Create(face);
        var states = new SurfaceDomainState[values.Length];
        for (int index = 0; index < values.Length; ++index)
            states[index] = data.State(values[index], tolerance);
        return Array.AsReadOnly(states);
    }

    public static TopoDS_Shape CreateIsoEdge(TopoDS_Shape face, SurfaceIsoDirection direction,
        double parameter, ParameterRange range)
    {
        range.Validate(nameof(range));
        if (!Enum.IsDefined(direction) || !double.IsFinite(parameter))
            throw new ArgumentOutOfRangeException(nameof(direction));
        using var data = FaceData.Create(face);
        var bounds = data.Bounds;
        bool inside = direction == SurfaceIsoDirection.ConstantU
            ? parameter >= bounds.FirstU && parameter <= bounds.LastU && range.First >= bounds.FirstV && range.Last <= bounds.LastV
            : parameter >= bounds.FirstV && parameter <= bounds.LastV && range.First >= bounds.FirstU && range.Last <= bounds.LastU;
        if (!inside) throw new ArgumentException("Iso-curve range is outside UV bounds.", nameof(range));
        using var curve = direction == SurfaceIsoDirection.ConstantU
            ? data.Surface.UIso(parameter) : data.Surface.VIso(parameter);
        using var builder = new BRepBuilderAPI_MakeEdge(curve, range.First, range.Last);
        if (!builder.IsDone()) throw new InvalidOperationException("Iso-curve edge construction failed.");
        using var edge = builder.Edge();
        var result = edge.Moved(data.Location);
        try
        {
            if (data.Face.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) result.Reverse();
            if (result.IsNull()) throw new InvalidOperationException("The surface operation returned null topology.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }
}
