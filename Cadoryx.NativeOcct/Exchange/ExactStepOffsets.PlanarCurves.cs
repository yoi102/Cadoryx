using OCCT;

namespace Cadoryx.NativeOcct.Exchange;

internal static partial class ExactStepOffsets
{
    private sealed class ExactPlaneCoordinates(gp_Ax3 plane) : IDisposable
    {
        private const double MachineEpsilon = 2.22044604925031308085e-16;
        private readonly gp_Ax3 axes = new(plane);

        internal gp_Pnt2d Point(gp_Pnt point)
        {
            using var origin = axes.Location();
            using var delta = new gp_Vec(origin, point);
            using var direction = axes.Direction();
            using var normal = new gp_Vec(direction);
            double distance = delta.Dot(normal);
            double scale = 1 + Math.Max(Math.Max(Math.Max(Math.Abs(point.X()), Math.Abs(point.Y())),
                Math.Abs(point.Z())), Math.Max(Math.Max(Math.Abs(origin.X()), Math.Abs(origin.Y())), Math.Abs(origin.Z())));
            if (!double.IsFinite(distance) || Math.Abs(distance) > 256 * MachineEpsilon * scale)
                throw new GeometryInspectionException("Exact planar pcurve basis has a nonplanar control point.");
            using var xDirection = axes.XDirection();
            using var yDirection = axes.YDirection();
            using var x = new gp_Vec(xDirection);
            using var y = new gp_Vec(yDirection);
            return new(delta.Dot(x), delta.Dot(y));
        }

        internal gp_Dir2d Direction(gp_Dir direction)
        {
            using var normal = axes.Direction();
            if (Math.Abs(direction.Dot(normal)) > 256 * MachineEpsilon)
                throw new GeometryInspectionException("Exact planar pcurve basis has a transverse direction.");
            using var x = axes.XDirection();
            using var y = axes.YDirection();
            return new(direction.Dot(x), direction.Dot(y));
        }

        internal double OffsetSign(gp_Dir direction)
        {
            using var xDirection = axes.XDirection();
            using var yDirection = axes.YDirection();
            using var x = new gp_Vec(xDirection);
            using var y = new gp_Vec(yDirection);
            using var normal = x.Crossed(y);
            using var vector = new gp_Vec(direction);
            using var crossed = vector.Crossed(normal);
            double sign = vector.Dot(normal);
            if (!double.IsFinite(sign) || Math.Abs(Math.Abs(sign) - 1) > 256 * MachineEpsilon ||
                crossed.Magnitude() > 256 * MachineEpsilon)
                throw new GeometryInspectionException("Exact planar pcurve offset direction is not parallel to its plane normal.");
            return sign < 0 ? -1 : 1;
        }

        public void Dispose() => axes?.Dispose();
    }

