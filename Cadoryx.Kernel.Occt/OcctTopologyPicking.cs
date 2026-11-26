using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// The numbers the surface operations take, counted by the same code that evaluates them, so a member picked in a 3D view becomes exactly the
/// number the recipe stores.
/// </summary>
public sealed partial class OcctGeometryKernel:ITopologyPickReader
{
    public Task<PickNumbers> ReadNumbersAsync(GeometryAssetRef body,PickNumbering numbering,IAssetStore assets,CancellationToken token=default)
    {
        if(!Enum.IsDefined(numbering))throw new ArgumentOutOfRangeException(nameof(numbering));
        return Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(body,assets);using var map=TopologySnapshot.Create(shape);
            if(numbering==PickNumbering.FreeBoundariesByLength)
            {
                if(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw CadMessage.Failure("Kernel.FillNeedsOpenSheet","Fill needs an open sheet, not a solid.");
                var members=new List<int[]>();var wires=FreeBoundaryWires(shape,members);
                try
                {
                    // The same order as the fill: longest first, a stable sort of the wires as they were found.
                    var order=Enumerable.Range(0,wires.Length).OrderByDescending(i=>wires[i].InspectProperties(MassPropertyKind.Length).Mass).ToArray();
                    return new PickNumbers(map.Fingerprint,HistoryAdapterVersion,HistoryShapeKind.Edge,[..order.Select(i=>members[i].ToImmutableArray())]);
                }
                finally{foreach(var wire in wires)wire?.Dispose();}
            }
            if(numbering==PickNumbering.AllFaces)
                return new PickNumbers(map.Fingerprint,HistoryAdapterVersion,HistoryShapeKind.Face,
                    [..map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE).Select(t=>ImmutableArray.Create(t.Selection.Index))]);
            if(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
                throw numbering==PickNumbering.SolidFaces?CadMessage.Failure("Kernel.ReplaceFaceNeedsSolid","Replace face needs one solid as the first body."):CadMessage.Failure("Kernel.UnfoldNeedsOneSheetMetalSolid","Unfold needs one solid sheet-metal body.");
            using var adjacency=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            int count=adjacency.Ancestors.Count;
            var faces=Enumerable.Range(0,count);
            if(numbering==PickNumbering.PlanarFacesByArea)
            {
                if(count>4096)throw CadMessage.Failure("Kernel.UnfoldTooManyFaces","Unfold supports bodies of at most 4096 faces.");
                // As the unfold ranks its fixed face: the planar faces, largest area first, then in face order.
                var areas=new double[count];var planar=new bool[count];
                for(int f=0;f<count;f++)
                {
                    token.ThrowIfCancellationRequested();
                    using var face=global::OCCT.TopoDSFunctions.Face(adjacency.Ancestors[f]);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
                    planar[f]=surface.GetType()==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane;areas[f]=planar[f]?FaceArea(adjacency.Ancestors[f]):0;
                }
                faces=faces.Where(f=>planar[f]).OrderByDescending(f=>areas[f]).ThenBy(f=>f);
            }
            return new PickNumbers(map.Fingerprint,HistoryAdapterVersion,HistoryShapeKind.Face,
                [..faces.Select(f=>ImmutableArray.Create(NativeTopologyEditing.FindTopologyIndex(shape,adjacency.Ancestors[f])))]);
        },token);
    }

    public Task<ControlPointGrid> ReadControlPointsAsync(GeometryAssetRef body,int? face,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        using var shape=OcctGeometryBridge.ReadShape(body,assets);
        FreeformSurfaceDefinition definition;
        if(face is not {} index)
        {
            if(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw CadMessage.Failure("Kernel.DeformNeedsSheet","Deform edits an open sheet, not a solid.");
            var faces=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            try
            {
                if(faces.Length!=1)throw CadMessage.Failure("Kernel.DeformNeedsOneFace","Deform needs a sheet with exactly one face.");
                definition=DeformDefinition(faces[0]);
            }
            finally{foreach(var member in faces)member.Dispose();}
        }
        else
        {
            using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(shape,members);
            if(index<0||index>=members.Extent())throw CadMessage.Failure("Kernel.PickedTopologyNotFace","The picked topology is not a face.");
            using var member=members.FindKey(index+1);
            if(member.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)throw CadMessage.Failure("Kernel.PickedTopologyNotFace","The picked topology is not a face.");
            try{definition=FreeformAuthoring.GetSurfaceDefinition(member);}
            catch(ArgumentException){throw CadMessage.Failure("Kernel.OnlySplineFacesHavePoles","Only Bézier and B-spline faces have control points to move.");}
        }
        return new ControlPointGrid(definition.UPoleCount,definition.VPoleCount,[..definition.Poles.Select(p=>new Vector3d(p.X,p.Y,p.Z))]);
    },token);

    public Task<EdgeMiddles> ReadEdgeMiddlesAsync(GeometryAssetRef body,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        using var shape=OcctGeometryBridge.ReadShape(body,assets);
        using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(shape,members);
        var result=new List<EdgeMiddle>();
        for(int i=1;i<=members.Extent();i++)
        {
            token.ThrowIfCancellationRequested();using var member=members.FindKey(i);
            if(member.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)continue;
            using var edge=global::OCCT.TopoDSFunctions.Edge(member);
            if(global::OCCT.BRep_Tool.Degenerated(edge))continue;
            using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);using var middle=curve.Value((curve.FirstParameter()+curve.LastParameter())/2);
            result.Add(new(i-1,new(middle.X(),middle.Y(),middle.Z())));
        }
        using var map=TopologySnapshot.Create(shape);return new EdgeMiddles(map.Fingerprint,HistoryAdapterVersion,[..result]);
    },token);
}
