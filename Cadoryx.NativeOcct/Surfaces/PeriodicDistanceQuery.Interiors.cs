using OCCT;
using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.NativeOcct.Surfaces;

internal sealed partial class PeriodicDistanceQuery
{
    private void RefinePeriodicInteriors(TopoDS_Shape first, TopoDS_Shape second)
    {
        if (!_native.IsDone() || _native.NbSolution() == 0 || _native.InnerSolution()) return;
        bool hasInterior = false;
        for (int i = 1; i <= _native.NbSolution() && !hasInterior; ++i)
            hasInterior = _native.SupportTypeShape1(i) != BRepExtrema_SupportType.BRepExtrema_IsVertex
                && _native.SupportTypeShape2(i) != BRepExtrema_SupportType.BRepExtrema_IsVertex;
        if (!hasInterior) return;
        using var firstMembers = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var secondMembers = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        bool membersMapped = false, changed = false, adopted = false;
        var results = new List<DistanceWitness>(_native.NbSolution());
        try
        {
            for (int i = 1; i <= _native.NbSolution(); ++i)
            {
                var witness = ReadNative(i);
                bool added = false;
                try
                {
                    bool interiorFirst = witness.FirstType is BRepExtrema_SupportType.BRepExtrema_IsOnEdge or BRepExtrema_SupportType.BRepExtrema_IsInFace;
                    bool interiorSecond = witness.SecondType is BRepExtrema_SupportType.BRepExtrema_IsOnEdge or BRepExtrema_SupportType.BRepExtrema_IsInFace;
                    if (interiorFirst && interiorSecond)
                    {
                        // Construction failures are outside the original narrow
                        // refinement catch and must propagate unchanged.
                        using var a = new InteriorSupport(witness.FirstSupport);
                        using var b = new InteriorSupport(witness.SecondSupport);
                        var p = witness.First; var q = witness.Second;
                        ModelPoint pa = default, pb = default;
                        bool refined;
                        try { refined = RefineInterior(a, b, ref p, ref q, out pa, out pb); }
                        catch (DistanceDomainException) { refined = false; }
                        catch (Exception error) when (IsStandardFailure(error)) { refined = false; }
                        if (refined)
                        {
                            if (!membersMapped)
                            {
                                TopExp.MapShapes(first, firstMembers); TopExp.MapShapes(second, secondMembers);
                                membersMapped = true;
                            }
                            // The exact original topology membership proof comes
                            // before accepting new parameters or points.
                            if (firstMembers.Contains(witness.FirstSupport) && secondMembers.Contains(witness.SecondSupport))
                            {
                                witness.First = p; witness.Second = q;
                                witness.FirstPoint = pa; witness.SecondPoint = pb; changed = true;
                            }
                        }
                    }
                    results.Add(witness); added = true;
                }
                finally { if (!added) witness?.Dispose(); }
            }
            if (!changed) return;
            double minimum = double.PositiveInfinity;
            foreach (var witness in results) minimum = Math.Min(minimum, DistanceBetween(witness.FirstPoint, witness.SecondPoint));
            if (!double.IsFinite(minimum)) throw new DistanceDomainException("Periodic refined interior distance is nonfinite.");
            // Keep native candidate order/cardinality, including unchanged
            // candidates; never sort, match by distance or invent a replacement.
            Distance = minimum; _interiors = results; adopted = true;
        }
        finally { if (!adopted) DisposeAll(results); }
    }

    // Required Wrapper source contract: the original Standard_Failure catch
    // sets this marker while preserving the existing .NET exception type.
    // Guards, std exceptions, disposal and managed failures remain unmarked.
    private static bool IsStandardFailure(Exception error) => error.Data["OCCT.Native.StandardFailure"] is true;
}
