using System.Collections.Immutable;
using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;
using Shape=global::OCCT.TopoDS_Shape;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Datums;

/// <summary>
/// 2026-12-09 (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): datums built from references (planes through three points, through a line and a
/// point, parallel through a point, normal to a line or a curve, tangent to a round face three ways; axes along a line or through a point
/// normal to a face; points on a curve, at a face's centre, projected, at an intersection), how they follow their sources and how a file keeps them.
/// </summary>
public sealed class DatumConstructionTests
{
    private static DatumBook With(DatumBook book,CadDatumPlane? plane=null,CadDatumAxis? axis=null,CadDatumPoint? point=null)=>book with
    {
        Planes=plane is null?book.Planes:book.Planes.SetItem(plane.Id,plane),Axes=axis is null?book.Axes:book.Axes.SetItem(axis.Id,axis),
        Points=point is null?book.Points:book.Points.SetItem(point.Id,point)
    };
    private static CadDatumPlane Plane(DefinitionId part,string name,DatumConstruction c,double offset=0)=>
        new(Guid.NewGuid(),part,name,DatumPlaneKind.Offset,DatumPlaneSource.Constructed(c),Value:offset);
    private static CadDatumAxis Axis(DefinitionId part,string name,DatumConstruction c)=>new(Guid.NewGuid(),part,name,DatumAxisKind.Construction){Construction=c};
    private static CadDatumPoint Point(DefinitionId part,string name,DatumConstruction c)=>new(Guid.NewGuid(),part,name,DatumPointKind.Construction){Construction=c};
    private static CadDatumPoint Fixed(DefinitionId part,string name,Vector3d at)=>new(Guid.NewGuid(),part,name,DatumPointKind.Independent,at);
    private static Vector3d Normal(RigidTransform3d frame)=>frame.Rotation.Rotate(Vector3d.UnitZ);
    private static void Near(Vector3d expected,Vector3d actual,double tolerance=1e-7)=>Assert.True((expected-actual).Length<=tolerance,$"expected {expected}, got {actual}");
    private static void Parallel(Vector3d expected,Vector3d actual)=>Assert.True(Math.Abs(Math.Abs(expected.Normalized().Dot(actual.Normalized()))-1)<1e-9,$"expected ±{expected}, got {actual}");

