using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
// Isolated SDK93 consumer source only. This finite boundary construction is
// not the analytic directional-graph/material proof or a production admission.
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.ModelingWorkspaces;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static class OriginalAnalyticProjectedDomain93
{
    public static Shape Create(Shape originalGraph, Shape exactFaceMember, Axis3 plane,
        Direction3d direction, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(originalGraph); ArgumentNullException.ThrowIfNull(exactFaceMember);
        token.ThrowIfCancellationRequested();
        var graphBefore = BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes();
        var faceBefore = BrepReferenceSnapshot.Capture(exactFaceMember).CopyBrepBytes();
        using var source = OriginalAnalyticBoundaryContexts.Capture(originalGraph, exactFaceMember);
        _ = OriginalAnalyticContextProofReader.Read(source);
        using var projection = source.Project(plane, direction);
        if (source.Occurrences.Count != projection.Occurrences.Count)
            throw new InvalidDataException("Projected finite domain lost original boundary occurrences.");
        var groups = source.Occurrences.Select((row, index) => (Row: row, Index: index))
            .GroupBy(item => item.Row.Identity.LoopIndex).ToArray();
        // Native capture has already checked the complete ledger. Keep this
        // consumer's stricter nonseam, no-shared-edge domain explicit; matching
        // unique edge counts cannot prove repeated occurrences.
        if (groups.Length == 0 || groups.Count(loop => loop.First().Row.Identity.IsOuter) != 1 ||
            source.Occurrences.Select(row => row.Identity.EdgeShapeIdentity).Distinct().Count() != source.Occurrences.Count)
            throw new InvalidDataException("Projected material requires one explicit outer and unambiguous, distinct nonseam edges.");
        var edges = new List<(Shape Edge, OriginalProjectedBoundaryOccurrence Row)>();
        var wires = new List<(bool Outer, Shape Wire)>();
        try
        {
            foreach (var loop in groups)
            {
                token.ThrowIfCancellationRequested();
                var first = loop.First().Row.Identity;
                var loopEdges = new List<Shape>();
                int ordinal = 0;
                foreach (var item in loop)
                {
                    var id = item.Row.Identity;
                    if (id.OrderedOrdinal != ordinal++ || id.WirePath != first.WirePath ||
                        id.WireShapeIdentity != first.WireShapeIdentity || id.IsOuter != first.IsOuter ||
                        id.NativeWireOrientation != first.NativeWireOrientation || id.IsSeam || id.IsDegenerate)
                        throw new InvalidDataException("Projected domain changed complete original loop identity/order.");
                    var edge = OriginalProjectedFiniteEdge93.Create(source, projection, item.Index, plane, direction, token);
                    edges.Add((edge, projection.Occurrences[item.Index]));
                    loopEdges.Add(edge);
                }
                var wire = ShapeFactory.CreateWire(loopEdges);
                try
                {
                    if (!wire.GetValidationReport(true, true).IsValid)
                        throw new InvalidDataException("Complete projected material wire is invalid.");
                    ConfirmMembers(wire, edges.TakeLast(loopEdges.Count).ToArray(), token);
                    wires.Add((first.IsOuter, wire));
                }
                catch { wire.Dispose(); throw; }
            }
            token.ThrowIfCancellationRequested();
            var result = NativePlanarFaces.Create(wires.Single(wire => wire.Outer).Wire,
                wires.Where(wire => !wire.Outer).Select(wire => wire.Wire).ToArray());
            try
            {
                if (result.Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE || !result.GetValidationReport(true, true).IsValid ||
                    !result.GetSelfInterferenceReport().IsClear || result.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE) != wires.Count)
                    throw new InvalidDataException("Complete projected outer/hole face is invalid or lost a loop.");
                ConfirmMembers(result, edges, token);
                ConfirmLoops(result, edges, token);
                if (!graphBefore.SequenceEqual(BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes()) ||
                    !faceBefore.SequenceEqual(BrepReferenceSnapshot.Capture(exactFaceMember).CopyBrepBytes()))
                    throw new InvalidDataException("Finite projected domain construction changed its original graph/member.");
                token.ThrowIfCancellationRequested();
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        finally
        {
            foreach (var wire in wires) wire.Wire.Dispose();
            foreach (var edge in edges) edge.Edge.Dispose();
        }
    }

    private static void ConfirmMembers(Shape built, IReadOnlyList<(Shape Edge, OriginalProjectedBoundaryOccurrence Row)> expected,
        CancellationToken token)
    {
        var actual = built.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            if (actual.Length != expected.Count)
                throw new InvalidDataException("Finite projected construction lost or added an edge.");
            var required = expected.Select(item => OriginalProjectedFiniteEdge93.CertifiedRepresentation(item.Row)).ToHashSet(StringComparer.Ordinal);
            if (required.Count != expected.Count)
                throw new InvalidDataException("Projected domain has ambiguous identical complete edge representations.");
            foreach (var edge in actual)
            {
                token.ThrowIfCancellationRequested();
                if (!required.Remove(OriginalProjectedFiniteEdge93.ActualRepresentation(edge)))
                    throw new InvalidDataException("Finite projected construction changed or duplicated a complete certified edge representation.");
            }
            if (required.Count != 0) throw new InvalidDataException("Finite projected construction omitted a complete certified edge.");
        }
        finally { foreach (var edge in actual) edge.Dispose(); }
    }

    private static void ConfirmLoops(Shape face, IReadOnlyList<(Shape Edge, OriginalProjectedBoundaryOccurrence Row)> expected,
        CancellationToken token)
    {
        static string LoopKey(IEnumerable<string> rows) => string.Join(";", rows.Order(StringComparer.Ordinal));
        var required = expected.GroupBy(item => item.Row.Source.Identity.LoopIndex)
            .Select(loop => LoopKey(loop.Select(item => OriginalProjectedFiniteEdge93.CertifiedRepresentation(item.Row))))
            .ToHashSet(StringComparer.Ordinal);
        var actual = face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
        try
        {
            if (actual.Length != required.Count) throw new InvalidDataException("Projected face changed complete loop inventory.");
            foreach (var wire in actual)
            {
                token.ThrowIfCancellationRequested();
                var members = wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
                try
                {
                    var key = LoopKey(members.Select(OriginalProjectedFiniteEdge93.ActualRepresentation));
                    if (!required.Remove(key)) throw new InvalidDataException("Projected face regrouped or duplicated a complete boundary loop.");
                }
                finally { foreach (var edge in members) edge.Dispose(); }
            }
            if (required.Count != 0) throw new InvalidDataException("Projected face omitted a complete boundary loop.");
        }
        finally { foreach (var wire in actual) wire.Dispose(); }
    }
}
