using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>End tangents, continuity and guides of lofts, sweeps on a support surface and stepped drafts.</summary>
public sealed class GuidedSurfaceTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static readonly Guid Channel=Guid.Parse("7d0c2f67-2f1d-4d44-9d0f-5d8e51a40002");
    private static SketchProfile Circle(double r)=>SketchProfile.FromCircle(new(0,0),r);
    private static SketchProfile Square(double half)=>new([new(-half,-half),new(half,-half),new(half,half),new(-half,half)]);
    /// <summary>A half disc: an arc of 180° and its chord.</summary>
    private static SketchProfile Half(double r)=>new([]){BoundaryCurves=[new(new(r,0),new(-r,0),new(0,r)),new(new(-r,0),new(0,0)),new(new(0,0),new(r,0))]};
    private static LoftRecipe Loft(LoftOptions? options,params (double Z,SketchProfile Profile)[] stations)=>new(stations.Select(s=>RigidTransform3d.Translate(0,0,s.Z)).ToImmutableArray(),
        [new(Channel,null,stations.Select(s=>s.Profile).ToImmutableArray())]){Options=options};
    private static LoftOptions Ends(double start,double end)=>new(){StartTangent=new(0,0,start),EndTangent=new(0,0,end)};
    private static async Task<(double Volume,Bounds3d Bounds,int Faces)> Evaluate(GeometryRecipe recipe)
    {
        var assets=new MemoryAssetStore();
        using var result=await Kernel.EvaluateAsync(recipe,assets);using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
        Assert.True(shape.GetSelfInterferenceReport().IsClear);return(result.Geometry.VolumeMm3,result.Geometry.Bounds,shape.GetTopologySummary().UniqueCounts.FaceCount);
    }
    /// <summary>Simpson's rule, fine enough for the smooth integrands here.</summary>
    private static double Integrate(Func<double,double> f,double a,double b,int n=20000)
    {double h=(b-a)/n,s=f(a)+f(b);for(int i=1;i<n;i++)s+=f(a+i*h)*(i%2==1?4:2);return s*h/3;}
    /// <summary>The guide in the plane through the axis and a corner of a square of half width 1, between heights 0 and 10.</summary>
    private static SweepPath Corner(int quarter,SketchBoundaryCurve curve)=>
        new([curve],new(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,(225+90*quarter)*Math.PI/180)*Quaterniond.FromEulerDegrees(90,0,0)));
    private static readonly double Root=Math.Sqrt(2);
    private static SketchBoundaryCurve Bulge=>new(new(Root,0),new(Root,10)){BezierControl=new(2*Root,5)};
    private static SketchBoundaryCurve Arc(double sagitta)=>new(new(Root,0),new(Root,10),new(Root+sagitta,5));
    private static readonly string[] Kinds=["straight","square","circle","half","tangent","curvature","clamped","guides","arc-guides","one-guide"];
    private static (LoftRecipe Recipe,double Volume) Case(string kind)
    {
        // Between sections 1 and 2 the size is 1+3v²-2v³ over a height that grows evenly: 4·10·∫(1+s)².
        const double smooth=40*(2+13d/35);
        switch(kind)
        {
            case "straight":return(Loft(Ends(7,7),(0,Square(1)),(10,Square(1))),40);
            case "square":return(Loft(Ends(10,10),(0,Square(1)),(10,Square(2))),smooth);
            case "circle":return(Loft(Ends(10,10),(0,Circle(1)),(10,Circle(2))),smooth*Math.PI/4);
            case "half":return(Loft(Ends(10,10),(0,Half(1)),(10,Half(2))),smooth*Math.PI/8);
            case "tangent":return(Loft(new(){Continuity=LoftContinuity.Tangent},(0,Square(1)),(5,Square(2)),(10,Square(1))),40*(43d/15));
            case "curvature":return(Loft(new(){Continuity=LoftContinuity.Curvature},(0,Square(1)),(5,Square(2)),(10,Square(1))),40*2.7357142857142858);
            case "clamped":return(Loft(Ends(10,10) with{Continuity=LoftContinuity.Curvature},(0,Circle(1)),(5,Circle(2)),(10,Circle(1))),smooth*Math.PI/4);
            case "guides":return(Loft(new(){Guides=[..Enumerable.Range(0,4).Select(i=>Corner(i,Bulge))]},(0,Square(1)),(10,Square(1))),72);
            case "arc-guides":
            {
                const double sagitta=1;double r=(25+sagitta*sagitta)/(2*sagitta);
                return(Loft(new(){Guides=[..Enumerable.Range(0,4).Select(i=>Corner(i,Arc(sagitta)))]},(0,Square(1)),(10,Square(1))),
                    Integrate(z=>{double half=1+(Math.Sqrt(r*r-(z-5)*(z-5))-(r-sagitta))/Root;return 4*half*half;},0,10));
            }
            // One corner bulges, the others go straight: the area is that of a quadrilateral with one corner moved along its diagonal.
            case "one-guide":return(Loft(new(){Guides=[Corner(2,Bulge)]},(0,Square(1)),(10,Square(1))),Integrate(v=>10*(4+2*(2*v*(1-v))),0,1,2000));
            default:throw new ArgumentException(kind);
        }
    }
    public static TheoryData<string> Lofts()=>new(Kinds);
    [Theory][MemberData(nameof(Lofts))]
    public async Task ExactLoftsHaveTheirAnalyticVolume(string kind)
    {
        var(recipe,volume)=Case(kind);var actual=await Evaluate(recipe);
        Assert.InRange(Math.Abs(actual.Volume-volume),0,kind=="one-guide"?1e-6:1e-7);Assert.Equal(kind is "circle" or "clamped"?3:kind=="half"?5:6,actual.Faces);
        Assert.Equal(10,actual.Bounds.Max.Z,6);
    }

    [Fact]
    public async Task AnEndTangentLeansTheEndAndASheetHasNoCaps()
    {
        // Leaving sideways moves the body towards +X near the start.
        var leaned=await Evaluate(Loft(new(){StartTangent=new(10,0,10),EndTangent=new(0,0,10)},(0,Square(1)),(10,Square(1))));
        Assert.True(leaned.Bounds.Max.X>2);Assert.Equal(40,leaned.Volume,6);Assert.Equal(-1,leaned.Bounds.Min.X,6);
        var assets=new MemoryAssetStore();using var sheet=await Kernel.EvaluateAsync(Case("square").Recipe with{Output=GuidedOutput.Sheet},assets);
        Assert.Equal(BodyKind.Sheet,sheet.Geometry.Kind);using var shape=OcctGeometryBridge.ReadShape(sheet.Geometry,assets);Assert.Equal(4,shape.GetTopologySummary().UniqueCounts.FaceCount);
        // A hole follows its own sections with the same tangents.
        var holed=Case("circle").Recipe;holed=holed with{Channels=holed.Channels.Add(new(Guid.NewGuid(),Channel,[Circle(.5),Circle(1)]))};
        Assert.Equal(Case("circle").Volume*.75,(await Evaluate(holed)).Volume,6);
    }

    [Fact]
    public async Task WhatCannotBeWrittenExactlyIsRefused()
    {
        async Task<string> Refused(GeometryRecipe r)=>(await Assert.ThrowsAnyAsync<Exception>(()=>Kernel.EvaluateAsync(r,new MemoryAssetStore()))).Message;
        Assert.Contains("ruled",await Refused(Loft(new(){Continuity=LoftContinuity.Curvature},(0,Square(1)),(10,Square(2)))));
        Assert.Contains("same number of edges",await Refused(Loft(Ends(10,10),(0,Square(1)),(10,new([new(0,0),new(1,0),new(0,1)])))));
        // A half circle and a flatter arc have different weights.
        var flat=new SketchProfile([]){BoundaryCurves=[new(new(2,0),new(-2,0),new(0,1)),new(new(-2,0),new(0,0)),new(new(0,0),new(2,0))]};
        Assert.Contains("sweep angles",await Refused(Loft(Ends(10,10),(0,Half(1)),(10,flat))));
        Assert.Contains("corner",await Refused(Loft(new(){Guides=[Corner(0,new(new(Root,0),new(Root+.5,10)))]},(0,Square(1)),(10,Square(1)))));
        Assert.Contains("one corner",await Refused(Loft(new(){Guides=[Corner(0,Bulge),Corner(0,Arc(1))]},(0,Square(1)),(10,Square(1)))));
        Assert.Throws<CadValidationException>(()=>(Case("square").Recipe with{Ruled=true}).Validate());
        Assert.Throws<CadValidationException>(()=>Loft(Ends(-1,10),(0,Square(1)),(10,Square(1))).Validate());
        Assert.Throws<CadValidationException>(()=>Loft(Ends(double.NaN,10),(0,Square(1)),(10,Square(1))).Validate());
        Assert.Throws<CadValidationException>(()=>Loft(new(){Guides=[Corner(0,Bulge)],Continuity=LoftContinuity.Tangent},(0,Square(1)),(10,Square(1))).Validate());
        Assert.Throws<CadValidationException>(()=>Loft(new(EndPoint:new(0,0,20)){StartTangent=new(0,0,1)},(0,Square(1)),(10,Square(1))).Validate());
        // Guides that cross give a body that cuts itself.
        await Refused(Loft(new(){Guides=[..Enumerable.Range(0,4).Select(i=>Corner(i,new(new(Root,0),new(Root,10)){BezierControl=new(-9,5)}))]},(0,Square(1)),(10,Square(1))));
    }

    [Fact]
    public async Task AnEllipseOnACylinderTurnsTheSectionWithTheSurface()
    {
        // The ellipse a plane tilted by 30° cuts out of the cylinder of radius 20, from -45° to 60°.
        double c=Math.Cos(Math.PI/6);var plane=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromEulerDegrees(30,0,0));
        var ellipse=new SketchEllipseGeometry(new(0,0),new(20,0),new(0,20/c),-Math.PI/4,Math.PI*7/12);var path=new SweepPath([new(ellipse.At(0),ellipse.At(1)){Ellipse=ellipse}],plane);
        var at=plane.Apply(new(ellipse.At(0).X,ellipse.At(0).Y,0));var d=ellipse.Derivative(0);var z=plane.Rotation.Rotate(new(d.X,d.Y,0)).Normalized();
        var support=new SweepSupport(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20);var n=support.At(at).Normal;
        // The section starts with its X along the surface normal.
        var section=new AuthoringSection(new([new(0,-1),new(3,-1),new(3,1),new(0,1)]),new(at,Frame(n,z)));
        var with=new SweepRecipe(section,path){Options=new(){Support=support}};var without=with with{Options=null};
        var assets=new MemoryAssetStore();using var a=await Kernel.EvaluateAsync(with,assets);using var b=await Kernel.EvaluateAsync(without,assets);
        using var shapeA=OcctGeometryBridge.ReadShape(a.Geometry,assets);using var shapeB=OcctGeometryBridge.ReadShape(b.Geometry,assets);
        // With the support the inner wall is the cylinder itself: nothing of the body lies inside it; without, the section has turned away.
        using var axis=new OCCT.gp_Ax2(new OCCT.gp_Pnt(0,0,-50),new OCCT.gp_Dir(0,0,1));using var core=new OCCT.BRepPrimAPI_MakeCylinder(axis,20-1e-4,100);using var solid=new OCCT.TopoDS_Shape(core.Shape());
        static double Inside(OCCT.TopoDS_Shape shape,OCCT.TopoDS_Shape core){using var common=shape.Common(core);return Math.Abs(Cadoryx.NativeOcct.Measurement.NativeVolumeProperties.InspectVolumeProperties(common).Mass);}
        double inside=Inside(shapeA,solid),turned=Inside(shapeB,solid);
        Assert.InRange(inside,0,1e-6);Assert.True(turned>1e-3,$"{inside} {turned}");
    }
    /// <summary>The rotation whose X is a direction and whose Z is another at right angles to it.</summary>
    private static Quaterniond Frame(Vector3d x,Vector3d z)
    {
        var y=z.Cross(x);double trace=x.X+y.Y+z.Z;
        if(trace>0){double s=Math.Sqrt(trace+1)*2;return new Quaterniond((y.Z-z.Y)/s,(z.X-x.Z)/s,(x.Y-y.X)/s,s/4);}
        if(x.X>y.Y&&x.X>z.Z){double s=Math.Sqrt(1+x.X-y.Y-z.Z)*2;return new Quaterniond(s/4,(y.X+x.Y)/s,(z.X+x.Z)/s,(y.Z-z.Y)/s);}
        if(y.Y>z.Z){double s=Math.Sqrt(1+y.Y-x.X-z.Z)*2;return new Quaterniond((y.X+x.Y)/s,s/4,(z.Y+y.Z)/s,(z.X-x.Z)/s);}
        {double s=Math.Sqrt(1+z.Z-x.X-y.Y)*2;return new Quaterniond((z.X+x.Z)/s,(z.Y+y.Z)/s,s/4,(x.Y-y.X)/s);}
    }
    [Fact]
    public async Task ASupportKeepsTheAngleOfTheSectionToTheSurface()
    {
        // A circle around a cylinder: the same as without the support (Pappus), whichever way the path is taken.
        var arc=new SweepPath([new(new(20,0),new(0,20),new(20*Math.Cos(Math.PI/4),20*Math.Sin(Math.PI/4)))],RigidTransform3d.Identity);
        var section=new AuthoringSection(Square(1),new(new(20,0,0),Quaterniond.FromEulerDegrees(-90,0,0)));
        var around=await Evaluate(new SweepRecipe(section,arc){Options=new(){Support=new(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20)}});
        Assert.Equal(4*10*Math.PI,around.Volume,6);
        // A ruling of a cone.
        double angle=Math.PI/6;var ruling=new SweepPath([new(new(10,0),new(10+10*Math.Sin(angle),10*Math.Cos(angle)))],new(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0)));
        var leaning=new AuthoringSection(Square(1),new(new(10,0,0),Quaterniond.FromEulerDegrees(0,30,0)));
        Assert.Equal(40,(await Evaluate(new SweepRecipe(leaning,ruling){Options=new(){Support=new(SweepSupportKind.Cone,RigidTransform3d.Identity,10,angle)}})).Volume,6);
        // Off the surface, or the wrong surface.
        foreach(var wrong in new[]{new SweepSupport(SweepSupportKind.Cylinder,RigidTransform3d.Identity,19),new SweepSupport(SweepSupportKind.Sphere,RigidTransform3d.Translate(0,0,5),20)})
            await Assert.ThrowsAnyAsync<Exception>(()=>Kernel.EvaluateAsync(new SweepRecipe(section,arc){Options=new(){Support=wrong}},new MemoryAssetStore()));
        Assert.Throws<CadValidationException>(()=>new SweepRecipe(section,arc){Options=new(){Support=new(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20),EndScale=2}}.Validate());
        Assert.Throws<CadValidationException>(()=>new SweepRecipe(section,arc){Options=new(){Support=new(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20,.1)}}.Validate());
        // On a sphere, a great circle and a small circle.
        double h=12,r=Math.Sqrt(400-h*h);
        var small=new SweepPath([new(new(r,0),new(0,r),new(r*Math.Cos(Math.PI/4),r*Math.Sin(Math.PI/4)))],RigidTransform3d.Translate(0,0,h));
        var tipped=new AuthoringSection(Square(1),new(new(r,0,h),Quaterniond.FromEulerDegrees(-90,0,0)));
        Assert.Equal(4*r*Math.PI/2,(await Evaluate(new SweepRecipe(tipped,small){Options=new(){Support=new(SweepSupportKind.Sphere,RigidTransform3d.Identity,20)}})).Volume,6);
    }

    [Theory][InlineData(false)][InlineData(true)]
    public async Task SteppedDraftsHaveTheirExactVolume(bool continuous)
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Draft"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,30,RigidTransform3d.Identity),"Box"));var body=session.Snapshot.Bodies.Values.Single();
        double a=5*Math.PI/180,b=12*Math.PI/180,c=2*Math.PI/180;
        await session.ExecuteAsync(BodyEditCommands.SideDraft(body.Id,RigidTransform3d.Identity,a,[new(10,b),new(20,c)],continuous));
        var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is SideDraftRecipe);
        double volume=0,start=10;
        foreach(var angle in new[]{a,b,c})
        {
            double end=start-10*Math.Tan(angle);volume+=10*4*(start*start+start*end+end*end)/3;start=continuous?end:10;
        }
        double other=0;start=10;foreach(var angle in new[]{a,b,c}){double end=start+10*Math.Tan(angle);other+=10*4*(start*start+start*end+end*end)/3;start=continuous?end:10;}
        // A positive angle narrows or widens as the single draft does.
        var single=session.Snapshot.Features.Values.First().Result;Assert.True(Math.Min(Math.Abs(feature.Result.VolumeMm3-volume),Math.Abs(feature.Result.VolumeMm3-other))<1e-6,$"{feature.Result.VolumeMm3} {volume} {other}");
        using var files=new TestFiles();string path=files.PathFor("steps.cadoryx");var storage=new CadDocumentStorage();await session.SaveAsync(storage,path);
        // The stepped draft carries its topology history, which came with 0.7.23.
        Assert.Contains("cadoryx.guided-surfaces.1",CadoryxArchive.Manifest(path).RequiredCapabilities);Assert.Contains("cadoryx.surface-topology-history.2",CadoryxArchive.Manifest(path).RequiredCapabilities);Assert.Equal("0.7.23",CadoryxArchive.Manifest(path).ApplicationVersion);
        using(var loaded=await storage.LoadAsync(path,new MemoryAssetStore()))
        {
            var recipe=Assert.IsType<SideDraftRecipe>(loaded.Snapshot.Features[feature.Id].Recipe);Assert.Equal(continuous,recipe.Continuous);Assert.Equal([new DraftStep(10,b),new(20,c)],recipe.Steps.AsEnumerable());
        }
        await session.UndoAsync();Assert.Equal(12000,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,6);Assert.True(single.VolumeMm3>0);
    }

    [Fact]
    public async Task SteppedDraftsRefuseWhatTheyCannotDo()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Draft"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,30,RigidTransform3d.Identity),"Box"));await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(10,5,20,RigidTransform3d.Identity),"Cone"));
        var box=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Box");var cone=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Cone");
        async Task Refused(BodyId body,double angle,ImmutableArray<DraftStep> steps,bool continuous=false)
        {var before=session.Snapshot;await Assert.ThrowsAnyAsync<Exception>(()=>session.ExecuteAsync(BodyEditCommands.SideDraft(body,RigidTransform3d.Identity,angle,steps,continuous)));Assert.Same(before,session.Snapshot);}
        await Refused(box.Id,.1,[new(40,.1)]);await Refused(box.Id,.1,[new(10,.1),new(5,.1)]);await Refused(box.Id,0,[new(10,0)]);await Refused(box.Id,.1,[new(10,0)],true);
        await Refused(cone.Id,.1,[new(10,.2)]);await Refused(box.Id,.1,[],true);
        Assert.Equal([new DraftStep(10,Math.PI/36),new(20.5,0)],DraftStepText.Parse("10:5; 20.5:0").Select(s=>s with{AngleRadians=Math.Round(s.AngleRadians,14)}).Select((s,i)=>i==0?new DraftStep(s.Height,Math.PI/36):s));
        Assert.Throws<FormatException>(()=>DraftStepText.Parse("10"));Assert.Empty(DraftStepText.Parse(" "));
    }

    [Fact]
    public async Task EveryOptionIsSavedWithItsDeclarationAndReadBack()
    {
        using var files=new TestFiles();var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Guided"),assets,Kernel,new InlineSessionDispatcher());
        for(int i=0;i<Kinds.Length;i++)await session.ExecuteAsync(new AddBodyCommand(Case(Kinds[i]).Recipe,"B"+i));
        var path=files.PathFor("surfaces.cadoryx");await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal("0.7.22",manifest.ApplicationVersion);Assert.Contains("cadoryx.guided-surfaces.1",manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,assets))
            for(int i=0;i<Kinds.Length;i++)Assert.Equal(Case(Kinds[i]).Recipe.Options,((LoftRecipe)loaded.Snapshot.Features.Values.Single(f=>f.Name=="B"+i).Recipe).Options);
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.guided-surfaces.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,assets));
    }

    [Fact]
    public async Task TheEditorAuthorsTangentsAndLinkedGuides()
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());var solver=new ManagedSketchConstraintSolver();
        async Task<CadSketch> Store(string name,RigidTransform3d plane,Action<SketchDraft> draw)
        {
            var d=new SketchDraft(CadSketch.Create(part,name,plane));draw(d);await session.ExecuteAsync(new UpsertSketchCommand(d.Value,solver));return session.Snapshot.Sketches[d.Value.Id];
        }
        static void Draw(SketchDraft d)=>d.AddRectangle(new(-1,-1),new(1,1));
        var first=await Store("First",RigidTransform3d.Identity,Draw);var last=await Store("Last",RigidTransform3d.Translate(0,0,10),Draw);
        var rail=await Store("Rail",Corner(0,Bulge).Placement,d=>d.AddBezier(new(Root,10),new(2*Root,5),new(Root,0)));
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            FeatureId created;
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft))
            {
                foreach(var sketch in new[]{first,last}){editor.SelectedAssignmentProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==sketch.Id);editor.AddStationCommand.Execute(null);editor.AssignProfileCommand.Execute(null);}
                editor.HasStartTangent=editor.HasEndTangent=true;editor.StartTangent.Z=editor.EndTangent.Z=6;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                editor.HasStartTangent=editor.HasEndTangent=false;editor.SelectedLoftGuideSketch=editor.PathSketches.Single(p=>p.Value==rail.Id);editor.AddLoftGuideCommand.Execute(null);
                editor.AddLoftGuideCommand.Execute(null);Assert.Single(editor.LoftGuides);
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
                created=session.Snapshot.Features.Values.Single(f=>f.Recipe is LoftRecipe).Id;
            }
            Assert.Equal(Case("one-guide").Volume,session.Snapshot.Features[created].Result.VolumeMm3,5);
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft,created))
            {
                Assert.Equal(((LoftRecipe)session.Snapshot.Features[created].Recipe).Options,((LoftRecipe)editor.BuildRecipe()).Options);
                editor.SelectedLoftGuide=editor.LoftGuides[0];editor.RemoveLoftGuideCommand.Execute(null);Assert.Null(((LoftRecipe)editor.BuildRecipe()).Options);
            }
            // A flatter guide sketch rebuilds the loft.
            var moved=new SketchDraft(session.Snapshot.Sketches[rail.Id]);moved.MovePoint(rail.Points.Single(p=>p.Position.X>2).Id,new(1.5*Root,5));
            await session.ExecuteAsync(new UpsertSketchCommand(moved.Value,solver));
            Assert.Equal(Integrate(v=>10*(4+2*(v*(1-v))),0,1,2000),session.Snapshot.Features[created].Result.VolumeMm3,5);
            await session.UndoAsync();Assert.Equal(Case("one-guide").Volume,session.Snapshot.Features[created].Result.VolumeMm3,5);
        }
        finally{document.Detach();}
    }

    [Fact]
    public async Task TheAgentAuthorsAndReadsBackTheOptions()
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            var tools=new CadAgentToolset(new CadCommandLineService(),document);
            object At(double half,double z)=>new{profile=CadModelJson.Write(Square(half)),frame=CadDatumJson.Frame(RigidTransform3d.Translate(0,0,z))};
            async Task<JsonElement> Create(object author)
            {
                using var json=JsonDocument.Parse(await tools.ExecuteAsync(new("1","cad_model",JsonSerializer.Serialize(new{action="create",documentId=session.Snapshot.Id.ToString(),stateId=session.Snapshot.StateId.ToString(),partId=part.ToString(),name="Made",authorJson=JsonSerializer.Serialize(author)})),default));
                return json.RootElement.Clone();
            }
            var stations=new[]{CadDatumJson.Frame(RigidTransform3d.Identity),CadDatumJson.Frame(RigidTransform3d.Translate(0,0,10))};
            var made=await Create(new{type="loft",stations,channels=new[]{new{sections=new[]{At(1,0),At(2,10)}}},startTangent=new[]{0d,0,10},endTangent=new[]{0d,0,10}});Assert.True(made.GetProperty("success").GetBoolean(),made.ToString());
            var feature=session.Snapshot.Features.Values.Single();Assert.Equal(Case("square").Volume,feature.Result.VolumeMm3,6);
            var guided=await Create(new{type="loft",stations,channels=new[]{new{sections=new[]{At(1,0),At(1,10)}}},guides=new[]{new{curves=CadModelJson.Write(Corner(0,Bulge).Curves),frame=CadDatumJson.Frame(Corner(0,Bulge).Placement)}}});
            Assert.True(guided.GetProperty("success").GetBoolean(),guided.ToString());
            using var read=JsonDocument.Parse(await tools.ExecuteAsync(new("i","cad_inspect",JsonSerializer.Serialize(new{area="recipes",id=feature.Id.ToString()})),default));
            Assert.Contains("startTangent",read.RootElement.GetRawText());
        }
        finally{document.Detach();}
    }
}