    /// <summary>The topology index of a body's vertex, edge or face as the main view reports it.</summary>
    private static async Task<ExactDatumGeometry> Pick(CadDocumentSession session,OcctGeometryKernel kernel,BodyId bodyId,global::OCCT.TopAbs_ShapeEnum kind,Func<Shape,bool> wanted)
    {
        var body=session.Snapshot.Bodies[bodyId];int index;string fingerprint;
        using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,session.Assets))using(var map=TopologySnapshot.Create(shape))
        {
            index=map.Topology.First(t=>{if(t.Kind!=kind)return false;using var sub=map.CopySubshape(t.Selection);return wanted(sub);}).Selection.Index;fingerprint=map.Fingerprint;
        }
        var path=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path;
        return await kernel.ResolveDatumReferenceAsync(session.Snapshot,path,bodyId,index,fingerprint,session.Assets);
    }
    private static bool VertexAt(Shape s,Vector3d p){var q=s.GetVertexPoint();return Math.Abs(q.X-p.X)<1e-7&&Math.Abs(q.Y-p.Y)<1e-7&&Math.Abs(q.Z-p.Z)<1e-7;}
    private static Func<Shape,bool> FacePointing(Vector3d normal,global::OCCT.GeomAbs_SurfaceType type=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)=>s=>
    {
        var f=s.GetFaceSurfaceSnapshot();if(f.SurfaceType!=type)return false;if(type!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return true;
        var n=s.EvaluateFace((f.FirstUParameter+f.LastUParameter)/2,(f.FirstVParameter+f.LastVParameter)/2).Normal;return new Vector3d(n.X,n.Y,n.Z).Dot(normal)>.999;
    };
    private static Func<Shape,bool> EdgeBetween(Vector3d a,Vector3d b)=>s=>
    {
        var e=s.GetEdgeCurveSnapshot();var p=new Vector3d(e.StartPoint.X,e.StartPoint.Y,e.StartPoint.Z);var q=new Vector3d(e.EndPoint.X,e.EndPoint.Y,e.EndPoint.Z);
        return (p-a).Length<1e-7&&(q-b).Length<1e-7||(p-b).Length<1e-7&&(q-a).Length<1e-7;
    };

    [Fact]
    public async Task PlanesAxesAndPointsFromDatumsFollowThemWhenTheyMove()
    {
        var(doc,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(doc,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        var a=Fixed(part,"A",new(0,0,5));var b=Fixed(part,"B",new(10,0,5));var c=Fixed(part,"C",new(0,10,5));var d=Fixed(part,"D",new(3,4,20));
        var along=new CadDatumAxis(Guid.NewGuid(),part,"Along",DatumAxisKind.TwoPoints,a.Id,b.Id);
        DatumGeometryRef P(CadDatumPoint p)=>DatumGeometryRef.OfDatum(DatumRefKind.DatumPoint,p.Id);
        var three=Plane(part,"Three",new(DatumConstructionKind.ThreePoints,[P(a),P(b),P(c)]),offset:2);
        var linePoint=Plane(part,"Line and point",new(DatumConstructionKind.LinePoint,[DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,along.Id),P(d)]));
        var parallel=Plane(part,"Parallel",new(DatumConstructionKind.ParallelPoint,[DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.XZ),P(d)],Reverse:true));
        var normal=Plane(part,"Normal",new(DatumConstructionKind.NormalToLine,[DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,along.Id),P(d)]));
        var onAxis=Point(part,"On axis",new(DatumConstructionKind.OnCurve,[DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,along.Id)],4,DatumCurvePosition.DistanceFromStart));
        var projected=Point(part,"Projected",new(DatumConstructionKind.Projection,[P(d),DatumGeometryRef.OfDatum(DatumRefKind.DatumPlane,three.Id)]));
        var meet=Point(part,"Meet",new(DatumConstructionKind.Intersection,[DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,along.Id),DatumGeometryRef.OfDatum(DatumRefKind.DatumPlane,normal.Id)]));
        var up=Axis(part,"Up",new(DatumConstructionKind.PointNormal,[P(d),DatumGeometryRef.OfDatum(DatumRefKind.DatumPlane,three.Id)]));
        var copy=Axis(part,"Copy",new(DatumConstructionKind.AlongLine,[DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,along.Id)]));
        var book=DatumBook.Empty with{Points=new[]{a,b,c,d,onAxis,projected,meet}.ToImmutableDictionary(p=>p.Id),Axes=new[]{along,up,copy}.ToImmutableDictionary(x=>x.Id),
            Planes=new[]{three,linePoint,parallel,normal}.ToImmutableDictionary(p=>p.Id)};
        await session.ExecuteAsync(new SetDatumsCommand(book));
        var s=session.Snapshot;s.Validate();
        Near(new(0,0,7),s.Datums.Planes[three.Id].Frame.Translation);Near(Vector3d.UnitZ,Normal(s.Datums.Planes[three.Id].Frame));
        Parallel(new(0,15,-4),Normal(s.Datums.Planes[linePoint.Id].Frame));Assert.True(Math.Abs((new Vector3d(3,4,20)-s.Datums.Planes[linePoint.Id].Frame.Translation).Dot(Normal(s.Datums.Planes[linePoint.Id].Frame)))<1e-9);
        Near(new(3,4,20),s.Datums.Planes[parallel.Id].Frame.Translation);Near(new(0,-1,0),Normal(s.Datums.Planes[parallel.Id].Frame));
        Near(new(3,4,20),s.Datums.Planes[normal.Id].Frame.Translation);Near(new(1,0,0),Normal(s.Datums.Planes[normal.Id].Frame));
        Near(new(4,0,5),s.Datums.Points[onAxis.Id].Position);Near(new(3,4,7),s.Datums.Points[projected.Id].Position);Near(new(3,0,5),s.Datums.Points[meet.Id].Position);
        Near(new(3,4,20),s.Datums.Axes[up.Id].Frame.Translation);Near(Vector3d.UnitZ,Normal(s.Datums.Axes[up.Id].Frame));Near(new(1,0,0),Normal(s.Datums.Axes[copy.Id].Frame));
        // Moving the source points moves everything built on them, in dependency order.
        await session.ExecuteAsync(new SetDatumsCommand(With(session.Snapshot.Datums,point:session.Snapshot.Datums.Points[d.Id] with{Value=new(6,4,30)})));
        s=session.Snapshot;s.Validate();
        Near(new(6,4,30),s.Datums.Planes[normal.Id].Frame.Translation);Near(new(6,0,5),s.Datums.Points[meet.Id].Position);Near(new(6,4,7),s.Datums.Points[projected.Id].Position);
        // Three points in line give no plane: the plane is frozen with its reason, and what is built on it follows into the frozen state.
        await session.ExecuteAsync(new SetDatumsCommand(With(session.Snapshot.Datums,point:session.Snapshot.Datums.Points[c.Id] with{Value=new(20,0,5)})));
        s=session.Snapshot;s.Validate();Assert.True(s.Datums.Planes[three.Id].IsStale);Assert.True(s.Datums.Points[projected.Id].IsStale);
        Assert.Equal("Db.DatumReferenceDegenerate",DatumReferences.StaleReason(s,three.Id)!.Key);Assert.Equal("Db.DatumReferenceDatumStale",DatumReferences.StaleReason(s,projected.Id)!.Key);
        Assert.Null(DatumReferences.StaleReason(s,meet.Id));
        // Back in place, it follows again.
        await session.ExecuteAsync(new SetDatumsCommand(With(session.Snapshot.Datums,point:session.Snapshot.Datums.Points[c.Id] with{Value=new(0,10,5)})));
        s=session.Snapshot;s.Validate();Assert.False(s.Datums.Planes[three.Id].IsStale);Assert.False(s.Datums.Points[projected.Id].IsStale);
    }

    [Fact]
    public async Task DatumsOnSketchPointsAndCurvesFollowTheSketchAndFreezeWhenItsEntitiesGo()
    {
        var(doc,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(doc,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        var p0=new SketchPoint(SketchEntityId.New(),new(0,0));var p1=new SketchPoint(SketchEntityId.New(),new(10,0));var p2=new SketchPoint(SketchEntityId.New(),new(4,6));
        var c0=new SketchPoint(SketchEntityId.New(),new(20,0));var a0=new SketchPoint(SketchEntityId.New(),new(25,0));var a1=new SketchPoint(SketchEntityId.New(),new(20,5));var a2=new SketchPoint(SketchEntityId.New(),new(15,0));
        var line=new SketchLine(SketchEntityId.New(),p0.Id,p1.Id);var arc=new SketchArc(SketchEntityId.New(),a0.Id,a1.Id,a2.Id);
        var sketch=CadSketch.Create(part,"Layout",RigidTransform3d.Translate(0,0,3)) with{Points=[p0,p1,p2,c0,a0,a1,a2],Lines=[line],Arcs=[arc]};
        await session.ExecuteAsync(new UpsertSketchCommand(sketch,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        DatumGeometryRef S(SketchEntityId id,DatumRefKind kind=DatumRefKind.SketchPoint)=>DatumGeometryRef.OfSketch(kind,sketch.Id,id);
        var linePoint=Plane(part,"Up from line",new(DatumConstructionKind.LinePoint,[S(line.Id,DatumRefKind.SketchCurve),DatumGeometryRef.At(new(4,0,10))]));
        var normalToArc=Plane(part,"Across arc",new(DatumConstructionKind.NormalToCurve,[S(arc.Id,DatumRefKind.SketchCurve)],.5,DatumCurvePosition.Ratio));
        var onLine=Point(part,"On line",new(DatumConstructionKind.OnCurve,[S(line.Id,DatumRefKind.SketchCurve)],2,DatumCurvePosition.DistanceFromEnd));
        var top=Point(part,"Apex",new(DatumConstructionKind.Projection,[S(p2.Id),DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.XY)]));
        await session.ExecuteAsync(new SetDatumsCommand(With(With(With(session.Snapshot.Datums,linePoint),normalToArc,point:onLine),point:top)));
        var s=session.Snapshot;s.Validate();
        Parallel(new(0,1,0),Normal(s.Datums.Planes[linePoint.Id].Frame));Near(new(20,5,3),s.Datums.Planes[normalToArc.Id].Frame.Translation);Parallel(new(1,0,0),Normal(s.Datums.Planes[normalToArc.Id].Frame));
        Near(new(8,0,3),s.Datums.Points[onLine.Id].Position);Near(new(4,6,0),s.Datums.Points[top.Id].Position);
        // Editing the sketch moves the datums built on it.
        var edited=s.Sketches[sketch.Id] with{Points=[p0,p1 with{Position=new(10,10)},p2 with{Position=new(1,2)},c0,a0,a1,a2]};
        await session.ExecuteAsync(new UpsertSketchCommand(edited,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        s=session.Snapshot;s.Validate();
        Parallel(new(7,-7,-4),Normal(s.Datums.Planes[linePoint.Id].Frame));Near(new(10-2/Math.Sqrt(2),10-2/Math.Sqrt(2),3),s.Datums.Points[onLine.Id].Position);Near(new(1,2,0),s.Datums.Points[top.Id].Position);
        // The line taken out of the sketch freezes the datums built on it, each with its reason; the others go on following.
        await session.ExecuteAsync(new UpsertSketchCommand(s.Sketches[sketch.Id] with{Lines=[]},new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        s=session.Snapshot;s.Validate();Assert.True(s.Datums.Planes[linePoint.Id].IsStale);Assert.True(s.Datums.Points[onLine.Id].IsStale);Assert.False(s.Datums.Points[top.Id].IsStale);
        Assert.Equal("Db.DatumReferenceSketchEntityGone",DatumReferences.StaleReason(s,onLine.Id)!.Key);
        // The sketch removed: everything on it is frozen where it was.
        await session.ExecuteAsync(new RemoveSketchCommand(sketch.Id));
        s=session.Snapshot;s.Validate();Assert.True(s.Datums.Points[top.Id].IsStale);Near(new(1,2,0),s.Datums.Points[top.Id].Position);
        Assert.Equal("Db.DatumReferenceSketchGone",DatumReferences.StaleReason(s,top.Id)!.Key);
    }

    [Fact]
    public async Task ModelVerticesEdgesAndFacesGiveExactDatumsPinnedToTheirFeatureRevisionAndSurviveTheFile()
    {
        using var files=new TestFiles();var(doc,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using(var session=new CadDocumentSession(doc,assets,kernel,new InlineSessionDispatcher()))
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Block",part));
            await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,12,RigidTransform3d.Translate(40,0,0)),"Pin",part));
            await session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(4,RigidTransform3d.Translate(0,60,0)),"Ball",part));
            var block=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Block").Id;var pin=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Pin").Id;
            var ball=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Ball").Id;
            var v1=await Pick(session,kernel,block,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,s=>VertexAt(s,new(0,0,30)));
            var v2=await Pick(session,kernel,block,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,s=>VertexAt(s,new(10,0,30)));
            var v3=await Pick(session,kernel,block,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,s=>VertexAt(s,new(0,20,30)));
            var vertical=await Pick(session,kernel,block,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,EdgeBetween(new(10,20,0),new(10,20,30)));
            var topFace=await Pick(session,kernel,block,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,FacePointing(Vector3d.UnitZ));
            var wall=await Pick(session,kernel,pin,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,FacePointing(Vector3d.Zero,global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder));
            var rim=await Pick(session,kernel,pin,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,s=>s.GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle&&Math.Abs(s.GetEdgeCurveSnapshot().StartPoint.Z-12)<1e-7);
            var sphere=await Pick(session,kernel,ball,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,s=>true);
            Assert.Equal(ExactDatumKind.Vertex,v1.Kind);Assert.Equal(ExactDatumKind.Line,vertical.Kind);Assert.Equal(30,vertical.Length,9);Assert.Equal(ExactDatumKind.Cylinder,wall.Kind);
            Assert.Equal(ExactDatumKind.Circle,rim.Kind);Assert.True(rim.Reference);Assert.Equal(Math.Tau,rim.Angle,9);Assert.Equal(ExactDatumKind.Surface,sphere.Kind);
            var M=DatumGeometryRef.OfModel;
            var three=Plane(part,"Top by corners",new(DatumConstructionKind.ThreePoints,[M(v1),M(v2),M(v3)]));
            var tangentAt=Plane(part,"Tangent at",new(DatumConstructionKind.TangentAtPoint,[M(wall),DatumGeometryRef.At(new(45,0,6))]));
            var tangentParallel=Plane(part,"Tangent parallel",new(DatumConstructionKind.TangentParallel,[M(wall),DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.YZ)],Alternate:true));
            var tangentAngle=Plane(part,"Tangent at 90",new(DatumConstructionKind.TangentAngle,[M(wall),DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.YZ)],Math.PI/2));
            var acrossRim=Plane(part,"Across rim",new(DatumConstructionKind.NormalToCurve,[M(rim)],.25,DatumCurvePosition.Ratio));
            var onEdge=Point(part,"On edge",new(DatumConstructionKind.OnCurve,[M(vertical)],3,DatumCurvePosition.DistanceFromStart));
            var centre=new DatumConstruction(DatumConstructionKind.FaceCenter,[M(topFace)]);centre=centre with{Native=await kernel.EvaluateDatumConstructionAsync(centre,assets)};
            var centrePoint=Point(part,"Centre",centre);
            var meet=Point(part,"Meet",new(DatumConstructionKind.Intersection,[M(vertical),DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.XY)]));
            var ballNormal=new DatumConstruction(DatumConstructionKind.PointNormal,[M(v1),M(sphere)]);ballNormal=ballNormal with{Native=await kernel.EvaluateDatumConstructionAsync(ballNormal,assets)};
            var toBall=Axis(part,"To ball",ballNormal);
            var edgeAxis=Axis(part,"Edge axis",new(DatumConstructionKind.AlongLine,[M(vertical)]));
            var book=session.Snapshot.Datums;
            foreach(var p in new[]{three,tangentAt,tangentParallel,tangentAngle,acrossRim})book=With(book,p);
            foreach(var p in new[]{onEdge,centrePoint,meet})book=With(book,point:p);
            foreach(var x in new[]{toBall,edgeAxis})book=With(book,axis:x);
            await session.ExecuteAsync(new SetDatumsCommand(book));
            var s=session.Snapshot;s.Validate();
            Near(new(0,0,30),s.Datums.Planes[three.Id].Frame.Translation);Parallel(Vector3d.UnitZ,Normal(s.Datums.Planes[three.Id].Frame));
            Near(new(1,0,0),Normal(s.Datums.Planes[tangentAt.Id].Frame));Assert.Equal(45,s.Datums.Planes[tangentAt.Id].Frame.Translation.X,9);
            Near(new(-1,0,0),Normal(s.Datums.Planes[tangentParallel.Id].Frame));Assert.Equal(35,s.Datums.Planes[tangentParallel.Id].Frame.Translation.X,9);
            Parallel(new(0,1,0),Normal(s.Datums.Planes[tangentAngle.Id].Frame));Assert.Equal(5,Math.Abs(s.Datums.Planes[tangentAngle.Id].Frame.Translation.Y),9);
            Assert.Equal(12,s.Datums.Planes[acrossRim.Id].Frame.Translation.Z,9);Assert.Equal(5,(s.Datums.Planes[acrossRim.Id].Frame.Translation-new Vector3d(40,0,12)).Length,9);
            Assert.True(Math.Abs(Normal(s.Datums.Planes[acrossRim.Id].Frame).Dot(s.Datums.Planes[acrossRim.Id].Frame.Translation-new Vector3d(40,0,12)))<1e-9);
            Assert.Equal(20,s.Datums.Points[onEdge.Id].Position.Y,9);Assert.Equal(10,s.Datums.Points[onEdge.Id].Position.X,9);
            Assert.True(Math.Abs(s.Datums.Points[onEdge.Id].Position.Z-3)<1e-9||Math.Abs(s.Datums.Points[onEdge.Id].Position.Z-27)<1e-9);
            Near(new(5,10,30),s.Datums.Points[centrePoint.Id].Position,1e-6);Near(new(10,20,0),s.Datums.Points[meet.Id].Position);
            Near(new(0,0,30),s.Datums.Axes[toBall.Id].Frame.Translation);Parallel(new Vector3d(0,60,0)-new Vector3d(0,0,30),Normal(s.Datums.Axes[toBall.Id].Frame));
            Parallel(Vector3d.UnitZ,Normal(s.Datums.Axes[edgeAxis.Id].Frame));
            // A freeform construction mixed with a moving datum is refused: the code could not follow it.
            var moving=Fixed(part,"Moving",new(1,1,40));
            Assert.Throws<CadValidationException>(()=>new DatumConstruction(DatumConstructionKind.PointNormal,[DatumGeometryRef.OfDatum(DatumRefKind.DatumPoint,moving.Id),M(sphere)])
                {Native=ballNormal.Native}.Validate());
            // The file keeps every construction and declares it; an older reader refuses it.
            var path=files.PathFor("constructions.cadoryx");var storage=new CadDocumentStorage(datumResolver:kernel);await session.SaveAsync(storage,path);
            var manifest=CadoryxArchive.Manifest(path);
            Assert.Contains(ExtendedModelingCapability.DatumReferenceConstructions,manifest.RequiredCapabilities);Assert.Equal(ExtendedModelingCapability.PartBasicsVersion,manifest.ApplicationVersion);
            using(var loaded=await storage.LoadAsync(path,assets))
            {
                loaded.Snapshot.Validate();
                // Records holding immutable arrays compare them by reference, so the parts are compared one by one.
                foreach(var (id,p) in s.Datums.Planes)
                {var q=loaded.Snapshot.Datums.Planes[id];Assert.Equal(p.Primary,q.Primary);Assert.Equal(p.Frame,q.Frame);Assert.Equal(p.Revision,q.Revision);Assert.Equal(p.SourceRevisions.ToArray(),q.SourceRevisions.ToArray());}
                foreach(var (id,a) in s.Datums.Axes)
                {var q=loaded.Snapshot.Datums.Axes[id];Assert.Equal(a.Construction,q.Construction);Assert.Equal(a.Frame,q.Frame);Assert.Equal(a.SourceRevisions.ToArray(),q.SourceRevisions.ToArray());}
                foreach(var (id,p) in s.Datums.Points)
                {var q=loaded.Snapshot.Datums.Points[id];Assert.Equal(p.Construction,q.Construction);Assert.Equal(p.Position,q.Position);Assert.Equal(p.SourceRevisions.ToArray(),q.SourceRevisions.ToArray());}
            }
            CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.DatumReferenceConstructions)});
            await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,assets));
            // Rebuilding the block freezes what is built on its topology, with the reason, and keeps its place; the pin's datums go on.
            var blockFeature=session.Snapshot.Bodies[block].Producer!.Value;
            await session.ExecuteAsync(new RecomputeCommand(blockFeature,new BoxRecipe(10,20,40,RigidTransform3d.Identity)));
            s=session.Snapshot;s.Validate();
            Assert.True(s.Datums.Planes[three.Id].IsStale);Assert.True(s.Datums.Points[centrePoint.Id].IsStale);Assert.True(s.Datums.Axes[toBall.Id].IsStale);
            Assert.False(s.Datums.Planes[tangentAt.Id].IsStale);Near(new(0,0,30),s.Datums.Planes[three.Id].Frame.Translation);
            Assert.Equal("Db.DatumReferenceFeatureRebuilt",DatumReferences.StaleReason(s,three.Id)!.Key);
        }
    }

    [Fact]
    public void ConstructionsAreInferredFromTheirReferencesAsSolidworksDoes()
    {
        var p=DatumGeometryRef.OfDatum(DatumRefKind.DatumPoint,Guid.NewGuid());var axis=DatumGeometryRef.OfDatum(DatumRefKind.DatumAxis,Guid.NewGuid());
        var plane=DatumGeometryRef.OfBasis(DocumentWorkPlaneKind.XY);
        Assert.Equal(DatumConstructionKind.ThreePoints,DatumReferences.Infer(DatumConstructionTarget.Plane,[p,p with{Datum=Guid.NewGuid()},p with{Datum=Guid.NewGuid()}])[0]);
        Assert.Equal(DatumConstructionKind.LinePoint,DatumReferences.Infer(DatumConstructionTarget.Plane,[axis,p])[0]);
        Assert.Contains(DatumConstructionKind.NormalToLine,DatumReferences.Infer(DatumConstructionTarget.Plane,[axis,p]));
        Assert.Equal(DatumConstructionKind.ParallelPoint,DatumReferences.Infer(DatumConstructionTarget.Plane,[plane,p])[0]);
        Assert.Equal(DatumConstructionKind.AlongLine,DatumReferences.Infer(DatumConstructionTarget.Axis,[axis])[0]);
        Assert.Equal(DatumConstructionKind.PointNormal,DatumReferences.Infer(DatumConstructionTarget.Axis,[p,plane])[0]);
        Assert.Equal(DatumConstructionKind.Projection,DatumReferences.Infer(DatumConstructionTarget.Point,[p,plane])[0]);
        Assert.Equal(DatumConstructionKind.Intersection,DatumReferences.Infer(DatumConstructionTarget.Point,[axis,plane])[0]);
        Assert.Empty(DatumReferences.Infer(DatumConstructionTarget.Plane,[plane,plane]));
    }
}
