using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.BoundaryProjection;

public static partial class DirectionalBoundaryProjections
{
    /// <summary>Call-private identity ledger of a complete original topology/representation closure (port of the
    /// native ContextCapture). Integer IDs only encode original aliasing inside this snapshot.</summary>
    private sealed class ContextCapture : IDisposable
    {
        private sealed record PathRow(TopoDS_Shape Shape, int Parent, int Ordinal, int ShapeId, int LocationId);
        private sealed record RepRow(int EdgeId, int Ordinal, int Kind, Handle_BRep_CurveRepresentation Value);

        private readonly List<PathRow> paths = [];
        private readonly Dictionary<ulong, int> shapeIds = [];
        private readonly List<TopoDS_Shape> definitions = [];
        private readonly List<TopLoc_Location> locations = [];
        private readonly List<ulong> datums = [];
        private readonly List<gp_Trsf> datumTransforms = [];
        private readonly List<ulong> surfaces = [], curves = [], pcurves = [];
        private readonly List<RepRow> representations = [];
        private readonly HashSet<ulong> activeShapes = [], activeGeometry = [];
        private readonly List<IDisposable> owned = [];
        private long geometryCost;
        private int selected = -1, selectedMatches;

        public ContextCapture(TopoDS_Shape root, TopoDS_Shape member)
        {
            try
            {
                Walk(root, -1, 0, 0, member);
                Require(selectedMatches == 1, "Context face member is foreign, oppositely oriented or has ambiguous repeated paths.");
            }
            catch { Dispose(); throw; }
        }

        public TopoDS_Face Selected() => TopoDSFunctions.Face(paths[selected].Shape);

        private T Own<T>(T value) where T : IDisposable { owned.Add(value); return value; }

        // p60 exposes no native address; identities are interned with IsSameHandle into call-private synthetic keys.
        private readonly List<Handle_Standard_Transient> identities = [];

        private ulong Address(Handle_Standard_Transient value)
        {
            Require(!value.IsNull(), "Null handle in original context closure.");
            for (int index = 0; index < identities.Count; index++)
                if (identities[index].IsSameHandle(value)) return (ulong)(index + 1);
            Require(identities.Count < 65536, "Context identity budget exceeded.");
            identities.Add(Own(value.Share()));
            return (ulong)identities.Count;
        }

        private int Id(List<ulong> values, Handle_Standard_Transient? value)
        {
            Require(value is not null && !value.IsNull(), "Null geometry in original context closure.");
            ulong address = Address(value!);
            int index = values.IndexOf(address);
            if (index >= 0) return index + 1;
            Require(values.Count < 32768, "Context geometry identity budget exceeded.");
            values.Add(address);
            return values.Count;
        }

        private int LocationId(TopLoc_Location value)
        {
            if (value.IsIdentity()) return 0;
            for (int n = 0; n < locations.Count; n++) if (locations[n].IsEqual(value)) return n + 1;
            Require(locations.Count < 32768, "Context location identity budget exceeded.");
            locations.Add(Own(new TopLoc_Location(value)));
            int chain = 0;
            var node = new TopLoc_Location(value);
            try
            {
                while (!node.IsIdentity())
                {
                    Require(++chain <= 64, "Context location chain budget exceeded.");
                    using var datum = node.FirstDatum();
                    Require(!datum.IsNull() && Handle_TopLoc_Datum3D.IsExactNativeType(datum.AsStandard_Transient()), "Unknown original location datum implementation.");
                    ulong address = Address(datum!.AsStandard_Transient());
                    if (!datums.Contains(address))
                    {
                        Require(datums.Count < 32768, "Context location datum budget exceeded.");
                        datums.Add(address);
                        datumTransforms.Add(Own(datum!.Transformation()));
                    }
                    using var transform = datum!.Transformation();
                    for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 4; ++c) Require(double.IsFinite(transform.Value(r, c)), "Nonfinite raw context value.");
                    var next = node.NextLocation();
                    node.Dispose(); node = next;
                }
            }
            finally { node.Dispose(); }
            return locations.Count;
        }

        private void BeginGeometry(Handle_Standard_Transient value, int depth)
            => Require(depth <= 8 && activeGeometry.Add(Address(value)), "Cyclic or excessively nested context geometry.");
        private void EndGeometry(Handle_Standard_Transient value) => activeGeometry.Remove(Address(value));
        private void Cost(long value)
        {
            Require(value <= 1048576 && geometryCost <= 1048576 - value, "Context geometry budget exceeded.");
            geometryCost += value;
        }

