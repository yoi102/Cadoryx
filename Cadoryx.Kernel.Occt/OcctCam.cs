using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:ICamKernel
{
    /// <summary>Directions count as vertical within this (dimensionless) deviation.</summary>
    private const double CamVertical=1e-9;
    /// <summary>The tool may come this much closer to a wall, and stand this much below a floor, than the exact path (mm).</summary>
    internal const double CamRadialTolerance=1e-4,CamAxialTolerance=1e-4;
    /// <summary>Drill bodies are checked this much smaller, so that a drill exactly as large as its hole does not touch it.</summary>
    internal const double CamDrillShrink=1e-3;
    /// <summary>Path pieces that come closer to the part than the radius plus this are measured natively; the rest is settled on the mesh (twenty times its deflection).</summary>
    internal const double CamNear=0.1;
    internal const double CamMeshDeflection=0.005;
    private const int CamMaxTriangles=600_000,CamMaxBoundaryPieces=20_000,CamMaxNear=3000;

    private static Shape CamPlaced(Shape shape,RigidTransform3d frame)
    {
        frame.Validate();using var transform=OcctGeometryBridge.ToNative(frame.Inverse());
        using var placed=new global::OCCT.BRepBuilderAPI_Transform(shape,transform,true,false);
        if(!placed.IsDone())throw CadMessage.Failure("Kernel.CamBodyPlacementFailed","The body could not be placed in the setup.");
        return placed.Shape();
    }
    private static (CadBody Body,FeatureDefinition Producer) CamBody(DocumentSnapshot snapshot,BodyId id)
    {
        if(!snapshot.Bodies.TryGetValue(id,out var body)||body.Producer is not {} producer||!snapshot.Features.TryGetValue(producer,out var feature)||feature.Result.Revision!=body.Geometry.Revision||feature.Result.AssetId!=body.Geometry.AssetId)
            throw CadMessage.Failure("Kernel.CamBodyNoProducingFeature","The machined body has no current producing feature.");
        if(body.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.CamBodyMustBeOneSolid","The machined body must be one solid.");
        return(body,feature);
    }
    private static Bounds3d CamBounds(Shape shape)
    {
        using var box=new global::OCCT.Bnd_Box();global::OCCT.BRepBndLib.AddOptimal(shape,box,false,false);box.SetGap(0);
        if(box.IsVoid()||box.IsOpen())throw CadMessage.Failure("Kernel.CamBodyNoFiniteBounds","The body has no finite bounds.");
        double a=0,b=0,c=0,d=0,e=0,f=0;box.Get(ref a,ref b,ref c,ref d,ref e,ref f);return new(new(a,b,c),new(d,e,f));
    }

    public Task<CamBodyFeatures> InspectCamBodyAsync(DocumentSnapshot snapshot,BodyId body,RigidTransform3d frame,IAssetStore assets,CancellationToken token=default)
    {
        var (source,producer)=CamBody(snapshot,body);frame.Validate();
        return Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(source.Geometry,assets);using var map=TopologySnapshot.Create(shape);using var placed=CamPlaced(shape,frame);
            using var classifier=new global::OCCT.BRepClass3d_SolidClassifier(placed);
            var bounds=CamBounds(placed);var inverse=frame.Inverse();
            ExactTopologySelection Select(int index)=>new(snapshot.Id,producer.Id,producer.Result.Revision,producer.Result.AssetId,map.Fingerprint,index,HistoryShapeKind.Face,HistoryAdapterVersion);
            var faces=ImmutableArray.CreateBuilder<CamPlanarFace>();var holes=ImmutableArray.CreateBuilder<CamHole>();int budget=0;
            foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                token.ThrowIfCancellationRequested();int index=item.Selection.Index;
                using var face=map.CopySubshape(item.Selection);var surface=face.GetFaceSurfaceSnapshot();
                if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
                {
                    var p=face.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
                    var n=inverse.Rotation.Rotate(new(p.Normal.X,p.Normal.Y,p.Normal.Z)).Normalized();
                    if(Math.Sqrt(n.X*n.X+n.Y*n.Y)>CamVertical)continue;
                    var at=inverse.Apply(new(p.Point.X,p.Point.Y,p.Point.Z));var area=face.InspectProperties(MassPropertyKind.Area);
                    var center=inverse.Apply(new(area.CenterOfMass.X,area.CenterOfMass.Y,area.CenterOfMass.Z));
                    faces.Add(new(Select(index),at.Z,n.Z>0,Math.Abs(area.Mass),new(center.X,center.Y)));
                }
                else if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
                {
                    using var native=global::OCCT.TopoDSFunctions.Face(face);using var adaptor=global::OCCT.Handle_BRepAdaptor_Surface.Create(native,true);
                    using var cylinder=adaptor.Cylinder();using var axis=cylinder.Axis();using var direction=axis.Direction();
                    var d=inverse.Rotation.Rotate(new(direction.X(),direction.Y(),direction.Z()));
                    if(Math.Sqrt(d.X*d.X+d.Y*d.Y)>CamVertical)continue;
                    // Every candidate replays the original adjacency; more than this is a job for separate setups.
                    if(++budget>500)throw CadMessage.Failure("Kernel.CamTooManyVerticalCylinders","The body has more than 500 vertical cylindrical faces.");
                    NativeHoleInspector.CylinderEvidence evidence;
                    try{evidence=NativeHoleInspector.InspectCylinder(shape,index,token);}
                    catch(InvalidOperationException){continue;}
                    if(!evidence.Internal)continue;
                    var first=inverse.Apply(new(evidence.Origin.X,evidence.Origin.Y,evidence.Origin.Z));
                    var second=inverse.Apply(new(evidence.Origin.X+evidence.Direction.X*evidence.Length,evidence.Origin.Y+evidence.Direction.Y*evidence.Length,evidence.Origin.Z+evidence.Direction.Z*evidence.Length));
                    double top=Math.Max(first.Z,second.Z),bottom=Math.Min(first.Z,second.Z);bool through=true;
                    for(int i=0;i<32&&through;i++)through=!CamInside(classifier,new(first.X,first.Y,bottom-1e-3-(bottom-bounds.Min.Z)*i/32))&&!CamInside(classifier,new(first.X,first.Y,top+1e-3+(bounds.Max.Z-top)*i/32));
                    holes.Add(new(Select(index),new(first.X,first.Y),evidence.Diameter,top,bottom,through));
                }
            }
            return new CamBodyFeatures(bounds,faces.ToImmutable(),holes.ToImmutable());
        },token);
    }
    public Task<ExactTopologySelection> SelectCamFaceAsync(DocumentSnapshot snapshot,BodyId body,int fullTopologyIndex,IAssetStore assets,CancellationToken token=default)
    {
        var (source,producer)=CamBody(snapshot,body);
        return Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(source.Geometry,assets);using var map=TopologySnapshot.Create(shape);
            if(fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count||map.Topology[fullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)throw CadMessage.Failure("Kernel.CamBodyNoSuchFace","The body has no such face.");
            return new ExactTopologySelection(snapshot.Id,producer.Id,producer.Result.Revision,producer.Result.AssetId,map.Fingerprint,fullTopologyIndex,HistoryShapeKind.Face,HistoryAdapterVersion);
        },token);
    }
    public async Task<ExactTopologySelection?> ResolveCamOriginAsync(DocumentSnapshot snapshot,BodyId body,TopologyReference origin,IAssetStore assets,CancellationToken token=default)
    {
        origin.Validate();var (source,producer)=CamBody(snapshot,body);
        if(origin.DocumentId!=snapshot.Id||origin.Kind!=TopologyKind.Face)return null;
        int index;
        if(origin.FeatureId==producer.Id)
        {
            if(producer.Recipe is not BoxRecipe box)return null;
            var found=await Run(()=>
            {
                using var shape=OcctGeometryBridge.ReadShape(source.Geometry,assets);using var map=TopologySnapshot.Create(shape);
                return FindSemantic(map,box,TopologyKind.Face,origin.Boundary,null);
            },token).ConfigureAwait(false);
            if(found.Length!=1)return null;
            index=found[0];
        }
        else
        {
            var traced=await TraceAsync(snapshot,origin,producer.Id,assets,token).ConfigureAwait(false);
            if(traced is not {Status:Cadoryx.Kernel.Abstractions.Topology.HistoryResolutionStatus.Resolved,Target:{Kind:HistoryShapeKind.Face} target}||target.Revision!=source.Geometry.Revision||target.Asset!=source.Geometry.AssetId)return null;
            index=target.FullTopologyIndex;
        }
        return await SelectCamFaceAsync(snapshot,body,index,assets,token).ConfigureAwait(false);
    }
    private static bool CamInside(global::OCCT.BRepClass3d_SolidClassifier classifier,Vector3d p)
    {
        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);classifier.Perform(point,1e-7);
        return classifier.State()==global::OCCT.TopAbs_State.TopAbs_IN;
    }

    public Task<CamBoundary> CamFaceBoundaryAsync(DocumentSnapshot snapshot,BodyId body,ExactTopologySelection face,RigidTransform3d frame,double chordTolerance,IAssetStore assets,CancellationToken token=default)
    {
        var (source,producer)=CamBody(snapshot,body);CadGuard.Positive(chordTolerance);
        if(face.FeatureId!=producer.Id||face.Revision!=source.Geometry.Revision||face.Asset!=source.Geometry.AssetId)throw CadMessage.Failure("Kernel.CamTopologySelectionStale","Exact topology selection is stale; pick it again.");
        return Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(source.Geometry,assets);using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,[face]);
            using var member=map.CopySubshape(map.Select(face.FullTopologyIndex));using var placed=CamPlaced(shape,frame);using var classifier=new global::OCCT.BRepClass3d_SolidClassifier(placed);
            return ReadCamBoundary(member,frame,chordTolerance,classifier,placed,token);
        },token);
    }
    public Task<CamBoundary> CamProfileBoundaryAsync(SketchProfile profile,RigidTransform3d plane,RigidTransform3d frame,double chordTolerance,CancellationToken token=default)
    {
        profile.Validate();plane.Validate();frame.Validate();CadGuard.Positive(chordTolerance);
        return Run(()=>{using var face=OcctSketchProfileGeometry.CreateFace(profile,false);return ReadCamBoundary(face,(frame.Inverse()*plane).Inverse(),chordTolerance,null,null,token);},token);
    }

    private static CamBoundary ReadCamBoundary(Shape source,RigidTransform3d frame,double chordTolerance,global::OCCT.BRepClass3d_SolidClassifier? classifier,Shape? body,CancellationToken token)
    {
        using var placed=CamPlaced(source,frame);using var face=global::OCCT.TopoDSFunctions.Face(placed);
        var surface=placed.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)throw CadMessage.Failure("Kernel.CamBoundaryNotOnPlanarFace","The boundary must belong to a planar face.");
        var middle=placed.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
        var normal=new Vector3d(middle.Normal.X,middle.Normal.Y,middle.Normal.Z).Normalized();double height=middle.Point.Z;
        if(Math.Sqrt(normal.X*normal.X+normal.Y*normal.Y)>CamVertical)throw CadMessage.Failure("Kernel.CamPlaneNotPerpendicularToTool","The face or sketch plane is not perpendicular to the tool axis.");
        bool approximate=false;double error=0;int pieces=0;
        var loops=ImmutableArray.CreateBuilder<CamBoundaryLoop>();
        using var outer=global::OCCT.BRepTools.OuterWire(face);
        if(outer.IsNull())throw CadMessage.Failure("Kernel.CamFaceNoOuterBoundary","The face has no outer boundary.");
        using var wires=new global::OCCT.TopExp_Explorer(face,global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);var kept=new List<global::OCCT.TopoDS_Wire>();
        try
        {
            for(;wires.More();wires.Next())
            {
                using var current=wires.Current();var wire=global::OCCT.TopoDSFunctions.Wire(current);kept.Add(wire);bool isOuter=wire.IsSame(outer);
                var edges=new List<List<CamSegment>>();
                using(var traversal=new global::OCCT.BRepTools_WireExplorer(wire,face))
                    for(;traversal.More();traversal.Next())
                    {
                        token.ThrowIfCancellationRequested();using var edge=traversal.Current();
                        edges.Add(CamEdge(edge,height,chordTolerance,ref approximate,ref error));
                        if((pieces+=edges[^1].Count)>CamMaxBoundaryPieces)throw CadMessage.Failure("Kernel.CamBoundaryTooManyPieces","The boundary needs too many pieces; use a larger chord tolerance.");
                    }
                using(var children=new global::OCCT.TopoDS_Iterator(wire)){int n=0;for(;children.More();children.Next())n++;if(n!=edges.Count||n==0)throw CadMessage.Failure("Kernel.CamFaceBoundaryUnreadable","The boundary of the face could not be read completely.");}
                loops.Add(CamLoop(edges,isOuter));
            }
            if(loops.Count(l=>l.IsOuter)!=1)throw CadMessage.Failure("Kernel.CamFaceNeedsOneOuterBoundary","The face needs exactly one outer boundary.");
            if(classifier is not null&&normal.Z>0)
                for(int i=0;i<loops.Count;i++)
                {
                    token.ThrowIfCancellationRequested();// Chords lie up to their tolerance inside the curve, so the probe goes past it.
                    int walls=0,open=0;double step=1e-3+(approximate?chordTolerance:0);
                    foreach(var s in loops[i].Segments)
                        foreach(double t in new[]{.2,.5,.8})
                        {
                            // Just outside the face and just above its plane: material there is a wall.
                            var p=s.At(t);var d=s.Tangent(t);
                            if(CamInside(classifier,new(p.X+d.Y*step,p.Y-d.X*step,height+1e-3)))walls++;else open++;
                        }
                    loops[i]=loops[i] with{HasWall=open==0?true:walls==0?false:null};
                }
            // An island stands up to the highest point of the body over its outline; the pocket is cut over it above that height.
            if(body is not null)
            {
                var bounds=CamBounds(body);
                for(int i=0;i<loops.Count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(loops[i].IsOuter||loops[i].HasWall!=true)continue;
                    var (top,open)=CamColumn(kept[i],height,body,bounds);loops[i]=loops[i] with{Top=top,OpenBelowTop=open};
                }
            }
            return new(height,loops.ToImmutable(),approximate,error);
        }
        finally{foreach(var w in kept)w.Dispose();}
    }

    /// <summary>One edge in the parameter direction of its curve: a line, an arc, or a polyline within the chord tolerance.</summary>
    private static List<CamSegment> CamEdge(global::OCCT.TopoDS_Edge edge,double height,double chordTolerance,ref bool approximate,ref double error)
    {
        if(global::OCCT.BRep_Tool.Degenerated(edge))throw CadMessage.Failure("Kernel.CamBoundaryDegenerateEdge","The boundary contains a degenerate edge.");
        using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);double first=curve.FirstParameter(),last=curve.LastParameter();
        if(!double.IsFinite(first)||!double.IsFinite(last)||last-first<=0)throw CadMessage.Failure("Kernel.CamBoundaryUnboundedEdge","The boundary contains an unbounded edge.");
        Point2d At(double u)
        {
            using var p=curve.Value(u);
            if(Math.Abs(p.Z()-height)>1e-6)throw CadMessage.Failure("Kernel.CamBoundaryEdgeLeavesPlane","A boundary edge leaves the plane of the face.");
            return new(p.X(),p.Y());
        }
        switch(curve.GetType())
        {
            case global::OCCT.GeomAbs_CurveType.GeomAbs_Line:return [new(At(first),At(last))];
            case global::OCCT.GeomAbs_CurveType.GeomAbs_Circle:
            {
                using var circle=curve.Circle();using var center=circle.Location();using var axis=circle.Axis();using var direction=axis.Direction();
                if(Math.Abs(Math.Abs(direction.Z())-1)>1e-9)throw CadMessage.Failure("Kernel.CamBoundaryCircleNotInPlane","A boundary circle is not in the plane of the face.");
                double sweep=Math.Sign(direction.Z())*Math.Min(last-first,Math.Tau);bool full=Math.Tau-Math.Abs(sweep)<1e-9;var start=At(first);
                _=At((first+last)/2);
                return [new(start,full?start:At(last),new(center.X(),center.Y()),full?Math.Sign(sweep)*Math.Tau:sweep)];
            }
        }
        approximate=true;
        // Uniform refinement until every chord passes the test points within four fifths of the tolerance.
        for(int n=8;n<=8192;n*=2)
        {
            var points=Enumerable.Range(0,n+1).Select(i=>At(first+(last-first)*i/n)).ToArray();double worst=0;
            for(int i=0;i<n&&worst<=chordTolerance*.8;i++)
            {
                if(CamGeometry.Distance(points[i],points[i+1])<=1e-9)throw CadMessage.Failure("Kernel.CamBoundaryCurveStationaryPoint","A boundary curve has a stationary point.");
                var chord=new CamSegment(points[i],points[i+1]);
                foreach(double t in new[]{.125,.25,.5,.75,.875})worst=Math.Max(worst,CamGeometry.Project(chord,At(first+(last-first)*(i+t)/n)).Distance);
            }
            if(worst>chordTolerance*.8)continue;
            error=Math.Max(error,worst);return [..Enumerable.Range(0,n).Select(i=>new CamSegment(points[i],points[i+1]))];
        }
        throw CadMessage.Failure("Kernel.CamBoundaryCurveNotApproximated","A boundary curve could not be approximated within the chord tolerance.");
    }
    /// <summary>Joins ordered edges into one closed loop with the face on its left.</summary>
    private static CamBoundaryLoop CamLoop(List<List<CamSegment>> edges,bool isOuter)
    {
        const double gap=1e-5;
        static List<CamSegment> Reverse(List<CamSegment> e)=>[..e.AsEnumerable().Reverse().Select(s=>s.Reversed())];
        if(edges.Count>1)
        {
            var next=edges[1];double Near(Point2d p)=>Math.Min(CamGeometry.Distance(p,next[0].Start),CamGeometry.Distance(p,next[^1].End));
            if(Near(edges[0][0].Start)<Near(edges[0][^1].End))edges[0]=Reverse(edges[0]);
            for(int i=1;i<edges.Count;i++)
            {
                var end=edges[i-1][^1].End;
                if(CamGeometry.Distance(edges[i][^1].End,end)<CamGeometry.Distance(edges[i][0].Start,end))edges[i]=Reverse(edges[i]);
            }
        }
        var loop=edges.SelectMany(e=>e).ToList();
        for(int i=0;i<loop.Count;i++)
        {
            var start=loop[(i+1)%loop.Count].Start;
            if(CamGeometry.Distance(loop[i].End,start)>gap)throw CadMessage.Failure("Kernel.CamFaceBoundaryNotClosed","The boundary of the face is not closed.");
            if(loop[i].End!=start&&!(loop.Count==1))loop[i]=loop[i] with{End=start};
        }
        double area=CamGeometry.Area(loop);
        if(Math.Abs(area)<=1e-9)throw CadMessage.Failure("Kernel.CamBoundaryLoopEmpty","A boundary loop encloses nothing.");
        if(area>0!=isOuter)loop=Reverse(loop);
        return new([..loop],isOuter,null);
    }

    /// <summary>
    /// The tool body above a height is a vertical cylinder, so the cylinder misses the body exactly when the horizontal distance from its axis to the faces of the body above that height
    /// is at least the radius. That distance equals the space distance from the vertical wall over the axis path to that part of the body. It is first
    /// measured on a triangulation, which cannot miss a minimum but allows the deflection of the mesh; every piece that comes near the part is then measured natively on the exact surfaces.
    /// </summary>
    public Task<CamGougeReport> CheckCamGougeAsync(CamGougeRequest request,IAssetStore assets,CancellationToken token=default)
    {
        request.Body.Validate();request.Frame.Validate();CadGuard.Positive(request.ToolRadius);
        if(request.Body.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.CamBodyMustBeOneSolid","The machined body must be one solid.");
        if(request.Cuts.IsDefault||request.Strokes.IsDefault||request.Cuts.IsEmpty&&request.Strokes.IsEmpty)throw CadMessage.Failure("Kernel.CamNothingToCheck","There is nothing to check.");
        return Run(()=>
        {
            using var source=OcctGeometryBridge.ReadShape(request.Body,assets);using var body=CamPlaced(source,request.Frame);var bounds=CamBounds(body);
            double excess=double.PositiveInfinity;int walls=0,triangles=0;
            CamGougeReport Fail(string reason)=>new(false,reason,excess,walls,triangles,CamMeshDeflection);
            foreach(var stroke in request.Strokes)
            {
                token.ThrowIfCancellationRequested();
                double half=Math.Atan2(request.ToolRadius,stroke.ShoulderZ-stroke.TipZ),r=request.ToolRadius-CamDrillShrink;
                if(!(r>0)||!(stroke.ShoulderZ>stroke.TipZ))return Fail("A drill has no checkable tip.");
                double tip=stroke.TipZ+CamDrillShrink/Math.Sin(half),shoulder=tip+r/Math.Tan(half),top=Math.Max(bounds.Max.Z,shoulder)+1;
                if(tip>=bounds.Max.Z)continue;
                using var axis=CamAxis(stroke.At,tip);using var coneMaker=new global::OCCT.BRepPrimAPI_MakeCone(axis,0,r,shoulder-tip);using var cone=coneMaker.Shape();
                using var shaftAxis=CamAxis(stroke.At,shoulder);using var shaftMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(shaftAxis,r,top-shoulder);using var shaft=shaftMaker.Shape();
                foreach(var tool in new[]{cone,shaft})
                {
                    using var common=body.Common(tool);double volume=CamVolume(common);
                    if(volume>1e-6)return Fail(string.Create(CultureInfo.InvariantCulture,$"the drill at X{stroke.At.X:0.###} Y{stroke.At.Y:0.###} removes {volume:0.######} mm³ of the finished part."));
                }
            }
            if(request.Cuts.IsEmpty)return new(true,null,double.PositiveInfinity,0,0,CamMeshDeflection);
            var mesh=CamMesh(body,token);triangles=mesh.Count;
            foreach(var cut in request.Cuts)
            {
                token.ThrowIfCancellationRequested();
                var nearest=CamMeshCheck.Nearest(mesh,cut,request.ToolRadius+CamNear,CamMeshDeflection+CamAxialTolerance,token);
                int worst=Enumerable.Range(0,nearest.Length).MinBy(i=>nearest[i]);
                if(nearest[worst]<request.ToolRadius-CamMeshDeflection-CamRadialTolerance)
                {
                    var at=cut.Path[worst].At(.5);
                    return Fail(string.Create(CultureInfo.InvariantCulture,$"at Z{cut.Z:0.###} near X{at.X:0.###} Y{at.Y:0.###} the part is {nearest[worst]:0.####} mm from the tool axis (triangulated); the radius is {request.ToolRadius:0.####} mm."));
                }
                // Pieces that stay well clear on the mesh are settled; everything that comes near the part is measured on the exact surfaces.
                var near=cut.Path.Where((_,i)=>nearest[i]<request.ToolRadius+CamNear).ToImmutableArray();
                double z=cut.Z+CamAxialTolerance,top=bounds.Max.Z+1;
                if(near.IsEmpty||z>=bounds.Max.Z-1e-9)continue;
                walls+=near.Length;
                if(walls>CamMaxNear)throw CadMessage.Failure("Kernel.CamPathTooManyPiecesAlongPart",$"More than {CamMaxNear} pieces of the path run along the part and cannot all be measured exactly; use a larger chord tolerance or fewer loops.",CamMaxNear);
                double distance=CamDistance(near,z,top-z,body,bounds,request.ToolRadius+2*CamNear,token);excess=Math.Min(excess,distance-request.ToolRadius);
                if(!(distance>=request.ToolRadius-CamRadialTolerance))
                    return Fail(string.Create(CultureInfo.InvariantCulture,$"at Z{cut.Z:0.###} the tool comes within {distance:0.####} mm of the part; its radius is {request.ToolRadius:0.####} mm."));
            }
            return new CamGougeReport(true,null,excess,walls,triangles,CamMeshDeflection);
        },token);
    }
    private static global::OCCT.gp_Ax2 CamAxis(Point2d at,double z)
    {
        using var origin=new global::OCCT.gp_Pnt(at.X,at.Y,z);using var up=new global::OCCT.gp_Dir(0,0,1);return new(origin,up);
    }
    private static double CamVolume(Shape shape)
    {
        double volume=0;var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try{foreach(var s in solids)volume+=Math.Abs(s.InspectVolumeProperties().Mass);}finally{foreach(var s in solids)s?.Dispose();}
        return volume;
    }
    /// <summary>The part of a face above a height: the face itself when it is above it or vertical, nothing when it is below, and otherwise its exact upper part (both parts must add up).</summary>
    private static Shape? CamAbove(Shape face,Bounds3d box,Bounds3d body,double z)
    {
        if(box.Max.Z<=z+1e-9)return null;
        if(box.Min.Z>=z-1e-9||CamIsVertical(face))return face.Clone();
        Shape Slab(double from,double to)
        {
            using var low=new global::OCCT.gp_Pnt(body.Min.X-1,body.Min.Y-1,from);using var high=new global::OCCT.gp_Pnt(body.Max.X+1,body.Max.Y+1,to);
            using var maker=new global::OCCT.BRepPrimAPI_MakeBox(low,high);return maker.Shape();
        }
        using var upper=Slab(z,body.Max.Z+1);using var lower=Slab(body.Min.Z-1,z);
        var above=face.Common(upper);
        try
        {
            using var below=face.Common(lower);double total=CamArea(face),a=CamArea(above),b=CamArea(below);
            // A strip below the height thinner than a few micrometres is not resolved as a face; then only the upper part is compared.
            if(z-box.Min.Z<2e-3?!(a>0&&a<=total*(1+1e-6)):Math.Abs(a+b-total)>Math.Max(1e-6,total*1e-5))throw CadMessage.Failure("Kernel.CamFaceNotDividedAtHeight","A face of the part could not be divided at the cutting height; the path cannot be verified.");
            return above;
        }
        catch{above?.Dispose();throw;}
    }
    private static double CamArea(Shape shape)
    {
        double area=0;var faces=shape.GetFaces();
        try{foreach(var f in faces)area+=Math.Abs(f.InspectProperties(MassPropertyKind.Area).Mass);}finally{foreach(var f in faces)f?.Dispose();}
        return area;
    }
    /// <summary>
    /// The body over the region inside an island's loop: its highest point, and the volume of that column up to the highest point that is not body.
    /// Both come from the exact common of the body with the vertical prism over the loop.
    /// </summary>
    private static (double? Top,double Open) CamColumn(global::OCCT.TopoDS_Wire wire,double floor,Shape body,Bounds3d bounds)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
        if(!maker.IsDone())throw CadMessage.Failure("Kernel.CamIslandOutlineNotFace","The outline of an island could not be read as a face.");
        using var made=maker.Face();var s=made.GetFaceSurfaceSnapshot();
        // The face looks up, so that the prism is the column itself and not the rest of space.
        bool down=made.EvaluateFace((s.FirstUParameter+s.LastUParameter)/2,(s.FirstVParameter+s.LastVParameter)/2).Normal.Z<0;
        using var reversed=down?made.Reversed():null;Shape face=reversed??made;
        using var up=new global::OCCT.gp_Vec(0,0,bounds.Max.Z-floor+1);using var column=face.Extrude(up);
        using var common=body.Common(column);double volume=CamVolume(common);
        if(!(volume>1e-9))return(null,0);
        double top=CamBounds(common).Max.Z,full=CamArea(face)*(top-floor);
        if(!(volume<=full*(1+1e-7)+1e-9))throw CadMessage.Failure("Kernel.CamIslandBodyNotMeasured","The body over an island could not be measured.");
        return(top,Math.Max(0,full-volume));
    }
    private static bool CamIsVertical(Shape shape)
    {
        using var face=global::OCCT.TopoDSFunctions.Face(shape);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
        switch(surface.GetType())
        {
            case global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane:{using var plane=surface.Plane();using var axis=plane.Axis();using var d=axis.Direction();return Math.Abs(d.Z())<=CamVertical;}
            case global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder:{using var cylinder=surface.Cylinder();using var axis=cylinder.Axis();using var d=axis.Direction();return Math.Sqrt(d.X()*d.X()+d.Y()*d.Y())<=CamVertical;}
            case global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion:{using var d=surface.Direction();return Math.Sqrt(d.X()*d.X()+d.Y()*d.Y())<=CamVertical;}
            default:return false;
        }
    }
    /// <summary>The smallest distance between the vertical walls over the path and the faces of the body, as far as they can be within the reach. The walls rise above the body,
    /// so a wall inside the material always crosses one of its faces.</summary>
    private static double CamDistance(ImmutableArray<CamSegment> path,double z,double height,Shape body,Bounds3d bounds,double reach,CancellationToken token)
    {
        var faces=body.GetFaces();var parts=new Shape?[faces.Length];var cut=new bool[faces.Length];
        try
        {
            var boxes=faces.Select(CamBounds).ToArray();double best=double.PositiveInfinity;
            using var up=new global::OCCT.gp_Vec(0,0,height);
            foreach(var s in path)
            {
                token.ThrowIfCancellationRequested();
                var b=CamGeometry.Bounds(s);using var compound=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.BRep_Builder();builder.MakeCompound(compound);bool any=false;
                for(int i=0;i<faces.Length;i++)
                    if(boxes[i].Min.X<=b.MaxX+reach&&boxes[i].Max.X>=b.MinX-reach&&boxes[i].Min.Y<=b.MaxY+reach&&boxes[i].Max.Y>=b.MinY-reach)
                    {
                        if(!cut[i]){cut[i]=true;parts[i]=CamAbove(faces[i],boxes[i],bounds,z);}
                        if(parts[i] is {} part){builder.Add(compound,part);any=true;}
                    }
                if(!any)continue;
                using var edge=CamPathEdge(s,z);using var wall=edge.Extrude(up);
                best=Math.Min(best,wall.DistanceTo(compound).Distance);
            }
            return best;
        }
        finally{foreach(var p in parts)p?.Dispose();foreach(var f in faces)f?.Dispose();}
    }
    private static Shape CamPathEdge(CamSegment s,double z)
    {
        if(!s.IsArc)
        {
            using var p=new global::OCCT.gp_Pnt(s.Start.X,s.Start.Y,z);using var q=new global::OCCT.gp_Pnt(s.End.X,s.End.Y,z);
            using var line=new global::OCCT.BRepBuilderAPI_MakeEdge(p,q);
            if(!line.IsDone())throw CadMessage.Failure("Kernel.CamCuttingMoveTooShort","A cutting move is too short to verify.");
            return line.Edge();
        }
        double r=s.Radius;
        using var center=new global::OCCT.gp_Pnt(s.Center.X,s.Center.Y,z);using var axis=new global::OCCT.gp_Dir(0,0,Math.Sign(s.Sweep));
        using var x=new global::OCCT.gp_Dir((s.Start.X-s.Center.X)/r,(s.Start.Y-s.Center.Y)/r,0);using var frame=new global::OCCT.gp_Ax2(center,axis,x);using var circle=new global::OCCT.gp_Circ(frame,r);
        using var arc=new global::OCCT.BRepBuilderAPI_MakeEdge(circle,0,Math.Min(Math.Abs(s.Sweep),Math.Tau));
        if(!arc.IsDone())throw CadMessage.Failure("Kernel.CamCuttingMoveTooShort","A cutting move is too short to verify.");
        return arc.Edge();
    }
    private static List<CamTriangle> CamMesh(Shape body,CancellationToken token)
    {
        using var mesher=global::OCCT.Handle_BRepMesh_IncrementalMesh.Create(body,CamMeshDeflection,false,0.2,true);
        var result=new List<CamTriangle>();
        using var faces=new global::OCCT.TopExp_Explorer(body,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        for(;faces.More();faces.Next())
        {
            token.ThrowIfCancellationRequested();
            using var current=faces.Current();using var face=global::OCCT.TopoDSFunctions.Face(current);using var location=new global::OCCT.TopLoc_Location();
            using var mesh=global::OCCT.BRep_Tool.Triangulation(face,location);
            if(mesh.IsNull())throw CadMessage.Failure("Kernel.CamFaceNotTriangulated","A face of the body could not be triangulated; the path cannot be verified.");
            using var transform=location.Transformation();
            var nodes=new Vector3d[mesh.NbNodes()+1];
            for(int i=1;i<nodes.Length;i++){using var p=mesh.Node(i);using var q=p.Transformed(transform);nodes[i]=new(q.X(),q.Y(),q.Z());}
            int count=mesh.NbTriangles();
            if(result.Count+count>CamMaxTriangles)throw CadMessage.Failure("Kernel.CamBodyTooDetailed","The body is too detailed for the check of the tool path.");
            for(int i=1;i<=count;i++)
            {
                using var t=mesh.Triangle(i);result.Add(new(nodes[t.Value(1)],nodes[t.Value(2)],nodes[t.Value(3)]));
            }
        }
        return result;
    }
}

