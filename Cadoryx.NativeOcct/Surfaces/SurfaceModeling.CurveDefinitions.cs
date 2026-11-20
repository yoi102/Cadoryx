using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static SurfaceCurveDefinition DeriveCurveDefinition(TopoDS_Shape face,
        TopoDS_Shape edge, double tolerance = 1e-6)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var data = FaceData.Create(face);
        NativeTopology.RequireShape(edge);
        using var nativeEdge = TopoDSFunctions.Edge(edge);
        double first = 0, last = 0;
        using var worldCurve = BRep_Tool.Curve(nativeEdge, ref first, ref last);
        if (worldCurve.IsNull())
            throw new ArgumentException("Deriving a pcurve requires an existing 3D edge curve.", nameof(edge));
        using var transform = data.Location.Transformation();
        using var inverse = transform.Inverted();
        using var transformed = worldCurve.Transformed(inverse);
        var source = Handle_Geom_Curve.DownCast(transformed);
        double scale = Math.Abs(transform.ScaleFactor());
        using var projector = Handle_ShapeConstruct_ProjectCurveOnSurface.Create();
        projector.Init(data.Surface, tolerance / scale);
        var curve = new Handle_Geom2d_Curve();
        if (!projector.Perform(source, first, last, curve))
            throw new ArgumentException("Deriving the UV curve failed.");
        if (curve.IsNull()) throw new ArgumentException("The UV curve projection is null.");
        double residual = 0;
        for (int index = 0; index <= 64; ++index)
        {
            double parameter = first + (last - first) * index / 64;
            using var uv = curve.Value(parameter);
            using var surfacePoint = data.Surface.Value(uv.X(), uv.Y());
            using var sourcePoint = source.Value(parameter);
            residual = Math.Max(residual, scale * surfacePoint.Distance(sourcePoint));
        }
        if (residual > tolerance)
            throw new ArgumentException("The input 3D edge is not on the surface within the requested tolerance.");
        return CopyCurve(curve, first, last, nativeEdge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED,
            tolerance, residual);
    }

    private static SurfaceCurveDefinition CopyCurve(Handle_Geom2d_Curve curve,
        double first, double last, bool reversed, double tolerance, double residual, int branch = 0)
    {
        using var boundedCurve = Handle_Geom2d_TrimmedCurve.Create(curve, first, last, true, false);
        using var bounded = boundedCurve.Share();
        var originalSpline = Handle_Geom2d_BSplineCurve.DownCast(curve);
        bool exact = true;
        Handle_Geom2d_BSplineCurve spline;
        try
        {
            if (!originalSpline.IsNull() && first == curve.FirstParameter() && last == curve.LastParameter())
            {
                using var copied = curve.Copy();
                spline = Handle_Geom2d_BSplineCurve.DownCast(copied);
            }
            else
                spline = Geom2dConvert.CurveToBSplineCurve(bounded.AsGeom2d_Curve());
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
        {
            using var approximation = new Geom2dConvert_ApproxCurve(bounded.AsGeom2d_Curve(),
                tolerance, GeomAbs_Shape.GeomAbs_C1, 128, 14);
            if (!approximation.IsDone() || !approximation.HasResult())
                throw new ArgumentException("UV curve approximation failed.");
            residual = Math.Max(residual, approximation.MaxError());
            exact = false;
            spline = approximation.Curve();
        }
        using (spline)
        {
            if (spline.IsNull()) throw new ArgumentException("The copied UV curve has no B-spline representation.");
            int poleCount = spline.NbPoles(), knotCount = spline.NbKnots();
            if (poleCount is < 2 or > 1000000 || knotCount is < 2 or > 1000000)
                throw new InvalidOperationException("The native curve definition returned invalid array sizes.");
            var poles = new SketchPoint2d[poleCount];
            var weights = new double[poleCount];
            var knots = new double[knotCount];
            var multiplicities = new int[knotCount];
            for (int index = 0; index < poleCount; ++index)
            {
                using var point = spline.Pole(index + 1);
                poles[index] = new(point.X(), point.Y());
                weights[index] = spline.Weight(index + 1);
            }
            for (int index = 0; index < knotCount; ++index)
            {
                knots[index] = spline.Knot(index + 1);
                multiplicities[index] = spline.Multiplicity(index + 1);
            }
            var definition = SketchCurve2d.BSpline(poles, knots, multiplicities,
                spline.Degree(), spline.IsPeriodic(), weights.All(value => value == 1) ? null : weights);
            double lower = spline.FirstParameter(), upper = spline.LastParameter();
            if (lower > definition.FirstParameter || upper < definition.LastParameter)
                definition = definition.Trim((lower - definition.FirstParameter) / (definition.LastParameter - definition.FirstParameter),
                    (upper - definition.FirstParameter) / (definition.LastParameter - definition.FirstParameter));
            if (reversed) definition = definition.Reverse();
            return new(definition, new(first, last), exact, exact && !originalSpline.IsNull(), residual, branch);
        }
    }

    public static SurfaceCurveDefinition GetCurveDefinition(TopoDS_Shape face, TopoDS_Shape edge,
        int seamBranch = 0, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (seamBranch is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(seamBranch));
        using var data = FaceData.Create(face);
        NativeTopology.RequireShape(edge);
        using var nativeEdge = TopoDSFunctions.Edge(edge);
        if (seamBranch != 0 && !BRep_Tool.IsClosed(nativeEdge, data.Face))
            throw new ArgumentException("This edge has no second seam branch on the face.", nameof(seamBranch));
        using var oriented = nativeEdge.Oriented(seamBranch == 0
            ? TopAbs_Orientation.TopAbs_FORWARD : TopAbs_Orientation.TopAbs_REVERSED);
        using var selected = TopoDSFunctions.Edge(oriented);
        double first = 0, last = 0;
        using var curve = BRep_Tool.CurveOnSurface(selected, data.Face, ref first, ref last);
        if (curve.IsNull()) throw new ArgumentException("The edge has no pcurve on the supplied face.", nameof(edge));
        return CopyCurve(curve, first, last, nativeEdge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED,
            tolerance, 0, seamBranch);
    }
}
