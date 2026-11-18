using OCCT;

namespace Cadoryx.NativeOcct;

internal static class ExactStepUnits
{
    private const double MachineEpsilon = 2.22044604925031308085e-16;

    internal readonly record struct RepresentationContext(
        StepRepr_Representation Representation, StepData_Factors Factors) : IDisposable
    {
        public void Dispose()
        {
            try { Representation.Dispose(); }
            finally { Factors.Dispose(); }
        }
    }

    internal static bool SameUnit(double first, double second) =>
        double.IsFinite(first) && double.IsFinite(second) && first > 0 && second > 0 &&
        Math.Abs(first - second) <= 64 * MachineEpsilon * Math.Max(first, second);

    internal static bool SameFactors(StepData_Factors first, StepData_Factors second) =>
        SameUnit(first.LengthFactor(), second.LengthFactor()) &&
        SameUnit(first.PlaneAngleFactor(), second.PlaneAngleFactor()) &&
        SameUnit(first.SolidAngleFactor(), second.SolidAngleFactor());

    internal static StepData_Factors ContextFactors(StepRepr_Representation representation, double cascadeUnit)
    {
        if (representation.IsNull() || !double.IsFinite(cascadeUnit) || cascadeUnit <= 0)
            throw new GeometryInspectionException($"Exact STEP units require a representation and a finite positive system length unit.");
        using var local = new StepData_Factors();
        local.SetCascadeUnit(cascadeUnit);
        using var context = representation.ContextOfItems();
        using var transient = context.Share();
        using var units = AssignedUnits(transient);
        if (units.IsNull()) throw new GeometryInspectionException("Exact STEP units have no assigned representation context.");
        using var array = units.Units();
        if (array.IsNull() || units.NbUnits() == 0)
            throw new GeometryInspectionException("Exact STEP units have an empty assigned representation context.");
        using var decoded = new STEPConstruct_UnitContext();
        for (int index = 1; index <= units.NbUnits(); index++)
        {
            using var unit = units.UnitsValue(index);
            using var item = new STEPConstruct_UnitContext();
            if (item.ComputeFactors(unit, local) != 0 ||
                item.LengthDone() && decoded.LengthDone() ||
                item.PlaneAngleDone() && decoded.PlaneAngleDone() ||
                item.SolidAngleDone() && decoded.SolidAngleDone() ||
                decoded.ComputeFactors(unit, local) != 0)
                throw new GeometryInspectionException("Exact STEP units contain an invalid or repeated unit assignment.");
        }
        if (decoded.PlaneAngleDone() && !SameUnit(decoded.PlaneAngleFactor(), decoded.PlaneAngleFactor()) ||
            decoded.SolidAngleDone() && !SameUnit(decoded.SolidAngleFactor(), decoded.SolidAngleFactor()))
            throw new GeometryInspectionException("Exact STEP units produced an invalid angle factor.");
        if (!decoded.LengthDone()) throw new GeometryInspectionException("Exact STEP units lack a proved length assignment.");
        var result = new StepData_Factors();
        try
        {
            result.InitializeFactors(decoded.LengthFactor(), decoded.PlaneAngleFactor(), decoded.SolidAngleFactor());
            if (!SameUnit(result.LengthFactor(), result.LengthFactor()))
                throw new GeometryInspectionException("Exact STEP units produced an invalid length factor.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static StepRepr_GlobalUnitAssignedContext AssignedUnits(Standard_Transient context)
    {
        var three = OcctHandles.DownCast<StepGeom_GeomRepContextAndGlobUnitAssCtxAndGlobUncertaintyAssCtx>(context);
        if (!three.IsNull()) return three.GlobalUnitAssignedContext();
        var two = OcctHandles.DownCast<StepGeom_GeometricRepresentationContextAndGlobalUnitAssignedContext>(context);
        return two.IsNull() ? OcctHandles.DownCast<StepRepr_GlobalUnitAssignedContext>(context) : two.GlobalUnitAssignedContext();
    }

    internal static IReadOnlyList<RepresentationContext> RepresentationContexts(Interface_Graph graph,
        Standard_Transient entity, double cascadeUnit)
    {
        var result = new List<RepresentationContext>();
        // SWIG exposes get_type_descriptor() only on Standard_Transient (it would return the
        // Standard_Transient type and match every sharing); take the exact type from an instance.
        using var probe = new StepRepr_Representation();
        using var type = probe.DynamicType();
        using var representations = graph.TypedSharings(entity, type);
        try
        {
            while (representations.More())
            {
                using var value = representations.Value();
                var representation = OcctHandles.DownCast<StepRepr_Representation>(value);
                StepData_Factors? factors = null;
                try
                {
                    factors = ContextFactors(representation, cascadeUnit);
                    result.Add(new(representation, factors));
                }
                catch { representation?.Dispose(); factors?.Dispose(); throw; }
                representations.Next();
            }
            return result;
        }
        catch
        {
            foreach (var context in result) context.Dispose();
            throw;
        }
    }

    internal static StepData_Factors RepresentationFactors(Interface_Graph graph,
        Standard_Transient entity, double cascadeUnit)
    {
        var contexts = RepresentationContexts(graph, entity, cascadeUnit);
        try
        {
            if (contexts.Count == 0)
                throw new GeometryInspectionException("Exact STEP units have no reachable geometry representation.");
            foreach (var context in contexts)
                if (!SameFactors(contexts[0].Factors, context.Factors))
                    throw new GeometryInspectionException("Exact STEP units are ambiguous across shared representation contexts.");
            var copy = new StepData_Factors();
            var first = contexts[0].Factors;
            copy.InitializeFactors(first.LengthFactor(), first.PlaneAngleFactor(), first.SolidAngleFactor());
            return copy;
        }
        finally { foreach (var context in contexts) context.Dispose(); }
    }

    internal static StepData_Factors WriterFactors(Interface_Graph graph,
        Standard_Transient entity, StepData_StepModel model)
    {
        var factors = RepresentationFactors(graph, entity, model.LocalLengthUnit());
        try
        {
            if (!SameUnit(factors.LengthFactor(), model.WriteLengthUnit() / model.LocalLengthUnit()))
                throw new GeometryInspectionException("Exact STEP units disagree with the completed writer transfer.");
            return factors;
        }
        catch { factors?.Dispose(); throw; }
    }
}
