using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static FreeformShapeResult FillBoundary(IReadOnlyList<TopoDS_Shape> boundaryEdges,
        IReadOnlyList<ModelPoint>? interiorPoints = null,
        FreeformContinuity continuity = FreeformContinuity.C0, double tolerance = 1e-5)
    {
        ArgumentNullException.ThrowIfNull(boundaryEdges);
        if (boundaryEdges.Count < 2)
            throw new ArgumentException("Boundary filling requires at least two edges.", nameof(boundaryEdges));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        ModelPoint[] points = interiorPoints?.ToArray() ?? [];
        using var fill = new BRepFill_Filling(3, 15, 2, false, tolerance, tolerance, 0.01, 0.1, 8, 12);
        foreach (var shape in boundaryEdges)
        {
            NativeTopology.RequireShape(shape);
            using var edge = TopoDSFunctions.Edge(shape);
            fill.Add(edge, ToContinuity(continuity), true);
        }
        foreach (var value in points)
        {
            RequireFinite(value, nameof(interiorPoints));
            using var point = new gp_Pnt(value.X, value.Y, value.Z);
            fill.Add(point);
        }
        fill.Build();
        if (!fill.IsDone())
            throw new InvalidOperationException("OCCT boundary filling did not complete.");
        var face = fill.Face();
        try
        {
            if (face.IsNull())
                throw new InvalidOperationException("OCCT boundary filling did not complete.");
            var diagnostics = new FreeformDiagnostics(0, boundaryEdges.Count + points.Length,
                1, 0, 0, 0, NativeBrep.IsValid(face), BRep_Tool.IsClosed(face),
                fill.G0Error(), fill.G1Error(), fill.G2Error(), fill.G0Error());
            return new FreeformShapeResult(face, diagnostics);
        }
        catch { face?.Dispose(); throw; }
    }
}
