using OCCT;

namespace Cadoryx.NativeOcct.Topology;

public readonly record struct TopologyCounts(int VertexCount, int EdgeCount, int WireCount,
    int FaceCount, int ShellCount, int SolidCount, int CompSolidCount, int CompoundCount);

public readonly record struct TopologyTolerances(double Minimum, double Maximum);

/// <summary>Application-owned data, with no borrowed native objects or SDK DTOs.</summary>
public sealed record TopologySummary(TopologyCounts UniqueCounts, TopologyCounts OccurrenceCounts,
    bool IsClosed, bool IsValid, TopologyTolerances VertexTolerance,
    TopologyTolerances EdgeTolerance, TopologyTolerances FaceTolerance);

public readonly record struct TopologyIssue(TopAbs_ShapeEnum Kind, BRepCheck_Status Status);

public sealed record TopologyValidation(bool IsValid, IReadOnlyList<TopologyIssue> Issues)
{
    public int IssueCount => Issues.Count;
}

public readonly record struct SelfInterferenceSummary(int SelfInterferenceFaultCount, int OtherFaultCount)
{
    public bool IsClear => SelfInterferenceFaultCount == 0 && OtherFaultCount == 0;
}

/// <summary>Topology inspection composed from the public SWIG OCCT interfaces.</summary>
public static class NativeTopology
{
    extension(TopoDS_Shape shape)
    {
        public TopAbs_ShapeEnum Kind => shape.ShapeType();
        public bool IsValid => NativeBrep.IsValid(shape);
        /// <summary>Unique face count (TopExp::MapShapes).</summary>
        public int FaceCount => NativeBrep.CountUnique(shape, TopAbs_ShapeEnum.TopAbs_FACE);
    }

    /// <summary>Stable product name of a shape kind ("Face", "Edge", ...), as the original SDK reported it.</summary>
    public static string KindName(TopAbs_ShapeEnum kind) => kind switch
    {
        TopAbs_ShapeEnum.TopAbs_COMPOUND => "Compound", TopAbs_ShapeEnum.TopAbs_COMPSOLID => "CompSolid",
        TopAbs_ShapeEnum.TopAbs_SOLID => "Solid", TopAbs_ShapeEnum.TopAbs_SHELL => "Shell",
        TopAbs_ShapeEnum.TopAbs_FACE => "Face", TopAbs_ShapeEnum.TopAbs_WIRE => "Wire",
        TopAbs_ShapeEnum.TopAbs_EDGE => "Edge", TopAbs_ShapeEnum.TopAbs_VERTEX => "Vertex", _ => "Shape"
    };

    /// <summary>Exact point of a vertex shape (BRep_Tool::Pnt).</summary>
    public static ModelPoint GetVertexPoint(this TopoDS_Shape vertex)
    {
        ArgumentNullException.ThrowIfNull(vertex);
        using var point = BRep_Tool.Pnt(TopoDSFunctions.Vertex(vertex));
        return new(point.X(), point.Y(), point.Z());
    }