    private static Handle_Geom2d_Curve ExactPlanarCurve(Handle_Geom_Curve curve, ExactPlaneCoordinates plane, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact planar pcurve basis.");
        using var transient = curve.Share();
        var offset = Handle_Geom_OffsetCurve.DownCast(transient);
        if (!offset.IsNull())
        {
            using var direction = offset.Direction();
            double sign = plane.OffsetSign(direction), distance = offset.Offset();
            if (!double.IsFinite(distance)) throw new GeometryInspectionException("Nonfinite exact planar offset.");
            using var source = offset.BasisCurve();
            using var basis = ExactPlanarCurve(source, plane, depth + 1);
            using var result = Handle_Geom2d_OffsetCurve.Create(basis, distance * sign);
            return result.Share().AsGeom2d_Curve();
        }
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(transient);
        if (!trimmed.IsNull())
        {
            using var source = trimmed.BasisCurve();
            using var basis = ExactPlanarCurve(source, plane, depth + 1);
            using var result = Handle_Geom2d_TrimmedCurve.Create(basis, trimmed.FirstParameter(), trimmed.LastParameter(), true, false);
            return result.Share().AsGeom2d_Curve();
        }
        var line = Handle_Geom_Line.DownCast(transient);
        if (!line.IsNull())
        {
            using var axes = line.Position();
            using var location = axes.Location();
            using var direction = axes.Direction();
            using var point = plane.Point(location);
            using var vector = plane.Direction(direction);
            using var result = Handle_Geom2d_Line.Create(point, vector);
            return result.Share().AsGeom2d_Curve();
        }
        var circle = Handle_Geom_Circle.DownCast(transient);
        if (!circle.IsNull())
        {
            using var sourceAxes = circle.Position();
            using var axes = PlanarAxes(sourceAxes, plane);
            using var result = Handle_Geom2d_Circle.Create(axes, circle.Radius());
            return result.Share().AsGeom2d_Curve();
        }
        var ellipse = Handle_Geom_Ellipse.DownCast(transient);
        if (!ellipse.IsNull())
        {
            using var sourceAxes = ellipse.Position();
            using var axes = PlanarAxes(sourceAxes, plane);
            using var result = Handle_Geom2d_Ellipse.Create(axes, ellipse.MajorRadius(), ellipse.MinorRadius());
            return result.Share().AsGeom2d_Curve();
        }
        var spline = Handle_Geom_BSplineCurve.DownCast(transient);
        if (!spline.IsNull()) return PlanarSpline(spline, plane);
        var bezier = Handle_Geom_BezierCurve.DownCast(transient);
        if (!bezier.IsNull()) return PlanarBezier(bezier, plane);
        throw new GeometryInspectionException("Unsupported exact planar pcurve basis kind.");
    }

    private static gp_Ax22d PlanarAxes(gp_Ax2 source, ExactPlaneCoordinates plane)
    {
        using var location = source.Location();
        using var xDirection = source.XDirection();
        using var yDirection = source.YDirection();
        using var point = plane.Point(location);
        using var x = plane.Direction(xDirection);
        using var y = plane.Direction(yDirection);
        return new(point, x, y);
    }

    private static Handle_Geom2d_Curve PlanarSpline(Handle_Geom_BSplineCurve spline, ExactPlaneCoordinates plane)
    {
        if (spline.NbPoles() > 100000 || spline.NbKnots() > 100000)
            throw new GeometryInspectionException("Exact planar spline control budget exceeded.");
        using var poles = new NCollection_Array1_gp_Pnt2d(1, spline.NbPoles());
        for (int index = 1; index <= spline.NbPoles(); index++)
        {
            using var source = spline.Pole(index);
            using var point = plane.Point(source);
            poles.SetValue(index, point);
        }
        using var knots = spline.Knots();
        using var multiplicities = spline.Multiplicities();
        if (spline.IsRational())
        {
            using var weights = spline.WeightsArray();
            using var result = Handle_Geom2d_BSplineCurve.Create(poles, weights, knots, multiplicities, spline.Degree(), spline.IsPeriodic());
            return result.Share().AsGeom2d_Curve();
        }
        using var polynomial = Handle_Geom2d_BSplineCurve.Create(poles, knots, multiplicities, spline.Degree(), spline.IsPeriodic());
        return polynomial.Share().AsGeom2d_Curve();
    }

    private static Handle_Geom2d_Curve PlanarBezier(Handle_Geom_BezierCurve bezier, ExactPlaneCoordinates plane)
    {
        using var poles = new NCollection_Array1_gp_Pnt2d(1, bezier.NbPoles());
        for (int index = 1; index <= bezier.NbPoles(); index++)
        {
            using var source = bezier.Pole(index);
            using var point = plane.Point(source);
            poles.SetValue(index, point);
        }
        if (bezier.IsRational())
        {
            using var weights = bezier.WeightsArray();
            using var result = Handle_Geom2d_BezierCurve.Create(poles, weights);
            return result.Share().AsGeom2d_Curve();
        }
        using var polynomial = Handle_Geom2d_BezierCurve.Create(poles);
        return polynomial.Share().AsGeom2d_Curve();
    }

