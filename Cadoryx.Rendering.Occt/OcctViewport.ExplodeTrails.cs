using Cadoryx.Db;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// Dashed guide lines showing each exploded component's path from its assembled centre to its exploded centre (2027-01-01, completing
/// Checkpoint E / A7 explode trails across WPF and Avalonia). Drawn unselectable and disposed with the viewport.
/// </summary>
public sealed partial class OcctViewport
{
    private const int MaxExplodeTrails = 2000;
    private readonly List<(Shape Shape, ViewerPresentation Presentation)> explodeTrails = [];
    public int ExplodeTrailCount => explodeTrails.Count;

    /// <summary>Draws one dashed guide trail per moved component, or clears all trails when empty.</summary>
    public void SetExplodeTrails(IReadOnlyList<(Vector3d From, Vector3d To)> trails)
    {
        ArgumentNullException.ThrowIfNull(trails);
        if (trails.Count > MaxExplodeTrails) throw new ArgumentOutOfRangeException(nameof(trails));
        foreach (var (from, to) in trails) { from.Validate(); to.Validate(); }
        bool hadAny = explodeTrails.Count > 0;
        ClearExplodeTrails();
        if (trails.Count == 0)
        {
            if (hadAny) viewer.Redraw();
            return;
        }
        try
        {
            foreach (var (from, to) in trails)
            {
                var delta = to - from;
                double length = delta.Length;
                if (length <= 1e-6) continue;
                var compound = BuildDashedTrail(from, delta, length);
                AddExplodeTrail(compound);
            }
        }
        catch (Exception error)
        {
            Exception? failure = error;
            RunCleanup(() => PreserveGraphicsFailure(error), ref failure);
            RunCleanup(ClearExplodeTrails, ref failure);
            throw;
        }
        viewer.Redraw();
    }

    private static global::OCCT.TopoDS_Compound BuildDashedTrail(Vector3d from, Vector3d delta, double length)
    {
        int dashes = Math.Clamp((int)Math.Ceiling(length / 6.0), 3, 24);
        double stride = 1.0 / dashes;
        double dashFraction = 0.6;
        var compound = new global::OCCT.TopoDS_Compound();
        try
        {
            using var builder = new global::OCCT.BRep_Builder();
            builder.MakeCompound(compound);
            for (int i = 0; i < dashes; i++)
            {
                double t0 = i * stride;
                double t1 = i == dashes - 1 ? 1.0 : Math.Min(1.0, t0 + stride * dashFraction);
                if (t1 - t0 <= 1e-9) continue;
                var p0 = from + delta * t0;
                var p1 = from + delta * t1;
                using var a = new global::OCCT.gp_Pnt(p0.X, p0.Y, p0.Z);
                using var b = new global::OCCT.gp_Pnt(p1.X, p1.Y, p1.Z);
                using var poly = new global::OCCT.BRepBuilderAPI_MakePolygon(a, b);
                using var wire = poly.Wire();
                builder.Add(compound, wire);
            }
            return compound;
        }
        catch
        {
            compound.Dispose();
            throw;
        }
    }

    private void AddExplodeTrail(Shape shape)
    {
        ViewerPresentation? presentation = null;
        try
        {
            presentation = viewer.Display(shape);
            presentation.SetColor(new(0.95, 0.58, 0.15));
            presentation.SetUnselectable();
            explodeTrails.Add((shape, presentation));
        }
        catch (Exception error)
        {
            Exception? failure = error;
            RunCleanup(() => PreserveGraphicsFailure(error), ref failure);
            DisposeOwnedResource(presentation, ref failure);
            DisposeOwnedResource(shape, ref failure);
            throw;
        }
    }

    private void ClearExplodeTrails()
    {
        Exception? failure = null;
        foreach (var (shape, presentation) in explodeTrails)
        { DisposeOwnedResource(presentation, ref failure); DisposeOwnedResource(shape, ref failure); }
        explodeTrails.Clear();
        ThrowCleanupFailure(failure);
    }
}