        private void Curve(Handle_Geom_Curve? value, int depth = 0)
        {
            Id(curves, value!.AsStandard_Transient());
            BeginGeometry(value!.AsStandard_Transient(), depth);
            if (Handle_Geom_TrimmedCurve.IsExactNativeType(value.AsStandard_Transient()))
            { using var c = Handle_Geom_TrimmedCurve.DownCast(value)!; using var b = c.BasisCurve(); Curve(b, depth + 1); }
            else if (Handle_Geom_OffsetCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom_OffsetCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation(), "Original context offset curve has an alternate evaluator.");
                using var b = c.BasisCurve(); Curve(b, depth + 1);
            }
            else if (Handle_Geom_BSplineCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom_BSplineCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation() && c.NbPoles() <= 4096 && c.NbKnots() <= 4096 && c.Degree() <= 25, "Original context spline curve is unproven.");
                Cost(c.NbPoles());
            }
            else if (Handle_Geom_BezierCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom_BezierCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation() && c.NbPoles() <= 4096, "Original context Bezier curve is unproven.");
                Cost(c.NbPoles());
            }
            else Require(Handle_Geom_Line.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom_Circle.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom_Ellipse.IsExactNativeType(value.AsStandard_Transient()) ||
                Handle_Geom_Hyperbola.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom_Parabola.IsExactNativeType(value.AsStandard_Transient()), "Unknown original context 3D curve implementation.");
            EndGeometry(value!.AsStandard_Transient());
        }

        private void Surface(Handle_Geom_Surface? value, int depth = 0)
        {
            Id(surfaces, value!.AsStandard_Transient());
            BeginGeometry(value!.AsStandard_Transient(), depth);
            if (Handle_Geom_RectangularTrimmedSurface.IsExactNativeType(value.AsStandard_Transient()))
            { using var s = Handle_Geom_RectangularTrimmedSurface.DownCast(value)!; using var b = s.BasisSurface(); Surface(b, depth + 1); }
            else if (Handle_Geom_OffsetSurface.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var s = Handle_Geom_OffsetSurface.DownCast(value)!;
                Require(!s.HasEvalRepresentation(), "Original retained offset support has an alternate evaluator.");
                using var b = s.BasisSurface(); Surface(b, depth + 1);
            }
            else if (Handle_Geom_SurfaceOfLinearExtrusion.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var s = Handle_Geom_SurfaceOfLinearExtrusion.DownCast(value)!;
                Require(!s.HasEvalRepresentation(), "Original retained extrusion support has an alternate evaluator.");
                using var b = s.BasisCurve(); Curve(b, depth + 1);
            }
            else if (Handle_Geom_SurfaceOfRevolution.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var s = Handle_Geom_SurfaceOfRevolution.DownCast(value)!;
                Require(!s.HasEvalRepresentation(), "Original retained revolution support has an alternate evaluator.");
                using var b = s.BasisCurve(); Curve(b, depth + 1);
            }
            else if (Handle_Geom_BSplineSurface.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var s = Handle_Geom_BSplineSurface.DownCast(value)!;
                Require(!s.HasEvalRepresentation() && (long)s.NbUPoles() * s.NbVPoles() <= 65536 && s.NbUKnots() <= 4096 && s.NbVKnots() <= 4096,
                    "Original retained spline support has an alternate evaluator or exceeds budget.");
                Cost((long)s.NbUPoles() * s.NbVPoles());
            }
            else if (Handle_Geom_BezierSurface.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var s = Handle_Geom_BezierSurface.DownCast(value)!;
                Require(!s.HasEvalRepresentation() && (long)s.NbUPoles() * s.NbVPoles() <= 65536, "Original retained Bezier support has an alternate evaluator or exceeds budget.");
                Cost((long)s.NbUPoles() * s.NbVPoles());
            }
            else Require(Handle_Geom_Plane.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom_CylindricalSurface.IsExactNativeType(value.AsStandard_Transient()) ||
                Handle_Geom_ConicalSurface.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom_SphericalSurface.IsExactNativeType(value.AsStandard_Transient()) ||
                Handle_Geom_ToroidalSurface.IsExactNativeType(value.AsStandard_Transient()), "Unknown original context support implementation.");
            EndGeometry(value!.AsStandard_Transient());
        }

        private void PCurve(Handle_Geom2d_Curve? value, int depth = 0)
        {
            Id(pcurves, value!.AsStandard_Transient());
            BeginGeometry(value!.AsStandard_Transient(), depth);
            if (Handle_Geom2d_TrimmedCurve.IsExactNativeType(value.AsStandard_Transient()))
            { using var c = Handle_Geom2d_TrimmedCurve.DownCast(value)!; using var b = c.BasisCurve(); PCurve(b, depth + 1); }
            else if (Handle_Geom2d_OffsetCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom2d_OffsetCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation(), "Original retained offset pcurve has an alternate evaluator.");
                using var b = c.BasisCurve(); PCurve(b, depth + 1);
            }
            else if (Handle_Geom2d_BSplineCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom2d_BSplineCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation() && c.NbPoles() <= 4096 && c.NbKnots() <= 4096, "Original retained spline pcurve is unproven.");
                Cost(c.NbPoles());
            }
            else if (Handle_Geom2d_BezierCurve.IsExactNativeType(value.AsStandard_Transient()))
            {
                using var c = Handle_Geom2d_BezierCurve.DownCast(value)!;
                Require(!c.HasEvalRepresentation() && c.NbPoles() <= 4096, "Original retained Bezier pcurve is unproven.");
                Cost(c.NbPoles());
            }
            else Require(Handle_Geom2d_Line.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom2d_Circle.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom2d_Ellipse.IsExactNativeType(value.AsStandard_Transient()) ||
                Handle_Geom2d_Hyperbola.IsExactNativeType(value.AsStandard_Transient()) || Handle_Geom2d_Parabola.IsExactNativeType(value.AsStandard_Transient()), "Unknown original context pcurve implementation.");
            EndGeometry(value!.AsStandard_Transient());
        }

        private static int RepKind(Handle_BRep_CurveRepresentation r)
        {
            if (Handle_BRep_Curve3D.IsExactNativeType(r.AsStandard_Transient())) return 1;
            if (Handle_BRep_CurveOnSurface.IsExactNativeType(r.AsStandard_Transient())) return 2;
            if (Handle_BRep_CurveOnClosedSurface.IsExactNativeType(r.AsStandard_Transient())) return 3;
            if (Handle_BRep_CurveOn2Surfaces.IsExactNativeType(r.AsStandard_Transient())) return 4;
            if (Handle_BRep_Polygon3D.IsExactNativeType(r.AsStandard_Transient())) return 5;
            if (Handle_BRep_PolygonOnSurface.IsExactNativeType(r.AsStandard_Transient())) return 6;
            if (Handle_BRep_PolygonOnClosedSurface.IsExactNativeType(r.AsStandard_Transient())) return 7;
            if (Handle_BRep_PolygonOnTriangulation.IsExactNativeType(r.AsStandard_Transient())) return 8;
            if (Handle_BRep_PolygonOnClosedTriangulation.IsExactNativeType(r.AsStandard_Transient())) return 9;
            Require(false, "Unknown original raw edge representation.");
            return 0;
        }

        private void Representation(Handle_BRep_CurveRepresentation r, int edgeId, int ordinal)
        {
            Require(representations.Count < 32768, "Null/excessive raw edge representation list.");
            int kind = RepKind(r);
            using (var location = r.Location()) LocationId(location);
            if (kind == 1) using (var c = r.Curve3D()) Curve(c);
            if (kind is 2 or 3)
            {
                using (var s = r.Surface()) Surface(s);
                using (var p = r.PCurve()) PCurve(p);
                if (kind == 3) using (var p2 = r.PCurve2()) PCurve(p2);
            }
            if (kind == 4)
            {
                using (var s = r.Surface()) Surface(s);
                using (var s2 = r.Surface2()) Surface(s2);
                using (var l2 = r.Location2()) LocationId(l2);
            }
            if (kind is 6 or 7) using (var s = r.Surface()) Surface(s);
            using (var range = Handle_BRep_GCurve.DownCast(r))
                if (!range.IsNull())
                    Require(double.IsFinite(range.First()) && double.IsFinite(range.Last()) && range.First() < range.Last(), "Invalid original context geometric range.");
            representations.Add(new(edgeId, ordinal, kind, Own(r.Share()!)));
        }

        private void Definition(TopoDS_Shape shape, int shapeId)
        {
            using var tShape = shape.TShape();
            bool known;
            switch (shape.ShapeType())
            {
                case TopAbs_ShapeEnum.TopAbs_COMPOUND: known = Handle_TopoDS_TCompound.IsExactNativeType(tShape.AsStandard_Transient()); break;
                case TopAbs_ShapeEnum.TopAbs_COMPSOLID: known = Handle_TopoDS_TCompSolid.IsExactNativeType(tShape.AsStandard_Transient()); break;
                case TopAbs_ShapeEnum.TopAbs_SOLID: known = Handle_TopoDS_TSolid.IsExactNativeType(tShape.AsStandard_Transient()); break;
                case TopAbs_ShapeEnum.TopAbs_SHELL: known = Handle_TopoDS_TShell.IsExactNativeType(tShape.AsStandard_Transient()); break;
                case TopAbs_ShapeEnum.TopAbs_WIRE: known = Handle_TopoDS_TWire.IsExactNativeType(tShape.AsStandard_Transient()); break;
                case TopAbs_ShapeEnum.TopAbs_FACE:
                {
                    known = Handle_BRep_TFace.IsExactNativeType(tShape.AsStandard_Transient());
                    if (!known) break;
                    using var f = Handle_BRep_TFace.DownCast(tShape)!;
                    using (var s = f.Surface()) Surface(s);
                    using (var l = f.Location()) LocationId(l);
                    Require(double.IsFinite(f.Tolerance()), "Nonfinite raw context value.");
                    Require(f.NbTriangulations() <= 16, "Excessive original face triangulation list.");
                    break;
                }
                case TopAbs_ShapeEnum.TopAbs_EDGE:
                {
                    known = Handle_BRep_TEdge.IsExactNativeType(tShape.AsStandard_Transient());
                    if (!known) break;
                    using var e = Handle_BRep_TEdge.DownCast(tShape)!;
                    Require(double.IsFinite(e.Tolerance()), "Nonfinite raw context value.");
                    using var list = e.Curves();
                    int itCount = list.Size();
                    int ordinal = 0;
                    for (int itIndex = 1; itIndex <= itCount; ++itIndex)
                    {
                        using var r = list.Value(itIndex);
                        Require(!r.IsNull(), "Null/excessive raw edge representation list.");
                        Representation(r!, shapeId, ordinal++);
                    }
                    break;
                }
                case TopAbs_ShapeEnum.TopAbs_VERTEX:
                {
                    known = Handle_BRep_TVertex.IsExactNativeType(tShape.AsStandard_Transient());
                    if (!known) break;
                    using var v = Handle_BRep_TVertex.DownCast(tShape)!;
                    using var p = v.Pnt();
                    Require(double.IsFinite(v.Tolerance()) && double.IsFinite(p.X()) && double.IsFinite(p.Y()) && double.IsFinite(p.Z()), "Nonfinite raw context value.");
                    break;
                }
                default: known = false; break;
            }
            Require(known, "Unknown original context topology implementation.");
        }

        private void Walk(TopoDS_Shape shape, int parent, int ordinal, int depth, TopoDS_Shape member)
        {
            using var tShape = shape.TShape();
            ulong key = Address(tShape.AsStandard_Transient());
            Require(!shape.IsNull() && depth <= 32 && paths.Count < 32768 && activeShapes.Add(key), "Cyclic/excessive original topology paths.");
            if (!shapeIds.TryGetValue(key, out int shapeId))
            {
                Require(definitions.Count < 8192, "Context definition budget exceeded.");
                shapeId = definitions.Count + 1;
                shapeIds.Add(key, shapeId);
                definitions.Add(Own(new TopoDS_Shape(shape)));
                Definition(shape, shapeId);
            }
            int index = paths.Count;
            int locationId;
            using (var location = shape.Location()) locationId = LocationId(location);
            paths.Add(new(Own(new TopoDS_Shape(shape)), parent, ordinal, shapeId, locationId));
            if (shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE && shape.IsEqual(member)) { selected = index; ++selectedMatches; }
            int child = 0;
            using (var it = new TopoDS_Iterator(shape, true, true))
                for (; it.More(); it.Next())
                {
                    using var value = it.Value();
                    Walk(value, index, child++, depth + 1, member);
                }
            activeShapes.Remove(key);
        }

        private static void Transform(List<double> values, gp_Trsf t)
        {
            values.Add((int)t.Form()); values.Add(t.ScaleFactor());
            using var h = t.HVectorialPart();
            for (int r = 1; r <= 3; ++r) for (int c = 1; c <= 3; ++c) values.Add(h.Value(r, c));
            using var translation = t.TranslationPart();
            values.Add(translation.X()); values.Add(translation.Y()); values.Add(translation.Z());
        }

        public double[] Snapshot()
        {
            var faceSurfaces = new List<(int Path, int Surface, int Location)>();
            for (int n = 0; n < paths.Count; n++)
            {
                if (paths[n].Shape.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE) continue;
                using var face = TopoDSFunctions.Face(paths[n].Shape);
                using var location = new TopLoc_Location();
                using var surface = BRep_Tool.Surface(face, location);
                faceSurfaces.Add((n, Id(surfaces, surface.AsStandard_Transient()), LocationId(location)));
            }
            var current = new HashSet<ulong>();
            foreach (var d in definitions)
            {
                if (d.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE) continue;
                using var t = d.TShape();
                using var f = Handle_BRep_TFace.DownCast(t)!;
                using var s = f.Surface();
                if (!s.IsNull()) current.Add(Address(s.AsStandard_Transient()));
            }
            var retained = new HashSet<ulong>();
            foreach (var row in representations)
            {
                if (row.Kind is 2 or 3 or 4 or 6 or 7) using (var s = row.Value.Surface()) retained.Add(Address(s.AsStandard_Transient()));
                if (row.Kind == 4) using (var s2 = row.Value.Surface2()) retained.Add(Address(s2.AsStandard_Transient()));
            }
            int retainedOnly = retained.Count(s => !current.Contains(s));

            // Representation rows are computed first: they can still register identities.
            var r = new List<double>();
            foreach (var row in representations)
            {
                var a = row.Value;
                int locationId;
                using (var l = a.Location()) locationId = LocationId(l);
                r.AddRange([row.EdgeId, row.Ordinal, row.Kind, locationId]);
                int c = 0, p1 = 0, p2 = 0, s1 = 0, s2 = 0, loc2 = 0;
                if (row.Kind == 1) using (var x = a.Curve3D()) c = Id(curves, x.AsStandard_Transient());
                if (row.Kind is 2 or 3)
                {
                    using (var x = a.PCurve()) p1 = Id(pcurves, x.AsStandard_Transient());
                    using (var x = a.Surface()) s1 = Id(surfaces, x.AsStandard_Transient());
                    if (row.Kind == 3) using (var x = a.PCurve2()) p2 = Id(pcurves, x.AsStandard_Transient());
                }
                if (row.Kind == 4)
                {
                    using (var x = a.Surface()) s1 = Id(surfaces, x.AsStandard_Transient());
                    using (var x = a.Surface2()) s2 = Id(surfaces, x.AsStandard_Transient());
                    using (var x = a.Location2()) loc2 = LocationId(x);
                }
                if (row.Kind is 6 or 7) using (var x = a.Surface()) s1 = Id(surfaces, x.AsStandard_Transient());
                r.AddRange([c, p1, p2, s1, s2, loc2]);
                using (var range = Handle_BRep_GCurve.DownCast(a)) { r.Add(range.IsNull() ? 0 : range.First()); r.Add(range.IsNull() ? 0 : range.Last()); }
                r.Add(row.Kind is 3 or 4 ? (int)a.Continuity() : -1);
            }
            var p = new List<double>();
            for (int n = 0; n < paths.Count; n++)
            {
                var row = paths[n];
                p.AddRange([n, row.Parent, row.Ordinal, row.ShapeId, (int)row.Shape.ShapeType(), (int)row.Shape.Orientation(), row.LocationId]);
            }
            var f2 = new List<double>();
            foreach (var (path, surface, location) in faceSurfaces) f2.AddRange([path, surface, location]);
            var l2 = new List<double>();
            for (int n = 0; n < locations.Count; n++)
            {
                var chain = new List<double>();
                int nodes = 0;
                var node = new TopLoc_Location(locations[n]);
                try
                {
                    while (!node.IsIdentity())
                    {
                        Require(++nodes <= 64, "Context location chain budget exceeded.");
                        using var datum = node.FirstDatum();
                        int datumId = datums.IndexOf(Address(datum.AsStandard_Transient())) + 1;
                        Require(datumId > 0, "Missing original location datum.");
                        chain.Add(datumId); chain.Add(node.FirstPower());
                        var next = node.NextLocation();
                        node.Dispose(); node = next;
                    }
                }
                finally { node.Dispose(); }
                l2.Add(n + 1);
                using (var t = locations[n].Transformation()) Transform(l2, t);
                l2.Add(nodes); l2.AddRange(chain);
            }
            var d2 = new List<double>();
            for (int n = 0; n < datums.Count; n++) { d2.Add(n + 1); Transform(d2, datumTransforms[n]); }
            var output = new List<double> { 1, paths.Count, definitions.Count, representations.Count, surfaces.Count, curves.Count, pcurves.Count,
                selected, retainedOnly, locations.Count, datums.Count };
            foreach (var section in new[] { p, f2, r, l2, d2 })
            {
                Require(output.Count + 1 + section.Count <= 1048576, "Context snapshot byte profile exceeded.");
                output.Add(section.Count); output.AddRange(section);
            }
            return output.ToArray();
        }

        public void Dispose()
        {
            foreach (var value in owned) value.Dispose();
            owned.Clear();
        }
    }
}
