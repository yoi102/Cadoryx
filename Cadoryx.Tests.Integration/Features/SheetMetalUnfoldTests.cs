using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;

namespace Cadoryx.Tests.Features;

/// <summary>Flat patterns of existing sheet-metal solids, checked against the native sheet-metal flat pattern of the same part.</summary>
public sealed class SheetMetalUnfoldTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];

    /// <summary>Folds the recipe natively, imports only its solid (no sheet-metal history) and unfolds that body.</summary>
    private static async Task<(GeometryAssetRef Flat,CadDocumentSession Session)> UnfoldImported(SheetMetalRecipe folded,double k,int face=0)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        var session=new CadDocumentSession(DocumentSnapshot.Create("Unfold"),assets,kernel,new InlineSessionDispatcher());
        using(var shape=kernel.SheetMetalShape(folded,CancellationToken.None))
        {
            using var stored=OcctGeometryBridge.StoreShape(shape,assets);
            await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"Imported"));
        }
        var body=session.Snapshot.Bodies.Values.Single();
        await session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Unfold,[body.Id],k,face,"Flat"));
        return (session.Snapshot.Bodies.Values.Single().Geometry,session);
    }

    [Theory]
    [InlineData(90.0,SheetMetalBendDirection.Up,0.44)]
    [InlineData(90.0,SheetMetalBendDirection.Down,0.3)]
    [InlineData(135.0,SheetMetalBendDirection.Up,0.5)]
    // Steeper flanges are put on the two short sides only, since folded back at 135° four walls would meet at the corners.
    public async Task AnImportedTrayUnfoldsToTheNativeFlatPattern(double angle,SheetMetalBendDirection direction,double k)
    {
        var folded=new SheetMetalRecipe(Rectangle,2,1,k,[..(angle==90?new[]{0,1,2,3}:[1,3]).Select(i=>new SheetMetalFlange(i,20,angle,direction,StartInset:3,EndInset:3))],RigidTransform3d.Identity);
        var native=folded with{Flat=true};
        var (flat,session)=await UnfoldImported(folded,k);
        await using var _=session;
        Assert.Equal(BodyKind.Solid,flat.Kind);
        Assert.Equal(2*native.FlatArea,flat.VolumeMm3,3);
        Assert.Equal(2,flat.Bounds.Max.Z-flat.Bounds.Min.Z,4);
        double width=angle*Math.PI/180*(1+k*2)+20;
        Assert.Equal(100+2*width,flat.Bounds.Max.X-flat.Bounds.Min.X,3);
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Flat");
        Assert.Equal((SurfaceEditOperation.Unfold,k,0),(((SurfaceEditRecipe)feature.Recipe).Operation,((SurfaceEditRecipe)feature.Recipe).Value,((SurfaceEditRecipe)feature.Recipe).Option));
    }

    [Fact]
    public async Task AnLShapedPartWithAHemUnfolds()
    {
        ImmutableArray<Point2d> l=[new(0,0),new(60,0),new(60,30),new(30,30),new(30,60),new(0,60)];
        var folded=new SheetMetalRecipe(l,1.5,2,0.4,[new(0,15),new(2,10,EndInset:4),new(5,12,180)],RigidTransform3d.Identity);
        var (flat,session)=await UnfoldImported(folded,0.4);
        await using var _=session;
        Assert.Equal(1.5*(folded with{Flat=true}).FlatArea,flat.VolumeMm3,3);
    }

    [Fact]
    public async Task BodiesThatAreNotCylindricallyBentSheetsAreRejected()
    {
        // A flange on a curved edge bends along a torus, which has no exact flat pattern.
        var curved=new SheetMetalRecipe(Rectangle,2,1,0.44,[new(1,20)],RigidTransform3d.Identity){Bulges=[0,1,0,0]};
        await Assert.ThrowsAsync<CadValidationException>(()=>UnfoldImported(curved,0.44));
        // A plate has no 40th planar face.
        await Assert.ThrowsAsync<CadValidationException>(()=>UnfoldImported(new SheetMetalRecipe(Rectangle,2,1,0.44,[],RigidTransform3d.Identity),0.44,40));
        var g=new GeometryAssetRef(new AssetId(new string((char)0x61,64)),GeometryRevisionId.New(),BodyKind.Solid,new(Vector3d.Zero,new(1,1,1)),1);
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Unfold,[g],1.5,0).Validate());
        new SurfaceEditRecipe(SurfaceEditOperation.Unfold,[g],0.44,3).Validate();
    }

    [Fact]
    public async Task TheSurfaceEditorPreviewsAndCommitsAnUnfold()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Unfold editor"),assets,kernel,new InlineSessionDispatcher());
        var folded=new SheetMetalRecipe(Rectangle,2,1,0.44,[new(0,20),new(2,20)],RigidTransform3d.Identity);
        using(var shape=kernel.SheetMetalShape(folded,CancellationToken.None))
        {
            using var stored=OcctGeometryBridge.StoreShape(shape,assets);
            await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"Bracket"));
        }
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SurfaceEditorViewModel(vm,kernel,SurfaceEditOperation.Unfold);
            Assert.True(editor.IsUnfold);editor.UnfoldKFactor=0.44;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
            Assert.Contains("Unfolded 2 bends",editor.Report);
            await editor.ConfirmCommand.ExecuteAsync(null);
            Assert.Equal(2*(folded with{Flat=true}).FlatArea,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,3);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }
}
