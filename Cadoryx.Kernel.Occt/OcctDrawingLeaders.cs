using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-10: the ends of sheet notes' leaders on the BRep. A click on a view is a line through the body along the view's
/// direction: on a drawn line the leader ends on the front-most edge within reach of it, at its vertex when one is within reach,
/// else on the face whose outline was drawn there; within the view it ends where the line first meets a face; on a section's
/// cut it ends on the face nearest the point of the cutting plane. The point is kept as the fractions of the edge's or face's
/// parameter ranges and evaluated on the BRep, here and at every refresh; a face's point must lie within the face.
/// </summary>
public sealed partial class OcctGeometryKernel : IDrawingLeaderResolver
{
    public async Task<DrawingLeaderPick?> PickDrawingLeaderEndAsync(DocumentSnapshot document,DrawingSource source,Vector3d origin,Vector3d direction,
        double reachMm,DrawingLeaderPickMode mode,IAssetStore assets,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        static bool Finite(Vector3d v)=>double.IsFinite(v.X)&&double.IsFinite(v.Y)&&double.IsFinite(v.Z)&&Math.Abs(v.X)<=1e9&&Math.Abs(v.Y)<=1e9&&Math.Abs(v.Z)<=1e9;
        if(!Enum.IsDefined(mode)||!double.IsFinite(reachMm)||reachMm<=0||reachMm>1e6||!Finite(origin)||!Finite(direction)||Math.Abs(direction.Length-1)>1e-6)
            throw CadMessage.Failure("Kernel.LeaderPickInvalid","Invalid leader pick.");
        var occurrence=document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(source.Path));
        if(occurrence is null||document.Definitions.GetValueOrDefault(occurrence.DefinitionId) is not PartDefinition part||!part.Bodies.Contains(source.Body)||
           !document.Bodies.TryGetValue(source.Body,out var body)||body.Geometry.Revision!=source.Revision||body.Geometry.AssetId!=source.Asset||
           body.Producer!=source.Feature||body.Geometry.Kind==BodyKind.Empty)
            throw CadMessage.Failure("Kernel.LeaderSourceChanged","The part drawn in this view has changed; refresh the drawing first.");
        using var hold=assets.Acquire(body.Geometry.AssetId);
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);using var map=TopologySnapshot.Create(shape);
            using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(shape,members);
            if(members.Extent()!=map.Topology.Count)throw CadMessage.Failure("Kernel.LeaderTopologyUnreadable","The body's topology could not be read consistently.");
            var faces=new List<(int Index,Shape Shape)>();var edges=new List<(int Index,Shape Shape)>();
            try
            {
                for(int i=1;i<=members.Extent();i++)
                {
                    var member=members.FindKey(i);var kind=member.ShapeType();
                    if(kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)faces.Add((i-1,member));
                    else if(kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)edges.Add((i-1,member));
                    else member.Dispose();
                }
                var bounds=shape.GetBoundingBox();
                var centre=new Vector3d((bounds.Minimum.X+bounds.Maximum.X)/2,(bounds.Minimum.Y+bounds.Maximum.Y)/2,(bounds.Minimum.Z+bounds.Maximum.Z)/2);
                double size=Math.Max(1,bounds.Minimum.DistanceTo(bounds.Maximum));
                double Depth(Vector3d p)=>(p-origin).Dot(direction);
                double Off(Vector3d p){var d=p-origin;return(d-direction*d.Dot(direction)).Length;}
                (int Index,DrawingLeaderEnd End,double U,double V,double Depth)? found=null;
                if(mode==DrawingLeaderPickMode.Cut)
                {
                    using var at=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(at);using var point=maker.Shape();
                    double nearest=reachMm;
                    foreach(var face in faces)
                    {
                        token.ThrowIfCancellationRequested();
                        using var query=new global::OCCT.BRepExtrema_DistShapeShape(point,face.Shape);
                        if(!query.IsDone()||query.NbSolution()<1||query.Value()>nearest)continue;
                        using var on=query.PointOnShape2(1);
                        if(FaceFractions(face.Shape,new(on.X(),on.Y(),on.Z())) is not {} uv)continue;
                        nearest=query.Value();found=(face.Index,DrawingLeaderEnd.Face,uv.U,uv.V,-nearest);
                    }
                }
                else
                {
                    double t=(centre-origin).Dot(direction),span=size+1;
                    var a=origin+direction*(t-span);var b=origin+direction*(t+span);
                    using var pa=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z);using var pb=new global::OCCT.gp_Pnt(b.X,b.Y,b.Z);
                    using var lineMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(pa,pb);
                    if(!lineMaker.IsDone())throw CadMessage.Failure("Kernel.LeaderPickInvalid","Invalid leader pick.");
                    using var line=lineMaker.Edge();
                    if(mode==DrawingLeaderPickMode.Line)
                    {
                        (int Index,DrawingLeaderEnd End,double U,double Depth)? edge=null,vertex=null;
                        foreach(var candidate in edges)
                        {
                            token.ThrowIfCancellationRequested();
                            EdgeGeometry curve;
                            try{curve=candidate.Shape.GetEdgeCurveSnapshot();}
                            catch(Exception error) when(error is GeometryInspectionException or ArgumentException||error.Data["OCCT.Native.StandardFailure"] is true){continue;}
                            double range=curve.LastParameter-curve.FirstParameter;if(!(range>0))continue;
                            using var query=new global::OCCT.BRepExtrema_DistShapeShape(line,candidate.Shape);
                            if(!query.IsDone()||query.NbSolution()<1||query.Value()>reachMm)continue;
                            for(int s=1;s<=query.NbSolution();s++)
                            {
                                using var on=query.PointOnShape2(s);var p=new Vector3d(on.X(),on.Y(),on.Z());
                                double parameter;
                                if(query.SupportTypeShape2(s)==global::OCCT.BRepExtrema_SupportType.BRepExtrema_IsOnEdge){parameter=0;query.ParOnEdgeS2(s,ref parameter);}
                                else parameter=(p-P(curve.StartPoint)).Length<=(p-P(curve.EndPoint)).Length?curve.FirstParameter:curve.LastParameter;
                                double u=Math.Clamp((parameter-curve.FirstParameter)/range,0,1);
                                if(edge is not {} e||Depth(p)>e.Depth+1e-9)edge=(candidate.Index,DrawingLeaderEnd.Edge,u,Depth(p));
                            }
                            foreach(var (end,u) in new[]{(P(curve.StartPoint),0d),(P(curve.EndPoint),1d)})
                                if(Off(end)<=reachMm&&(vertex is not {} v||Depth(end)>v.Depth+1e-9))vertex=(candidate.Index,DrawingLeaderEnd.Vertex,u,Depth(end));
                        }
                        if((vertex??edge) is {} chosen)found=(chosen.Index,chosen.End,chosen.U,0,chosen.Depth);
                    }
                    if(found is null)
                    {
                        // Within the view, or the outline of a round face (no edge is drawn there): the front-most face the line meets.
                        double tolerance=mode==DrawingLeaderPickMode.Area?Math.Max(1e-7,1e-9*size):reachMm;
                        (int Index,Vector3d Point,double Depth)? front=null;
                        foreach(var face in faces)
                        {
                            token.ThrowIfCancellationRequested();
                            using var query=new global::OCCT.BRepExtrema_DistShapeShape(line,face.Shape);
                            if(!query.IsDone()||query.NbSolution()<1||query.Value()>tolerance)continue;
                            for(int s=1;s<=query.NbSolution();s++)
                            {
                                using var on=query.PointOnShape2(s);var p=new Vector3d(on.X(),on.Y(),on.Z());
                                if(front is not {} f||Depth(p)>f.Depth+1e-9)front=(face.Index,p,Depth(p));
                            }
                        }
                        if(front is {} hit&&FaceFractions(faces.First(f=>f.Index==hit.Index).Shape,hit.Point) is {} uv)
                            found=(hit.Index,DrawingLeaderEnd.Face,uv.U,uv.V,hit.Depth);
                    }
                }
                if(found is not {} result)return null;
                var target=BuildDrawingAttachment(document.Id,source.Path,occurrence.DefinitionId,body.Id,body.Producer,body.Geometry,map,result.Index,token);
                using var selected=map.CopySubshape(map.Select(result.Index));
                var exact=LeaderPoint(selected,result.End,result.U,result.V);
                return new DrawingLeaderPick(target,result.End,result.U,result.V,exact,mode==DrawingLeaderPickMode.Cut?result.Depth:Depth(exact));
            }
            finally
            {
                foreach(var face in faces)face.Shape.Dispose();
                foreach(var edge in edges)edge.Shape.Dispose();
            }
        },token).ConfigureAwait(false);
    }

    public async Task<Vector3d> EvaluateDrawingLeaderEndAsync(DocumentSnapshot document,DrawingTopologyReference target,DrawingLeaderEnd end,double u,double v,
        IAssetStore assets,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(!Enum.IsDefined(end)||!double.IsFinite(u)||!double.IsFinite(v)||u is <0 or >1||v is <0 or >1||(end==DrawingLeaderEnd.Face)!=(target.Kind==Cadoryx.Db.History.TopologyKind.Face))
            throw CadMessage.Failure("Kernel.LeaderPickInvalid","Invalid leader pick.");
        if(!document.Bodies.TryGetValue(target.BodyId,out var body)||body.Geometry.Revision!=target.Revision||body.Geometry.AssetId!=target.Asset)
            throw CadMessage.Failure("Kernel.LeaderTargetChanged","The geometry this leader ends on has changed.");
        using var hold=assets.Acquire(body.Geometry.AssetId);
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);using var map=TopologySnapshot.Create(shape);
            if(map.Fingerprint!=target.Fingerprint||target.FullTopologyIndex>=map.Topology.Count||
               map.Topology[target.FullTopologyIndex].Kind!=(end==DrawingLeaderEnd.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
                throw CadMessage.Failure("Kernel.LeaderTargetChanged","The geometry this leader ends on has changed.");
            using var selected=map.CopySubshape(map.Select(target.FullTopologyIndex));
            return LeaderPoint(selected,end,u,v);
        },token).ConfigureAwait(false);
    }

    /// <summary>The point of a leader's end on its edge or face; a face's point must lie within the face.</summary>
    private static Vector3d LeaderPoint(Shape member,DrawingLeaderEnd end,double u,double v)
    {
        if(end==DrawingLeaderEnd.Face)
        {
            var surface=member.GetFaceSurfaceSnapshot();
            var at=member.EvaluateFace(surface.FirstUParameter+u*(surface.LastUParameter-surface.FirstUParameter),
                surface.FirstVParameter+v*(surface.LastVParameter-surface.FirstVParameter)).Point;
            var hits=SurfaceModeling.ProjectPoint(member,at,limitToFace:true);
            if(!hits.Any(h=>h.Distance<=1e-6))throw CadMessage.Failure("Kernel.LeaderPointOffFace","The leader's point is not on its face.");
            return P(at);
        }
        var curve=member.GetEdgeCurveSnapshot();
        if(end==DrawingLeaderEnd.Vertex)return P(u==0?curve.StartPoint:curve.EndPoint);
        return P(member.EvaluateEdge(curve.FirstParameter+u*(curve.LastParameter-curve.FirstParameter)).Point);
    }

    /// <summary>The fractions of a face's parameter ranges at a point of it, or null when the point is not within the face.</summary>
    private static (double U,double V)? FaceFractions(Shape face,Vector3d point)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        double du=surface.LastUParameter-surface.FirstUParameter,dv=surface.LastVParameter-surface.FirstVParameter;
        if(!(du>0)||!(dv>0)||!double.IsFinite(du)||!double.IsFinite(dv))return null;
        var hits=SurfaceModeling.ProjectPoint(face,new(point.X,point.Y,point.Z),limitToFace:true);
        if(hits.Count==0||hits[0].Distance>1e-6*Math.Max(1,point.Length))return null;
        return(Math.Clamp((hits[0].Uv.X-surface.FirstUParameter)/du,0,1),Math.Clamp((hits[0].Uv.Y-surface.FirstVParameter)/dv,0,1));
    }
}
