using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class ExactStepOffsets
{
    private static Geom_Curve TransferBasis(Geom_Curve curve, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP transfer skeleton.");
        using var transient = curve.Share();
        var offset = OcctHandles.DownCast<Geom_OffsetCurve>(transient);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            return TransferBasis(basis, depth + 1);
        }
        var trimmed = OcctHandles.DownCast<Geom_TrimmedCurve>(transient);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            if (HasOffset(basis)) return TransferBasis(basis, depth + 1);
        }
        return curve.Share();
    }

    private static Geom2d_Curve AnalyticTransferPcurve(Geom2d_Curve curve, int depth = 0)
    {
        if (curve.IsNull() || depth > 32)
            throw new GeometryInspectionException("Invalid or over-depth exact STEP parameter skeleton.");
        var transient = curve;
        var trimmed = OcctHandles.DownCast<Geom2d_TrimmedCurve>(transient);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            using var converted = AnalyticTransferPcurve(basis, depth + 1);
            if (converted.IsSameHandle(basis)) return curve.Share();
            using var result = new Geom2d_TrimmedCurve(converted, trimmed.FirstParameter(), trimmed.LastParameter(), true, false);
            return result.Share();
        }
        var offset = OcctHandles.DownCast<Geom2d_OffsetCurve>(transient);
        if (offset.IsNull()) return curve.Share();
        using var originalBasis = offset.BasisCurve();
        using var analyticBasis = AnalyticTransferPcurve(originalBasis, depth + 1);
        using var basisTransient = analyticBasis.Share();
        var circle = OcctHandles.DownCast<Geom2d_Circle>(basisTransient);
        if (!circle.IsNull())
        {
            using var originalAxes = circle.Position();
            using var x = originalAxes.XDirection();
            using var y = originalAxes.YDirection();
            double sign = x.Crossed(y) > 0 ? 1 : -1;
            double radius = circle.Radius() + sign * offset.Offset();
            if (!double.IsFinite(radius) || radius == 0) return curve.Share();
            using var axes = CircularOffsetAxes(originalAxes, radius < 0);
            using var result = new Geom2d_Circle(axes, Math.Abs(radius));
            return result.Share();
        }
        var line = OcctHandles.DownCast<Geom2d_Line>(basisTransient);
        if (!line.IsNull())
        {
            using var axis = line.Position();
            using var direction = axis.Direction();
            using var normal = new gp_Vec2d(direction.Y(), -direction.X());
            using var displacement = normal.Multiplied(offset.Offset());
            using var location = axis.Location();
            using var translated = location.Translated(displacement);
            using var translatedAxis = new gp_Ax2d(translated, direction);
            using var result = new Geom2d_Line(translatedAxis);
            return result.Share();
        }
        return curve.Share();
    }

    private static gp_Ax22d CircularOffsetAxes(gp_Ax22d axes, bool reverse)
    {
        if (!reverse) return new(axes);
        using var location = axes.Location();
        using var x = axes.XDirection();
        using var y = axes.YDirection();
        using var reversedX = x.Reversed();
        using var reversedY = y.Reversed();
        return new(location, reversedX, reversedY);
    }

    internal static void PrepareTransferSkeleton(TopoDS_Shape copy)
    {
        using var builder = new BRep_Builder();
        using var edges = new TopTools_IndexedMapOfShape();
        using var faces = new TopTools_IndexedMapOfShape();
        TopExp.MapShapes(copy, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        TopExp.MapShapes(copy, TopAbs_ShapeEnum.TopAbs_FACE, faces);
        if (edges.Extent() > 100000 || faces.Extent() > 100000)
            throw new GeometryInspectionException("Exact STEP transfer skeleton topology budget exceeded.");
        for (int index = 1; index <= edges.Extent(); index++)
        {
            using var member = edges.FindKey(index);
            using var edge = TKBRep.TopoDS_Edge(member);
            using var location = new TopLoc_Location();
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(edge, location, ref first, ref last);
            if (curve.IsNull() || !HasOffset(curve)) continue;
            using var basis = TransferBasis(curve);
            builder.UpdateEdge(edge, basis, location, BRep_Tool.Tolerance(edge));
            builder.Range(edge, first, last, true);
        }
        for (int index = 1; index <= faces.Extent(); index++)
        {
            using var member = faces.FindKey(index);
            using var face = TKBRep.TopoDS_Face(member);
            using var faceEdges = new TopTools_IndexedMapOfShape();
            TopExp.MapShapes(face, TopAbs_ShapeEnum.TopAbs_EDGE, faceEdges);
            for (int edgeIndex = 1; edgeIndex <= faceEdges.Extent(); edgeIndex++)
            {
                using var edgeMember = faceEdges.FindKey(edgeIndex);
                using var edge = TKBRep.TopoDS_Edge(edgeMember);
                double first = 0, last = 0;
                using var original = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
                if (original.IsNull()) continue;
                using var converted = AnalyticTransferPcurve(original);
                if (converted.IsSameHandle(original)) continue;
                if (BRep_Tool.IsClosed(edge, face))
                    throw new GeometryInspectionException("Exact analytic parameter skeleton requires an explicit seam pair mapping.");
                builder.UpdateEdge(edge, converted, face, BRep_Tool.Tolerance(edge));
                builder.Range(edge, face, first, last);
            }
            using var location = new TopLoc_Location();
            using var surface = BRep_Tool.Surface(face, location);
            var trimmed = OcctHandles.DownCast<Geom_RectangularTrimmedSurface>(surface);
            using var support = trimmed.IsNull() ? surface.Share() : trimmed.BasisSurface();
            var extrusion = OcctHandles.DownCast<Geom_SurfaceOfLinearExtrusion>(support);
            if (extrusion.IsNull()) continue;
            using var originalBasis = extrusion.BasisCurve();
            if (!HasOffset(originalBasis)) continue;
            using var basis = TransferBasis(originalBasis);
            using var direction = extrusion.Direction();
            using var replacement = new Geom_SurfaceOfLinearExtrusion(basis, direction);
            using var replacementSurface = replacement.Share();
            builder.UpdateFace(face, replacementSurface, location, BRep_Tool.Tolerance(face));
        }
    }
}
