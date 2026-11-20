using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum TopologyBooleanOperation { Fuse, Cut, Common }

public static class BooleanHistoryModeling
{
    public static LocalFeatureResult Build(TopologyBooleanOperation operation,
        IReadOnlyList<TopologySnapshot> inputs, int argumentCount = 1)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (!Enum.IsDefined(operation)) throw new ArgumentOutOfRangeException(nameof(operation));
        if (inputs.Count is < 2 or > 256) throw new ArgumentException("Expected two to 256 snapshots.", nameof(inputs));
        if (argumentCount < 1 || argumentCount >= inputs.Count) throw new ArgumentOutOfRangeException(nameof(argumentCount));
        using var graph = new NativeFeatureInputGraph(NativeFeatureHistory.InputShapes(inputs));
        using var arguments = new NCollection_List_TopoDS_Shape();
        using var tools = new NCollection_List_TopoDS_Shape();
        for (int index = 0; index < graph.Count; ++index)
        {
            var group = index < argumentCount ? arguments : tools;
            using var appended = group.Append(graph.At(index));
        }
        using BRepAlgoAPI_BooleanOperation algorithm = operation switch
        {
            TopologyBooleanOperation.Fuse => new BRepAlgoAPI_Fuse(),
            TopologyBooleanOperation.Cut => new BRepAlgoAPI_Cut(),
            TopologyBooleanOperation.Common => new BRepAlgoAPI_Common(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        algorithm.SetArguments(arguments);
        algorithm.SetTools(tools);
        algorithm.SetNonDestructive(true);
        algorithm.SetRunParallel(false);
        algorithm.SetToFillHistory(true);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Boolean) { Ready = true };
        algorithm.Build();
        bool hasErrors = algorithm.HasErrors(), hasWarnings = algorithm.HasWarnings();
        string errors = algorithm.DumpErrorsBounded(65536UL);
        string warnings = algorithm.DumpWarningsBounded(65536UL);
        string diagnosticText = "";
        if (hasErrors) diagnosticText += "\nErrors:\n" + errors;
        if (hasWarnings) diagnosticText += "\nWarnings:\n" + warnings;
        if (!algorithm.IsDone() || hasErrors)
        {
            result.Fail("OCCT Boolean history operation did not complete." + diagnosticText);
        }
        else
        {
            using var shape = algorithm.Shape();
            result.SetShape(shape);
            result.Done = true;
            using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            TopExp.MapShapes(shape, final);
            bool stable = NativeFeatureHistory.HasStableDiagnosticMap(final, shape);
            if (stable) NativeFeatureHistory.Capture(algorithm, graph, result);
            result.NormalizeFinalHistory();
            result.Message = stable ? "Boolean topology history captured from the final output."
                : "Valid Boolean geometry; diagnostic copy order could not be verified, history unavailable.";
            result.Message += diagnosticText;
        }
        return result.Publish(Guid.NewGuid());
    }

}
