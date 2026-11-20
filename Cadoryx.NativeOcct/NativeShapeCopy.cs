using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct;

public static class NativeShapeCopy
{
    /// <summary>Copies geometry and retains pcurve representations outside the copied closure.</summary>
    public static TopoDS_Shape DeepCopy(TopoDS_Shape source) => DeepCopy(source, null);

    internal static TopoDS_Shape DeepCopy(TopoDS_Shape source, List<TopoDS_Shape>? correspondence)
    {
        NativeTopology.RequireShape(source);
        using var copier = new BRepBuilderAPI_Copy(source, true, false);
        if (!copier.IsDone()) throw new InvalidOperationException("Independent topology copy failed.");
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(source, members);
        using var edgeBuilder = new ShapeBuild_Edge();
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            using var copied = copier.ModifiedShape(member);
            if (!copied.IsNull())
            {
                copied.Orientation(member.Orientation());
                if (member.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE)
                {
                    bool hasSupport = false;
                    using var faces = new TopExp_Explorer(source, TopAbs_ShapeEnum.TopAbs_FACE);
                    while (faces.More() && !hasSupport)
                    {
                        using var face = faces.Current();
                        using var faceMembers = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                        TopExp.MapShapes(face, faceMembers);
                        hasSupport = faceMembers.Contains(member);
                        if (!hasSupport) faces.Next();
                    }
                    if (!hasSupport)
                    {
                        using var originalEdge = TopoDSFunctions.Edge(member);
                        using var copiedEdge = TopoDSFunctions.Edge(copied);
                        edgeBuilder.CopyPCurves(copiedEdge, originalEdge);
                    }
                }
            }
            if (correspondence is not null)
            {
                var value = new TopoDS_Shape(copied);
                try { correspondence.Add(value); }
                catch { value?.Dispose(); throw; }
            }
        }
        return copier.Shape();
    }
}

public static class NativePlanarFaces
{
    /// <summary>Builds a face from explicitly ordered outer/hole wires with caller-supplied winding.</summary>
    public static TopoDS_Shape Create(TopoDS_Shape outerWire, IReadOnlyList<TopoDS_Shape>? holeWires = null)
    {
        ArgumentNullException.ThrowIfNull(outerWire);
        int count = holeWires?.Count ?? 0;
        if (count > 256) throw new ArgumentOutOfRangeException(nameof(holeWires));
        var inputs = new TopoDS_Shape[count];
        for (int index = 0; index < count; ++index)
        {
            inputs[index] = holeWires![index];
            NativeTopology.RequireShape(inputs[index]);
        }
        using var outerCopy = NativeShapeCopy.DeepCopy(outerWire);
        var holes = new List<TopoDS_Shape>(count);
        try
        {
            foreach (var input in inputs)
            {
                var copy = NativeShapeCopy.DeepCopy(input);
                try { holes.Add(copy); } catch { copy?.Dispose(); throw; }
            }
            using var outer = TopoDSFunctions.Wire(outerCopy);
            using var builder = new BRepBuilderAPI_MakeFace(outer, false);
            foreach (var hole in holes)
            {
                using var wire = TopoDSFunctions.Wire(hole);
                builder.Add(wire);
            }
            if (!builder.IsDone()) throw new InvalidOperationException("OCCT could not build the sketch face with holes.");
            var face = builder.Face();
            try
            {
                if (!NativeBrep.IsValid(face))
                    throw new InvalidOperationException("The sketch face contains invalid or intersecting boundaries.");
                return face;
            }
            catch { face?.Dispose(); throw; }
        }
        finally { foreach (var hole in holes) hole?.Dispose(); }
    }
}