    /// <summary>Explorer occurrences, including repeated shared members; not unique-map counts.</summary>
    public static int CountSubShapes(this TopoDS_Shape shape, TopAbs_ShapeEnum kind)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (kind < TopAbs_ShapeEnum.TopAbs_COMPOUND || kind > TopAbs_ShapeEnum.TopAbs_VERTEX)
            throw new ArgumentOutOfRangeException(nameof(kind));
        int count = 0;
        using var explorer = new TopExp_Explorer(shape, kind);
        while (explorer.More())
        {
            count = checked(count + 1);
            explorer.Next();
        }
        return count;
    }

    internal static void RequireShape(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.IsNull()) throw new ArgumentException("Topology inspection requires a non-null shape.", nameof(shape));
    }

    public static TopologySummary GetTopologySummary(this TopoDS_Shape shape)
    {
        RequireShape(shape);
        return new(CountKinds(shape, true), CountKinds(shape, false), IsClosed(shape),
            NativeBrep.IsValid(shape), Tolerances(shape, TopAbs_ShapeEnum.TopAbs_VERTEX),
            Tolerances(shape, TopAbs_ShapeEnum.TopAbs_EDGE), Tolerances(shape, TopAbs_ShapeEnum.TopAbs_FACE));
    }

    private static TopologyCounts CountKinds(TopoDS_Shape shape, bool unique) => new(
        Count(shape, TopAbs_ShapeEnum.TopAbs_VERTEX, unique), Count(shape, TopAbs_ShapeEnum.TopAbs_EDGE, unique),
        Count(shape, TopAbs_ShapeEnum.TopAbs_WIRE, unique), Count(shape, TopAbs_ShapeEnum.TopAbs_FACE, unique),
        Count(shape, TopAbs_ShapeEnum.TopAbs_SHELL, unique), Count(shape, TopAbs_ShapeEnum.TopAbs_SOLID, unique),
        Count(shape, TopAbs_ShapeEnum.TopAbs_COMPSOLID, unique), Count(shape, TopAbs_ShapeEnum.TopAbs_COMPOUND, unique));

    private static int Count(TopoDS_Shape shape, TopAbs_ShapeEnum kind, bool unique)
    {
        if (unique) return NativeBrep.CountUnique(shape, kind);
        // Preserve the existing occurrence contract, including its explicit root count.
        // This deliberately differs from unique MapShapes counts on shared topology.
        int count = shape.ShapeType() == kind ? 1 : 0;
        using var explorer = new TopExp_Explorer(shape, kind);
        while (explorer.More())
        {
            count = checked(count + 1);
            explorer.Next();
        }
        return count;
    }

    private static TopologyTolerances Tolerances(TopoDS_Shape shape, TopAbs_ShapeEnum kind)
    {
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, kind, members);
        if (members.IsEmpty()) return new(0, 0);
        double minimum = double.PositiveInfinity, maximum = 0;
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            double tolerance;
            switch (kind)
            {
                case TopAbs_ShapeEnum.TopAbs_VERTEX:
                    using (var vertex = TopoDSFunctions.Vertex(member)) tolerance = BRep_Tool.Tolerance(vertex);
                    break;
                case TopAbs_ShapeEnum.TopAbs_EDGE:
                    using (var edge = TopoDSFunctions.Edge(member)) tolerance = BRep_Tool.Tolerance(edge);
                    break;
                case TopAbs_ShapeEnum.TopAbs_FACE:
                    using (var face = TopoDSFunctions.Face(member)) tolerance = BRep_Tool.Tolerance(face);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
            minimum = Math.Min(minimum, tolerance);
            maximum = Math.Max(maximum, tolerance);
        }
        return new(minimum, maximum);
    }

    private static bool IsClosed(TopoDS_Shape shape)
    {
        using var shells = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_SHELL, shells);
        if (shells.IsEmpty()) return BRep_Tool.IsClosed(shape);
        for (int index = 1; index <= shells.Extent(); ++index)
        {
            using var shell = shells.FindKey(index);
            if (!BRep_Tool.IsClosed(shell)) return false;
        }
        return true;
    }

    public static TopologyValidation GetValidationReport(this TopoDS_Shape shape,
        bool geometryChecks = true, bool exact = false)
    {
        RequireShape(shape);
        using var analyzer = new BRepCheck_Analyzer(shape, geometryChecks, false, exact);
        bool valid = analyzer.IsValid();
        using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, members);
        var issues = new List<TopologyIssue>();
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            using var result = analyzer.Result(member);
            if (result.IsNull()) continue;
            using var statuses = result.Status();
            // The Wrapper's NCollection_List.Value extension is explicitly 1-based.
            for (int statusIndex = 1; statusIndex <= statuses.Size(); ++statusIndex)
            {
                var status = statuses.Value(statusIndex);
                if (status != BRepCheck_Status.BRepCheck_NoError)
                    issues.Add(new(member.ShapeType(), status));
            }
        }
        return new(valid, Array.AsReadOnly(issues.ToArray()));
    }

    public static SelfInterferenceSummary GetSelfInterferenceReport(this TopoDS_Shape shape)
    {
        RequireShape(shape);
        // Analysis may update OCCT geometry caches. Keep the caller's graph separate.
        using var copy = new BRepBuilderAPI_Copy(shape, true, false);
        if (!copy.IsDone()) throw new InvalidOperationException("Could not copy the self-interference input.");
        using var input = copy.Shape();
        if (input.IsNull()) throw new InvalidOperationException("The self-interference copy is null.");
        using var analyzer = new BOPAlgo_ArgumentAnalyzer();
        analyzer.SetShape1(input);
        analyzer.SetRunParallel(false);
        // These setters are generated from writable scalar reference returns by the
        // Wrapper generator; the original getters alone cannot configure the analyzer.
        analyzer.SetStopOnFirstFaulty(false);
        analyzer.SetArgumentTypeMode(false);
        analyzer.SetSelfInterMode(true);
        analyzer.SetSmallEdgeMode(false);
        analyzer.SetRebuildFaceMode(false);
        analyzer.SetTangentMode(false);
        analyzer.SetMergeVertexMode(false);
        analyzer.SetMergeEdgeMode(false);
        analyzer.SetContinuityMode(false);
        analyzer.SetCurveOnSurfaceMode(false);
        analyzer.Perform();
        if (analyzer.HasErrors()) throw new InvalidOperationException("The self-interference analysis did not complete.");
        using var results = analyzer.GetCheckResult();
        int self = 0, other = 0;
        for (int index = 1; index <= results.Size(); ++index)
        {
            using var item = results.Value(index);
            if (item.GetCheckStatus() == BOPAlgo_CheckStatus.BOPAlgo_SelfIntersect) self = checked(self + 1);
            else other = checked(other + 1);
        }
        return new(self, other);
    }
}
