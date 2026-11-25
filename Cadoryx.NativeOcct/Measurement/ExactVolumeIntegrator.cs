using Cadoryx.NativeOcct;
using OCCT;

namespace Cadoryx.NativeOcct.Measurement;

/// <summary>Exact support/pcurve integration in a call-local frame, with explicit knot spans.</summary>
internal static partial class ExactVolumeIntegrator
{
    internal static AdaptiveMassProperties Compute(TopoDS_Shape shape, double relativeTolerance)
    {
        var faces = ClosedShellFaces(shape);
        try
        {
            if (faces.Count == 0) return new(new(MassPropertyKind.Volume, 0, default, default), relativeTolerance, 0);
            using var box = new Bnd_Box();
            BRepBndLib.AddOptimal(shape, box, false, false);
            if (box.IsVoid() || box.IsOpen()) throw new InvalidOperationException("Moment inspection needs finite exact bounds.");
            double xmin = 0, ymin = 0, zmin = 0, xmax = 0, ymax = 0, zmax = 0;
            box.Get(ref xmin, ref ymin, ref zmin, ref xmax, ref ymax, ref zmax);
            ModelPoint origin = ReferencePoint(shape, new(xmin + (xmax - xmin) / 2,
                ymin + (ymax - ymin) / 2, zmin + (zmax - zmin) / 2));
            double scale = Math.Max(xmax - xmin, Math.Max(ymax - ymin, zmax - zmin));
            if (!double.IsFinite(scale) || scale <= 0) throw new InvalidOperationException("Moment inspection needs a positive spatial scale.");
            double volumeScale = scale * scale * scale, inertiaScale = volumeScale * scale * scale;
            using var reference = new GProp_GProps();
            BRepGProp.VolumeProperties(shape, reference, 1e-6, true);
            double massScale = Math.Abs(reference.Mass() / volumeScale);
            double budget = relativeTolerance * Math.Max(massScale, 1e-20) / 8;
            var quadrature = new MomentQuadrature();
            Moments total = default;
            for (int index = 0; index < faces.Count; ++index)
            {
                quadrature.BeginFace(index);
                IntegrateFace(faces[index], origin, scale, budget, faces.Count, quadrature, ref total);
            }
            return Finish(total, origin, scale, volumeScale, inertiaScale, relativeTolerance);
        }
        finally { foreach (var face in faces) face?.Dispose(); }
    }

