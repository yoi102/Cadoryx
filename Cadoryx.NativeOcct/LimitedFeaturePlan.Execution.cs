using OCCT;
using static Cadoryx.NativeOcct.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct;

public sealed partial class LimitedFeaturePlan
{
    public LocalFeatureResult Build()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var graph = new NativeFeatureInputGraph(inputs.Inputs);
        ValidateInputs(graph);
        var operation = Options.Kind switch
        {
            LimitedFeatureKind.Prism => LocalFeatureOperation.Prism,
            LimitedFeatureKind.DraftedPrism => LocalFeatureOperation.DraftedPrism,
            LimitedFeatureKind.Revolved => LocalFeatureOperation.Revolved,
            LimitedFeatureKind.Pipe => LocalFeatureOperation.Pipe,
            _ => throw new ArgumentOutOfRangeException(nameof(Options))
        };
        using var result = new NativeFeatureResultBuilder(operation);
        try
        {
            using var support = TopoDSFunctions.Face(graph.At(2));
            int fuse = Options.AddMaterial ? 1 : 0;
            switch (Options.Kind)
            {
                case LimitedFeatureKind.Prism:
                {
                    using var direction = NativeFeatureGeometry.Direction(Options.Direction);
                    using var algorithm = new BRepFeat_MakePrism(graph.At(0), graph.At(1), support, direction, fuse, Options.Modify);
                    AddSliding(graph, algorithm.Add);
                    result.Ready = true;
                    Perform(algorithm, graph);
                    Finish(algorithm, graph, result);
                    break;
                }
                case LimitedFeatureKind.DraftedPrism:
                {
                    using var profile = TopoDSFunctions.Face(graph.At(1));
                    using var algorithm = new BRepFeat_MakeDPrism(graph.At(0), profile, support, Options.DraftAngle, fuse, Options.Modify);
                    AddSliding(graph, algorithm.Add);
                    result.Ready = true;
                    Perform(algorithm, graph);
                    Finish(algorithm, graph, result);
                    break;
                }
                case LimitedFeatureKind.Revolved:
                {
                    using var origin = NativeFeatureGeometry.Point(Options.AxisOrigin);
                    using var direction = NativeFeatureGeometry.Direction(Options.Direction);
                    using var axis = new gp_Ax1(origin, direction);
                    using var algorithm = new BRepFeat_MakeRevol(graph.At(0), graph.At(1), support, axis, fuse, Options.Modify);
                    AddSliding(graph, algorithm.Add);
                    result.Ready = true;
                    Perform(algorithm, graph);
                    Finish(algorithm, graph, result);
                    break;
                }
                case LimitedFeatureKind.Pipe:
                {
                    using var spine = TopoDSFunctions.Wire(graph.At(pathInput));
                    using var algorithm = new BRepFeat_MakePipe(graph.At(0), graph.At(1), support, spine, fuse, Options.Modify);
                    AddSliding(graph, algorithm.Add);
                    result.Ready = true;
                    switch (Options.Limit)
                    {
                        case LocalFeatureLimit.Extent: algorithm.Perform(); break;
                        case LocalFeatureLimit.Until: algorithm.Perform(graph.At(untilInput)); break;
                        case LocalFeatureLimit.FromUntil: algorithm.Perform(graph.At(fromInput), graph.At(untilInput)); break;
                        default: throw new ArgumentOutOfRangeException(nameof(Options));
                    }
                    Finish(algorithm, graph, result);
                    break;
                }
            }
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
        {
            bool prism = Options.Kind is LimitedFeatureKind.Prism or LimitedFeatureKind.DraftedPrism;
            string category = prism ? "Prism" : "Local sweep";
            string phase = result.Done ? "history" : "construction";
            result.Fail($"{category} {phase}: {error.Message}");
        }
        return result.Publish(Id);
    }

    private void AddSliding(NativeFeatureInputGraph graph, Action<TopoDS_Edge, TopoDS_Face> add)
    {
        foreach (var pair in sliding)
        {
            using var edge = TopoDSFunctions.Edge(graph.At(pair.EdgeInput));
            using var face = TopoDSFunctions.Face(graph.At(pair.FaceInput));
            add(edge, face);
        }
    }

    private void Perform(BRepFeat_MakePrism algorithm, NativeFeatureInputGraph graph)
    {
        switch (Options.Limit)
        {
            case LocalFeatureLimit.Extent: algorithm.Perform(Options.Extent); break;
            case LocalFeatureLimit.Until: algorithm.Perform(graph.At(untilInput)); break;
            case LocalFeatureLimit.FromUntil: algorithm.Perform(graph.At(fromInput), graph.At(untilInput)); break;
            case LocalFeatureLimit.UntilEnd: algorithm.PerformUntilEnd(); break;
            case LocalFeatureLimit.FromEnd: algorithm.PerformFromEnd(graph.At(untilInput)); break;
            case LocalFeatureLimit.ThroughAll: algorithm.PerformThruAll(); break;
            case LocalFeatureLimit.UntilAndExtent: algorithm.PerformUntilHeight(graph.At(untilInput), Options.Extent); break;
            default: throw new ArgumentOutOfRangeException(nameof(Options));
        }
    }

