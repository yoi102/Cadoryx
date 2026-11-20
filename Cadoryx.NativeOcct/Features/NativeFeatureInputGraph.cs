using OCCT;

namespace Cadoryx.NativeOcct.Features;

/// <summary>One geometry copy retaining shared identities across every ordered source argument.</summary>
internal sealed class NativeFeatureInputGraph : IDisposable
{
    private readonly TopoDS_Shape[] shapes;
    private readonly NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher[] topology;

    internal int Count => shapes.Length;
    internal IReadOnlyList<NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher> Topology => topology;

    internal NativeFeatureInputGraph(IReadOnlyList<TopoDS_Shape> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count is < 1 or > 512) throw new ArgumentException("Local features require one to 512 inputs.", nameof(inputs));
        shapes = new TopoDS_Shape[inputs.Count];
        topology = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher[inputs.Count];
        var original = new List<NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher>();
        try
        {
            using var compound = new TopoDS_Compound();
            using var builder = new BRep_Builder();
            builder.MakeCompound(compound);
            foreach (var shape in inputs)
            {
                NativeBrep.RequireExactFaces(shape);
                var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                try
                {
                    TopExp.MapShapes(shape, members);
                    Require(members.Extent() <= 100000, "Local feature topology exceeds the bounded limit.");
                    original.Add(members);
                }
                catch { members?.Dispose(); throw; }
                bool wasFree = shape.Free();
                try { builder.Add(compound, shape); }
                finally { shape.Free(wasFree); }
            }
            using var copier = new BRepBuilderAPI_Copy(compound, true, false);
            Require(copier.IsDone(), "Local input graph copy failed.");
            for (int argument = 0; argument < inputs.Count; ++argument)
            {
                shapes[argument] = copier.ModifiedShape(inputs[argument]);
                Require(!shapes[argument].IsNull(), "Missing input copy correspondence.");
                shapes[argument].Orientation(inputs[argument].Orientation());
                var mapped = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                topology[argument] = mapped;
                for (int index = 1; index <= original[argument].Extent(); ++index)
                {
                    using var source = original[argument].FindKey(index);
                    using var copied = copier.ModifiedShape(source);
                    Require(!copied.IsNull(), "Missing topology copy correspondence.");
                    copied.Orientation(source.Orientation());
                    mapped.Add(copied);
                }
                Require(mapped.Extent() == original[argument].Extent(), "Input topology correspondence is not one-to-one.");
            }
        }
        catch { Dispose(); throw; }
        finally { foreach (var members in original) members?.Dispose(); }
    }

    internal TopoDS_Shape At(int index)
    {
        if ((uint)index >= (uint)shapes.Length) throw new ArgumentOutOfRangeException(nameof(index));
        return shapes[index];
    }

    internal TopoDS_Shape Subshape(int argument, int index, TopAbs_ShapeEnum kind)
    {
        At(argument);
        var members = topology[argument];
        if ((uint)index >= (uint)members.Extent()) throw new ArgumentOutOfRangeException(nameof(index));
        var member = members.FindKey(index + 1);
        try
        {
            Require(member.ShapeType() == kind, "Wrong selected topology kind.");
            return member;
        }
        catch { member?.Dispose(); throw; }
    }

    internal int Index(int argument, TopoDS_Shape shape)
    {
        At(argument);
        return shape.IsNull() ? -1 : topology[argument].FindIndex(shape) - 1;
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }

    public void Dispose()
    {
        foreach (var members in topology) members?.Dispose();
        foreach (var shape in shapes) shape?.Dispose();
    }
}
