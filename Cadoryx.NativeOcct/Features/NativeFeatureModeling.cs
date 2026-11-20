using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

/// <summary>Batch and local feature workflows with operand-group history.</summary>
public static class NativeFeatureModeling
{
    private sealed class InputSet : IDisposable
    {
        internal TopoDS_Shape[] Shapes { get; }
        internal bool Recovered { get; }

        internal InputSet(IEnumerable<TopoDS_Shape> source, FeatureModelingOptions options)
        {
            if (!double.IsFinite(options.FuzzyTolerance) || options.FuzzyTolerance < 0 || !Enum.IsDefined(options.Glue))
                throw new ArgumentOutOfRangeException(nameof(options));
            var values = source.ToArray();
            Shapes = new TopoDS_Shape[values.Length];
            try
            {
                for (int index = 0; index < values.Length; ++index)
                {
                    NativeTopology.RequireShape(values[index]);
                    var shape = new TopoDS_Shape(values[index]);
                    Shapes[index] = shape;
                    if (!options.RepairInputs || NativeBrep.IsValid(shape)) continue;
                    using var fixer = Handle_ShapeFix_Shape.Create(shape);
                    fixer.Perform();
                    using var fixedShape = fixer.Shape();
                    if (!fixedShape.IsNull())
                    {
                        var repaired = new TopoDS_Shape(fixedShape);
                        shape?.Dispose();
                        Shapes[index] = repaired;
                    }
                    Recovered = true;
                }
            }
            catch { Dispose(); throw; }
        }

        public void Dispose() { foreach (var shape in Shapes) shape?.Dispose(); }
    }

