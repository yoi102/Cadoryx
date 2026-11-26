using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>Replace face: a solid face is swapped for another body's surface, the solid being extended up to it or cut back to it.</summary>
public sealed partial class OcctGeometryKernel
{
    /// <summary>
    /// The face is first swept far along its outward normal and fused on, so the solid reaches past the replacement surface; the result
    /// is split by the replacement sheet and only the pieces behind the sheet (seen along the face normal) are kept. The replacement
    /// must cover the face completely, otherwise the swept material is not separated and the edit is refused.
    /// </summary>
    private static Shape ReplaceFace(Shape solid,Shape replacement,int faceIndex,List<CadDiagnostic> diagnostics,CancellationToken token)
    {using var mapped=ReplaceFaceMapped(solid,replacement,faceIndex,diagnostics,token);return new Shape(mapped.Shape);}
    /// <summary>
    /// The same edit with the records of the fuse, of the split, of the pieces kept, of the fuse of those pieces and of the unification. The swept
    /// material is the edit's own tool and has no record as a source; the replacement sheet's faces follow the split.
    /// </summary>
    private static MappedShape ReplaceFaceMapped(Shape solid,Shape replacement,int faceIndex,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(solid,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.ReplaceFaceNeedsSolid","Replace face needs one solid as the first body.");
        if(Count(replacement,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0||Count(replacement,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)==0)
            throw CadMessage.Failure("Kernel.ReplacementMustBeSheet","The replacement must be a sheet (surface body).");
        using var adjacency=solid.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int count=adjacency.Ancestors.Count;
        if(faceIndex>=count)throw CadMessage.Failure("Kernel.ReplaceFaceIndexRange",$"The solid has {count} faces; choose 0 to {count-1}, or −1 for the face nearest to the replacement.",count,count-1);
        int chosen=faceIndex;
        if(chosen<0)
        {
            var distances=new double[count];
            for(int f=0;f<count;f++)
            {
                using var query=new global::OCCT.BRepExtrema_DistShapeShape(adjacency.Ancestors[f],replacement);
                distances[f]=query.IsDone()&&query.NbSolution()>0?query.Value():double.PositiveInfinity;
            }
            // The face meant is the one the replacement faces: among the faces whose normals are (nearly) best aligned with the sheet's,
            // the nearest. A sheet cutting through the side walls is near them, but they are not what it replaces.
            var sheetFaces=replacement.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            try
            {
                var sheetNormal=SurfaceModeling.Evaluate(sheetFaces[0],new(0.5,0.5),normalized:true).Normal is {} sn?V(sn).Normalized():Vector3d.UnitZ;
                var alignment=new double[count];
                for(int f=0;f<count;f++)
                {
                    var fn=SurfaceModeling.Evaluate(adjacency.Ancestors[f],new(0.5,0.5),normalized:true).Normal;
                    alignment[f]=fn is {} v?Math.Abs(V(v).Normalized().Dot(sheetNormal)):0;
                }
                double top=alignment.Max(),nearest=double.PositiveInfinity;
                for(int f=0;f<count;f++)
                    if(alignment[f]>=top-0.05&&double.IsFinite(distances[f])&&distances[f]<nearest-1e-9){nearest=distances[f];chosen=f;}
            }
            finally{foreach(var sheetFace in sheetFaces)sheetFace.Dispose();}
            if(chosen<0)throw CadMessage.Failure("Kernel.NoFaceNearReplacement","No face of the solid is near the replacement surface.");
        }
        var face=adjacency.Ancestors[chosen];
        var center=SurfaceModeling.Evaluate(face,new(0.5,0.5),normalized:true);
        var normal=center.Normal is {} n?V(n).Normalized():throw CadMessage.Failure("Kernel.FaceHasNoNormal","The face has no normal.");
        var box=solid.GetBoundingBox();var other=replacement.GetBoundingBox();
        double reach=2*Math.Sqrt(Math.Pow(Math.Max(box.Maximum.X,other.Maximum.X)-Math.Min(box.Minimum.X,other.Minimum.X),2)+
            Math.Pow(Math.Max(box.Maximum.Y,other.Maximum.Y)-Math.Min(box.Minimum.Y,other.Minimum.Y),2)+
            Math.Pow(Math.Max(box.Maximum.Z,other.Maximum.Z)-Math.Min(box.Minimum.Z,other.Minimum.Z),2))+1;
        token.ThrowIfCancellationRequested();
        using var sweepVector=new global::OCCT.gp_Vec(normal.X*reach,normal.Y*reach,normal.Z*reach);
        using var sweep=face.Extrude(sweepVector);
        using var grown=NativeHistoryOperations.Boolean(TopologyBooleanOperation.Fuse,solid,sweep,out var fuse);HistoryStep? history=fuse;
        var tools=replacement.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            using var split=NativeHistoryOperations.Split([grown],tools,out var splitting);history=history.Then(splitting);
            var pieces=split.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
            try
            {
                if(pieces.Length<2)throw CadMessage.Failure("Kernel.ReplacementDoesNotCrossFace","The replacement surface does not cut across the face; extend it so it covers the whole face.");
                var kept=new List<Shape>();int removed=0;
                foreach(var piece in pieces)
                {
                    token.ThrowIfCancellationRequested();
                    var properties=piece.InspectVolumeProperties();if(properties.Mass<=1e-9)continue;
                    var p=properties.CenterOfMass;
                    // Side of the replacement the piece lies on, measured along the face normal: behind (negative) is kept.
                    double best=double.PositiveInfinity,side=0;
                    foreach(var tool in tools)
                    {
                        var hits=SurfaceModeling.ProjectPoint(tool,p,false);if(hits.Count==0)continue;
                        var hit=hits.MinBy(h=>h.Distance);if(hit.Distance>=best)continue;
                        best=hit.Distance;side=(p.X-hit.Point.X)*normal.X+(p.Y-hit.Point.Y)*normal.Y+(p.Z-hit.Point.Z)*normal.Z;
                    }
                    if(!double.IsFinite(best))throw CadMessage.Failure("Kernel.SolidPieceNotLocated","A piece of the solid cannot be located against the replacement surface.");
                    if(side<0)kept.Add(piece);else removed++;
                }
                if(kept.Count==0||removed==0)throw CadMessage.Failure("Kernel.ReplaceRemovesAllOrNothing","Replacing the face would remove the whole solid or nothing; check the replacement surface.");
                using(var builder=new global::OCCT.BRep_Builder())using(var compound=new global::OCCT.TopoDS_Compound())
                {builder.MakeCompound(compound);foreach(var piece in kept)builder.Add(compound,piece);history=history.Then(HistoryStep.Keeping(compound));}
                var result=kept[0].Clone();
                try
                {
                    foreach(var piece in kept.Skip(1)){var fused=NativeHistoryOperations.Boolean(TopologyBooleanOperation.Fuse,result,piece,out var fusing);history=history.Then(fusing);result.Dispose();result=fused;}
                    var unified=NativeHistoryOperations.Unify(result,true,true,out var unifying);history=history.Then(unifying);result.Dispose();result=unified;
                    if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.ReplaceSplitsSolid","Replacing the face would split the solid into several pieces.");
                    double before=solid.InspectVolumeProperties().Mass,after=result.InspectVolumeProperties().Mass;
                    diagnostics.Add(new("SURFACE.REPLACE",FormattableString.Invariant($"Replaced face {chosen} by the sheet surface; volume {before:0.###} → {after:0.###} mm³.")));
                    var traced=history.Map(result);history=null;return traced;
                }
                catch{result.Dispose();throw;}
            }
            finally{foreach(var piece in pieces)piece.Dispose();}
        }
        finally{foreach(var tool in tools)tool.Dispose();history?.Dispose();}
    }
}