    private readonly record struct PlanarPcurveChange(TopoDS_Edge Edge, TopoDS_Face Face,
        Handle_Geom2d_Curve Curve, double Tolerance) : IDisposable
    {
        public void Dispose()
        {
            try { Edge.Dispose(); }
            finally { try { Face.Dispose(); } finally { Curve.Dispose(); } }
        }
    }

    internal static int CompleteImportedPlanarOffsetPcurves(TopoDS_Shape shape)
    {
        var changes = new List<PlanarPcurveChange>();
        using var faces = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        if (faces.Extent() > 100000) throw new GeometryInspectionException("Exact planar pcurve face budget exceeded.");
        try
        {
            for (int index = 1; index <= faces.Extent(); index++)
            {
                using var member = faces.FindKey(index);
                using var face = TopoDSFunctions.Face(member);
                using var surface = BRep_Tool.Surface(face);
                var trimmed = Handle_Geom_RectangularTrimmedSurface.DownCast(surface);
                using var support = trimmed.IsNull() ? surface.Share() : trimmed.BasisSurface();
                var plane = Handle_Geom_Plane.DownCast(support);
                if (plane.IsNull()) continue;
                using var axes = plane.Position();
                using var coordinates = new ExactPlaneCoordinates(axes);
                using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                TopExp.MapShapes(face, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                if (edges.Extent() > 100000) throw new GeometryInspectionException("Exact planar pcurve edge budget exceeded.");
                for (int edgeIndex = 1; edgeIndex <= edges.Extent(); edgeIndex++)
                {
                    using var edgeMember = edges.FindKey(edgeIndex);
                    using var edge = TopoDSFunctions.Edge(edgeMember);
                    double first = 0, last = 0, lower = 0, upper = 0;
                    using (var location = new TopLoc_Location())
                    using (var untouched = BRep_Tool.Curve(edge, location, ref first, ref last))
                        if (untouched.IsNull() || !HasOffset(untouched)) continue;
                    using var curve = BRep_Tool.Curve(edge, ref first, ref last);
                    using var existing = BRep_Tool.CurveOnSurface(edge, face, ref lower, ref upper);
                    if (existing.IsNull() || first != lower || last != upper || !BRep_Tool.SameRange(edge) || !BRep_Tool.SameParameter(edge))
                        throw new GeometryInspectionException("Exact planar pcurve requires the actual edge-face parameter contract.");
                    var pcurve = ExactPlanarCurve(curve, coordinates);
                    TopoDS_Edge? edgeCopy = null;
                    TopoDS_Face? faceCopy = null;
                    try
                    {
                        edgeCopy = new(edge);
                        faceCopy = new(face);
                        changes.Add(new(edgeCopy, faceCopy, pcurve, BRep_Tool.Tolerance(edge)));
                    }
                    catch { edgeCopy?.Dispose(); faceCopy?.Dispose(); pcurve?.Dispose(); throw; }
                }
            }
            using var builder = new BRep_Builder();
            foreach (var change in changes) builder.UpdateEdge(change.Edge, change.Curve, change.Face, change.Tolerance);
            return changes.Count;
        }
        finally { foreach (var change in changes) change.Dispose(); }
    }

    internal static int CompleteImportedPlanarOffsetPcurves(Handle_TDocStd_Document document)
    {
        if (document.IsNull()) throw new GeometryInspectionException("Exact planar pcurve import document is null.");
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.ShapeTool(main);
        using var roots = new NCollection_Sequence_TDF_Label();
        // Every part once and in its own place: the occurrences of an assembly share its edges, and looking at them all would copy their curves each time.
        tool.GetShapes(roots);
        int repaired = 0;
        for (int index = 1; index <= roots.Length(); index++)
        {
            using var label = roots.Value(index);
            if (!Handle_XCAFDoc_ShapeTool.IsSimpleShape(label)) continue;
            using var shape = Handle_XCAFDoc_ShapeTool.GetShape(label);
            repaired += CompleteImportedPlanarOffsetPcurves(shape);
        }
        return repaired;
    }
}
