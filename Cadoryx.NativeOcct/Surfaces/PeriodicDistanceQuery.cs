using OCCT;
using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.NativeOcct.Surfaces;

/// <summary>Original-support periodic corrections layered on OCCT's native candidate discovery.</summary>
internal sealed partial class PeriodicDistanceQuery : IDisposable
{
    private const double MachineEpsilon = 2.22044604925031308085e-16;
    private readonly BRepExtrema_DistShapeShape _native;
    private readonly List<DistanceWitness> _corrections = [];
    private List<DistanceWitness> _interiors = [];
    internal double Distance { get; private set; }

    internal PeriodicDistanceQuery(TopoDS_Shape first, TopoDS_Shape second)
    {
        _native = new(first, second);
        try
        {
            Distance = _native.IsDone() && _native.NbSolution() > 0 ? _native.Value() : double.PositiveInfinity;
            CompleteVertexEdge(first, second, false);
            CompleteVertexEdge(second, first, true);
            if (_corrections.Count == 0) RefinePeriodicInteriors(first, second);
        }
        catch { Dispose(); throw; }
    }

    internal bool IsDone => _corrections.Count != 0 || _native.IsDone();
    internal int Count => _corrections.Count != 0 ? _corrections.Count : _native.NbSolution();
    internal bool IsInnerSolution => _corrections.Count == 0 && _native.InnerSolution();

    internal ModelPoint PointOnFirst(int index)
    {
        if (_corrections.Count != 0) return At(_corrections, index).FirstPoint;
        if (_interiors.Count != 0) return At(_interiors, index).FirstPoint;
        using var value = _native.PointOnShape1(index);
        return Point(value);
    }
    internal ModelPoint PointOnSecond(int index)
    {
        if (_corrections.Count != 0) return At(_corrections, index).SecondPoint;
        if (_interiors.Count != 0) return At(_interiors, index).SecondPoint;
        using var value = _native.PointOnShape2(index);
        return Point(value);
    }
    internal DistanceWitness CopySolution(int index) => _corrections.Count != 0 ? At(_corrections, index).Copy()
        : _interiors.Count != 0 ? At(_interiors, index).Copy() : ReadNative(index);

