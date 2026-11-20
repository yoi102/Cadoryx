using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.NativeOcct.Features;

public static class GuidedLoft
{
    public static AuthoringResult Build(IEnumerable<TopoDS_Shape> sections, GuidedLoftOptions? options = null)
    {
        var source = ScalarLawDefinition.Copy(sections, 128);
        options ??= new();
        if (source.Length < 2 || options.MaximumDegree is < 2 or > 25 ||
            !Enum.IsDefined(options.Continuity) || !Enum.IsDefined(options.Parameterization))
            throw new ArgumentOutOfRangeException(nameof(sections));
        SketchModeling.ValidateTolerance(options.Tolerance, nameof(options.Tolerance));
        SketchModeling.ValidateTolerance(options.LengthWeight, nameof(options.LengthWeight));
        SketchModeling.ValidateTolerance(options.CurvatureWeight, nameof(options.CurvatureWeight));
        SketchModeling.ValidateTolerance(options.TorsionWeight, nameof(options.TorsionWeight));
        using var graph = AuthoringInputCopy.Create(source);
        using var result = new NativeAuthoringResultBuilder(graph);
        try
        {
            using var builder = new BRepOffsetAPI_ThruSections(options.Solid, options.Ruled, options.Tolerance);
            builder.SetMutableInput(true);
            builder.CheckCompatibility(false);
            builder.SetSmoothing(options.Smoothing);
            builder.SetMaxDegree(options.MaximumDegree);
            builder.SetContinuity(options.Continuity switch
            {
                AuthoringContinuity.C0 => GeomAbs_Shape.GeomAbs_C0,
                AuthoringContinuity.C1 => GeomAbs_Shape.GeomAbs_C1,
                _ => GeomAbs_Shape.GeomAbs_C2
            });
            builder.SetParType((Approx_ParametrizationType)options.Parameterization);
            builder.SetCriteriumWeight(options.LengthWeight, options.CurvatureWeight, options.TorsionWeight);
            using var supplied = WorkingSections(graph);
            using var compatibility = new BRepFill_CompatibleWires(supplied);
            if (options.CorrectCompatibility)
            {
                compatibility.Perform();
                Require(compatibility.IsDone(), "OCCT section compatibility failed.");
            }
            using var working = options.CorrectCompatibility ? compatibility.Shape() : new NCollection_Sequence_TopoDS_Shape(supplied);
            for (int index = 1; index <= working.Length(); ++index)
            {
                using var section = working.Value(index);
                using var wire = TopoDSFunctions.Wire(section);
                builder.AddWire(wire);
            }
            result.Ready = true;
            builder.Build();
            result.Done = builder.IsDone();
            result.AlgorithmStatus = (int)builder.GetStatus();
            if (result.Done)
            {
                using var built = builder.Shape();
                result.SetShape(built);
                using var first = builder.FirstShape();
                using var last = builder.LastShape();
                using var workingFirst = working.Value(1);
                using var workingLast = working.Value(working.Length());
                result.Add(!first.IsNull() ? first : graph.Inputs[0].ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX
                    ? graph.Inputs[0] : workingFirst, AuthoringHistoryKind.FirstSection);
                result.Add(!last.IsNull() ? last : graph.Inputs[^1].ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX
                    ? graph.Inputs[^1] : workingLast, AuthoringHistoryKind.LastSection);
                using var corrected = compatibility.Generated();
                CaptureHistory(builder, corrected, options.CorrectCompatibility, working, graph, result);
                result.Message = "Explicit compatible working sections and composed exact edge history are copied; original inputs are unchanged.";
            }
            else result.Message = "OCCT loft did not complete.";
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
        {
            result.Done = false;
            result.Message = error.Message;
        }
        return result.Publish(Guid.NewGuid());
    }

    private static NCollection_Sequence_TopoDS_Shape WorkingSections(AuthoringInputCopy graph)
    {
        var working = new NCollection_Sequence_TopoDS_Shape();
        try
        {
            using var builder = new BRep_Builder();
            for (int index = 0; index < graph.Inputs.Count; ++index)
            {
                var section = graph.Inputs[index];
                if (section.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE)
                {
                    working.Append(section);
                    continue;
                }
                Require((index == 0 || index == graph.Inputs.Count - 1) && section.ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX,
                    "Only loft endpoints can be vertices.");
                using var edge = new TopoDS_Edge();
                using var wire = new TopoDS_Wire();
                builder.MakeEdge(edge);
                using var forward = section.Oriented(TopAbs_Orientation.TopAbs_FORWARD);
                using var reverse = section.Oriented(TopAbs_Orientation.TopAbs_REVERSED);
                builder.Add(edge, forward);
                builder.Add(edge, reverse);
                builder.Degenerated(edge, true);
                builder.MakeWire(wire);
                builder.Add(wire, edge);
                wire.Closed(true);
                working.Append(wire);
            }
            return working;
        }
        catch { working?.Dispose(); throw; }
    }

    private static void CaptureHistory(BRepOffsetAPI_ThruSections builder,
        NCollection_DataMap_TopoDS_Shape_NCollection_List_TopoDS_Shape_TopTools_ShapeMapHasher corrected,
        bool useCompatibility, NCollection_Sequence_TopoDS_Shape working,
        AuthoringInputCopy graph, NativeAuthoringResultBuilder result)
    {
        for (int argument = 0; argument < graph.Inputs.Count; ++argument)
        {
            var topology = result.Domains[argument];
            for (int index = 1; index <= topology.Extent(); ++index)
            {
                using var original = topology.FindKey(index);
                using var candidates = useCompatibility && corrected.IsBound(original)
                    ? corrected.Find(original) : new NCollection_List_TopoDS_Shape();
                if (!useCompatibility || !corrected.IsBound(original))
                {
                    using var appended = candidates.Append(original);
                }
                bool mapped = false;
                for (int item = 1; item <= candidates.Size(); ++item)
                {
                    using var candidate = candidates.Value(item);
                    using var generated = builder.Generated(candidate);
                    using var modified = builder.Modified(candidate);
                    for (int relation = 1; relation <= generated.Size(); ++relation)
                    {
                        using var target = generated.Value(relation);
                        result.Add(target, AuthoringHistoryKind.Generated, argument, index - 1, original.ShapeType(), original);
                        mapped = true;
                    }
                    for (int relation = 1; relation <= modified.Size(); ++relation)
                    {
                        using var target = modified.Value(relation);
                        result.Add(target, AuthoringHistoryKind.Modified, argument, index - 1, original.ShapeType(), original);
                        mapped = true;
                    }
                }
                if (!mapped) result.Add(null, AuthoringHistoryKind.Unmapped, argument, index - 1, original.ShapeType(), original);
            }
            using var section = working.Value(argument + 1);
            var input = graph.Inputs[argument];
            result.Add(section, AuthoringHistoryKind.CompatibleSection, argument, 0, input.ShapeType(), input);
        }
    }
}