    private void Perform(BRepFeat_MakeDPrism algorithm, NativeFeatureInputGraph graph)
    {
        switch (Options.Limit)
        {
            case LocalFeatureLimit.Extent: algorithm.Perform(Options.Extent); break;
            case LocalFeatureLimit.Until: algorithm.Perform(graph.At(untilInput)); break;
            case LocalFeatureLimit.FromUntil: algorithm.Perform(graph.At(fromInput), graph.At(untilInput)); break;
            case LocalFeatureLimit.UntilEnd: algorithm.PerformUntilEnd(); break;
            case LocalFeatureLimit.FromEnd: algorithm.PerformFromEnd(graph.At(untilInput)); break;
            case LocalFeatureLimit.ThroughAll: algorithm.PerformThruAll(); break;
            case LocalFeatureLimit.UntilAndExtent: algorithm.PerformUntilHeight(graph.At(untilInput), Options.Extent); break;
            default: throw new ArgumentOutOfRangeException(nameof(Options));
        }
    }

    private void Perform(BRepFeat_MakeRevol algorithm, NativeFeatureInputGraph graph)
    {
        switch (Options.Limit)
        {
            case LocalFeatureLimit.Extent: algorithm.Perform(Options.Extent); break;
            case LocalFeatureLimit.Until: algorithm.Perform(graph.At(untilInput)); break;
            case LocalFeatureLimit.FromUntil: algorithm.Perform(graph.At(fromInput), graph.At(untilInput)); break;
            case LocalFeatureLimit.ThroughAll: algorithm.PerformThruAll(); break;
            case LocalFeatureLimit.UntilAndExtent: algorithm.PerformUntilAngle(graph.At(untilInput), Options.Extent); break;
            default: throw new ArgumentOutOfRangeException(nameof(Options));
        }
    }

    private void Finish(BRepFeat_Form algorithm, NativeFeatureInputGraph graph, NativeFeatureResultBuilder result)
    {
        result.Done = algorithm.IsDone();
        result.AlgorithmStatus = (int)algorithm.CurrentStatusError();
        bool prism = Options.Kind is LimitedFeatureKind.Prism or LimitedFeatureKind.DraftedPrism;
        if (!result.Done)
        {
            result.Fail(prism ? "The BRepFeat prism limiter construction failed."
                : "Local BRepFeat sweep could not satisfy its limiter.", result.AlgorithmStatus);
            return;
        }
        using var shape = algorithm.Shape();
        result.SetShape(shape);
        NativeFeatureHistory.Capture(algorithm, graph, result);
        CopyGroups(algorithm, result);
        // Preserve the original limiter reference's unspecified native kind (-1).
        if (fromInput >= 0)
            result.Add(graph.At(fromInput), LocalFeatureHistoryKind.Limit, fromInput, 0, 0, (TopAbs_ShapeEnum)(-1));
        if (untilInput >= 0)
            result.Add(graph.At(untilInput), LocalFeatureHistoryKind.Limit, untilInput, 0, 1, (TopAbs_ShapeEnum)(-1));
        result.Message = prism ? "BRepFeat prism uses explicit support/sliding/limiter semantics; no Boolean fallback."
            : "Local BRepFeat sweep built with explicit support and shape limits.";
    }

    private static void CopyGroups(BRepFeat_Form algorithm, NativeFeatureResultBuilder result)
    {
        result.GroupSupport |= LocalFeatureGroupSupport.Caps | LocalFeatureGroupSupport.Contacts | LocalFeatureGroupSupport.Laterals;
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        if (!result.Shape.IsNull()) TopExp.MapShapes(result.Shape, final);
        using var first = BRepFeatFormState.FirstSourceShape(algorithm);
        using var last = BRepFeatFormState.LastSourceShape(algorithm);
        CopyCap(first, LocalFeatureHistoryKind.FirstCap);
        CopyCap(last, LocalFeatureHistoryKind.LastCap);
        using var contacts = BRepFeatFormState.NewEdges(algorithm);
        using var tangent = BRepFeatFormState.TangentEdges(algorithm);
        CopyFinalGroup(contacts, LocalFeatureHistoryKind.Contact);
        CopyFinalGroup(tangent, LocalFeatureHistoryKind.TangentContact);
        result.AddProfileLaterals(final);

        void CopyCap(TopoDS_Shape source, LocalFeatureHistoryKind kind)
        {
            if (source.IsNull()) return;
            using var mapped = BRepFeatFormState.MappedShapes(algorithm, source);
            CopyFinalGroup(mapped, kind);
        }

        void CopyFinalGroup(NCollection_List_TopoDS_Shape members, LocalFeatureHistoryKind kind)
        {
            Require(members.Size() <= 1000000, "Feature-form group exceeds the bounded history limit.");
            for (int index = 1; index <= members.Size(); ++index)
            {
                using var member = members.Value(index);
                int target = final.FindIndex(member);
                if (target == 0) continue;
                using var canonical = final.FindKey(target);
                result.Add(canonical, kind);
            }
        }
    }
}
