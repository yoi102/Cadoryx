using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.BoundaryProjection;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Draft native material-domain input. A projected face is not by itself
// evidence of From/Until order, profile coverage, result history or CAD state.
internal static class CertifiedProjectedFace91
{
    public static Shape Create(Shape original,Axis3 plane,Direction3d direction,CancellationToken token=default,Shape? originalGraph=null)
    {
        ArgumentNullException.ThrowIfNull(original);token.ThrowIfCancellationRequested();
        byte[] before=BrepReferenceSnapshot.Capture(original).CopyBrepBytes();
        byte[]? graphBefore=originalGraph is null?null:BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes();
        using var owner=originalGraph is null?DirectionalBoundaryProjections.Project(original,plane,direction):
            DirectionalBoundaryProjections.ProjectInContext(originalGraph,original,plane,direction);
        var certificates=DirectionalBoundaryCoefficientCertificate91.CertifyOwnedProjection(owner,plane,direction,token);
        if(owner.Occurrences.Count!=certificates.Count)
            throw new InvalidDataException("Projected material occurrence inventory changed.");
        var context=originalGraph is null?null:owner.GetContextSnapshot();
        var wires=new List<(bool Outer,Shape Wire)>();
        try
        {
            foreach(var loop in owner.Occurrences.Select((o,i)=>(Occurrence:o,Index:i)).GroupBy(x=>x.Occurrence.LoopIndex))
            {
                var edges=new List<Shape>();
                try
                {
                    int ordinal=0;
                    foreach(var item in loop)
                    {
                        token.ThrowIfCancellationRequested();var o=item.Occurrence;
                        if(o.OriginalOrdinal!=ordinal++||o.IsSeam||o.IsDegenerate||
                            !Same(o,certificates[item.Index].Occurrence))
                            throw new InvalidDataException("Original material loop order or occurrence identity changed.");
                        using var curve=owner.CopyCurve(item.Index);
                        using var builder=new global::OCCT.BRepBuilderAPI_MakeEdge(curve,o.OriginalFirst,o.OriginalLast);
                        if(!builder.IsDone()||builder.Error()!=global::OCCT.BRepBuilderAPI_EdgeError.BRepBuilderAPI_EdgeDone)
                            throw new InvalidDataException($"Projected finite edge failed: {builder.Error()}.");
                        using var edge=builder.Shape();
                        if(edge.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)throw new InvalidDataException("Projected curve did not construct an edge.");
                        edges.Add(NativeTopologyEditing.WithOrientation(edge,o.OriginalOrientation));
                    }
                    token.ThrowIfCancellationRequested();
                    using var projectedWireMaker=new global::OCCT.BRepBuilderAPI_MakeWire();
                    foreach(var edge in edges)
                    {
                        using var typedEdge=global::OCCT.TopoDSFunctions.Edge(edge);
                        projectedWireMaker.Add(typedEdge);
                    }
                    var wire=projectedWireMaker.Wire();
                    try
                    {
                        if(!wire.GetValidationReport(true,true).IsValid||
                            wire.GetTopologySummary().UniqueCounts.EdgeCount!=edges.Count)
                            throw new InvalidDataException("Complete projected wire is invalid or lost original occurrences.");
                        wires.Add((loop.First().Occurrence.IsOuter,wire));
                    }
                    catch{wire?.Dispose();throw;}
                }
                finally{foreach(var edge in edges)edge?.Dispose();}
            }
            if(wires.Count(w=>w.Outer)!=1)throw new InvalidDataException("Material needs exactly one explicit original outer loop.");
            token.ThrowIfCancellationRequested();
            var result=NativePlanarFaces.Create(wires.Single(w=>w.Outer).Wire,wires.Where(w=>!w.Outer).Select(w=>w.Wire).ToArray());
            try
            {
                if(!result.GetValidationReport(true,true).IsValid||!result.GetSelfInterferenceReport().IsClear)
                    throw new InvalidDataException("Projected complete outer/hole material is invalid or self-interfering.");
                if(!before.SequenceEqual(BrepReferenceSnapshot.Capture(original).CopyBrepBytes()))
                    throw new InvalidDataException("Projection changed the original finite face.");
                if(originalGraph is not null)
                {
                    if(!graphBefore!.SequenceEqual(BrepReferenceSnapshot.Capture(originalGraph).CopyBrepBytes()))
                        throw new InvalidDataException("Projection changed the complete original material context.");
                    if(!context!.NativeValues.SequenceEqual(owner.GetContextSnapshot().NativeValues))
                        throw new InvalidDataException("The independent original context ledger changed during material construction.");
                }
                token.ThrowIfCancellationRequested();return result;
            }
            catch{result?.Dispose();throw;}
        }
        finally{foreach(var item in wires)item.Wire.Dispose();}
    }
    private static bool Same(DirectionalBoundaryOccurrence a,DirectionalBoundaryOccurrence b)=>
        a.LoopIndex==b.LoopIndex&&a.OriginalOrdinal==b.OriginalOrdinal&&a.IsOuter==b.IsOuter&&
        a.OriginalOrientation==b.OriginalOrientation&&a.IsSeam==b.IsSeam&&a.IsDegenerate==b.IsDegenerate&&
        a.OriginalCurveType==b.OriginalCurveType&&a.OriginalFirst==b.OriginalFirst&&a.OriginalLast==b.OriginalLast&&
        a.OriginalFaceOrientation==b.OriginalFaceOrientation&&a.OriginalWireOrientation==b.OriginalWireOrientation&&
        a.OriginalLocation.SequenceEqual(b.OriginalLocation);
}
