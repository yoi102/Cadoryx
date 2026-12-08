using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// The hole a fastener is put in (2026-12-09, A5): the manufacturing hole inspection proves the hole from its clicked wall (complete, inward,
/// with its counterbore or countersink), and the end it is entered from is the one nearer the click when it is open at both ends. The face
/// the part sits on is the one flat face of the hole's faces through the centre of that end, facing out of the hole.
/// </summary>
public sealed partial class OcctGeometryKernel : IAssemblyHoleReader
{
    public Task<AssemblyHole> ReadAssemblyHoleAsync(DocumentSnapshot document,OccurrencePath path,BodyId bodyId,int fullTopologyIndex,string fingerprint,
        Vector3d localClick,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        var occurrence=document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(path))??
            throw CadMessage.Failure("Kernel.AssemblyInstancePathGone","The selected instance path no longer exists.");
        if(document.Definitions[occurrence.DefinitionId] is not PartDefinition part||!part.Bodies.Contains(bodyId)||!document.Bodies.TryGetValue(bodyId,out var body))
            throw CadMessage.Failure("Kernel.AssemblyBodyNotInDefinition","The selected body is not in this instance definition.");
        using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);
        using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count)
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        if(map.Topology[fullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            throw CadMessage.Failure("Kernel.AssemblyHoleClickWall","Click the round wall of the hole.");
        var hole=NativeHoleInspector.Inspect(shape,fullTopologyIndex,token);
        Vector3d V(NativeHoleInspector.Point p)=>new(p.X,p.Y,p.Z);
        var opening=V(hole.Entry);var inward=V(hole.Direction).Normalized();var far=opening+inward*hole.Depth;
        // A hole open at both ends is entered from the end of the clicked shaft nearer the click (the shaft of a counterbored or
        // countersunk hole starts at the head's depth); a blind hole from its opening.
        bool fromFar=hole.Through&&(localClick-opening).Dot(inward)>(hole.HeadDepth+hole.Depth)/2;
        Vector3d seat;
        if(fromFar){seat=far;inward=inward*-1;}
        else
        {
            if(hole.Head==2)throw CadMessage.Failure("Kernel.AssemblyHoleCountersunk","The hole is countersunk at this end: a hex head, a nut or a washer cannot sit in it.");
            seat=opening+inward*(hole.Head==1?hole.HeadDepth:0);
        }
        // The part sits on the flat face through the centre of that end whose outward normal leaves the hole.
        var seats=new List<int>();
        foreach(int index in hole.Faces)
        {
            if(index==fullTopologyIndex)continue;
            using var face=map.CopySubshape(map.Select(index));var surface=face.GetFaceSurfaceSnapshot();
            if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)continue;
            var at=face.EvaluateFace(Mid(surface.FirstUParameter,surface.LastUParameter),Mid(surface.FirstVParameter,surface.LastVParameter));
            var normal=P(at.Normal).Normalized();
            if(Math.Abs((seat-P(at.Point)).Dot(normal))<1e-6&&normal.Dot(inward)<-1+1e-9)seats.Add(index);
        }
        if(seats.Count!=1)throw CadMessage.Failure("Kernel.AssemblyHoleNoFlatSeat","The hole does not open onto one flat face at this end; the part cannot be seated on it.");
        token.ThrowIfCancellationRequested();
        return new AssemblyHole(fullTopologyIndex,seats[0],seat,inward,hole.Diameter,hole.Through,!fromFar&&hole.Head==1);
    },token);

    /// <summary>
    /// A fastener's underside and round datum, by the same proofs the datum resolver takes: the shank of a bolt is a cylinder, and the
    /// bore of an extruded nut or washer a face swept from an exact circle along its axis (its rims are fitted curves, which are no datum).
    /// </summary>
    public Task<FastenerSeat> ReadFastenerSeatAsync(GeometryAssetRef body,double radiusMm,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        using var shape=OcctGeometryBridge.ReadShape(body,assets);using var map=TopologySnapshot.Create(shape);
        var undersides=new List<int>();var rounds=new List<int>();
        foreach(var item in map.Topology.Where(i=>i.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var face=map.CopySubshape(item.Selection);var surface=face.GetFaceSurfaceSnapshot();
                var type=surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion?Swept(face,surface):surface.SurfaceType;
                if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
                {
                    var at=face.EvaluateFace(Mid(surface.FirstUParameter,surface.LastUParameter),Mid(surface.FirstVParameter,surface.LastVParameter));
                    if(Math.Abs(at.Point.Z)<1e-6&&P(at.Normal).Normalized().Z<-1+1e-9)undersides.Add(item.Selection.Index);
                }
                else if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder&&surface.LastUParameter-surface.FirstUParameter>=0.1)
                {
                    double span=surface.LastUParameter-surface.FirstUParameter,v=Mid(surface.FirstVParameter,surface.LastVParameter);
                    var (center,axis,radius)=Circle(P(face.EvaluateFace(surface.FirstUParameter+span*.2,v).Point),P(face.EvaluateFace(surface.FirstUParameter+span*.5,v).Point),
                        P(face.EvaluateFace(surface.FirstUParameter+span*.8,v).Point));
                    if(Math.Abs(center.X)<1e-6&&Math.Abs(center.Y)<1e-6&&Math.Abs(Math.Abs(axis.Z)-1)<1e-9&&Math.Abs(radius-radiusMm)<1e-6)rounds.Add(item.Selection.Index);
                }
            }
            // A face no circle can be fitted to is neither of these.
            catch(CadValidationException){}
        }
        if(undersides.Count!=1||rounds.Count!=1)
            throw CadMessage.Failure("Kernel.FastenerSeatNotFound","The underside and the round face of the part were not found exactly once.");
        return new FastenerSeat(undersides[0],rounds[0],map.Fingerprint);
    },token);
}
