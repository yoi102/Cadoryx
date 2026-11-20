using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static FreeformShapeResult SplitTopology(IReadOnlyList<TopoDS_Shape> objects,
        IReadOnlyList<TopoDS_Shape> tools)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(tools);
        if (objects.Count == 0 || tools.Count == 0)
            throw new ArgumentException("Topology splitting requires object and tool shapes.");
        using var arguments = new NCollection_List_TopoDS_Shape();
        using var toolShapes = new NCollection_List_TopoDS_Shape();
        foreach (var shape in objects)
        {
            NativeTopology.RequireShape(shape);
            using var appended = arguments.Append(shape);
        }
        foreach (var shape in tools)
        {
            NativeTopology.RequireShape(shape);
            using var appended = toolShapes.Append(shape);
        }
        using var splitter = new BRepAlgoAPI_Splitter();
        splitter.SetArguments(arguments);
        splitter.SetTools(toolShapes);
        splitter.SetNonDestructive(true);
        splitter.Build();
        if (!splitter.IsDone())
            throw new InvalidOperationException("OCCT topology splitting did not complete.");
        var result = splitter.Shape();
        try
        {
            if (result.IsNull())
                throw new InvalidOperationException("OCCT topology splitting did not complete.");
            int modified = 0, generated = 0, deleted = 0;
            foreach (var shape in objects)
            {
                using var sources = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                if (SupportsSplitHistory(shape)) sources.Add(shape);
                else TopExp.MapShapes(shape, sources);
                for (int index = 1; index <= sources.Extent(); ++index)
                {
                    using var source = sources.FindKey(index);
                    if (!SupportsSplitHistory(source)) continue;
                    using var modifiedShapes = splitter.Modified(source);
                    using var generatedShapes = splitter.Generated(source);
                    modified = checked(modified + modifiedShapes.Size());
                    generated = checked(generated + generatedShapes.Size());
                    if (splitter.IsDeleted(source)) deleted = checked(deleted + 1);
                }
            }
            int solids = checked(result.CountSubShapes(TopAbs_ShapeEnum.TopAbs_SOLID) +
                (result.ShapeType() == TopAbs_ShapeEnum.TopAbs_SOLID ? 1 : 0));
            int faces = checked(result.CountSubShapes(TopAbs_ShapeEnum.TopAbs_FACE) +
                (result.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE ? 1 : 0));
            var diagnostics = new FreeformDiagnostics(0, objects.Count + tools.Count,
                checked(solids + faces), modified, generated, deleted,
                NativeBrep.IsValid(result), BRep_Tool.IsClosed(result), 0, 0, 0, 0);
            return new FreeformShapeResult(result, diagnostics);
        }
        catch { result?.Dispose(); throw; }
    }

    private static bool SupportsSplitHistory(TopoDS_Shape shape)
        => shape.ShapeType() is TopAbs_ShapeEnum.TopAbs_VERTEX or TopAbs_ShapeEnum.TopAbs_EDGE
            or TopAbs_ShapeEnum.TopAbs_FACE or TopAbs_ShapeEnum.TopAbs_SOLID;
}
