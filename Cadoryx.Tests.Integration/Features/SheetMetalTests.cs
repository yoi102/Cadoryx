using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Features;

public sealed class SheetMetalTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    private static SheetMetalRecipe Tray(bool flat=false,SheetMetalBendDirection direction=SheetMetalBendDirection.Up,ImmutableArray<Point2d>? outline=null)=>
        new(outline??Rectangle,2,1,0.44,[..Enumerable.Range(0,4).Select(i=>new SheetMetalFlange(i,20,90,direction))],RigidTransform3d.Identity,flat);

    private static async Task<GeometryAssetRef> Evaluate(GeometryRecipe recipe)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        using var result=await kernel.EvaluateAsync(recipe,assets);return result.Geometry;
    }

    [Fact]
    public async Task FoldedTrayHasExactBendVolumeAndHeight()
    {
        var g=await Evaluate(Tray());
        double bends=320*(20*2+Math.PI/4*(3*3-1*1));
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal(100*60*2+bends,g.VolumeMm3,3);
        Assert.Equal(23,g.Bounds.Max.Z,4);Assert.Equal(0,g.Bounds.Min.Z,4);
        Assert.Equal(-3,g.Bounds.Min.X,4);Assert.Equal(103,g.Bounds.Max.X,4);
        var reversed=await Evaluate(Tray(outline:[..Rectangle.Reverse()]));
        Assert.Equal(g.VolumeMm3,reversed.VolumeMm3,3);Assert.Equal(g.Bounds.Max.Z,reversed.Bounds.Max.Z,6);Assert.Equal(g.Bounds.Min.X,reversed.Bounds.Min.X,6);
    }

    [Fact]
    public async Task DownwardFlangesHangBelowTheBase()
    {
        var g=await Evaluate(Tray(direction:SheetMetalBendDirection.Down));
        Assert.Equal(-21,g.Bounds.Min.Z,4);Assert.Equal(2,g.Bounds.Max.Z,4);
    }

    [Fact]
    public async Task FlatPatternUsesTheBendAllowance()
    {
        var recipe=Tray(flat:true);var table=recipe.BendTable();
        double allowance=Math.PI/2*(1+0.44*2);
        Assert.All(table,b=>Assert.Equal(allowance,b.Allowance,10));
        Assert.All(table,b=>Assert.Equal(2*3-allowance,b.Deduction,10));
        var g=await Evaluate(recipe);
        Assert.Equal(2*recipe.FlatArea,g.VolumeMm3,3);
        Assert.Equal(-(20+allowance),g.Bounds.Min.X,4);Assert.Equal(2,g.Bounds.Max.Z,4);
    }

    [Fact]
    public async Task CollidingFlangesAtAReflexCornerAreRejected()
    {
        ImmutableArray<Point2d> l=[new(0,0),new(60,0),new(60,30),new(30,30),new(30,60),new(0,60)];
        var recipe=new SheetMetalRecipe(l,2,1,0.5,[new(2,20),new(3,20)],RigidTransform3d.Identity);
        await Assert.ThrowsAsync<CadValidationException>(()=>Evaluate(recipe));
        Assert.Throws<CadValidationException>(()=>(recipe with{Flanges=[new(2,20),new(2,10)]}).Validate());
        Assert.Throws<CadValidationException>(()=>(recipe with{KFactor=1.5}).Validate());
    }

    [Fact]
    public async Task AnEndInsetClearsFlangesAtAReflexCorner()
    {
        ImmutableArray<Point2d> l=[new(0,0),new(60,0),new(60,30),new(30,30),new(30,60),new(0,60)];
        var recipe=new SheetMetalRecipe(l,2,1,0.5,[new(2,20,EndInset:3.5),new(3,20)],RigidTransform3d.Identity);
        var g=await Evaluate(recipe);
        double perMm=20*2+Math.PI/4*(3*3-1*1);
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal(Math.Abs(SheetMetalRecipe.SignedArea(l))*2+(26.5+30)*perMm,g.VolumeMm3,3);
        // The developed strips (BA + L ≈ 23.1 mm wide) still overlap in the notch, so the flat blank is rejected
        // until the inset also clears the neighbouring strip.
        await Assert.ThrowsAsync<CadValidationException>(()=>Evaluate(recipe with{Flat=true}));
        var cleared=recipe with{Flat=true,Flanges=[new(2,20,EndInset:24),new(3,20)]};
        var flat=await Evaluate(cleared);
        Assert.Equal(2*cleared.FlatArea,flat.VolumeMm3,3);
        Assert.Throws<CadValidationException>(()=>(recipe with{Flanges=[new(2,20,StartInset:20,EndInset:10)]}).Validate());
        Assert.Throws<CadValidationException>(()=>(recipe with{Flanges=[new(2,20,StartInset:-1)]}).Validate());
    }

    /// <summary>A 180° flange with zero inner radius folds flat back onto the plate (closed hem); 180° with a radius is an open hem.</summary>
    [Theory][InlineData(0.0)][InlineData(1.0)]
    public async Task HemsFoldTheFlangeBackOverThePlate(double radius)
    {
        var recipe=new SheetMetalRecipe(Rectangle,2,radius,0.44,[new(0,15,180)],RigidTransform3d.Identity);
        var g=await Evaluate(recipe);
        double bend=Math.PI*((radius+2)*(radius+2)-radius*radius)/2;
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal(100*60*2+100*(15*2+bend),g.VolumeMm3,3);
        Assert.Equal(4+2*radius,g.Bounds.Max.Z,4);Assert.Equal(-(radius+2),g.Bounds.Min.Y,4);
        var flat=await Evaluate(recipe with{Flat=true});
        Assert.Equal(2*(recipe with{Flat=true}).FlatArea,flat.VolumeMm3,3);
    }

    /// <summary>Insets run along the outline direction, so the same physical flange results from either winding.</summary>
    [Fact]
    public void InsetsFollowTheOutlineDirectionForBothWindings()
    {
        var kernel=new OcctGeometryKernel();
        var ccw=new SheetMetalRecipe(Rectangle,2,1,0.44,[new(0,20,StartInset:10,EndInset:30)],RigidTransform3d.Identity);
        var cw=new SheetMetalRecipe([new(100,0),new(0,0),new(0,60),new(100,60)],2,1,0.44,[new(0,20,StartInset:30,EndInset:10)],RigidTransform3d.Identity);
        foreach(var recipe in new[]{ccw,cw})
        {
            using var shape=kernel.SheetMetalShape(recipe,CancellationToken.None);
            double Inside(double x0,double x1)
            {
                using var maker=new global::OCCT.BRepPrimAPI_MakeBox(new global::OCCT.gp_Pnt(x0,-30,-1),x1-x0,30,40);using var probe=maker.Shape();
                using var common=shape.Common(probe);return common.InspectVolumeProperties().Mass;
            }
            Assert.Equal(0,Inside(0,10),6);Assert.Equal(0,Inside(70,100),6);
            Assert.Equal(60*(20*2+Math.PI/4*(3*3-1*1)),Inside(10,70),3);
        }
    }

    [Fact]
    public async Task SheetMetalStoresAndDrivesParameters()
    {
        var assets=new MemoryAssetStore();using var files=new TestFiles();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Sheet"),assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Tray(),"Tray"));
        var feature=session.Snapshot.Features.Values.Single();
        var keys=ParameterTargets.All(session.Snapshot).Where(t=>t.Owner==feature.Id.Value).Select(t=>t.Property).ToArray();
        Assert.Contains("Flange0.Length",keys);Assert.Contains("KFactor",keys);
        var length=new CadParameter(Guid.NewGuid(),"wall",ParameterDimension.Length,"30 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([length],[new ParameterBinding(Guid.NewGuid(),length.Id,ParameterTarget.Feature(feature.Id,"Flange0.Length"))])));
        var driven=(SheetMetalRecipe)session.Snapshot.Features[feature.Id].Recipe;
        Assert.Equal(30,driven.Flanges[0].Length);
        Assert.Contains("Flange1.EndInset",keys);
        var relief=new CadParameter(Guid.NewGuid(),"relief",ParameterDimension.Length,"4 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([length,relief],[new ParameterBinding(Guid.NewGuid(),length.Id,ParameterTarget.Feature(feature.Id,"Flange0.Length")),
            new ParameterBinding(Guid.NewGuid(),relief.Id,ParameterTarget.Feature(feature.Id,"Flange1.EndInset"))])));
        driven=(SheetMetalRecipe)session.Snapshot.Features[feature.Id].Recipe;
        Assert.Equal(4,driven.Flanges[1].EndInset);
        string path=files.PathFor("sheet.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        var saved=(SheetMetalRecipe)loaded.Snapshot.Features.Values.Single().Recipe;
        Assert.Equal(driven.Profile.ToArray(),saved.Profile.ToArray());Assert.Equal(driven.Flanges.ToArray(),saved.Flanges.ToArray());
        Assert.Equal((driven.Thickness,driven.BendRadius,driven.KFactor,driven.Flat),(saved.Thickness,saved.BendRadius,saved.KFactor,saved.Flat));
    }

    [Fact]
    public async Task EditorPreviewsCommitsAndReopensAsFlatPattern()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Sheet editor"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using(var editor=new SheetMetalEditorViewModel(vm,kernel))
            {
                Assert.Equal(4,editor.Flanges.Count);Assert.Contains("BA",editor.BendTable);
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Empty(session.Snapshot.Features);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var feature=session.Snapshot.Features.Values.Single();Assert.IsType<SheetMetalRecipe>(feature.Recipe);
            await using(var editor=new SheetMetalEditorViewModel(vm,kernel,feature.Id))
            {
                editor.Flat=true;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var flat=(SheetMetalRecipe)session.Snapshot.Features[feature.Id].Recipe;
            Assert.True(flat.Flat);Assert.Equal(2,session.Snapshot.Bodies.Values.Single().Geometry.Bounds.Max.Z,4);
            Assert.Throws<CadValidationException>(()=>SheetMetalEditorViewModel.ParseOutline("0,0; 1"));
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }

    private static readonly ImmutableArray<Point2d> Window=[new(40,20),new(60,20),new(60,40),new(40,40)];

    [Fact]
    public async Task CutoutsGoThroughTheBaseFoldedAndFlat()
    {
        var recipe=Tray() with{Cutouts=[Window],RoundCutouts=[new(new(20,30),5)]};
        double bends=320*(20*2+Math.PI/4*(3*3-1*1));
        Assert.Equal(6000-400-25*Math.PI,recipe.BaseArea,9);
        var g=await Evaluate(recipe);
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal((6000-400-25*Math.PI)*2+bends,g.VolumeMm3,3);
        var flat=await Evaluate(recipe with{Flat=true});
        Assert.Equal(2*(recipe with{Flat=true}).FlatArea,flat.VolumeMm3,3);
        // A cut-out has to stay inside the outline.
        Assert.Throws<CadValidationException>(()=>(recipe with{Cutouts=[[new(90,20),new(110,20),new(110,40),new(90,40)]]}).Validate());
        Assert.Throws<CadValidationException>(()=>(recipe with{RoundCutouts=[new(new(2,30),5)]}).Validate());
        // Stored and reloaded with its cut-outs.
        var assets=new MemoryAssetStore();using var files=new TestFiles();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Cut-outs"),assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe with{CloseCorners=true},"Tray"));
        string path=files.PathFor("cutouts.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        var saved=(SheetMetalRecipe)loaded.Snapshot.Features.Values.Single().Recipe;
        Assert.Equal(Window.ToArray(),saved.Cutouts.Single().ToArray());Assert.Equal(new CircularSketchRegion(new(20,30),5),saved.RoundCutouts.Single());
        Assert.True(saved.CloseCorners);
    }

    /// <summary>At each corner of the tray the first wall runs on by R + T and the next one back by R, filling the corner column.</summary>
    [Fact]
    public async Task ClosedCornersJoinTheWalls()
    {
        var open=Tray();var closed=open with{CloseCorners=true};
        Assert.Equal(4,closed.ClosedCorners().Length);
        var kernel=new OcctGeometryKernel();
        double Corner(SheetMetalRecipe recipe)
        {
            using var shape=kernel.SheetMetalShape(recipe,CancellationToken.None);
            using var maker=new global::OCCT.BRepPrimAPI_MakeBox(new global::OCCT.gp_Pnt(101,-3,3),2,3,20);using var probe=maker.Shape();
            using var common=shape.Common(probe);return common.InspectVolumeProperties().Mass;
        }
        Assert.Equal(0,Corner(open),6);Assert.Equal(2*3*20,Corner(closed),4);
        var g=await Evaluate(closed);var o=await Evaluate(open);
        Assert.Equal(o.VolumeMm3+4*(3*20+1*20)*2,g.VolumeMm3,3);
        Assert.Equal(BodyKind.Solid,g.Kind);
        var flat=await Evaluate(closed with{Flat=true});
        Assert.Equal(2*(closed with{Flat=true}).FlatArea,flat.VolumeMm3,3);
        // Clockwise outlines close the same corners, and an inset at a corner leaves it open.
        Assert.Equal(g.VolumeMm3,(await Evaluate(Tray(outline:[..Rectangle.Reverse()]) with{CloseCorners=true})).VolumeMm3,3);
        var inset=closed with{Flanges=closed.Flanges.SetItem(0,closed.Flanges[0] with{EndInset=5})};
        Assert.Equal(3,inset.ClosedCorners().Length);
        Assert.Empty((closed with{Flanges=[..closed.Flanges.Select(f=>f with{AngleDegrees=80})]}).ClosedCorners());
    }

    [Fact]
    public void EditorParsesCutouts()
    {
        var (polygons,circles)=SheetMetalEditorViewModel.ParseCutouts("40,20; 60,20; 60,40; 40,40 | 20,30,5");
        Assert.Equal(Window.ToArray(),polygons.Single().ToArray());Assert.Equal(new CircularSketchRegion(new(20,30),5),circles.Single());
        Assert.Throws<CadValidationException>(()=>SheetMetalEditorViewModel.ParseCutouts("1,2,x"));
        var recipe=Tray() with{Cutouts=[Window],RoundCutouts=[new(new(20,30),5)]};
        var (again,round)=SheetMetalEditorViewModel.ParseCutouts(SheetMetalEditorViewModel.FormatCutouts(recipe));
        Assert.Equal(Window.ToArray(),again.Single().ToArray());Assert.Single(round);
    }

    /// <summary>A "D" plate: a 100 × 60 rectangle whose right edge is a convex half circle of radius 30 about (100,30).</summary>
    private static SheetMetalRecipe DPlate(params SheetMetalFlange[] flanges)=>
        new([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[..flanges],RigidTransform3d.Identity){Bulges=[0,1,0,0]};

    [Fact]
    public async Task AFlangeOnACurvedEdgeFollowsTheArc()
    {
        var recipe=DPlate(new SheetMetalFlange(1,20));
        Assert.Equal(Math.PI*30,recipe.EdgeLength(1),9);Assert.Equal(6000+450*Math.PI,recipe.BaseArea,9);
        var g=await Evaluate(recipe);
        // Pappus: the wall (40 mm² at radius 32) and the bend (2π mm² with its centroid 13/(3π) outside the edge) swept through π.
        double flange=Math.PI*(40*32+2*Math.PI*(30+13/(3*Math.PI)));
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal((6000+450*Math.PI)*2+flange,g.VolumeMm3,3);
        Assert.Equal(133,g.Bounds.Max.X,4);Assert.Equal(23,g.Bounds.Max.Z,4);
        // The same part described clockwise, and an inset along the arc.
        var cw=new SheetMetalRecipe([new(0,60),new(100,60),new(100,0),new(0,0)],2,1,0.44,[new(1,20)],RigidTransform3d.Identity){Bulges=[0,-1,0,0]};
        Assert.Equal(g.VolumeMm3,(await Evaluate(cw)).VolumeMm3,3);
        var inset=await Evaluate(DPlate(new SheetMetalFlange(1,20,StartInset:Math.PI*15)));
        Assert.Equal((6000+450*Math.PI)*2+flange/2,inset.VolumeMm3,3);
        // The flat pattern lays the flange out as an annular strip of width BA + L.
        var flat=recipe with{Flat=true};double width=Math.PI/2*(1+0.44*2)+20;
        Assert.Equal(6000+450*Math.PI+Math.PI/2*((30+width)*(30+width)-900),flat.FlatArea,9);
        Assert.Equal(2*flat.FlatArea,(await Evaluate(flat)).VolumeMm3,3);
        // Straight flanges still meet the curved edge.
        Assert.Equal(BodyKind.Solid,(await Evaluate(DPlate(new SheetMetalFlange(0,15),new SheetMetalFlange(1,20,StartInset:3,EndInset:3)))).Kind);
    }

    [Fact]
    public async Task ConcaveEdgesTakeFlangesUntilTheArcCentre()
    {
        // The top edge dips 25 mm into the plate (bulge −0.5, radius 62.5).
        var dip=new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[new(2,15)],RigidTransform3d.Identity){Bulges=[0,0,-0.5,0]};
        Assert.Equal(6000-(62.5*62.5*(4*Math.Atan(0.5)-Math.Sin(4*Math.Atan(0.5)))/2),dip.BaseArea,6);
        var g=await Evaluate(dip);
        Assert.Equal(BodyKind.Solid,g.Kind);Assert.Equal(18,g.Bounds.Max.Z,4);
        // Toward the arc centre (50, 97.5) the wall ends 3 mm inside the arc ends: 60 + 3·0.6.
        Assert.Equal(61.8,g.Bounds.Max.Y,4);
        // A 4 mm notch (radius 2) is tighter than the 3 mm wall offset, so its flange would cross the notch centre.
        var notch=new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(52,60),new(48,60),new(0,60)],2,1,0.44,[new(3,10)],RigidTransform3d.Identity)
            {Bulges=[0,0,0,-1,0,0]};
        await Assert.ThrowsAsync<CadValidationException>(()=>Evaluate(notch));
        Assert.Throws<CadValidationException>(()=>(dip with{Bulges=[0,0,1.5,0]}).Validate());
        Assert.Throws<CadValidationException>(()=>(dip with{Bulges=[0,0,-0.5]}).Validate());
    }

    [Fact]
    public async Task CurvedEdgesAreStoredAndEdited()
    {
        var recipe=DPlate(new SheetMetalFlange(1,20));
        var (points,bulges)=SheetMetalEditorViewModel.ParseShape(SheetMetalEditorViewModel.FormatOutline(recipe));
        Assert.Equal(recipe.Profile.ToArray(),points.ToArray());Assert.Equal(new double[]{0,1,0,0},bulges.ToArray());
        Assert.Empty(SheetMetalEditorViewModel.ParseShape("0,0; 1,0; 1,1").Bulges);
        Assert.Throws<CadValidationException>(()=>SheetMetalEditorViewModel.ParseShape("0,0,1,2; 1,0; 1,1"));
        var assets=new MemoryAssetStore();using var files=new TestFiles();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("D"),assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe,"D"));
        string path=files.PathFor("d.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        var saved=(SheetMetalRecipe)loaded.Snapshot.Features.Values.Single().Recipe;
        Assert.Equal(new double[]{0,1,0,0},saved.Bulges.ToArray());
        Assert.Equal(session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,loaded.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
    }

    /// <summary>A triangular tray turns 120° at each corner; the walls are mitred on the bisectors and meet.</summary>
    [Fact]
    public async Task NonSquareCornersCloseWithMitres()
    {
        double h=50*Math.Sqrt(3);
        ImmutableArray<Point2d> triangle=[new(0,0),new(100,0),new(50,h)];
        var open=new SheetMetalRecipe(triangle,2,1,0.44,[new(0,20),new(1,20),new(2,20)],RigidTransform3d.Identity);
        var closed=open with{CloseCorners=true};
        Assert.Equal(3,closed.ClosedCorners().Length);
        Assert.All(closed.ClosedCorners(),c=>Assert.Equal(2*Math.PI/3,closed.CornerTurn(c),9));
        var g=await Evaluate(closed);
        double plate=Math.Sqrt(3)/4*100*100*2,flanges=3*100*(20*2+Math.PI/4*(3*3-1*1)),mitres=3*Math.Sqrt(3)*(9-1)/2*(20+20);
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal(plate+flanges+mitres,g.VolumeMm3,3);
        Assert.Equal(plate+flanges,(await Evaluate(open)).VolumeMm3,3);
        var flat=closed with{Flat=true};
        Assert.Equal(2*flat.FlatArea,(await Evaluate(flat)).VolumeMm3,3);
    }
}