    public static FeatureOperationResult Boolean(FeatureBooleanOperation operation,
        IReadOnlyList<TopoDS_Shape> arguments, IReadOnlyList<TopoDS_Shape> tools, FeatureModelingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(tools);
        if (arguments.Count == 0) throw new ArgumentException("At least one Boolean argument is required.", nameof(arguments));
        if (operation != FeatureBooleanOperation.Fuse && tools.Count == 0)
            throw new ArgumentException("Cut, common, and section require at least one tool.", nameof(tools));
        options ??= new();
        using var inputs = new InputSet(arguments.Concat(tools), options);
        using BRepAlgoAPI_BooleanOperation builder = operation switch
        {
            FeatureBooleanOperation.Fuse => new BRepAlgoAPI_Fuse(),
            FeatureBooleanOperation.Cut => new BRepAlgoAPI_Cut(),
            FeatureBooleanOperation.Common => new BRepAlgoAPI_Common(),
            FeatureBooleanOperation.Section => new BRepAlgoAPI_Section(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        using var argumentList = new NCollection_List_TopoDS_Shape();
        using var toolList = new NCollection_List_TopoDS_Shape();
        for (int index = 0; index < inputs.Shapes.Length; ++index)
        {
            var group = index < arguments.Count ? argumentList : toolList;
            using var appended = group.Append(inputs.Shapes[index]);
        }
        builder.SetArguments(argumentList);
        builder.SetTools(toolList);
        ApplyOptions(builder, options);
        builder.Build();
        return Complete(builder, inputs, Enumerable.Range(0, inputs.Shapes.Length).ToArray(), options,
            "batch Boolean", "OCCT batch Boolean operation did not complete.");
    }

    public static FeatureOperationResult AddBoss(TopoDS_Shape source, TopoDS_Shape profile,
        ModelPoint direction, FeatureModelingOptions? options = null) => LinearFeature(source, profile, direction, true, options);

    public static FeatureOperationResult CutPocket(TopoDS_Shape source, TopoDS_Shape profile,
        ModelPoint direction, FeatureModelingOptions? options = null) => LinearFeature(source, profile, direction, false, options);

    private static FeatureOperationResult LinearFeature(TopoDS_Shape source, TopoDS_Shape profile,
        ModelPoint direction, bool add, FeatureModelingOptions? options)
    {
        options ??= new();
        using var inputs = new InputSet([source, profile], options);
        if (!double.IsFinite(direction.X) || !double.IsFinite(direction.Y) || !double.IsFinite(direction.Z))
            throw new ArgumentOutOfRangeException(nameof(direction));
        using var vector = new gp_Vec(direction.X, direction.Y, direction.Z);
        if (vector.SquareMagnitude() <= 0) throw new ArgumentException("Linear feature direction must be non-zero.", nameof(direction));
        using var prism = new BRepPrimAPI_MakePrism(inputs.Shapes[1], vector, false, false);
        if (!prism.IsDone()) return Failed(inputs.Recovered, "OCCT could not construct the linear feature tool.");
        using var tool = prism.Shape();
        if (tool.IsNull()) return Failed(inputs.Recovered, "OCCT could not construct the linear feature tool.");
        using BRepAlgoAPI_BooleanOperation builder = add
            ? new BRepAlgoAPI_Fuse(inputs.Shapes[0], tool) : new BRepAlgoAPI_Cut(inputs.Shapes[0], tool);
        ApplyOptions(builder, options);
        builder.Build();
        return Complete(builder, inputs, [0], options, add ? "prismatic boss" : "prismatic pocket",
            add ? "OCCT boss construction did not complete." : "OCCT pocket construction did not complete.");
    }

    public static FeatureOperationResult Defeature(TopoDS_Shape source, IReadOnlyList<TopoDS_Shape> faces,
        FeatureModelingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count == 0) throw new ArgumentException("At least one selection is required.", nameof(faces));
        options ??= new();
        using var inputs = new InputSet(new[] { source }.Concat(faces), options);
        using var builder = new BRepAlgoAPI_Defeaturing();
        builder.SetShape(inputs.Shapes[0]);
        builder.SetRunParallel(options.RunParallel);
        builder.SetToFillHistory(true);
        for (int index = 1; index < inputs.Shapes.Length; ++index)
        {
            if (inputs.Shapes[index].ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE)
                throw new ArgumentException("Defeaturing selections must be faces.", nameof(faces));
            builder.AddFaceToRemove(inputs.Shapes[index]);
        }
        builder.Build();
        return Complete(builder, inputs, Enumerable.Range(0, inputs.Shapes.Length).ToArray(), options,
            "defeaturing", "OCCT defeaturing did not complete.", builder.HasErrors(), builder.HasWarnings() ? 1 : 0);
    }

    private static void ApplyOptions(BRepAlgoAPI_BooleanOperation builder, FeatureModelingOptions options)
    {
        builder.SetRunParallel(options.RunParallel);
        builder.SetFuzzyValue(options.FuzzyTolerance);
        builder.SetNonDestructive(options.NonDestructive);
        builder.SetGlue((BOPAlgo_GlueEnum)options.Glue);
    }

    private static FeatureOperationResult Failed(bool recovered, string message, int warningCount = 0)
        => new(null, new(false, recovered, 1, warningCount, 0, false, message), [], []);

    private static FeatureOperationResult Complete(BRepBuilderAPI_MakeShape builder, InputSet inputs,
        IReadOnlyList<int> sources, FeatureModelingOptions options, string stage, string failure,
        bool hasErrors = false, int warningCount = 0)
    {
        if (!builder.IsDone() || hasErrors) return Failed(inputs.Recovered, failure, warningCount);
        var history = new List<FeatureHistoryItem>();
        var deleted = new List<int>();
        TopoDS_Shape? shape = null;
        try
        {
            CaptureHistory(builder, inputs.Shapes, sources, history, deleted);
            shape = builder.Shape();
            if (shape.IsNull())
            {
                var failed = new FeatureOperationResult(null,
                    new(false, inputs.Recovered, 1, warningCount, 0, false, stage + " produced a null result."), history.ToArray(), deleted.ToArray());
                shape?.Dispose();
                return failed;
            }
            if (options.UnifyResult)
            {
                using var unify = Handle_ShapeUpgrade_UnifySameDomain.Create(shape, true, true, true);
                unify.Build();
                using var unified = unify.Shape();
                if (!unified.IsNull())
                {
                    var replacement = new TopoDS_Shape(unified);
                    shape?.Dispose();
                    shape = replacement;
                }
            }
            return new(shape, new(true, inputs.Recovered, 0, warningCount, 0, NativeBrep.IsValid(shape), stage),
                history.ToArray(), deleted.ToArray());
        }
        catch
        {
            shape?.Dispose();
            foreach (var item in history) item?.Dispose();
            throw;
        }
    }

    private static void CaptureHistory(BRepBuilderAPI_MakeShape builder, TopoDS_Shape[] inputs,
        IReadOnlyList<int> sources, List<FeatureHistoryItem> history, List<int> deleted)
    {
        foreach (int sourceIndex in sources)
        {
            var source = inputs[sourceIndex];
            using var candidates = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            candidates.Add(source);
            for (int kind = (int)TopAbs_ShapeEnum.TopAbs_COMPOUND; kind <= (int)TopAbs_ShapeEnum.TopAbs_VERTEX; ++kind)
            {
                using var explorer = new TopExp_Explorer(source, (TopAbs_ShapeEnum)kind);
                for (; explorer.More(); explorer.Next())
                {
                    using var candidate = explorer.Current();
                    candidates.Add(candidate);
                }
            }
            using var modifiedSeen = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            using var generatedSeen = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            for (int index = 1; index <= candidates.Extent(); ++index)
            {
                using var candidate = candidates.FindKey(index);
                if (!SupportsHistory(candidate)) continue;
                try
                {
                    using var modified = builder.Modified(candidate);
                    AppendHistory(modified, modifiedSeen, sourceIndex, FeatureHistoryKind.Modified, history);
                }
                catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { }
                try
                {
                    using var generated = builder.Generated(candidate);
                    AppendHistory(generated, generatedSeen, sourceIndex, FeatureHistoryKind.Generated, history);
                }
                catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { }
            }
            try { if (SupportsHistory(source) && builder.IsDeleted(source)) deleted.Add(sourceIndex); }
            catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { }
        }
    }

    private static void AppendHistory(NCollection_List_TopoDS_Shape values,
        NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher seen, int source,
        FeatureHistoryKind kind, List<FeatureHistoryItem> history)
    {
        for (int index = 1; index <= values.Size(); ++index)
        {
            using var value = values.Value(index);
            if (seen.Contains(value)) continue;
            seen.Add(value);
            var shape = new TopoDS_Shape(value);
            try { history.Add(new(source, kind, shape)); }
            catch { shape?.Dispose(); throw; }
        }
    }

    private static bool SupportsHistory(TopoDS_Shape shape)
        => shape.ShapeType() is TopAbs_ShapeEnum.TopAbs_VERTEX or TopAbs_ShapeEnum.TopAbs_EDGE
            or TopAbs_ShapeEnum.TopAbs_FACE or TopAbs_ShapeEnum.TopAbs_SOLID;
}
