using OCCT;

namespace Cadoryx.NativeOcct;

public static partial class NativeBrep
{
    public static TopoDS_Shape Section(this TopoDS_Shape source, TopoDS_Shape tool)
    {
        RequireExactFaces(source);
        RequireExactFaces(tool);
        using var maker = new BRepAlgoAPI_Section(source, tool, false);
        using var progress = new Message_ProgressRange();
        maker.Build(progress);
        if (!maker.IsDone() || maker.HasErrors())
            throw new InvalidOperationException("OCCT section construction did not complete.");
        return RequireResult(maker.Shape(), "section");
    }

    public static TopoDS_Shape Offset(this TopoDS_Shape shape, double distance, double tolerance = 1e-6)
    {
        RequireOffset(distance, tolerance);
        RequireExactFaces(shape);
        using var maker = new BRepOffsetAPI_MakeOffsetShape();
        maker.PerformByJoin(shape, distance, tolerance);
        if (!maker.IsDone()) throw new InvalidOperationException("OCCT offset construction did not complete.");
        return RequireResult(maker.Shape(), "offset");
    }

    public static TopoDS_Shape MakeThickSolid(this TopoDS_Shape shape,
        IReadOnlyList<TopoDS_Shape> closingFaces, double offset, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(closingFaces);
        if (closingFaces.Count == 0) throw new ArgumentException("A thick solid requires closing faces.", nameof(closingFaces));
        RequireOffset(offset, tolerance);
        RequireExactFaces(shape);
        if (shape.ShapeType() != TopAbs_ShapeEnum.TopAbs_SOLID)
            throw new ArgumentException("Thick-solid construction requires a solid source shape.", nameof(shape));
        using var faces = new NCollection_List_TopoDS_Shape();
        foreach (var face in closingFaces)
        {
            RequireUsable(face);
            // Use the native cast for its type check, then append a value to the owning list.
            using var typedFace = TopoDSFunctions.Face(face);
            using var appended = faces.Append(typedFace);
        }
        using var maker = new BRepOffsetAPI_MakeThickSolid();
        maker.MakeThickSolidByJoin(shape, faces, offset, tolerance);
        if (!maker.IsDone()) throw new InvalidOperationException("OCCT thick-solid construction did not complete.");
        return RequireResult(maker.Shape(), "thick solid");
    }

    private static void RequireOffset(double offset, double tolerance)
    {
        if (!double.IsFinite(offset) || offset == 0)
            throw new ArgumentOutOfRangeException(nameof(offset), "The offset must be finite and non-zero.");
        if (!double.IsFinite(tolerance) || tolerance <= 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "The tolerance must be finite and positive.");
    }
}
