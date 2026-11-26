using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using OCCT;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Surfaces;

/// <summary>Extrusions that start or stop at planes with curved edges, cylinders and spheres, on their near or far side.</summary>
public sealed class AnalyticSpanTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static TopoDS_Shape Plane(double z,double low=-2,double high=12)
    {
        using var polygon=new BRepBuilderAPI_MakePolygon();foreach(var (x,y) in new[]{(low,low),(high,low),(high,high),(low,high)}){using var p=new gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private static TopoDS_Shape Disc(double z,double radius=9,double tilt=0)
    {
        using var at=new gp_Pnt(5,5,z);using var up=new gp_Dir(-tilt,0,1);using var axes=new gp_Ax2(at,up);using var circle=new gp_Circ(axes,radius);
        using var edge=new BRepBuilderAPI_MakeEdge(circle);using var wire=new BRepBuilderAPI_MakeWire(edge.Edge());using var maker=new BRepBuilderAPI_MakeFace(wire.Wire(),true);return maker.Face();
    }
    /// <summary>The whole round face of a cylinder along Y through (5, ·, z).</summary>
    private static TopoDS_Shape Barrel(double z,double radius,double length=30)
    {
        using var at=new gp_Pnt(5,5-length/2,z);using var along=new gp_Dir(0,1,0);using var axes=new gp_Ax3(at,along);using var cylinder=new gp_Cylinder(axes,radius);
        using var maker=new BRepBuilderAPI_MakeFace(cylinder,0,2*Math.PI,0,length);return maker.Face();
    }
    private static TopoDS_Shape Ball(double z,double radius)
    {
        using var at=new gp_Pnt(5,5,z);using var up=new gp_Dir(1,0,0);using var axes=new gp_Ax3(at,up);using var sphere=new gp_Sphere(axes,radius);using var maker=new BRepBuilderAPI_MakeFace(sphere);return maker.Face();
    }
    private static TopoDS_Shape Freeform(double z)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new ModelPoint(5*u,5*v,z+.2*u*v))).ToArray();
        return FreeformAuthoring.CreateSurfaceFace(FreeformSurfaceDefinition.Bezier(3,3,poles));
    }
    internal static async Task<(CadDocumentSession Session,ExtrudeRecipe Recipe,CadBody Target)> Setup(TopoDS_Shape from,TopoDS_Shape until,RigidTransform3d frame,ExtrusionOperation operation,
        ExtrusionSurfaceBranch start=ExtrusionSurfaceBranch.Near,ExtrusionSurfaceBranch stop=ExtrusionSurfaceBranch.Near,bool same=false,SketchProfile? profile=null)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Analytic span"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,5,frame),"Target"));var target=session.Snapshot.Bodies.Values.Single();
        foreach(var (shape,name) in new[]{(from,"From"),(until,"Until")})
        using(shape)
        {
            using var native=OcctGeometryBridge.ToNative(frame);using var placed=shape.Transformed(native);using var stored=OcctGeometryBridge.StoreShape(placed,session.Assets);
            await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name,target.PartId));
        }
        var first=session.Snapshot.Features.Values.Single(f=>f.Name=="From");var last=same?first:session.Snapshot.Features.Values.Single(f=>f.Name=="Until");
        var a=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,first.Id,session.Assets,_=>true);var b=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,last.Id,session.Assets,_=>true);
        using var inverse=OcctGeometryBridge.ToNative(frame.Inverse());
        var support=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,target.Producer!.Value,session.Assets,f=>{using var local=f.Transformed(inverse);return local.GetBoundingBox().Maximum.Z<1e-5;});
        var recipe=new ExtrudeRecipe(profile??new SketchProfile([new(3,3),new(7,3),new(7,7),new(3,7)]){PolygonHoles=[[new(4,4),new(6,4),new(6,6),new(4,6)]]},0,frame,new(Side:ExtrusionSide.Positive,Operation:operation,
            Source:operation==ExtrusionOperation.NewBody?null:target.Geometry,Termination:ExtrusionTermination.FiniteSurface,LimitFace:b,LimitGeometry:last.Result,
            SupportFace:operation==ExtrusionOperation.NewBody?null:support,SurfaceBranch:stop,FromSurface:new(a,first.Result,start)));
        return(session,recipe,target);
    }
    internal static Task Add(CadDocumentSession session,ExtrudeRecipe recipe,CadBody target)=>
        session.ExecuteAsync(new AddExtrusionCommand(recipe,"Span",target.PartId,recipe.Options!.Operation==ExtrusionOperation.NewBody?null:target.Id));
    private static double Simpson(Func<double,double> f,double a,double b)
    {const int n=400;double h=(b-a)/n,s=f(a)+f(b);for(int i=1;i<n;i++)s+=f(a+i*h)*(i%2==1?4:2);return s*h/3;}
    /// <summary>The integral of a height over the square ring.</summary>
    private static double Ring(Func<double,double,double> height)
    {
        double Square(double low,double high)=>Simpson(x=>Simpson(y=>height(x,y),low,high),low,high);
        return Square(3,7)-Square(4,6);
    }
    private static double Cylinder(double r,double x)=>Math.Sqrt(r*r-(x-5)*(x-5));
    private static double Sphere(double r,double x,double y)=>Math.Sqrt(r*r-(x-5)*(x-5)-(y-5)*(y-5));
    public static TheoryData<string,bool> Cases
    {get{var data=new TheoryData<string,bool>();foreach(var name in new[]{"disc","tilted-disc","disc-until","barrel","barrel-far","barrel-until","ball","ball-far","ball-until","through-barrel","through-ball","barrel-freeform"})foreach(var r in new[]{false,true})data.Add(name,r);return data;}}

    [Theory,MemberData(nameof(Cases))]
    public async Task TheMaterialHasItsAnalyticVolume(string name,bool rotated)
    {
        var frame=rotated?new RigidTransform3d(new(17,-9,3),Quaterniond.FromEulerDegrees(18,27,-35)):RigidTransform3d.Identity;var near=ExtrusionSurfaceBranch.Near;var far=ExtrusionSurfaceBranch.Far;
        // A freeform cap over the ring is 0.2 above its corner height on average.
        var (from,until,start,stop,volume)=name switch
        {
            "disc"=>(Disc(2),Freeform(12),near,near,12*10.2),
            "tilted-disc"=>(Disc(4,9,.1),Plane(12),near,near,12*8d),
            "disc-until"=>(Plane(2),Disc(9),near,near,12*7d),
            "barrel"=>(Barrel(10,4),Plane(20),near,near,Ring((x,_)=>10+Cylinder(4,x))),
            "barrel-far"=>(Barrel(10,4),Plane(20),far,near,Ring((x,_)=>10-Cylinder(4,x))),
            "barrel-until"=>(Plane(2),Barrel(10,4),near,near,Ring((x,_)=>8-Cylinder(4,x))),
            "ball"=>(Ball(10,6),Plane(20),near,near,Ring((x,y)=>10+Sphere(6,x,y))),
            "ball-far"=>(Ball(10,6),Plane(20),far,near,Ring((x,y)=>10-Sphere(6,x,y))),
            "ball-until"=>(Disc(2),Ball(10,6),near,far,Ring((x,y)=>8+Sphere(6,x,y))),
            "through-barrel"=>(Barrel(10,4),Plane(30),near,far,Ring((x,_)=>2*Cylinder(4,x))),
            "through-ball"=>(Ball(10,6),Plane(30),near,far,Ring((x,y)=>2*Sphere(6,x,y))),
            _=>(Barrel(10,4),Freeform(20),near,near,Ring((x,_)=>10.2+Cylinder(4,x)))
        };
        bool same=name.StartsWith("through");var (session,recipe,target)=await Setup(from,until,frame,ExtrusionOperation.NewBody,start,stop,same);
        await using var _=session;await Add(session,recipe,target);
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Span");Assert.InRange(Math.Abs(feature.Result.VolumeMm3-volume),0,2e-6);
        await Kernel.ConfirmFiniteSurfaceExtrusionAsync(recipe,feature.Result,session.Assets);
        // The limits stay the surfaces they are.
        using(var shape=OcctGeometryBridge.ReadShape(feature.Result,session.Assets))
        {
            var faces=shape.GetFaces();var types=faces.Select(f=>f.GetFaceSurfaceSnapshot().SurfaceType).ToArray();foreach(var f in faces)f.Dispose();
            if(name.Contains("barrel"))Assert.Contains(GeomAbs_SurfaceType.GeomAbs_Cylinder,types);if(name.Contains("ball"))Assert.Contains(GeomAbs_SurfaceType.GeomAbs_Sphere,types);
        }
        if(rotated)return;
        using var files=new TestFiles();string path=files.PathFor("span.cadoryx");await session.SaveAsync(new CadDocumentStorage(surfaceExtrusionResolver:Kernel),path);
        using var loaded=await new CadDocumentStorage(surfaceExtrusionResolver:Kernel).LoadAsync(path,new MemoryAssetStore());
        Assert.Equal(start,Assert.IsType<ExtrudeRecipe>(loaded.Snapshot.Features.Values.Single(f=>f.Name=="Span").Recipe).Options!.FromSurface!.Branch);
    }

    [Theory][InlineData(ExtrusionOperation.Fuse)][InlineData(ExtrusionOperation.Cut)]
    public async Task ACylinderBoundsAFuseOrACut(ExtrusionOperation operation)
    {
        // The cylinder of radius 4 around z = 5 reaches from 1 to 9 over the middle of the ring.
        var (session,recipe,target)=await Setup(Barrel(5,4),Plane(8),RigidTransform3d.Identity,operation);await using var _=session;await Add(session,recipe,target);
        double below=Ring((x,_)=>Cylinder(4,x));
        Assert.Equal(operation==ExtrusionOperation.Cut?500-below:500+12*3,session.Snapshot.Features.Values.Single(f=>f.Name=="Span").Result.VolumeMm3,5);
        await session.UndoAsync();Assert.DoesNotContain(session.Snapshot.Features.Values,f=>f.Name=="Span");
    }

    [Fact]
    public async Task WhatDoesNotBoundTheWholeProfileIsRefused()
    {
        async Task<string> Refused(TopoDS_Shape from,TopoDS_Shape until,ExtrusionSurfaceBranch start=ExtrusionSurfaceBranch.Near,ExtrusionSurfaceBranch stop=ExtrusionSurfaceBranch.Near)
        {
            var (session,recipe,target)=await Setup(from,until,RigidTransform3d.Identity,ExtrusionOperation.NewBody,start,stop);await using var _=session;var before=session.Snapshot;
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>Add(session,recipe,target));Assert.Same(before,session.Snapshot);return error.Message;
        }
        Assert.Contains("whole material profile",await Refused(Disc(2,2.5),Plane(12)));Assert.Contains("whole material profile",await Refused(Barrel(10,1.5),Plane(20)));
        Assert.Contains("whole material profile",await Refused(Ball(10,2.5),Plane(20)));Assert.Contains("whole material profile",await Refused(Barrel(10,4,3),Plane(20)));
        // Crossing, in the wrong order, or behind the profile.
        Assert.Contains("in front of the Until",await Refused(Barrel(10,4),Plane(6.3)));Assert.Contains("in front of the Until",await Refused(Barrel(10,4),Plane(3)));
        await Refused(Disc(-3),Plane(12));
        Assert.Contains("near branch",await Refused(Disc(2),Plane(12),ExtrusionSurfaceBranch.Far));
        // Both sides of a cylinder that runs along the direction are the same side.
        using var at=new gp_Pnt(5,5,-5);using var along=new gp_Dir(0,0,1);using var axes=new gp_Ax3(at,along);using var tube=new gp_Cylinder(axes,4);using var maker=new BRepBuilderAPI_MakeFace(tube,0,2*Math.PI,0,30);
        await Refused(maker.Face(),Plane(20));
        // Two freeform limits have no far side.
        await Refused(Freeform(2),Freeform(12),ExtrusionSurfaceBranch.Far);
    }
}
