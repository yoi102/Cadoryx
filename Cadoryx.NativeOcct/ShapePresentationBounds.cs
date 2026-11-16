using OCCT;

namespace Cadoryx.NativeOcct;

public readonly record struct PresentationBoundsSnapshot(ModelBounds? FinitePart, bool HasUnboundedExtents)
{
    public bool HasFinitePart => FinitePart.HasValue;
    public bool IsVoid => !HasFinitePart && !HasUnboundedExtents;
}

public static class ShapePresentationBounds
{
    public static PresentationBoundsSnapshot Inspect(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        using var finite = new Bnd_Box();
        bool unbounded = false;
        foreach (var kind in new[] { TopAbs_ShapeEnum.TopAbs_FACE, TopAbs_ShapeEnum.TopAbs_EDGE, TopAbs_ShapeEnum.TopAbs_VERTEX })
        {
            using var primitives = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            if (!shape.IsNull()) TopExp.MapShapes(shape, kind, primitives);
            for (int index = 1; index <= primitives.Extent(); ++index)
            {
                using var primitive = primitives.FindKey(index);
                using var bounds = new Bnd_Box();
                BRepBndLib.Add(primitive, bounds, false);
                if (bounds.IsVoid()) throw new InvalidOperationException("Cannot determine source primitive display bounds.");
                if (bounds.IsOpen())
                {
                    unbounded = true;
                    continue;
                }
                double a = 0, b = 0, c = 0, d = 0, e = 0, f = 0;
                bounds.Get(ref a, ref b, ref c, ref d, ref e, ref f);
                var coordinates = new[] { a, b, c, d, e, f };
                if (coordinates.Any(value => !double.IsFinite(value)))
                    throw new InvalidOperationException("Nonfinite native display bounds.");
                if (coordinates.Any(Precision.IsInfinite))
                {
                    unbounded = true;
                    continue;
                }
                if (a > d || b > e || c > f) throw new InvalidOperationException("Inverted native display bounds.");
                finite.Add(bounds);
            }
        }
        if (finite.IsVoid()) return new(null, unbounded);
        if (finite.IsOpen()) throw new InvalidOperationException("Finite display part unexpectedly became open.");
        double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
        finite.Get(ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);
        return new(new ModelBounds(new(minX, minY, minZ), new(maxX, maxY, maxZ)), unbounded);
    }
}