    private static List<TopoDS_Face> ClosedShellFaces(TopoDS_Shape shape)
    {
        var faces = new List<TopoDS_Face>();
        try
        {
            using var shells = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_SHELL);
            while (shells.More())
            {
                using var shell = shells.Current();
                if (BRep_Tool.IsClosed(shell))
                {
                    using var members = new TopExp_Explorer(shell, TopAbs_ShapeEnum.TopAbs_FACE);
                    while (members.More())
                    {
                        using var current = members.Current();
                        if (current.Orientation() is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED)
                        {
                            var face = TopoDSFunctions.Face(current);
                            try { faces.Add(face); } catch { face?.Dispose(); throw; }
                        }
                        members.Next();
                    }
                }
                shells.Next();
            }
            return faces;
        }
        catch { foreach (var face in faces) face?.Dispose(); throw; }
    }

    private static ModelPoint ReferencePoint(TopoDS_Shape shape, ModelPoint fallback)
    {
        double x = 0, y = 0, z = 0;
        long count = 0;
        using var vertices = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_VERTEX);
        while (vertices.More())
        {
            using var current = vertices.Current();
            using var vertex = TopoDSFunctions.Vertex(current);
            using var point = BRep_Tool.Pnt(vertex);
            x += point.X(); y += point.Y(); z += point.Z(); ++count;
            vertices.Next();
        }
        // Preserve occurrence weighting and the SDK's reference origin. A
        // tolerance-closed boundary can have residual flux depending on origin.
        return count == 0 ? fallback : new(x / count, y / count, z / count);
    }

    private static void IntegrateFace(TopoDS_Face face, ModelPoint origin, double scale,
        double budget, int faceCount, MomentQuadrature quadrature, ref Moments total)
    {
        using var surface = new BRepGProp_Face(true);
        surface.Load(face);
        using var location = new TopLoc_Location();
        using var support = BRep_Tool.Surface(face, location);
        if (support.IsNull()) throw new InvalidOperationException("Moment inspection needs an exact support surface.");
        using var transform = location.Transformation();
        using var inverse = transform.Inverted();
        using var nativeOrigin = new gp_Pnt(origin.X, origin.Y, origin.Z);
        using var supportOrigin = nativeOrigin.Transformed(inverse);
        using var shiftVector = new gp_Vec(-supportOrigin.X(), -supportOrigin.Y(), -supportOrigin.Z());
        using var shift = new gp_Trsf();
        shift.SetTranslation(shiftVector);
        using var shifted = support.Transformed(shift);
        var localSupport = Handle_Geom_Surface.DownCast(shifted);
        using var localSurface = Handle_GeomAdaptor_Surface.Create(localSupport);
        using var linearTransform = new gp_Trsf(transform);
        using var zero = new gp_Vec(0, 0, 0);
        linearTransform.SetTranslationPart(zero);
        var placement = new LinearPlacement(linearTransform);
        double umin = 0, umax = 0, vmin = 0, vmax = 0;
        var elementary = ElementarySupport.Create(localSurface, linearTransform, scale);
        surface.Bounds(ref umin, ref umax, ref vmin, ref vmax);
        using var basis = Handle_BRepAdaptor_Surface.Create(face, true);
        using var adaptorU = new NCollection_Array1_double(1, basis.NbUIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        using var adaptorV = new NCollection_Array1_double(1, basis.NbVIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        basis.UIntervals(adaptorU, GeomAbs_Shape.GeomAbs_CN);
        basis.VIntervals(adaptorV, GeomAbs_Shape.GeomAbs_CN);
        var uKnots = CopyValues(adaptorU);
        var vKnots = CopyValues(adaptorV);
        // Offset adaptors can hide their original extrusion/revolution knots.
        AppendSupportKnots(support, umin, umax, vmin, vmax, uKnots, vKnots);
        SortUnique(uKnots); SortUnique(vKnots);
        var edges = BoundaryEdges(face);
        try
        {
            bool natural = face.NbChildren() == 0;
            if (!natural && edges.Count == 0) throw new InvalidOperationException("Moment inspection needs exact face boundaries.");
            int boundaryCount = natural ? 1 : edges.Count;
            // These output proxies are call-local and reused sequentially. OCCT
            // D1 writes their complete values; neither a result nor a callback
            // can retain them outside this face's integration.
            using var uv = new gp_Pnt2d();
            using var derivative = new gp_Vec2d();
            using var point = new gp_Pnt();
            using var du = new gp_Vec();
            using var dv = new gp_Vec();
            bool reversed = face.Orientation() == TopAbs_Orientation.TopAbs_REVERSED;
            void Native(double u, double v, out double x, out double y, out double z, out double nx, out double ny, out double nz)
            {
                // Four native calls per point; the placement (a rotation and a scale) is applied here.
                localSurface.D1(u, v, point, du, dv);
                double px = 0, py = 0, pz = 0, ux = 0, uy = 0, uz = 0, wx = 0, wy = 0, wz = 0;
                point.Coord(ref px, ref py, ref pz); du.Coord(ref ux, ref uy, ref uz); dv.Coord(ref wx, ref wy, ref wz);
                (px, py, pz) = placement.Apply(px, py, pz); (ux, uy, uz) = placement.Apply(ux, uy, uz); (wx, wy, wz) = placement.Apply(wx, wy, wz);
                x = px / scale; y = py / scale; z = pz / scale;
                nx = uy * wz - uz * wy; ny = uz * wx - ux * wz; nz = ux * wy - uy * wx;
            }
            void Evaluate(double u, double v, out double x, out double y, out double z, out double nx, out double ny, out double nz)
            {
                if (elementary is not null) elementary.Evaluate(u, v, out x, out y, out z, out nx, out ny, out nz);
                else Native(u, v, out x, out y, out z, out nx, out ny, out nz);
            }
            // The managed formulas are used only where they give what the native evaluator gives.
            if (elementary is not null)
                for (int sample = 0; sample < 5 && elementary is not null; ++sample)
                {
                    double u = umin + (umax - umin) * (.07 + .2 * sample), v = vmin + (vmax - vmin) * (.93 - .21 * sample);
                    if (!double.IsFinite(u) || !double.IsFinite(v)) { elementary = null; break; }
                    Native(u, v, out double x, out double y, out double z, out double nx, out double ny, out double nz);
                    elementary.Evaluate(u, v, out double ex, out double ey, out double ez, out double mx, out double my, out double mz);
                    double size = Math.Max(1e-300, Math.Abs(nx) + Math.Abs(ny) + Math.Abs(nz));
                    if (Math.Abs(x - ex) + Math.Abs(y - ey) + Math.Abs(z - ez) > 1e-12 || Math.Abs(nx - mx) + Math.Abs(ny - my) + Math.Abs(nz - mz) > 1e-11 * size) elementary = null;
                }
            for (int edgeIndex = 0; edgeIndex < boundaryCount; ++edgeIndex)
            {
                if (natural) surface.Load(false, GeomAbs_IsoType.GeomAbs_IsoU);
                else if (!surface.Load(edges[edgeIndex])) throw new InvalidOperationException("Moment inspection needs a usable exact pcurve.");
                double first = surface.FirstParameter(), last = surface.LastParameter();
                using var nativeKnots = surface.GetTKnots(first, last);
                var boundaryKnots = CopyValues(nativeKnots);
                if (!natural) AppendBoundaryKnots(edges[edgeIndex], face, first, last, umin, umax, vmin, vmax, vKnots, boundaryKnots);
                SortUnique(boundaryKnots);
                quadrature.BeginBoundary(edgeIndex, boundaryCount, uKnots.Count - 1, boundaryKnots.Count - 1);
                double edgeBudget = budget / ((double)faceCount * boundaryCount);

                Moments Boundary(double t)
                {
                    surface.D12d(t, uv, derivative);
                    double u = Math.Clamp(uv.X(), umin, umax), v = Math.Clamp(uv.Y(), vmin, vmax), dy = derivative.Y();
                    if (dy == 0 || u == umin) return default;
                    // The native U knots of an elementary surface are its two ends.
                    List<double> innerKnots;
                    if (elementary is not null) innerKnots = [umin, u];
                    else { using var nativeInnerKnots = surface.GetUKnots(umin, u); innerKnots = CopyValues(nativeInnerKnots); }
                    foreach (double value in uKnots)
                        if (value > Math.Min(umin, u) && value < Math.Max(umin, u)) innerKnots.Add(value);
                    SortUnique(innerKnots);
                    double innerBudget = edgeBudget * .1 / Math.Max(Math.Abs(dy * (last - first)), 1e-30);

                    Moments Integrand(double parameter)
                    {
                        Evaluate(parameter, v, out double x, out double y, out double z, out double nx, out double ny, out double nz);
                        if (reversed) { nx = -nx; ny = -ny; nz = -nz; }
                        double flux = (x * nx + y * ny + z * nz) / (scale * scale);
                        Moments sample = default;
                        sample.Value[0] = flux / 3;
                        sample.Value[1] = x * flux / 4; sample.Value[2] = y * flux / 4; sample.Value[3] = z * flux / 4;
                        sample.Value[4] = (y * y + z * z) * flux / 5; sample.Value[5] = (x * x + z * z) * flux / 5;
                        sample.Value[6] = (x * x + y * y) * flux / 5; sample.Value[7] = -x * y * flux / 5;
                        sample.Value[8] = -x * z * flux / 5; sample.Value[9] = -y * z * flux / 5;
                        return sample;
                    }
                    Moments inner = default;
                    for (int i = 0; i + 1 < innerKnots.Count; ++i)
                        inner.Add(quadrature.Integrate(Integrand, innerKnots[i], innerKnots[i + 1],
                            innerBudget / (innerKnots.Count - 1), 0, true), u < umin ? -1 : 1);
                    Moments result = default;
                    result.Add(inner, dy);
                    return result;
                }

                for (int i = 0; i + 1 < boundaryKnots.Count; ++i)
                {
                    quadrature.BeginSpan(i);
                    total.Add(quadrature.Integrate(Boundary, boundaryKnots[i], boundaryKnots[i + 1],
                        edgeBudget / (boundaryKnots.Count - 1)));
                }
            }
        }
        finally { foreach (var edge in edges) edge?.Dispose(); }
    }

    /// <summary>The rotation and scale of a placement whose translation was taken out.</summary>
    private readonly struct LinearPlacement
    {
        private readonly double a, b, c, d, e, f, g, h, i;
        internal LinearPlacement(gp_Trsf t)
        {
            // Value includes the scale factor.
            a = t.Value(1, 1); b = t.Value(1, 2); c = t.Value(1, 3);
            d = t.Value(2, 1); e = t.Value(2, 2); f = t.Value(2, 3);
            g = t.Value(3, 1); h = t.Value(3, 2); i = t.Value(3, 3);
        }
        internal (double X, double Y, double Z) Apply(double x, double y, double z)
            => (a * x + b * y + c * z, d * x + e * y + f * z, g * x + h * y + i * z);
    }

    private static List<TopoDS_Edge> BoundaryEdges(TopoDS_Face face)
    {
        var result = new List<TopoDS_Edge>();
        try
        {
            using var domain = new BRepGProp_Domain();
            domain.Init(face);
            while (domain.More())
            {
                var edge = domain.Value();
                try { result.Add(edge); } catch { edge?.Dispose(); throw; }
                domain.Next();
            }
            return result;
        }
        catch { foreach (var edge in result) edge?.Dispose(); throw; }
    }

    private static void AppendBoundaryKnots(TopoDS_Edge edge, TopoDS_Face face, double first, double last,
        double umin, double umax, double vmin, double vmax, List<double> vKnots, List<double> boundaryKnots)
    {
        double curveFirst = 0, curveLast = 0;
        using var original = OriginalPcurve(edge, face, ref curveFirst, ref curveLast);
        if (original.IsNull()) throw new InvalidOperationException("Moment inspection needs the original pcurve spans.");
        using var pcurve = edge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED ? original.Reversed() : original.Share();
        using var curve = Handle_Geom2dAdaptor_Curve.Create(pcurve, first, last);
        using var exact = new NCollection_Array1_double(1, curve.NbIntervals(GeomAbs_Shape.GeomAbs_CN) + 1);
        curve.Intervals(exact, GeomAbs_Shape.GeomAbs_CN);
        boundaryKnots.AddRange(CopyValues(exact));
        AppendBasisKnots(pcurve, first, last, boundaryKnots);

        void Crossings(double x, double y, double dx, double dy)
        {
            using var trim = Handle_Geom2d_TrimmedCurve.Create(pcurve, first, last, true, false);
            using var position = new gp_Pnt2d(x, y);
            using var direction = new gp_Dir2d(dx, dy);
            using var iso = Handle_Geom2d_Line.Create(position, direction);
            using var trimCurve = trim.Share();
            using var isoCurve = iso.Share();
            using var crossings = new Geom2dAPI_InterCurveCurve(trimCurve.AsGeom2d_Curve(), isoCurve.AsGeom2d_Curve(), 1e-12);
            using var intersector = crossings.Intersector();
            if (!intersector.IsDone()) throw new InvalidOperationException("Moment inspection could not locate original domain crossings.");
            for (int pointIndex = 1; pointIndex <= crossings.NbPoints(); ++pointIndex)
            {
                using var point = intersector.Point(pointIndex);
                double parameter = point.ParamOnFirst();
                if (parameter > first && parameter < last) boundaryKnots.Add(parameter);
            }
        }
        Crossings(umin, 0, 0, 1); Crossings(umax, 0, 0, 1);
        Crossings(0, vmin, 1, 0); Crossings(0, vmax, 1, 0);
        for (int i = 1; i + 1 < vKnots.Count; ++i) Crossings(0, vKnots[i], 1, 0);
    }

    private static AdaptiveMassProperties Finish(Moments total, ModelPoint origin, double scale,
        double volumeScale, double inertiaScale, double relativeTolerance)
    {
        double mass = total.Value[0];
        if (!double.IsFinite(mass) || mass == 0) throw new InvalidOperationException("Moment inspection did not resolve a nonzero closed volume.");
        double estimatedError = total.Error[0] / Math.Abs(mass);
        if (estimatedError > relativeTolerance) throw new InvalidOperationException("Moment inspection did not meet the requested mass error.");
        for (int i = 0; i < 10; ++i)
            if (total.Error[i] > relativeTolerance * Math.Abs(mass))
                throw new InvalidOperationException("Moment inspection did not meet the requested normalized moment error.");
        double cx = total.Value[1] / mass, cy = total.Value[2] / mass, cz = total.Value[3] / mass;
        double i12 = (total.Value[7] + mass * cx * cy) * inertiaScale;
        double i13 = (total.Value[8] + mass * cx * cz) * inertiaScale;
        double i23 = (total.Value[9] + mass * cy * cz) * inertiaScale;
        ModelMassProperties properties = new(MassPropertyKind.Volume, mass * volumeScale,
            new(origin.X + cx * scale, origin.Y + cy * scale, origin.Z + cz * scale),
            new((total.Value[4] - mass * (cy * cy + cz * cz)) * inertiaScale, i12, i13,
                i12, (total.Value[5] - mass * (cx * cx + cz * cz)) * inertiaScale, i23,
                i13, i23, (total.Value[6] - mass * (cx * cx + cy * cy)) * inertiaScale));
        NativePropertyData.RequireFinite(properties);
        return new(properties, relativeTolerance, estimatedError);
    }
}
