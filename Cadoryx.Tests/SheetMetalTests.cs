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

namespace Cadoryx.Tests;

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
}
