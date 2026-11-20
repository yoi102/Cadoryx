using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static FreeformShapeResult Heal(TopoDS_Shape shape, double tolerance = 1e-6)
    {
        NativeTopology.RequireShape(shape);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        bool beforeValid = NativeBrep.IsValid(shape);
        TopoDS_Shape result;
        if (shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE)
        {
            using var face = TopoDSFunctions.Face(shape);
            using var fix = Handle_ShapeFix_Face.Create(face);
            fix.SetPrecision(tolerance);
            fix.SetMinTolerance(tolerance * 0.1);
            fix.SetMaxTolerance(tolerance * 10);
            fix.Perform();
            result = fix.Result();
        }
        else if (shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_SHELL)
        {
            using var shell = TopoDSFunctions.Shell(shape);
            using var fix = Handle_ShapeFix_Shell.Create(shell);
            fix.SetPrecision(tolerance);
            fix.SetMinTolerance(tolerance * 0.1);
            fix.SetMaxTolerance(tolerance * 10);
            fix.Perform();
            result = fix.Shape();
        }
        else
        {
            using var fix = Handle_ShapeFix_Shape.Create(shape);
            fix.SetPrecision(tolerance);
            fix.SetMinTolerance(tolerance * 0.1);
            fix.SetMaxTolerance(tolerance * 10);
            fix.Perform();
            result = fix.Shape();
        }
        try
        {
            if (result.IsNull())
                throw new InvalidOperationException("OCCT freeform healing produced a null result.");
            bool afterValid = NativeBrep.IsValid(result);
            var diagnostics = new FreeformDiagnostics(0, 1, 1, beforeValid == afterValid ? 0 : 1,
                0, 0, afterValid, BRep_Tool.IsClosed(result), 0, 0, 0, 0);
            return new FreeformShapeResult(result, diagnostics);
        }
        catch { result?.Dispose(); throw; }
    }

    public static FreeformShapeResult OffsetFaceOrShell(TopoDS_Shape shape,
        double distance, double tolerance = 1e-6)
    {
        NativeTopology.RequireShape(shape);
        var offset = shape.Offset(distance, tolerance);
        try
        {
            var report = offset.GetValidationReport();
            var diagnostics = new FreeformDiagnostics(0, 1, 1, 0, 0, 0, report.IsValid,
                offset.GetTopologySummary().IsClosed, 0, 0, 0, 0);
            return new FreeformShapeResult(offset, diagnostics);
        }
        catch { offset?.Dispose(); throw; }
    }

    public static FreeformShapeResult SewHealValidate(IReadOnlyList<TopoDS_Shape> faces,
        double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count == 0)
            throw new ArgumentException("Sewing requires at least one shape.", nameof(faces));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var sewing = Handle_BRepBuilderAPI_Sewing.Create(tolerance, true, true, true, false);
        foreach (var face in faces)
        {
            NativeTopology.RequireShape(face);
            sewing.Add(face);
        }
        using var progress = new Message_ProgressRange();
        sewing.Perform(progress);
        using var sewn = sewing.SewedShape();
        if (sewn.IsNull())
            throw new InvalidOperationException("OCCT sewing produced a null result.");
        return Heal(sewn, tolerance);
    }
}
