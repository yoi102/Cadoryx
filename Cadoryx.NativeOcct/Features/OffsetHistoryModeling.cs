using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

/// <summary>
/// Offset of a solid (optionally with some faces moved by their own distance), or the wall between it and its offset with some faces open,
/// with the native face, edge and vertex history of the offset algorithm.
/// </summary>
public static class OffsetHistoryModeling
{
    public static LocalFeatureResult Build(TopologySnapshot source, double distance, bool sharpCorners,
        IReadOnlyList<TopologySelection> open, IReadOnlyList<(TopologySelection Face, double Distance)> own, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(distance) || own.Any(o => !double.IsFinite(o.Distance))) throw new ArgumentOutOfRangeException(nameof(distance));
        foreach (var face in open.Concat(own.Select(o => o.Face))) NativeFeatureHistory.Select(source, face, TopAbs_ShapeEnum.TopAbs_FACE);
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var algorithm = new BRepOffset_MakeOffset();
        // A boolean leaves its one solid in a compound; the offset needs the solid itself, whose members stay those of the source.
        using var wrapped = new TopExp_Explorer(graph.At(0), TopAbs_ShapeEnum.TopAbs_SOLID, TopAbs_ShapeEnum.TopAbs_SHAPE);
        Require(wrapped.More(), "An offset needs a solid.");
        using var solid = wrapped.Current();
        wrapped.Next();
        Require(!wrapped.More(), "An offset needs exactly one solid.");
        algorithm.Initialize(solid, distance, tolerance, BRepOffset_Mode.BRepOffset_Skin, false, false,
            sharpCorners ? GeomAbs_JoinType.GeomAbs_Intersection : GeomAbs_JoinType.GeomAbs_Arc, open.Count > 0, false);
        foreach (var selection in open)
        {
            using var member = graph.Subshape(0, selection.Index, TopAbs_ShapeEnum.TopAbs_FACE);
            using var face = TopoDSFunctions.Face(member);
            algorithm.AddFace(face);
        }
        foreach (var (selection, value) in own)
        {
            using var member = graph.Subshape(0, selection.Index, TopAbs_ShapeEnum.TopAbs_FACE);
            using var face = TopoDSFunctions.Face(member);
            algorithm.SetOffsetOnFace(face, value);
        }
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Offset) { Ready = true };
        using (var progress = new Message_ProgressRange())
        {
            if (open.Count > 0) algorithm.MakeThickSolid(progress);
            else algorithm.MakeOffsetShape(progress);
        }
        if (!algorithm.IsDone())
        {
            result.Fail($"OCCT offset error {algorithm.Error()}.");
            return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
        }
        using var shape = algorithm.Shape();
        if (shape.IsNull())
        {
            result.Fail("The OCCT offset left nothing.");
            return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
        }
        result.SetShape(shape);
        result.Done = true;
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, final);
        Require(final.Extent() <= 100000, "Result topology exceeds the history limit.");
        if (NativeFeatureHistory.HasStableDiagnosticMap(final, shape))
        {
            NativeFeatureHistory.Capture(graph, result, algorithm.Generated, algorithm.Modified, algorithm.IsDeleted);
            result.NormalizeFinalHistory();
            if (open.Count == 0) result.PromoteOffsetImages();
            result.Message = "Native offset history captured from the final output.";
        }
        else result.Message = "Valid offset geometry; diagnostic copy order unproven, history unavailable.";
        return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
    }
}
