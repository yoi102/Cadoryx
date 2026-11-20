using OCCT;

namespace Cadoryx.NativeOcct.Exchange;

/// <summary>
/// OCCT 8.0.1 scales an offset's basis but omits its distance factor. During transfer this scope
/// supplies the representation length factor to every reachable Handle_StepGeom_OffsetCurve3d distance,
/// then restores the caller-owned model exactly, including on transfer failure.
/// </summary>
internal sealed class ExactStepOffsetReadScope : IDisposable
{
    private readonly List<(Handle_StepGeom_OffsetCurve3d Offset, double Original)> originals = [];

    internal ExactStepOffsetReadScope(STEPControl_Reader reader)
    {
        using var model = reader.StepModel();
        if (model.IsNull()) throw new GeometryInspectionException("Exact STEP units require a loaded reader model.");
        var offsets = new List<Handle_StepGeom_OffsetCurve3d>();
        try
        {
            for (int index = 1; index <= model.NbEntities(); index++)
            {
                using var entity = model.Value(index);
                var offset = Handle_StepGeom_OffsetCurve3d.DownCast(entity);
                if (offset.IsNull()) offset?.Dispose(); else offsets.Add(offset);
            }
            if (offsets.Count == 0) return;
            using var interfaceModel = model.Share();
            using var graph = new Interface_Graph(interfaceModel.AsInterface_InterfaceModel());
            double cascadeUnit = reader.SystemLengthUnit();
            var adjusted = new List<(Handle_StepGeom_OffsetCurve3d Offset, double Value)>();
            foreach (var offset in offsets)
            {
                using var transient = offset.Share();
                var contexts = ExactStepUnits.RepresentationContexts(graph, transient.AsStandard_Transient(), cascadeUnit);
                try
                {
                    if (contexts.Count == 0)
                    {
                        // Part21 may retain unused geometric entities. Never guess their units or modify
                        // them; a selected bare root depending on such an offset is explicitly rejected.
                        RejectUnrepresentedRoot(reader, graph, transient.AsStandard_Transient());
                        continue;
                    }
                    foreach (var context in contexts)
                    {
                        _ = ReadOffsetDistance(offset, context.Factors); // Validate all distances before activation.
                        if (!ExactStepUnits.SameFactors(contexts[0].Factors, context.Factors))
                            throw new NotSupportedException(
                                "Exact STEP offsets shared by conflicting unit contexts require the context-local reader copy, which is pending its SWIG port.");
                    }
                    adjusted.Add((offset, ReadOffsetDistance(offset, contexts[0].Factors)));
                }
                finally { foreach (var context in contexts) context.Dispose(); }
            }
            foreach (var (offset, value) in adjusted)
            {
                originals.Add((offset, offset.Distance()));
                offset.SetDistance(value);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            foreach (var offset in offsets) if (!originals.Any(o => ReferenceEquals(o.Offset, offset))) offset?.Dispose();
        }
    }

    internal int AdjustedCount => originals.Count;

    private static void RejectUnrepresentedRoot(STEPControl_Reader reader, Interface_Graph graph, Handle_Standard_Transient offset)
    {
        for (int index = 1; index <= reader.NbRootsForTransfer(); index++)
        {
            using var root = reader.RootForTransfer(index);
            if (root.IsSameHandle(offset))
                throw new GeometryInspectionException("Exact STEP units have no reachable geometry representation.");
            using var type = root.DynamicType();
            using var parents = graph.TypedSharings(offset, type);
            while (parents.More())
            {
                using var parent = parents.Value();
                if (parent.IsSameHandle(root))
                    throw new GeometryInspectionException("Exact STEP units have no reachable geometry representation.");
                parents.Next();
            }
        }
    }

    internal static double ReadOffsetDistance(Handle_StepGeom_OffsetCurve3d offset, StepData_Factors factors)
    {
        double distance = offset.Distance();
        double value = distance * factors.LengthFactor();
        if (!double.IsFinite(distance) || !double.IsFinite(value) || (distance != 0 && value == 0))
            throw new GeometryInspectionException("Exact STEP units overflowed or underflowed a read offset distance.");
        return value;
    }

    public void Dispose()
    {
        foreach (var (offset, original) in originals)
        {
            offset.SetDistance(original);
            offset?.Dispose();
        }
        originals.Clear();
    }
}
