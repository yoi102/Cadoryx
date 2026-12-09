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
/// the part sits on is the one flat face of the hole's faces through the centre of that end, facing out of the hole. A clicked rim (the
/// circular edge of an end) stands for its hole, entered from that end.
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
        var kind=map.Topology[fullTopologyIndex].Kind;
        if(kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
            throw CadMessage.Failure("Kernel.AssemblyHoleClickWall","Click the round wall of the hole or one of its rims.");
        int wall=fullTopologyIndex;
        if(kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)(wall,localClick)=RimOf(shape,map,fullTopologyIndex,token);
        var hole=NativeHoleInspector.Inspect(shape,wall,token);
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
            if(index==wall)continue;
            using var face=map.CopySubshape(map.Select(index));var surface=face.GetFaceSurfaceSnapshot();
            if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)continue;
            var at=face.EvaluateFace(Mid(surface.FirstUParameter,surface.LastUParameter),Mid(surface.FirstVParameter,surface.LastVParameter));
            var normal=P(at.Normal).Normalized();
            if(Math.Abs((seat-P(at.Point)).Dot(normal))<1e-6&&normal.Dot(inward)<-1+1e-9)seats.Add(index);
        }
        if(seats.Count!=1)throw CadMessage.Failure("Kernel.AssemblyHoleNoFlatSeat","The hole does not open onto one flat face at this end; the part cannot be seated on it.");
        token.ThrowIfCancellationRequested();
        return new AssemblyHole(wall,seats[0],seat,inward,hole.Diameter,hole.Through,!fromFar&&hole.Head==1);
    },token);

    /// <summary>
    /// The hole a clicked rim belongs to (2026-12-09, A5): its shaft, and the middle of the rim, which stands for the click, so that the
    /// rim decides the end the part goes in from. The rim may be the top or bottom of the shaft, the mouth of a counterbore or a
    /// countersink, or the edge where a counterbore's floor meets the shaft; the hole is the one whose faces (its shaft, its recess and
    /// the faces round its ends, as the hole inspection proves them) hold both faces of the rim. Only round faces whose axis line,
    /// through the rim's centre along its normal, crosses their box are inspected.
    /// </summary>
    private static (int Wall,Vector3d Middle) RimOf(global::OCCT.TopoDS_Shape shape,TopologySnapshot map,int edgeIndex,CancellationToken token)
    {
        var refused=CadMessage.Failure("Kernel.AssemblyHoleRimNotOfHole","The clicked edge is not a rim of one hole.");
        using var edge=map.CopySubshape(map.Select(edgeIndex));var range=edge.GetEdgeCurveSnapshot();
        if(!double.IsFinite(range.FirstParameter)||!double.IsFinite(range.LastParameter)||range.LastParameter-range.FirstParameter<=1e-9)throw refused;
        double span=range.LastParameter-range.FirstParameter;
        Vector3d At(double t)=>P(edge.EvaluateEdge(range.FirstParameter+span*t).Point);
        Vector3d center,axis;
        try{(center,axis,_)=Circle(At(.2),At(.5),At(.8));}
        catch(CadValidationException){throw refused;}
        var middle=At(.5);
        // The two faces of the rim, by their indices in the exact map.
        using var adjacency=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var sides=new HashSet<int>();
        for(int item=0;item<adjacency.Items.Count;item++)
        {
            if(NativeTopologyEditing.FindTopologyIndex(shape,adjacency.Items[item])!=edgeIndex)continue;
            foreach(int face in adjacency.GetAncestorIndices(item).ToArray())sides.Add(NativeTopologyEditing.FindTopologyIndex(shape,adjacency.Ancestors[face]));
            break;
        }
        if(sides.Count!=2||sides.Contains(-1))throw refused;
        var walls=new HashSet<int>();
        foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            token.ThrowIfCancellationRequested();
            using var face=map.CopySubshape(item.Selection);
            if(face.GetFaceSurfaceSnapshot().SurfaceType is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion))continue;
            var box=face.GetBoundingBox();
            if(!Crosses(center,axis,P(box.Minimum),P(box.Maximum)))continue;
            NativeHoleInspector.Evidence hole;
            try{hole=NativeHoleInspector.Inspect(shape,item.Selection.Index,token);}
            catch(InvalidOperationException){continue;}
            if(sides.All(hole.Faces.Contains))walls.Add(hole.ShaftFace);
        }
        if(walls.Count!=1)throw refused;
        return (walls.Single(),middle);
    }
    /// <summary>Whether the line through <paramref name="point"/> along <paramref name="direction"/> crosses the box (slightly widened).</summary>
    private static bool Crosses(Vector3d point,Vector3d direction,Vector3d min,Vector3d max)
    {
        double from=double.NegativeInfinity,to=double.PositiveInfinity;
        double[] p=[point.X,point.Y,point.Z],d=[direction.X,direction.Y,direction.Z],lo=[min.X-1e-6,min.Y-1e-6,min.Z-1e-6],hi=[max.X+1e-6,max.Y+1e-6,max.Z+1e-6];
        for(int i=0;i<3;i++)
        {
            if(Math.Abs(d[i])<1e-12){if(p[i]<lo[i]||p[i]>hi[i])return false;continue;}
            double a=(lo[i]-p[i])/d[i],b=(hi[i]-p[i])/d[i];
            from=Math.Max(from,Math.Min(a,b));to=Math.Min(to,Math.Max(a,b));
        }
        return from<=to;
    }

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
