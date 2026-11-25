using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using OCCT;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Surfaces;

/// <summary>Extrusions that start at (or stop at) a planar face with straight edges.</summary>
public sealed class PlanarSpanTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static TopoDS_Shape Polygon(params (double X,double Y,double Z)[] points)
    {
        using var polygon=new BRepBuilderAPI_MakePolygon();foreach(var (x,y,z) in points){using var p=new gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private static TopoDS_Shape Tilted(double z,double slope)=>Polygon((-2,-2,z-2*slope),(12,-2,z+12*slope),(12,12,z+12*slope),(-2,12,z-2*slope));
    private static TopoDS_Shape Freeform(double z)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new ModelPoint(5*u,5*v,z+.2*u*v))).ToArray();
        return FreeformAuthoring.CreateSurfaceFace(FreeformSurfaceDefinition.Bezier(3,3,poles));
    }
    private static async Task<(CadDocumentSession Session,ExtrudeRecipe Recipe,CadBody Target)> Setup(TopoDS_Shape from,TopoDS_Shape until,RigidTransform3d frame,ExtrusionOperation operation)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Planar span"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,5,frame),"Target"));var target=session.Snapshot.Bodies.Values.Single();
        foreach(var (shape,name) in new[]{(from,"From"),(until,"Until")})
        using(shape)
        {
            using var native=OcctGeometryBridge.ToNative(frame);using var placed=shape.Transformed(native);using var stored=OcctGeometryBridge.StoreShape(placed,session.Assets);
            await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name,target.PartId));
        }
        var first=session.Snapshot.Features.Values.Single(f=>f.Name=="From");var last=session.Snapshot.Features.Values.Single(f=>f.Name=="Until");
        var start=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,first.Id,session.Assets,_=>true);var stop=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,last.Id,session.Assets,_=>true);
        using var inverse=OcctGeometryBridge.ToNative(frame.Inverse());
        var support=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,target.Producer!.Value,session.Assets,f=>{using var local=f.Transformed(inverse);return local.GetBoundingBox().Maximum.Z<1e-5;});
        var recipe=new ExtrudeRecipe(new SketchProfile([new(3,3),new(7,3),new(7,7),new(3,7)]){PolygonHoles=[[new(4,4),new(6,4),new(6,6),new(4,6)]]},0,frame,new(Side:ExtrusionSide.Positive,Operation:operation,
            Source:operation==ExtrusionOperation.NewBody?null:target.Geometry,Termination:ExtrusionTermination.FiniteSurface,LimitFace:stop,LimitGeometry:last.Result,
            SupportFace:operation==ExtrusionOperation.NewBody?null:support,SurfaceBranch:ExtrusionSurfaceBranch.Near,FromSurface:new(start,first.Result,ExtrusionSurfaceBranch.Near)));
        return(session,recipe,target);
    }
    private static Task Add(CadDocumentSession session,ExtrudeRecipe recipe,CadBody target)=>
        session.ExecuteAsync(new AddExtrusionCommand(recipe,"Span",target.PartId,recipe.Options!.Operation==ExtrusionOperation.NewBody?null:target.Id));

    [Theory]
    [InlineData(0.0,true,false)][InlineData(0.1,true,false)][InlineData(-0.13,true,true)][InlineData(0.1,false,false)][InlineData(0.07,false,true)]
    public async Task APlaneStartsOrEndsANewBody(double slope,bool planarFrom,bool rotated)
    {
        var frame=rotated?new RigidTransform3d(new(17,-9,3),Quaterniond.FromEulerDegrees(18,27,-35)):RigidTransform3d.Identity;
        var (session,recipe,target)=await Setup(planarFrom?Tilted(2,slope):Freeform(2),planarFrom?Freeform(12):Tilted(12,slope),frame,ExtrusionOperation.NewBody);
        await using var _=session;await Add(session,recipe,target);
        // Over a centred square ring of 12 mm² the plane is at its middle height and the freeform face 0.2 above its corner height.
        double middle=5*slope,height=planarFrom?12.2-2-middle:12+middle-2.2;
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Span");Assert.Equal(12*height,feature.Result.VolumeMm3,6);
        await Kernel.ConfirmFiniteSurfaceExtrusionAsync(recipe,feature.Result,session.Assets);
        using var files=new TestFiles();string path=files.PathFor("span.cadoryx");await session.SaveAsync(new CadDocumentStorage(surfaceExtrusionResolver:Kernel),path);
        using var loaded=await new CadDocumentStorage(surfaceExtrusionResolver:Kernel).LoadAsync(path,new MemoryAssetStore());
        Assert.NotNull(Assert.IsType<ExtrudeRecipe>(loaded.Snapshot.Features.Values.Single(f=>f.Name=="Span").Recipe).Options!.FromSurface);
    }

    [Theory][InlineData(ExtrusionOperation.Fuse)][InlineData(ExtrusionOperation.Cut)]
    public async Task TwoPlanesBoundAFuseOrACut(ExtrusionOperation operation)
    {
        var (session,recipe,target)=await Setup(Tilted(2,.05),Tilted(operation==ExtrusionOperation.Cut?4:7,-.02),RigidTransform3d.Identity,operation);
        await using var _=session;await Add(session,recipe,target);
        // From 2.25 in the middle of the ring; up to 3.9, or out of the top (z = 5) up to 6.9.
        Assert.Equal(operation==ExtrusionOperation.Cut?500-12*(3.9-2.25):500+12*(6.9-5),session.Snapshot.Features.Values.Single(f=>f.Name=="Span").Result.VolumeMm3,6);
        await session.UndoAsync();Assert.DoesNotContain(session.Snapshot.Features.Values,f=>f.Name=="Span");
    }

    [Fact]
    public async Task CurvedEdgesSmallFacesAndOtherSurfacesAreRefused()
    {
        async Task<string> Refused(TopoDS_Shape from)
        {
            var (session,recipe,target)=await Setup(from,Freeform(12),RigidTransform3d.Identity,ExtrusionOperation.NewBody);await using var _=session;var before=session.Snapshot;
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>Add(session,recipe,target));Assert.Same(before,session.Snapshot);return error.Message;
        }
        TopoDS_Shape disc;
        using(var at=new gp_Pnt(5,5,2))using(var up=new gp_Dir(0,0,1))using(var axes=new gp_Ax2(at,up))using(var circle=new gp_Circ(axes,9))
        {using var edge=new BRepBuilderAPI_MakeEdge(circle);using var wire=new BRepBuilderAPI_MakeWire(edge.Edge());using var maker=new BRepBuilderAPI_MakeFace(wire.Wire(),true);disc=maker.Face();}
        Assert.Contains("straight edges",await Refused(disc));
        Assert.Contains("whole material profile",await Refused(Polygon((4,4,2),(6,4,2),(6,9,2),(4,9,2))));
        TopoDS_Shape barrel;
        using(var at=new gp_Pnt(5,-1,-17))using(var along=new gp_Dir(0,1,0))using(var x=new gp_Dir(0,0,1))using(var axes=new gp_Ax3(at,along,x))using(var cylinder=new gp_Cylinder(axes,20))
        {using var maker=new BRepBuilderAPI_MakeFace(cylinder,-.4,.4,0,12);barrel=maker.Face();}
        Assert.Contains("unproven",await Refused(barrel));
        // Behind the sketch plane, or beyond the end, there is nothing to start from.
        await Refused(Tilted(-3,0));await Refused(Tilted(20,0));
    }
}
