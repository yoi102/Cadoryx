using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static TopoDS_Shape InterpolateSurface(IReadOnlyList<IReadOnlyList<ModelPoint>> grid,
        double tolerance = 1e-7)
        => FitSurface(grid, 3, 8, null, tolerance);

    public static TopoDS_Shape ApproximateSurface(IReadOnlyList<IReadOnlyList<ModelPoint>> grid,
        int minimumDegree = 3, int maximumDegree = 8,
        FreeformContinuity continuity = FreeformContinuity.C2, double tolerance = 1e-5)
        => FitSurface(grid, minimumDegree, maximumDegree, continuity, tolerance);

    private static TopoDS_Shape FitSurface(IReadOnlyList<IReadOnlyList<ModelPoint>> grid,
        int minimumDegree, int maximumDegree, FreeformContinuity? continuity, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (grid.Count < 2)
            throw new ArgumentException("A surface grid requires at least two U rows.", nameof(grid));
        int vCount = grid[0]?.Count ?? 0;
        if (vCount < 2 || grid.Any(row => row is null || row.Count != vCount))
            throw new ArgumentException("A surface grid must be rectangular with at least two V columns.", nameof(grid));
        ValidateDegreeRange(minimumDegree, maximumDegree);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        _ = checked(grid.Count * vCount);
        using var points = new NCollection_Array2_gp_Pnt(1, grid.Count, 1, vCount);
        for (int u = 0; u < grid.Count; ++u)
        for (int v = 0; v < vCount; ++v)
        {
            ModelPoint value = grid[u][v];
            RequireFinite(value, nameof(grid));
            using var point = new gp_Pnt(value.X, value.Y, value.Z);
            points.SetValue(u + 1, v + 1, point);
        }
        using var approximation = new GeomAPI_PointsToBSplineSurface();
        if (continuity is { } requested)
            approximation.Init(points, minimumDegree, maximumDegree, ToContinuity(requested), tolerance);
        else
            approximation.Interpolate(points);
        if (!approximation.IsDone())
            throw new InvalidOperationException("OCCT surface approximation did not complete.");
        using var spline = approximation.Surface();
        if (spline.IsNull())
            throw new InvalidOperationException("OCCT surface approximation did not complete.");
        using var surface = spline.Share();
        using var builder = new BRepBuilderAPI_MakeFace(surface.AsGeom_Surface(), tolerance);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT could not build the approximated surface face.");
        return builder.Face();
    }

    public static TopoDS_Shape CreateRuledFace(TopoDS_Shape firstEdge, TopoDS_Shape secondEdge)
    {
        NativeTopology.RequireShape(firstEdge);
        NativeTopology.RequireShape(secondEdge);
        using var first = TopoDSFunctions.Edge(firstEdge);
        using var second = TopoDSFunctions.Edge(secondEdge);
        var face = BRepFill.Face(first, second);
        if (!face.IsNull()) return face;
        face?.Dispose();
        throw new InvalidOperationException("OCCT ruled-face construction produced a null face.");
    }
}
