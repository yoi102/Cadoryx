using OCCT;
using static Cadoryx.NativeOcct.Topology.BrepGraphProtocol;

namespace Cadoryx.NativeOcct.Topology;

internal sealed record BrepOccurrenceEntry(int[] Path, TopoDS_Shape Member);

internal static class BrepOccurrenceGraph
{
    internal static List<BrepOccurrenceEntry> Walk(TopoDS_Shape root, CancellationToken token)
    {
        var entries = new List<BrepOccurrenceEntry>();
        try
        {
            WalkInto(root, [], [], entries, token);
            return entries;
        }
        catch { foreach (var entry in entries) entry.Member.Dispose(); throw; }
    }

    private static void WalkInto(TopoDS_Shape member, List<int> path, List<TopoDS_Shape> ancestors,
        List<BrepOccurrenceEntry> entries, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Require(!member.IsNull() && path.Count <= BrepOccurrenceSnapshot.MaximumDepth && entries.Count < MaximumRows,
            "Complete occurrence traversal exceeds row/depth limit or has a null member.");
        foreach (var ancestor in ancestors) Require(!member.IsPartner(ancestor), "Cyclic native containment is unsupported.");
        int[] storedPath = path.ToArray();
        var storedMember = new TopoDS_Shape(member);
        try { entries.Add(new(storedPath, storedMember)); }
        catch { storedMember?.Dispose(); throw; }
        ancestors.Add(member);
        try
        {
            int index = 0;
            using var children = new TopoDS_Iterator(member, true, true);
            while (children.More())
            {
                using var child = children.Value();
                path.Add(index++);
                try { WalkInto(child, path, ancestors, entries, token); }
                finally { path.RemoveAt(path.Count - 1); }
                children.Next();
            }
        }
        finally { ancestors.RemoveAt(ancestors.Count - 1); }
    }

    internal static TopoDS_Shape Resolve(TopoDS_Shape root, IReadOnlyList<int> path)
    {
        Require(path.Count <= BrepOccurrenceSnapshot.MaximumDepth, "Occurrence path depth is invalid.");
        var current = new TopoDS_Shape(root);
        try
        {
            foreach (int index in path)
            {
                Require(index >= 0, "Negative occurrence path index.");
                using var children = new TopoDS_Iterator(current, true, true);
                for (int child = 0; child < index && children.More(); ++child) children.Next();
                Require(children.More(), "Occurrence path is outside the actual root.");
                var next = children.Value();
                current?.Dispose();
                current = next;
            }
            return current;
        }
        catch { current?.Dispose(); throw; }
    }

    internal static (int Same, int Exact) Multiplicity(IReadOnlyList<BrepOccurrenceEntry> entries, TopoDS_Shape member)
    {
        int same = 0, exact = 0;
        foreach (var entry in entries)
        {
            if (entry.Member.IsSame(member)) ++same;
            if (entry.Member.IsEqual(member)) ++exact;
        }
        return (same, exact);
    }
}