    private static DistanceWitness At(List<DistanceWitness> values, int index)
    {
        if (index < 1 || index > values.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return values[index - 1];
    }

    private DistanceWitness ReadNative(int index)
    {
        using var pa = _native.PointOnShape1(index);
        using var pb = _native.PointOnShape2(index);
        var a = _native.SupportOnShape1(index);
        TopoDS_Shape? b = null;
        try
        {
            b = _native.SupportOnShape2(index);
            var typeA = _native.SupportTypeShape1(index);
            var typeB = _native.SupportTypeShape2(index);
            DistanceParameters p = default, q = default;
            if (typeA == BRepExtrema_SupportType.BRepExtrema_IsOnEdge) _native.ParOnEdgeS1(index, ref p.U);
            if (typeB == BRepExtrema_SupportType.BRepExtrema_IsOnEdge) _native.ParOnEdgeS2(index, ref q.U);
            if (typeA == BRepExtrema_SupportType.BRepExtrema_IsInFace) _native.ParOnFaceS1(index, ref p.U, ref p.V);
            if (typeB == BRepExtrema_SupportType.BRepExtrema_IsInFace) _native.ParOnFaceS2(index, ref q.U, ref q.V);
            return new(Point(pa), Point(pb), a, b, typeA, typeB, p, q);
        }
        catch { a?.Dispose(); b?.Dispose(); throw; }
    }

    private void Accept(DistanceWitness witness, double distance)
    {
        bool adopted = false;
        try
        {
            if (!double.IsFinite(distance)) throw new DistanceDomainException("Periodic distance produced a nonfinite witness.");
            double floor = 64 * MachineEpsilon * Math.Max(1, distance);
            if (distance < Distance - floor)
            {
                DisposeAll(_corrections);
                Distance = distance; _corrections.Add(witness); adopted = true;
            }
            else if (_corrections.Count != 0 && Math.Abs(distance - Distance) <= floor)
            {
                foreach (var previous in _corrections)
                    if (previous.FirstSupport.IsSame(witness.FirstSupport) && previous.SecondSupport.IsSame(witness.SecondSupport)
                        && Math.Abs(previous.EdgeParameter - witness.EdgeParameter) <= floor) return;
                Distance = Math.Min(Distance, distance); _corrections.Add(witness); adopted = true;
            }
        }
        finally { if (!adopted) witness?.Dispose(); }
    }

    private void CompleteVertexEdge(TopoDS_Shape vertexShape, TopoDS_Shape edgeShape, bool edgeOnFirst)
    {
        using var vertices = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(vertexShape, TopAbs_ShapeEnum.TopAbs_VERTEX, vertices);
        TopExp.MapShapes(edgeShape, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        if (vertices.IsEmpty()) return;
        for (int e = 1; e <= edges.Extent(); ++e)
        {
            using var edgeValue = edges.FindKey(e);
            using var edge = TopoDSFunctions.Edge(edgeValue);
            if (BRep_Tool.Degenerated(edge)) continue;
            double first = 0, last = 0;
            using var originalCurve = BRep_Tool.Curve(edge, ref first, ref last);
            using var curve = UnwrapCurve(originalCurve, "Periodic distance trim depth exceeded.");
            if (curve.IsNull() || !curve.IsPeriodic()) continue;
            double period = curve.Period(), basis = curve.FirstParameter();
            if (!double.IsFinite(first) || !double.IsFinite(last) || last <= first
                || !double.IsFinite(period) || period <= 0 || !double.IsFinite(basis))
                throw new DistanceDomainException("Periodic distance needs a finite original interval and period.");
            if (first >= basis && last <= basis + period) continue;
            double turns = Math.Floor((first - basis) / period), shift = turns * period, normalizedFirst = first - shift;
            if (!double.IsFinite(shift) || normalizedFirst < basis || normalizedFirst >= basis + period
                || Math.Abs(turns) > 1 / (64 * MachineEpsilon))
                throw new DistanceDomainException("Periodic distance cannot preserve the original parameter resolution.");
            double span = Math.Min(last - first, period), upper = Math.Min(normalizedFirst + span, basis + period);
            for (int v = 1; v <= vertices.Extent(); ++v)
            {
                using var vertexValue = vertices.FindKey(v);
                using var vertex = TopoDSFunctions.Vertex(vertexValue);
                using var point = BRep_Tool.Pnt(vertex);
                void Project(double lower, double higher, double originalLower)
                {
                    if (higher <= lower) return;
                    void AcceptParameter(double parameter)
                    {
                        double original = originalLower + (parameter - lower);
                        if (original <= first || original >= last) return;
                        using var projected = curve.Value(original);
                        double distance = point.Distance(projected);
                        TopoDS_Shape? a = null, b = null;
                        DistanceWitness witness;
                        try
                        {
                            a = edgeOnFirst ? new(edge) : new(vertex);
                            b = edgeOnFirst ? new(vertex) : new(edge);
                            witness = new(edgeOnFirst ? Point(projected) : Point(point), edgeOnFirst ? Point(point) : Point(projected), a, b,
                                edgeOnFirst ? BRepExtrema_SupportType.BRepExtrema_IsOnEdge : BRepExtrema_SupportType.BRepExtrema_IsVertex,
                                edgeOnFirst ? BRepExtrema_SupportType.BRepExtrema_IsVertex : BRepExtrema_SupportType.BRepExtrema_IsOnEdge,
                                edgeOnFirst ? new(original, 0) : default, edgeOnFirst ? default : new(original, 0));
                        }
                        catch { a?.Dispose(); b?.Dispose(); throw; }
                        Accept(witness, distance);
                    }
                    using var projection = new GeomAPI_ProjectPointOnCurve(point, curve, lower, higher);
                    for (int p = 1; p <= projection.NbPoints(); ++p) AcceptParameter(projection.Parameter(p));
                    AcceptParameter(lower); AcceptParameter(higher);
                }
                Project(normalizedFirst, upper, first);
                double remaining = span - (upper - normalizedFirst);
                if (remaining > 0) Project(basis, basis + remaining, first + (upper - normalizedFirst));
            }
        }
    }

    private static Handle_Geom_Curve UnwrapCurve(Handle_Geom_Curve source, string depthMessage)
    {
        var basis = source.Share();
        try
        {
            for (int depth = 0; !basis.IsNull(); ++depth)
            {
                var trim = Handle_Geom_TrimmedCurve.DownCast(basis);
                if (trim.IsNull()) break;
                if (depth >= 64) throw new DistanceDomainException(depthMessage);
                var next = trim.BasisCurve(); basis?.Dispose(); basis = next;
            }
            return basis;
        }
        catch { basis?.Dispose(); throw; }
    }
    private static ModelPoint Point(gp_Pnt p) => new(p.X(), p.Y(), p.Z());
    private static double DistanceBetween(ModelPoint a, ModelPoint b)
    {
        double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
        return Math.Sqrt(x * x + y * y + z * z);
    }
    private static void DisposeAll(List<DistanceWitness> values)
    { foreach (var value in values) value?.Dispose(); values.Clear(); }
    public void Dispose() { DisposeAll(_corrections); DisposeAll(_interiors); _native?.Dispose(); }
    private sealed class DistanceDomainException(string message) : InvalidOperationException(message) { }
}
