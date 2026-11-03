using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class ExactVolumeIntegrator
{
    internal static bool HasKnotBreaks(TopoDS_Shape shape)
    {
        using var faces = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
        while (faces.More())
        {
            using var current = faces.Current();
            using var face = TopoDSFunctions.Face(current);
            using var surface = Handle_BRepAdaptor_Surface.Create(face, true);
            if (surface.UContinuity() != GeomAbs_Shape.GeomAbs_CN || surface.VContinuity() != GeomAbs_Shape.GeomAbs_CN)
                return true;
            using var edges = new TopExp_Explorer(face, TopAbs_ShapeEnum.TopAbs_EDGE);
            while (edges.More())
            {
                using var edgeValue = edges.Current();
                using var edge = TopoDSFunctions.Edge(edgeValue);
                if (!BRep_Tool.Degenerated(edge))
                {
                    using var curve = Handle_BRepAdaptor_Curve.Create(edge);
                    if (curve.Continuity() != GeomAbs_Shape.GeomAbs_CN) return true;
                }
                double first = 0, last = 0;
                using var pcurve = OriginalPcurve(edge, face, ref first, ref last);
                if (!pcurve.IsNull())
                {
                    using var curve = Handle_Geom2dAdaptor_Curve.Create(pcurve, first, last);
                    if (curve.Continuity() != GeomAbs_Shape.GeomAbs_CN) return true;
                }
                edges.Next();
            }
            faces.Next();
        }
        return false;
    }

    // Requires the Wrapper's default-scalar-pointer omission source rule (not
    // present in s113), with IsStored omitted. Do not replace it with projection or an
    // adaptor constructor: a missing pcurve must remain a null Handle here.
    private static Handle_Geom2d_Curve OriginalPcurve(TopoDS_Edge edge, TopoDS_Face face, ref double first, ref double last)
        => BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);

    internal static bool RequiresSpanMoments(TopoDS_Shape shape)
    {
        using var edges = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_EDGE);
        while (edges.More())
        {
            using var current = edges.Current();
            using var edge = TopoDSFunctions.Edge(current);
            if (!BRep_Tool.Degenerated(edge))
            {
                using var curve = Handle_BRepAdaptor_Curve.Create(edge);
                var kind = curve.GetType();
                if (kind is GeomAbs_CurveType.GeomAbs_OffsetCurve or GeomAbs_CurveType.GeomAbs_Circle or
                    GeomAbs_CurveType.GeomAbs_Ellipse or GeomAbs_CurveType.GeomAbs_Hyperbola or GeomAbs_CurveType.GeomAbs_Parabola)
                    return true;
                if (kind == GeomAbs_CurveType.GeomAbs_BSplineCurve)
                {
                    using var spline = curve.BSpline();
                    if (spline.IsRational()) return true;
                }
                if (kind == GeomAbs_CurveType.GeomAbs_BezierCurve)
                {
                    using var bezier = curve.Bezier();
                    if (bezier.IsRational()) return true;
                }
            }
            edges.Next();
        }
        using var faces = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
        while (faces.More())
        {
            using var current = faces.Current();
            using var face = TopoDSFunctions.Face(current);
            using var surface = Handle_BRepAdaptor_Surface.Create(face, true);
            if (surface.GetType() == GeomAbs_SurfaceType.GeomAbs_BSplineSurface)
            {
                using var spline = surface.BSpline();
                if (spline.IsURational() || spline.IsVRational()) return true;
            }
            if (surface.GetType() == GeomAbs_SurfaceType.GeomAbs_BezierSurface)
            {
                using var bezier = surface.Bezier();
                if (bezier.IsURational() || bezier.IsVRational()) return true;
            }
            faces.Next();
        }
        return false;
    }

    private static void AppendKnot(double knot, double first, double last, bool periodic, double period, List<double> values)
    {
        if (!periodic)
        {
            if (knot > first && knot < last) values.Add(knot);
            return;
        }
        double lower = Math.Ceiling((first - knot) / period), upper = Math.Floor((last - knot) / period);
        if (!double.IsFinite(lower) || !double.IsFinite(upper) || upper - lower > 1_000_000)
            throw new ArgumentException("Moment periodic knot span exceeds its resource bound.");
        int count = (int)Math.Max(0, upper - lower + 1);
        for (int index = 0; index < count; ++index)
        {
            double value = knot + (lower + index) * period;
            if (value > first && value < last) values.Add(value);
        }
    }

    private static void AppendBasisKnots(Handle_Geom_Curve curve, double first, double last, List<double> values, int depth = 0)
    {
        if (depth > 64) throw new ArgumentException("Moment curve basis exceeds64levels.");
        if (curve.IsNull()) return;
        using var offset = Handle_Geom_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            AppendBasisKnots(basis, first, last, values, depth + 1);
            return;
        }
        using var trim = Handle_Geom_TrimmedCurve.DownCast(curve);
        if (!trim.IsNull())
        {
            using var basis = trim.BasisCurve();
            AppendBasisKnots(basis, first, last, values, depth + 1);
            return;
        }
        using var spline = Handle_Geom_BSplineCurve.DownCast(curve);
        if (!spline.IsNull())
        {
            bool periodic = spline.IsPeriodic();
            double period = periodic ? spline.Period() : 0;
            for (int i = 1; i <= spline.NbKnots(); ++i) AppendKnot(spline.Knot(i), first, last, periodic, period, values);
        }
    }

    private static void AppendBasisKnots(Handle_Geom2d_Curve curve, double first, double last, List<double> values, int depth = 0)
    {
        if (depth > 64) throw new ArgumentException("Moment pcurve basis exceeds64levels.");
        if (curve.IsNull()) return;
        using var offset = Handle_Geom2d_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            AppendBasisKnots(basis, first, last, values, depth + 1);
            return;
        }
        using var trim = Handle_Geom2d_TrimmedCurve.DownCast(curve);
        if (!trim.IsNull())
        {
            using var basis = trim.BasisCurve();
            AppendBasisKnots(basis, first, last, values, depth + 1);
            return;
        }
        using var spline = Handle_Geom2d_BSplineCurve.DownCast(curve);
        if (!spline.IsNull())
        {
            bool periodic = spline.IsPeriodic();
            double period = periodic ? spline.Period() : 0;
            for (int i = 1; i <= spline.NbKnots(); ++i) AppendKnot(spline.Knot(i), first, last, periodic, period, values);
        }
    }

    private static void AppendSupportKnots(Handle_Geom_Surface surface, double umin, double umax, double vmin, double vmax,
        List<double> u, List<double> v, int depth = 0)
    {
        if (depth > 64) throw new ArgumentException("Moment support basis exceeds64levels.");
        if (surface.IsNull()) return;
        using var offset = Handle_Geom_OffsetSurface.DownCast(surface);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisSurface();
            AppendSupportKnots(basis, umin, umax, vmin, vmax, u, v, depth + 1);
            return;
        }
        using var trim = Handle_Geom_RectangularTrimmedSurface.DownCast(surface);
        if (!trim.IsNull())
        {
            using var basis = trim.BasisSurface();
            AppendSupportKnots(basis, umin, umax, vmin, vmax, u, v, depth + 1);
            return;
        }
        using var extrusion = Handle_Geom_SurfaceOfLinearExtrusion.DownCast(surface);
        if (!extrusion.IsNull())
        {
            using var basis = extrusion.BasisCurve();
            AppendBasisKnots(basis, umin, umax, u);
        }
        using var revolution = Handle_Geom_SurfaceOfRevolution.DownCast(surface);
        if (!revolution.IsNull())
        {
            using var basis = revolution.BasisCurve();
            AppendBasisKnots(basis, vmin, vmax, v);
        }
    }

    private static List<double> CopyValues(NCollection_Array1_double values)
    {
        var result = new List<double>(values.Length());
        for (int i = values.Lower(); i <= values.Upper(); ++i) result.Add(values.Value(i));
        return result;
    }

    private static List<double> CopyValues(Handle_NCollection_HArray1_double values)
    {
        var result = new List<double>(values.Length());
        for (int i = values.Lower(); i <= values.Upper(); ++i) result.Add(values.Value(i));
        return result;
    }

    private static void SortUnique(List<double> values)
    {
        values.Sort();
        int count = 0;
        for (int i = 0; i < values.Count; ++i)
            if (count == 0 || values[i] != values[count - 1]) values[count++] = values[i];
        if (count != values.Count) values.RemoveRange(count, values.Count - count);
    }
}
