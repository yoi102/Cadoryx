using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public static class DefeatureHistoryModeling
{
    public static LocalFeatureResult Build(TopologySnapshot source, IReadOnlyList<TopologySelection> faces, bool unifyResult = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count is < 1 or > 256) throw new ArgumentException("Expected one to 256 exact source faces.", nameof(faces));
        int[] indices = new int[faces.Count];
        for (int index = 0; index < indices.Length; ++index)
        {
            NativeFeatureHistory.Select(source, faces[index], TopAbs_ShapeEnum.TopAbs_FACE);
            indices[index] = faces[index].Index;
        }
        if (indices.Distinct().Count() != indices.Length) throw new ArgumentException("Duplicate face selection.", nameof(faces));
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var algorithm = new BRepAlgoAPI_Defeaturing();
        algorithm.SetShape(graph.At(0));
        algorithm.SetRunParallel(false);
        algorithm.SetToFillHistory(true);
        foreach (int index in indices)
        {
            using var face = graph.Subshape(0, index, TopAbs_ShapeEnum.TopAbs_FACE);
            algorithm.AddFaceToRemove(face);
        }
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Defeature) { Ready = true };
        algorithm.Build();
        if (!algorithm.IsDone() || algorithm.HasErrors()) result.Fail("OCCT defeaturing did not complete.");
        else
        {
            bool allDeleted = true;
            foreach (int index in indices.Order())
            {
                using var face = graph.Subshape(0, index, TopAbs_ShapeEnum.TopAbs_FACE);
                allDeleted = allDeleted && algorithm.IsDeleted(face);
            }
            if (!allDeleted) result.Fail("Native history did not confirm removal of every selected source face.");
            else
            {
                using var shape = algorithm.Shape();
                result.SetShape(shape);
                result.Done = true;
                using var history = algorithm.History();
                Require(!history.IsNull(), "Defeaturing did not retain its requested native history.");
                if (unifyResult)
                {
                    using var unify = Handle_ShapeUpgrade_UnifySameDomain.Create(result.Shape, true, true, true);
                    unify.SetSafeInputMode(true);
                    unify.Build();
                    using var unified = unify.Shape();
                    using var unificationHistory = unify.History();
                    Require(!unified.IsNull() && !unificationHistory.IsNull(), "Same-domain unification lacks a complete native history.");
                    history.Merge(unificationHistory);
                    result.SetShape(unified);
                    result.Composed = true;
                }
                using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                TopExp.MapShapes(result.Shape, final);
                Require(final.Extent() <= 100000, "Defeature result topology exceeds the history limit.");
                if (NativeFeatureHistory.HasStableDiagnosticMap(final, result.Shape))
                {
                    NativeFeatureHistory.Capture(history, graph, result);
                    result.NormalizeFinalHistory();
                    result.Message = "Exact defeature source-subshape history captured from final output; selected deletions and optional unification composed.";
                }
                else result.Message = "Valid defeature geometry; diagnostic copy order unproven, topology history unavailable.";
            }
        }
        return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
    }
}
