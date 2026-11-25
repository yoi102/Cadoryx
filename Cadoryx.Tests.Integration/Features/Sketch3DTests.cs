using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Features;

/// <summary>3D sketch paths (lines with tangent bends, splines) and pipes swept along them.</summary>
public sealed class Sketch3DTests
{
    private static readonly ImmutableArray<Vector3d> Route=[new(0,0,0),new(300,0,0),new(300,200,0),new(300,200,150)];
    private static Sketch3DRecipe Bent(double radius=40)=>new(Route,BendRadius:radius);

    private static async Task<CadDocumentSession> Session(GeometryRecipe path)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Route"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(path,"Route"));
        return session;
    }

    [Fact]
    public async Task ABentPolylineIsAnExactTangentWire()
    {
        var recipe=Bent();
        Assert.Equal(2,recipe.Bends().Length);Assert.All(recipe.Bends(),b=>Assert.Equal(40,b.Setback,9));
        Assert.Equal(650-160+40*Math.PI,recipe.PolylineLength,9);
        await using var session=await Session(recipe);
        var body=session.Snapshot.Bodies.Values.Single();
        Assert.Equal(BodyKind.Wire,body.Geometry.Kind);
        Assert.Equal(300,body.Geometry.Bounds.Max.X,6);Assert.Equal(150,body.Geometry.Bounds.Max.Z,6);
        using var shape=OcctGeometryBridge.ReadShape(body.Geometry,session.Assets);
        Assert.Equal(recipe.PolylineLength,shape.InspectProperties(MassPropertyKind.Length).Mass,6);
        Assert.Equal(5,Cadoryx.NativeOcct.NativeBrep.CountUnique(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));
        using var files=new TestFiles();
        string path=files.PathFor("route.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        var saved=Assert.IsType<Sketch3DRecipe>(loaded.Snapshot.Features.Values.Single().Recipe);
        Assert.Equal(Route.ToArray(),saved.Points.ToArray());Assert.Equal(40,saved.BendRadius);
    }

    [Fact]
    public async Task SplinesAndClosedLoopsAreWires()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using(var spline=await kernel.EvaluateAsync(new Sketch3DRecipe(Route,Sketch3DCurve.Spline),assets))
            Assert.Equal(BodyKind.Wire,spline.Geometry.Kind);
        var loop=new Sketch3DRecipe([new(0,0,0),new(100,0,0),new(100,100,50),new(0,100,50)],BendRadius:10,Closed:true);
        Assert.Equal(4,loop.Bends().Length);
        using(var closed=await kernel.EvaluateAsync(loop,assets))Assert.Equal(BodyKind.Wire,closed.Geometry.Kind);
        Assert.Throws<CadValidationException>(()=>Bent(160).Validate());
        Assert.Throws<CadValidationException>(()=>new Sketch3DRecipe(Route,Sketch3DCurve.Spline,5).Validate());
        Assert.Throws<CadValidationException>(()=>new Sketch3DRecipe([new(0,0,0),new(0,0,0)]).Validate());
        Assert.Throws<CadValidationException>(()=>new Sketch3DRecipe([new(0,0,0),new(10,0,0),new(5,0,0)]).Validate());
    }

    [Theory][InlineData(20.0,2.0)][InlineData(10.0,0.0)]
    public async Task APipeFollowsTheRouteAndItsEdits(double diameter,double wall)
    {
        await using var session=await Session(Bent());
        var route=session.Snapshot.Bodies.Values.Single();
        var command=new AddPipeCommand(route.Id,diameter,wall,"Pipe");
        await session.ExecuteAsync(command);
        var pipe=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Pipe").Geometry;
        double area=Math.PI/4*(diameter*diameter-(wall==0?0:(diameter-2*wall)*(diameter-2*wall)));
        Assert.Equal(BodyKind.Solid,pipe.Kind);
        Assert.Equal(area*Bent().PolylineLength,pipe.VolumeMm3,area*Bent().PolylineLength*1e-4);
        Assert.Contains(command.Diagnostics,d=>d.Code=="PIPE.SWEEP");
        // Re-routing the sketch re-sweeps the pipe.
        await session.ExecuteAsync(new RecomputeCommand(route.Producer!.Value,new Sketch3DRecipe([..Route.SetItem(3,new(300,200,250))],BendRadius:40)));
        var moved=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Pipe").Geometry;
        // The pipe ends square to the vertical last segment, at the route end.
        Assert.Equal(250,moved.Bounds.Max.Z,4);
        Assert.Equal(area*(Bent().PolylineLength+100),moved.VolumeMm3,area*(Bent().PolylineLength+100)*1e-4);
        Assert.Throws<CadValidationException>(()=>new PipeRecipe(route.Geometry,10,5).Validate());
    }

    [Fact]
    public async Task TheEditorDrawsA3DSketchAndAPipe()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Route editor"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;var kernel=new OcctGeometryKernel();
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using(var editor=new WeldmentEditorViewModel(vm,kernel,WeldmentMode.Sketch3D))
            {
                Assert.True(editor.IsSketch3D);Assert.True(editor.UsesPath);Assert.True(editor.CanSetBendRadius);
                editor.Path=WeldmentEditorViewModel.FormatPath(Route);editor.BendRadius=40;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Contains("4",editor.Report);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            Assert.IsType<Sketch3DRecipe>(session.Snapshot.Features.Values.Single().Recipe);
            await using(var editor=new WeldmentEditorViewModel(vm,kernel,WeldmentMode.Pipe))
            {
                Assert.True(editor.IsPipe);Assert.Single(editor.Paths);Assert.NotNull(editor.SelectedPath);
                editor.PipeDiameter=16;editor.PipeWall=1.5;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Contains("16",editor.Report);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var pipe=session.Snapshot.Features.Values.Single(f=>f.Recipe is PipeRecipe);
            await using(var editor=new WeldmentEditorViewModel(vm,kernel,feature:pipe.Id))
            {
                Assert.True(editor.IsPipe);Assert.False(editor.CanChoosePath);Assert.Equal(16,editor.PipeDiameter);
            }
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }

    /// <summary>A rough route snapped onto axis-parallel segments of exact length by its constraints.</summary>
    private static readonly ImmutableArray<Sketch3DConstraint> RouteConstraints=
    [
        new(Sketch3DConstraintKind.Fix,0),new(Sketch3DConstraintKind.AlongX,0),new(Sketch3DConstraintKind.Length,0,Value:300),
        new(Sketch3DConstraintKind.AlongY,1),new(Sketch3DConstraintKind.Length,1,Value:200),
        new(Sketch3DConstraintKind.AlongZ,2),new(Sketch3DConstraintKind.Length,2,Value:150)
    ];
    private static readonly ImmutableArray<Vector3d> Rough=[new(0,0,0),new(290,5,3),new(305,190,-4),new(298,207,140)];

    [Fact]
    public void ConstraintsSnapARoughRouteAndCountFreedom()
    {
        var solution=Sketch3DSolver.Solve(Rough,false,RouteConstraints);
        Assert.Equal(0,solution.FreeDegrees);
        for(int i=0;i<Route.Length;i++){Assert.Equal(Route[i].X,solution.Points[i].X,6);Assert.Equal(Route[i].Y,solution.Points[i].Y,6);Assert.Equal(Route[i].Z,solution.Points[i].Z,6);}
        Assert.Equal(9,Sketch3DSolver.Solve(Rough,false,[new(Sketch3DConstraintKind.Fix,0)]).FreeDegrees);
        // A right angle and two lengths in a plane leave the plane's orientation free but fix the shape.
        var corner=Sketch3DSolver.Solve([new(0,0,0),new(10,1,0),new(11,9,0)],false,
            [new(Sketch3DConstraintKind.Fix,0),new(Sketch3DConstraintKind.Length,0,Value:10),new(Sketch3DConstraintKind.Length,1,Value:8),new(Sketch3DConstraintKind.Angle,0,1,90)]);
        Assert.Equal(Math.Sqrt(164),(corner.Points[2]-corner.Points[0]).Length,6);
        Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(Rough,false,[new(Sketch3DConstraintKind.Length,0,Value:100),new(Sketch3DConstraintKind.Length,0,Value:200)]));
        Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Validate(4,false,[new(Sketch3DConstraintKind.Length,3,Value:5)]));
        Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Validate(4,false,[new(Sketch3DConstraintKind.Angle,0,0,90)]));
        var text=WeldmentEditorViewModel.FormatConstraints(RouteConstraints);
        Assert.Equal("fix 0; x 0; length 0 300; y 1; length 1 200; z 2; length 2 150",text);
        Assert.Equal(RouteConstraints.ToArray(),WeldmentEditorViewModel.ParseConstraints(text).ToArray());
        Assert.Throws<CadValidationException>(()=>WeldmentEditorViewModel.ParseConstraints("length 0"));
    }

    [Fact]
    public async Task ConstraintValuesAreParametersThatResolveTheRoute()
    {
        await using var session=await Session(new Sketch3DRecipe(Rough,BendRadius:40){Constraints=RouteConstraints});
        var body=session.Snapshot.Bodies.Values.Single();
        Assert.Equal(150,body.Geometry.Bounds.Max.Z,5);Assert.Equal(300,body.Geometry.Bounds.Max.X,5);
        var feature=session.Snapshot.Features.Values.Single();
        var keys=ParameterTargets.All(session.Snapshot).Where(t=>t.Owner==feature.Id.Value).Select(t=>t.Property).ToArray();
        Assert.Equal(["BendRadius","Constraint2.Value","Constraint4.Value","Constraint6.Value"],keys);
        var rise=new CadParameter(Guid.NewGuid(),"rise",ParameterDimension.Length,"250 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([rise],[new ParameterBinding(Guid.NewGuid(),rise.Id,ParameterTarget.Feature(feature.Id,"Constraint6.Value"))])));
        Assert.Equal(250,session.Snapshot.Bodies.Values.Single().Geometry.Bounds.Max.Z,5);
        using var files=new TestFiles();
        string path=files.PathFor("constrained.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        var saved=Assert.IsType<Sketch3DRecipe>(loaded.Snapshot.Features.Values.Single().Recipe);
        Assert.Equal(250,saved.Constraints[6].Value);Assert.Equal(RouteConstraints.Length,saved.Constraints.Length);
    }

    private static Sketch3DConstraint C(Sketch3DConstraintKind kind,int a,int b=-1,double value=0)=>new(kind,a,b,value);

    [Fact]
    public void FurtherConstraintsAreMet()
    {
        ImmutableArray<Vector3d> rough=[new(0,0,0),new(52,3,1),new(47,44,2),new(-3,38,9),new(20,20,30)];
        var points=Sketch3DSolver.Solve(rough,false,[C(Sketch3DConstraintKind.Fix,0),C(Sketch3DConstraintKind.PlaneZ,1,value:5),C(Sketch3DConstraintKind.PlaneX,2,value:50),
            C(Sketch3DConstraintKind.PlaneY,3,value:40),C(Sketch3DConstraintKind.Distance,0,4,45),C(Sketch3DConstraintKind.EqualLength,0,2),C(Sketch3DConstraintKind.Coplanar,0,2)]).Points;
        Assert.Equal(5,points[1].Z,9);Assert.Equal(50,points[2].X,9);Assert.Equal(40,points[3].Y,9);Assert.Equal(45,(points[4]-points[0]).Length,8);
        Assert.Equal((points[1]-points[0]).Length,(points[3]-points[2]).Length,8);
        Assert.Equal(0,(points[1]-points[0]).Normalized().Cross((points[3]-points[2]).Normalized()).Dot((points[2]-points[0]).Normalized()),8);
        // The last point lands on the first segment's line.
        var online=Sketch3DSolver.Solve(rough,false,[C(Sketch3DConstraintKind.Fix,0),C(Sketch3DConstraintKind.Fix,1),C(Sketch3DConstraintKind.PointOnLine,4,0)]);
        Assert.Equal(0,(online.Points[4]-rough[0]).Cross((rough[1]-rough[0]).Normalized()).Length,8);Assert.Equal(7,online.FreeDegrees);
        foreach(var wrong in new[]{C(Sketch3DConstraintKind.PointOnLine,1,0),C(Sketch3DConstraintKind.Distance,1,1,5),C(Sketch3DConstraintKind.Distance,0,1,0),C(Sketch3DConstraintKind.PlaneX,5,value:1),C(Sketch3DConstraintKind.PlaneX,0,1,1),C(Sketch3DConstraintKind.EqualLength,0,0)})
            Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Validate(5,false,[wrong]));
        ImmutableArray<Sketch3DConstraint> all=[C(Sketch3DConstraintKind.PlaneX,0,value:-1.5),C(Sketch3DConstraintKind.Distance,0,4,45),C(Sketch3DConstraintKind.EqualLength,0,2),C(Sketch3DConstraintKind.PointOnLine,4,0),C(Sketch3DConstraintKind.Coplanar,0,2),C(Sketch3DConstraintKind.TangentY,0)];
        var text=WeldmentEditorViewModel.FormatConstraints(all);Assert.Equal("planex 0 -1.5; distance 0 4 45; equal 0 2; online 4 0; coplanar 0 2; tangenty 0",text);
        Assert.Equal(all.ToArray(),WeldmentEditorViewModel.ParseConstraints(text).ToArray());
    }

    [Fact]
    public void AConflictNamesOnlyTheConstraintsInvolved()
    {
        var error=Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(Rough,false,[..RouteConstraints,C(Sketch3DConstraintKind.PlaneX,1,value:250)]));
        Assert.Contains("Fix 1",error.Message);Assert.Contains("AlongX 1",error.Message);Assert.Contains("Length 1 300",error.Message);Assert.Contains("PlaneX 2 250",error.Message);
        Assert.DoesNotContain("AlongY",error.Message);Assert.DoesNotContain("AlongZ",error.Message);Assert.DoesNotContain("Length 2",error.Message);
        var pair=Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(Rough,false,[C(Sketch3DConstraintKind.Parallel,0,1),C(Sketch3DConstraintKind.Length,0,value:100),C(Sketch3DConstraintKind.Length,2,value:9),C(Sketch3DConstraintKind.Length,0,value:200)]));
        Assert.EndsWith("Length 1 100; Length 1 200",pair.Message);
    }

    [Fact]
    public async Task ASplineLeavesItsEndsAlongTheirTangentsAndIsStored()
    {
        ImmutableArray<Vector3d> points=[new(0,0,0),new(40,30,10),new(90,20,30)];
        foreach(var tangents in new[]{new[]{C(Sketch3DConstraintKind.TangentX,0)},[C(Sketch3DConstraintKind.TangentZ,2)],[C(Sketch3DConstraintKind.TangentY,0),C(Sketch3DConstraintKind.TangentX,2)]})
        {
            await using var session=await Session(new Sketch3DRecipe(points,Sketch3DCurve.Spline){Constraints=[..tangents]});
            using var shape=OcctGeometryBridge.ReadShape(session.Snapshot.Bodies.Values.Single().Geometry,session.Assets);
            var edge=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE).Single();using var native=global::OCCT.TopoDSFunctions.Edge(edge);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native);
            foreach(var t in tangents)
            {
                var v=edge.EvaluateEdge(t.A==0?curve.FirstParameter():curve.LastParameter()).Tangent;var d=new Vector3d(v.X,v.Y,v.Z).Normalized();
                Assert.Equal(1,Math.Abs(t.TangentAxis switch{0=>d.X,1=>d.Y,_=>d.Z}),9);
            }
            edge.Dispose();
            using var files=new TestFiles();string path=files.PathFor("tangent.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
            Assert.Equal(tangents,Assert.IsType<Sketch3DRecipe>(loaded.Snapshot.Features.Values.Single().Recipe).Constraints.ToArray());
        }
        foreach(var bad in new[]{new Sketch3DRecipe(points){Constraints=[C(Sketch3DConstraintKind.TangentX,0)]},new Sketch3DRecipe(points,Sketch3DCurve.Spline){Constraints=[C(Sketch3DConstraintKind.TangentX,1)]},
            new Sketch3DRecipe(points,Sketch3DCurve.Spline,Closed:true){Constraints=[C(Sketch3DConstraintKind.TangentX,0)]}})Assert.Throws<CadValidationException>(bad.Validate);
    }

    [Fact]
    public async Task OnlyNewConstraintKindsDeclareTheirCapability()
    {
        foreach(bool extended in new[]{false,true})
        {
            await using var session=await Session(new Sketch3DRecipe(Rough){Constraints=extended?[C(Sketch3DConstraintKind.PlaneZ,1,value:3)]:RouteConstraints});
            using var files=new TestFiles();string path=files.PathFor("c.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
            Assert.Equal(extended,CadoryxArchive.Manifest(path).RequiredCapabilities.Contains(ExtendedModelingCapability.Sketch3DRelations));
        }
    }

    [Fact]
    public async Task APipeAlongSharpCornersIsMitred()
    {
        await using var session=await Session(new Sketch3DRecipe(Route));
        var route=session.Snapshot.Bodies.Values.Single();
        await session.ExecuteAsync(new AddPipeCommand(route.Id,20,2,"Mitred"));
        var pipe=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Mitred").Geometry;
        double area=Math.PI/4*(400-256);
        Assert.Equal(BodyKind.Solid,pipe.Kind);
        Assert.Equal(area*650,pipe.VolumeMm3,area*650*1e-4);
        // The mitre reaches past the corner by the pipe radius.
        Assert.Equal(310,pipe.Bounds.Max.X,3);
    }
}
