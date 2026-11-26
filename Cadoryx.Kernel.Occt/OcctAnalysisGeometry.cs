using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Analysis;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Kind=global::OCCT.TopAbs_ShapeEnum;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:IAnalysisGeometryKernel
{
    private const int MaximumAnalysisFaces=2000;

    public async Task<ImmutableArray<AnalysisFace>> ListAnalysisFacesAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(!document.Bodies.TryGetValue(body,out var found)||found.Geometry.Kind!=BodyKind.Solid||found.Producer is not {} producer||
            !document.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed)
            throw CadMessage.Failure("Kernel.StudyNeedsCurrentSolid","A static study needs a current solid body.");
        var geometry=found.Geometry;using var hold=assets.Acquire(geometry.AssetId);
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,assets);RequireAnalysisSolid(shape);using var map=TopologySnapshot.Create(shape);
            using var boundary=new NativeBoundary(shape,0,token);
            return boundary.Faces.Select((f,i)=>
            {
                token.ThrowIfCancellationRequested();
                using var member=map.CopySubshape(map.Select(f.Index));var type=member.GetFaceSurfaceSnapshot();var properties=member.InspectProperties(MassPropertyKind.Area);
                var triangles=ImmutableArray.CreateBuilder<Vector3d>();
                for(int t=0;t<boundary.TriangleFaces.Count;t++)if(boundary.TriangleFaces[t]==i)for(int k=0;k<3;k++)triangles.Add(boundary.Triangles[3*t+k]);
                return new AnalysisFace(new(document.Id,producer,geometry.Revision,geometry.AssetId,map.Fingerprint,f.Index,HistoryShapeKind.Face,HistoryAdapterVersion),
                    type.SurfaceType.ToString().Replace("GeomAbs_","",StringComparison.Ordinal),Math.Abs(properties.Mass),Point(properties.CenterOfMass),
                    f.Planar?FacePlane(map,f.Index).Normal:null,triangles.ToImmutable());
            }).ToImmutableArray();
        },token).ConfigureAwait(false);
    }

    public async Task<AnalysisMesh> MeshAnalysisBodyAsync(GeometryAssetRef geometry,IReadOnlyList<ExactTopologySelection> faces,AnalysisMeshOptions options,IAssetStore assets,
        IProgress<double>? progress=null,CancellationToken token=default)
    {
        geometry.Validate();options.Validate();
        if(geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.StudyNeedsOneSolidBody","A static study needs one solid body.");
        foreach(var face in faces)
        {
            face.Validate();
            if(face.Kind!=HistoryShapeKind.Face||face.Asset!=geometry.AssetId||face.Revision!=geometry.Revision)
                throw CadMessage.Failure("Kernel.StudyFaceSourceDiffers","Selected face differs from its exact native source map. Reselect explicitly.");
        }
        using var hold=assets.Acquire(geometry.AssetId);
        var surface=await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,assets);RequireAnalysisSolid(shape);
            using(var map=TopologySnapshot.Create(shape))ConfirmFaceFeatureMap(map,faces);
            using var boundary=new NativeBoundary(shape,options.SizeMm,token);return boundary.Surface(token);
        },token).ConfigureAwait(false);
        // The mesher itself is managed code and does not occupy the native queue.
        var draft=await Task.Run(()=>AnalysisMeshDraft.Create(surface,options,progress,token),token).ConfigureAwait(false);
        var exact=await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,assets);using var boundary=new NativeBoundary(shape,null,token);return boundary.Evaluate(draft.Placements,token);
        },token).ConfigureAwait(false);
        return await Task.Run(()=>draft.Complete(exact),token).ConfigureAwait(false);
    }

    private static void RequireAnalysisSolid(Shape shape)
    {
        var counts=shape.GetTopologySummary().UniqueCounts;
        if(counts.SolidCount!=1||!shape.GetValidationReport(true,true).IsValid)throw CadMessage.Failure("Kernel.StudyNeedsOneValidSolid","A static study needs one valid solid.");
    }

    /// <summary>The faces, edges and vertices of one shape in map order, with a fine triangulation when a mesh size is given.</summary>
    private sealed class NativeBoundary:IDisposable
    {
        private readonly Shape copy;
        private readonly global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher members=new();
        private readonly List<global::OCCT.TopoDS_Face> faces=[];
        private readonly List<int> edges=[];
        private readonly Dictionary<int,List<int>> edgeFaces=[],vertexFaces=[];
        public List<(int Index,bool Planar,double Area)> Faces {get;}=[];
        public List<Vector3d> Triangles {get;}=[];
        public List<int> TriangleFaces {get;}=[];
        private readonly List<double> parameters=[];
        private readonly List<Dictionary<int,(Vector3d Point,double Parameter)[]>> polygons=[];

        /// <param name="size">The mesh size; zero for a coarse display triangulation, none for no triangulation.</param>
        public NativeBoundary(Shape shape,double? size,CancellationToken token)
        {
            copy=Cadoryx.NativeOcct.NativeShapeCopy.DeepCopy(shape);
            try
            {
                global::OCCT.TopExp.MapShapes(copy,members);int count=members.Extent();
                if(count>100_000)throw CadMessage.Failure("Kernel.StudyBodyTooComplex","The body has too many faces and edges for a static study.");
                for(int i=1;i<=count;i++)
                {
                    using var item=members.FindKey(i);var kind=item.ShapeType();
                    if(kind==Kind.TopAbs_EDGE){edges.Add(i);continue;}
                    if(kind!=Kind.TopAbs_FACE)continue;
                    var face=global::OCCT.TopoDSFunctions.Face(item);faces.Add(face);
                    if(faces.Count>MaximumAnalysisFaces)throw CadMessage.Failure("Kernel.StudyBodyTooManyFaces",$"The body has more than {MaximumAnalysisFaces} faces.",MaximumAnalysisFaces);
                    using var adaptor=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
                    double area=Math.Abs(face.InspectProperties(MassPropertyKind.Area).Mass);
                    Faces.Add((i-1,adaptor.GetType()==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane,area));
                    Collect(face,Kind.TopAbs_EDGE,edgeFaces);Collect(face,Kind.TopAbs_VERTEX,vertexFaces);
                }
                token.ThrowIfCancellationRequested();
                if(size is {} s)Triangulate(s,token);
            }
            catch{Dispose();throw;}
        }
        private void Collect(Shape face,Kind kind,Dictionary<int,List<int>> target)
        {
            using var explorer=new global::OCCT.TopExp_Explorer(face,kind,Kind.TopAbs_SHAPE);
            for(;explorer.More();explorer.Next())
            {
                using var item=explorer.Current();int index=members.FindIndex(item);
                if(!target.TryGetValue(index,out var list))target.Add(index,list=[]);
                if(!list.Contains(faces.Count-1))list.Add(faces.Count-1);
            }
        }
        private void Triangulate(double size,CancellationToken token)
        {
            var box=copy.GetBoundingBox();double diagonal=box.Minimum.DistanceTo(box.Maximum);
            double linear=size>0?Math.Max(Math.Min(size*.004,diagonal*.002),diagonal*2e-6):diagonal*.003,angular=size>0?.12:.35;
            using(var mesh=global::OCCT.Handle_BRepMesh_IncrementalMesh.Create(copy,linear,false,angular,false))
                if(!mesh.IsDone())throw CadMessage.Failure("Kernel.StudyBoundaryNotTriangulated","The body boundary could not be triangulated.");
            for(int f=0;f<faces.Count;f++)
            {
                token.ThrowIfCancellationRequested();
                using var location=new global::OCCT.TopLoc_Location();using var triangulation=global::OCCT.BRep_Tool.Triangulation(faces[f],location);
                if(triangulation.IsNull()||!triangulation.HasUVNodes())throw CadMessage.Failure("Kernel.StudyFaceNotTriangulated",$"Face {Faces[f].Index} could not be triangulated.",Faces[f].Index);
                if(TriangleFaces.Count+triangulation.NbTriangles()>AnalysisSurface.MaximumTriangles)throw CadMessage.Failure("Kernel.StudyBoundaryTooFine","The body needs too fine a boundary for this mesh size: choose a larger mesh size.");
                using var transform=location.Transformation();int n=triangulation.NbNodes();var points=new Vector3d[n];var uv=new (double U,double V)[n];
                for(int i=1;i<=n;i++)
                {
                    using var node=triangulation.Node(i);node.Transform(transform);points[i-1]=new(node.X(),node.Y(),node.Z());
                    using var at=triangulation.UVNode(i);uv[i-1]=(at.X(),at.Y());
                }
                for(int i=1;i<=triangulation.NbTriangles();i++)
                {
                    using var t=triangulation.Triangle(i);int a=t.Value(1)-1,b=t.Value(2)-1,c=t.Value(3)-1;
                    if((points[b]-points[a]).Cross(points[c]-points[a]).Length==0)continue;
                    Triangles.Add(points[a]);Triangles.Add(points[b]);Triangles.Add(points[c]);TriangleFaces.Add(f);
                    parameters.AddRange([uv[a].U,uv[a].V,uv[b].U,uv[b].V,uv[c].U,uv[c].V]);
                }
                var own=new Dictionary<int,(Vector3d,double)[]>();polygons.Add(own);
                if(size<=0)continue;
                foreach(var (index,list) in edgeFaces)
                {
                    if(list[0]!=f)continue;
                    using var item=members.FindKey(index);using var edge=global::OCCT.TopoDSFunctions.Edge(item);
                    using var polygon=global::OCCT.BRep_Tool.PolygonOnTriangulation(edge,triangulation,location);
                    if(polygon.IsNull()||!polygon.HasParameters())continue;
                    own[index]=Enumerable.Range(1,polygon.NbNodes()).Select(i=>(points[polygon.Node(i)-1],polygon.Parameter(i))).ToArray();
                }
            }
        }
        public AnalysisSurface Surface(CancellationToken token)
        {
            var corners=new List<Vector3d>();var cornerFaces=new List<ImmutableArray<int>>();var corner=new Dictionary<int,int>();
            foreach(var (index,list) in vertexFaces.OrderBy(p=>p.Key))
            {
                using var item=members.FindKey(index);using var vertex=global::OCCT.TopoDSFunctions.Vertex(item);using var p=global::OCCT.BRep_Tool.Pnt(vertex);
                corner.Add(index,corners.Count);corners.Add(new(p.X(),p.Y(),p.Z()));cornerFaces.Add([..list]);
            }
            var result=ImmutableArray.CreateBuilder<AnalysisEdge>();
            foreach(int index in FeatureEdges())
            {
                token.ThrowIfCancellationRequested();
                using var item=members.FindKey(index);using var edge=global::OCCT.TopoDSFunctions.Edge(item);
                using var first=global::OCCT.TopExp.FirstVertex(edge,false);using var last=global::OCCT.TopExp.LastVertex(edge,false);
                if(first.IsNull()||last.IsNull())throw CadMessage.Failure("Kernel.StudyEdgeNoEndPoints",$"Edge {index-1} has no end points.",index-1);
                int a=corner[members.FindIndex(first)],b=corner[members.FindIndex(last)];
                var points=polygons[edgeFaces[index][0]].GetValueOrDefault(index)??Sample(edge);
                if(points[0].Parameter>points[^1].Parameter)Array.Reverse(points);
                var list=points.Select(p=>p.Point).ToArray();
                // The ends are the vertices themselves; a body whose curves miss them by more than their tolerance is not meshed.
                double length=0;for(int i=1;i<list.Length;i++)length+=(list[i]-list[i-1]).Length;
                if((list[0]-corners[a]).Length>Math.Max(1e-4,.02*length)||(list[^1]-corners[b]).Length>Math.Max(1e-4,.02*length))
                    throw CadMessage.Failure("Kernel.StudyEdgeNotAtVertices",$"Edge {index-1} does not end at its vertices.",index-1);
                list[0]=corners[a];list[^1]=corners[b];
                result.Add(new(a,b,[..edgeFaces[index]],[..points.Select(p=>p.Parameter)],[..list]));
            }
            return new()
            {
                Corners=[..corners],CornerFaces=[..cornerFaces],Edges=result.ToImmutable(),Triangles=[..Triangles],TriangleFaces=[..TriangleFaces],TriangleParameters=[..parameters],
                Planar=[..Faces.Select(f=>f.Planar)],FaceAreas=[..Faces.Select(f=>f.Area)],FaceIndices=[..Faces.Select(f=>f.Index)],
                VolumeMm3=Math.Abs(copy.InspectVolumeProperties().Mass)
            };
        }
        /// <summary>The edges between two faces, in map order; seams and degenerate edges only exist in parameter space.</summary>
        private IEnumerable<int> FeatureEdges()
        {
            foreach(int index in edges)
            {
                if(!edgeFaces.TryGetValue(index,out var list)||list.Count<2)continue;
                using var item=members.FindKey(index);using var edge=global::OCCT.TopoDSFunctions.Edge(item);
                if(!global::OCCT.BRep_Tool.Degenerated(edge))yield return index;
            }
        }
        private static (Vector3d Point,double Parameter)[] Sample(global::OCCT.TopoDS_Edge edge)
        {
            using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);double a=curve.FirstParameter(),b=curve.LastParameter();
            return Enumerable.Range(0,129).Select(i=>{double t=a+(b-a)*i/128;using var p=curve.Value(t);return (new Vector3d(p.X(),p.Y(),p.Z()),t);}).ToArray();
        }
        public Vector3d[] Evaluate(IReadOnlyList<AnalysisPlacement> placements,CancellationToken token)
        {
            var result=new Vector3d[placements.Count];var curves=new Dictionary<int,global::OCCT.Handle_BRepAdaptor_Curve>();var surfaces=new Dictionary<int,global::OCCT.Handle_BRepAdaptor_Surface>();
            try
            {
                var index=FeatureEdges().ToArray();
                for(int i=0;i<result.Length;i++)
                {
                    if((i&1023)==0)token.ThrowIfCancellationRequested();
                    var p=placements[i];global::OCCT.gp_Pnt point;
                    if(p.Edge>=0)
                    {
                        if(!curves.TryGetValue(p.Edge,out var curve))
                        {
                            using var item=members.FindKey(index[p.Edge]);using var edge=global::OCCT.TopoDSFunctions.Edge(item);curves.Add(p.Edge,curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge));
                        }
                        point=curve.Value(p.U);
                    }
                    else
                    {
                        if(!surfaces.TryGetValue(p.Face,out var surface))surfaces.Add(p.Face,surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(faces[p.Face],false));
                        point=surface.Value(p.U,p.V);
                        // The parameters of a triangle at a degenerate point (the tip of a cone) do not blend; the point itself is projected instead.
                        if(new Vector3d(point.X(),point.Y(),point.Z()) is var q&&(q-p.Near).Length>.02*p.Scale)
                        {
                            using var near=new global::OCCT.gp_Pnt(p.Near.X,p.Near.Y,p.Near.Z);using var geometry=surface.GeomSurfaceTransformed();
                            using var project=new global::OCCT.GeomAPI_ProjectPointOnSurf(near,geometry);
                            if(project.NbPoints()>0){point.Dispose();point=project.NearestPoint();}
                        }
                    }
                    using(point)result[i]=new(point.X(),point.Y(),point.Z());
                }
            }
            finally{foreach(var c in curves.Values)c.Dispose();foreach(var s in surfaces.Values)s.Dispose();}
            return result;
        }
        public void Dispose(){foreach(var f in faces)f.Dispose();faces.Clear();members.Dispose();copy.Dispose();}
    }
}