internal readonly record struct CamTriangle(Vector3d A,Vector3d B,Vector3d C);

/// <summary>Horizontal distance between the axis path and the triangles of the body above each cutting height.</summary>
internal static class CamMeshCheck
{
    /// <summary>For each piece of the path its horizontal distance to the triangles above the height, or infinity beyond the limit.</summary>
    internal static double[] Nearest(List<CamTriangle> mesh,CamCut cut,double limit,double lift,CancellationToken token)
    {
        var result=new double[cut.Path.Length];Array.Fill(result,double.PositiveInfinity);
        double z=cut.Z+lift;var boxes=cut.Path.Select(CamGeometry.Bounds).ToArray();
        double size=Math.Max(boxes.Max(b=>b.MaxX)-boxes.Min(b=>b.MinX),boxes.Max(b=>b.MaxY)-boxes.Min(b=>b.MinY)),cell=Math.Max(Math.Max(limit,.5),size/256);
        int Index(double v)=>(int)Math.Floor(v/cell);
        var cells=new Dictionary<(int,int),List<int>>();
        for(int i=0;i<boxes.Length;i++)
            for(int x=Index(boxes[i].MinX-limit);x<=Index(boxes[i].MaxX+limit);x++)for(int y=Index(boxes[i].MinY-limit);y<=Index(boxes[i].MaxY+limit);y++)
            {
                if(!cells.TryGetValue((x,y),out var list))cells[(x,y)]=list=[];
                list.Add(i);
            }
        int x0=cells.Keys.Min(k=>k.Item1),x1=cells.Keys.Max(k=>k.Item1),y0=cells.Keys.Min(k=>k.Item2),y1=cells.Keys.Max(k=>k.Item2);
        var polygon=new List<Point2d>(4);var tested=new HashSet<int>();int n=0;
        foreach(var t in mesh)
        {
            if((++n&1023)==0)token.ThrowIfCancellationRequested();
            Clip(t,z,polygon);
            if(polygon.Count==0)continue;
            double minX=polygon.Min(p=>p.X),maxX=polygon.Max(p=>p.X),minY=polygon.Min(p=>p.Y),maxY=polygon.Max(p=>p.Y);
            tested.Clear();
            for(int x=Math.Max(x0,Index(minX));x<=Math.Min(x1,Index(maxX));x++)for(int y=Math.Max(y0,Index(minY));y<=Math.Min(y1,Index(maxY));y++)
                if(cells.TryGetValue((x,y),out var near))
                    foreach(int i in near)
                    {
                        if(!tested.Add(i))continue;
                        var b=boxes[i];double reach=Math.Min(limit,result[i]);
                        if(b.MinX-reach>maxX||b.MaxX+reach<minX||b.MinY-reach>maxY||b.MaxY+reach<minY)continue;
                        double d=Distance(polygon,cut.Path[i]);
                        if(d<reach)result[i]=d;
                    }
        }
        return result;
    }
    private static void Clip(CamTriangle t,double z,List<Point2d> result)
    {
        result.Clear();
        ReadOnlySpan<Vector3d> v=[t.A,t.B,t.C];
        for(int i=0;i<3;i++)
        {
            var a=v[i];var b=v[(i+1)%3];
            if(a.Z>z)result.Add(new(a.X,a.Y));
            if(a.Z>z!=b.Z>z){double s=(z-a.Z)/(b.Z-a.Z);result.Add(new(a.X+(b.X-a.X)*s,a.Y+(b.Y-a.Y)*s));}
        }
    }
    private static double Distance(List<Point2d> polygon,CamSegment s)
    {
        if(polygon.Count==1)return CamGeometry.Project(s,polygon[0]).Distance;
        bool positive=false,negative=false;double best=double.PositiveInfinity,area=0;
        for(int i=0;i<polygon.Count;i++)
        {
            var a=polygon[i];var b=polygon[(i+1)%polygon.Count];
            best=Math.Min(best,CamGeometry.Distance(new CamSegment(a,b),s));
            double side=(b.X-a.X)*(s.Start.Y-a.Y)-(b.Y-a.Y)*(s.Start.X-a.X);
            area+=a.X*b.Y-a.Y*b.X;
            positive|=side>1e-12;negative|=side<-1e-12;
        }
        // A wall projects to a line; only a real polygon can contain the axis.
        return positive!=negative&&Math.Abs(area)>1e-9?0:best;
    }
}
