using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

/// <summary>
/// The OCCT operations the surface edits are made of, run with the same settings as their plain forms, each returning its native record
/// as a <see cref="HistoryStep"/> that owns the algorithm.
/// </summary>
public static class NativeHistoryOperations
{
    /// <summary>A Boolean of two shapes, as <see cref="NativeBrep"/> runs it (non-destructive, sequential).</summary>
    public static TopoDS_Shape Boolean(TopologyBooleanOperation operation, TopoDS_Shape source, TopoDS_Shape tool, out HistoryStep step)
    {
        NativeBrep.RequireExactFaces(source);
        NativeBrep.RequireExactFaces(tool);
        BRepAlgoAPI_BooleanOperation algorithm = operation switch
        {
            TopologyBooleanOperation.Fuse => new BRepAlgoAPI_Fuse(),
            TopologyBooleanOperation.Cut => new BRepAlgoAPI_Cut(),
            TopologyBooleanOperation.Common => new BRepAlgoAPI_Common(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        try
        {
            using var arguments = new NCollection_List_TopoDS_Shape();
            using var tools = new NCollection_List_TopoDS_Shape();
            using (arguments.Append(source)) { }
            using (tools.Append(tool)) { }
            algorithm.SetArguments(arguments);
            algorithm.SetTools(tools);
            algorithm.SetNonDestructive(true);
            algorithm.SetRunParallel(false);
            algorithm.SetToFillHistory(true);
            using (var progress = new Message_ProgressRange()) algorithm.Build(progress);
            if (!algorithm.IsDone() || algorithm.HasErrors()) throw new InvalidOperationException("OCCT Boolean operation did not complete.");
            var result = algorithm.Shape();
            if (result.IsNull())
            {
                result.Dispose();
                throw new InvalidOperationException("OCCT Boolean operation returned a null shape.");
            }
            step = HistoryStep.Of(algorithm, source, tool).Owns(algorithm);
            return result;
        }
        catch { algorithm.Dispose(); throw; }
    }

    /// <summary>The objects split by the tools, as <c>FreeformAuthoring.SplitTopology</c> splits them.</summary>
    public static TopoDS_Shape Split(IReadOnlyList<TopoDS_Shape> objects, IReadOnlyList<TopoDS_Shape> tools, out HistoryStep step)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(tools);
        if (objects.Count == 0 || tools.Count == 0) throw new ArgumentException("Topology splitting requires object and tool shapes.");
        var splitter = new BRepAlgoAPI_Splitter();
        try
        {
            using var arguments = new NCollection_List_TopoDS_Shape();
            using var toolShapes = new NCollection_List_TopoDS_Shape();
            foreach (var shape in objects)
            {
                NativeTopology.RequireShape(shape);
                using (arguments.Append(shape)) { }
            }
            foreach (var shape in tools)
            {
                NativeTopology.RequireShape(shape);
                using (toolShapes.Append(shape)) { }
            }
            splitter.SetArguments(arguments);
            splitter.SetTools(toolShapes);
            splitter.SetNonDestructive(true);
            splitter.Build();
            if (!splitter.IsDone()) throw new InvalidOperationException("OCCT topology splitting did not complete.");
            var result = splitter.Shape();
            if (result.IsNull())
            {
                result.Dispose();
                throw new InvalidOperationException("OCCT topology splitting did not complete.");
            }
            step = HistoryStep.Of(splitter, [.. objects, .. tools]).Owns(splitter);
            return result;
        }
        catch { splitter.Dispose(); throw; }
    }

    /// <summary>Same-domain faces (and edges) merged, as the edits that call it merge them; the shape itself when unification gives nothing.</summary>
    public static TopoDS_Shape Unify(TopoDS_Shape shape, bool faces, bool edges, out HistoryStep step)
    {
        var unify = Handle_ShapeUpgrade_UnifySameDomain.Create(shape, edges, faces);
        try
        {
            unify.Build();
            var unified = unify.Shape();
            if (unified.IsNull())
            {
                unified.Dispose();
                unify.Dispose();
                step = HistoryStep.Identity();
                return new TopoDS_Shape(shape);
            }
            var history = unify.History();
            if (history.IsNull())
            {
                history.Dispose();
                unified.Dispose();
                throw new InvalidOperationException("Same-domain unification kept no native history.");
            }
            step = HistoryStep.Of(history, shape).Owns(history, unify);
            return unified;
        }
        catch { unify.Dispose(); throw; }
    }

    /// <summary>A shape moved without copying its geometry, as <see cref="NativeBrep.Transformed(TopoDS_Shape, gp_Trsf)"/> moves it.</summary>
    public static TopoDS_Shape Transform(TopoDS_Shape shape, gp_Trsf transform, out HistoryStep step)
    {
        var maker = new BRepBuilderAPI_Transform(shape, transform, false, false);
        try
        {
            if (!maker.IsDone()) throw new InvalidOperationException("OCCT transform did not complete.");
            var result = maker.Shape();
            step = HistoryStep.Of(maker, shape).Owns(maker);
            return result;
        }
        catch { maker.Dispose(); throw; }
    }
}
