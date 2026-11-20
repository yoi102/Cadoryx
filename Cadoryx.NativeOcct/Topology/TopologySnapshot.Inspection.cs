using OCCT;

namespace Cadoryx.NativeOcct.Topology;

public sealed partial class TopologySnapshot
{
    private (TopologySnapshotMetrics Metrics, IReadOnlyList<TopologyFinding> Findings) Inspect()
    {
        var metrics = ReadMetrics();
        var findings = new List<TopologyFinding>();
        using var analyzer = new BRepCheck_Analyzer(shape);
        using var small = new ShapeAnalysis_CheckSmallFace();
        double maximumGap = 0;
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            using var checks = analyzer.Result(member);
            if (!checks.IsNull())
            {
                using var statuses = checks.Status();
                for (int statusIndex = 1; statusIndex <= statuses.Size(); ++statusIndex)
                {
                    var status = statuses.Value(statusIndex);
                    if (status != BRepCheck_Status.BRepCheck_NoError)
                        AddFinding(findings, TopologyFindingKind.Validation, index - 1, -1, (int)status, 0, 0);
                }
            }
            double tolerance = ReadTolerance(member);
            if (tolerance > Options.ToleranceOutlier)
                AddFinding(findings, TopologyFindingKind.ToleranceOutlier, index - 1, -1, 1, tolerance, Options.ToleranceOutlier);
            switch (member.ShapeType())
            {
                case TopAbs_ShapeEnum.TopAbs_WIRE:
                    using (var wire = TopoDSFunctions.Wire(member))
                    using (var support = FindWireSupport(wire))
                        InspectWire(wire, support, findings, ref maximumGap);
                    break;
                case TopAbs_ShapeEnum.TopAbs_SHELL:
                    InspectShell(member, findings);
                    break;
                case TopAbs_ShapeEnum.TopAbs_FACE:
                    using (var face = TopoDSFunctions.Face(member))
                    using (var area = new GProp_GProps())
                    using (var first = new TopoDS_Edge())
                    using (var second = new TopoDS_Edge())
                    {
                        BRepGProp.SurfaceProperties(face, area);
                        double absoluteArea = Math.Abs(area.Mass());
                        if (absoluteArea < Options.SmallArea)
                            AddFinding(findings, TopologyFindingKind.SmallAreaFace, index - 1, -1, 1, absoluteArea, Options.SmallArea);
                        if (small.CheckSpotFace(face, Options.SmallLength))
                            AddFinding(findings, TopologyFindingKind.SingularFace, index - 1, -1, 1, 0, Options.SmallLength);
                        if (small.CheckStripFace(face, first, second, Options.SmallLength))
                            AddFinding(findings, TopologyFindingKind.StripFace, index - 1, members.FindIndex(first) - 1, 1, 0, Options.SmallLength);
                    }
                    break;
            }
        }
        return (metrics with { MaximumEndpointGap = maximumGap }, findings.AsReadOnly());
    }

    private TopologySnapshotMetrics ReadMetrics()
    {
        using var analyzer = new BRepCheck_Analyzer(shape);
        bool valid = analyzer.IsValid();
        bool hasFace = false, hasSolid = false, allClosed = true;
        double maximumTolerance = 0;
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var member = members.FindKey(index);
            maximumTolerance = Math.Max(maximumTolerance, ReadTolerance(member));
            hasFace |= member.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE;
            hasSolid |= member.ShapeType() == TopAbs_ShapeEnum.TopAbs_SOLID;
            if (member.ShapeType() == TopAbs_ShapeEnum.TopAbs_SHELL) allClosed &= BRep_Tool.IsClosed(member);
        }
        // Snapshot diagnostics use the original direct GProp measurements. The
        // product's stable adaptive volume integrator has a separate contract.
        double? measuredArea = null, measuredVolume = null;
        if (hasFace)
        {
            using var area = new GProp_GProps();
            BRepGProp.SurfaceProperties(shape, area);
            double value = area.Mass();
            if (valid && double.IsFinite(value)) measuredArea = value;
        }
        if (hasSolid)
        {
            using var volume = new GProp_GProps();
            BRepGProp.VolumeProperties(shape, volume, true);
            double value = volume.Mass();
            if (valid && allClosed && double.IsFinite(value)) measuredVolume = value;
        }
        return new(valid, members.Extent(), maximumTolerance, measuredArea, measuredVolume, 0);
    }

    private void AddFinding(List<TopologyFinding> findings, TopologyFindingKind kind,
        int source, int related, int status, double value, double limit)
        => findings.Add(new(kind, source < 0 ? null : new(Identity, source),
            related < 0 ? null : new(Identity, related), status, value, limit));

    private TopoDS_Face FindWireSupport(TopoDS_Wire wire)
    {
        using var faces = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE);
        while (faces.More())
        {
            using var face = faces.Current();
            using var children = new TopoDS_Iterator(face);
            while (children.More())
            {
                using var child = children.Value();
                if (child.IsSame(wire)) return TopoDSFunctions.Face(face);
                children.Next();
            }
            faces.Next();
        }
        return new();
    }

    private void InspectShell(TopoDS_Shape shell, List<TopologyFinding> findings)
    {
        using var analysis = new ShapeAnalysis_Shell();
        analysis.CheckOrientedShells(shell, true, true);
        int shellIndex = members.FindIndex(shell) - 1;
        if (analysis.HasBadEdges())
        {
            using var badEdges = analysis.BadEdges();
            using var edges = new TopExp_Explorer(badEdges, TopAbs_ShapeEnum.TopAbs_EDGE);
            while (edges.More())
            {
                using var edge = edges.Current();
                AddFinding(findings, TopologyFindingKind.ShellOrientation, members.FindIndex(edge) - 1, shellIndex, 1, 0, 0);
                edges.Next();
            }
        }
        var faceEdges = new List<NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher>();
        try
        {
            using var faces = new TopExp_Explorer(shell, TopAbs_ShapeEnum.TopAbs_FACE);
            while (faces.More())
            {
                using var face = faces.Current();
                var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                try
                {
                    TopExp.MapShapes(face, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
                    faceEdges.Add(edges);
                }
                catch { edges?.Dispose(); throw; }
                faces.Next();
            }
            bool[] reached = new bool[faceEdges.Count];
            int components = 0;
            for (int start = 0; start < faceEdges.Count; ++start)
            {
                if (reached[start]) continue;
                ++components;
                var pending = new Queue<int>();
                pending.Enqueue(start);
                reached[start] = true;
                while (pending.TryDequeue(out int current))
                {
                    for (int other = 0; other < faceEdges.Count; ++other)
                    {
                        if (reached[other]) continue;
                        for (int edgeIndex = 1; edgeIndex <= faceEdges[current].Extent(); ++edgeIndex)
                        {
                            using var edge = faceEdges[current].FindKey(edgeIndex);
                            if (!faceEdges[other].Contains(edge)) continue;
                            reached[other] = true;
                            pending.Enqueue(other);
                            break;
                        }
                    }
                }
            }
            if (components > 1)
                AddFinding(findings, TopologyFindingKind.DisconnectedShell, shellIndex, -1, 1, components, 1);
        }
        finally { foreach (var edges in faceEdges) edges?.Dispose(); }
    }
}
