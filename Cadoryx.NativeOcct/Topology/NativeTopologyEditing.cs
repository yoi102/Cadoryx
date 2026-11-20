using OCCT;

namespace Cadoryx.NativeOcct.Topology;

public static class NativeTopologyEditing
{
    /// <summary>Zero-based index in the original TopExp map, or -1 for a foreign member.</summary>
    public static int FindTopologyIndex(TopoDS_Shape root, TopoDS_Shape selected)
    {
        NativeTopology.RequireShape(root);
        NativeTopology.RequireShape(selected);
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(root, members);
        int found = members.FindIndex(selected);
        return found == 0 ? -1 : found - 1;
    }

    /// <summary>Only a unique original TShape partner can identify an index.</summary>
    public static int FindTopologyPartnerIndex(TopoDS_Shape root, TopoDS_Shape selected)
    {
        NativeTopology.RequireShape(root);
        NativeTopology.RequireShape(selected);
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(root, members);
        int found = -1;
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            if (!member.IsPartner(selected)) continue;
            if (found >= 0) return -1;
            found = index - 1;
        }
        return found;
    }

    public static TopoDS_Shape WithOrientation(TopoDS_Shape shape, int orientation)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (orientation < (int)TopAbs_Orientation.TopAbs_FORWARD || orientation > (int)TopAbs_Orientation.TopAbs_EXTERNAL)
            throw new ArgumentOutOfRangeException(nameof(orientation));
        return shape.Oriented((TopAbs_Orientation)orientation);
    }

    public static TopoDS_Shape ReplaceSubshape(this TopoDS_Shape shape, TopoDS_Shape target, TopoDS_Shape replacement)
    {
        NativeTopology.RequireShape(shape);
        NativeTopology.RequireShape(target);
        NativeTopology.RequireShape(replacement);
        if (!Contains(shape, target))
            throw new ArgumentException("The replacement target is not contained in the source topology.", nameof(target));
        using var reshaper = Handle_BRepTools_ReShape.Create();
        reshaper.Replace(target, replacement);
        return RequireResult(reshaper.Apply(shape), "replacement");
    }

    public static TopoDS_Shape RemoveSubshape(this TopoDS_Shape shape, TopoDS_Shape target)
    {
        NativeTopology.RequireShape(shape);
        NativeTopology.RequireShape(target);
        if (shape.IsSame(target)) throw new ArgumentException("The root shape cannot be removed from itself.", nameof(target));
        if (!Contains(shape, target))
            throw new ArgumentException("The removal target is not contained in the source topology.", nameof(target));
        using var reshaper = Handle_BRepTools_ReShape.Create();
        reshaper.Remove(target);
        return RequireResult(reshaper.Apply(shape), "removal");
    }

    private static bool Contains(TopoDS_Shape root, TopoDS_Shape target)
    {
        if (root.IsSame(target)) return true;
        using var explorer = new TopExp_Explorer(root, target.ShapeType());
        while (explorer.More())
        {
            using var current = explorer.Current();
            if (current.IsSame(target)) return true;
            explorer.Next();
        }
        return false;
    }

    private static TopoDS_Shape RequireResult(TopoDS_Shape result, string operation)
    {
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException($"OCCT produced a null {operation} result.");
    }
}
