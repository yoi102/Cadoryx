using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests;

// Temporary capability/rejection checks for the still-disabled native FromUntil
// author. They prove no fall-through to Until, not a constructed feature.
public sealed class FiniteSurfaceFromCapabilityTests
{
    [Fact]
    public void DisabledFromAuthorIsNotAdvertisedAsAnOrdinaryUntilCapability()
    {
        var kernel=new OcctGeometryKernel();var recipe=Recipe();
        Assert.False(kernel.Supports(recipe));
        Assert.True(kernel.Supports(recipe with{Options=recipe.Options! with{FromSurface=null}}));
        Assert.True(kernel.Supports(new ExtrudeRecipe(recipe.Profile,1,RigidTransform3d.Identity)));
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task BothEvaluationEntrypointsRejectBeforeReadingAnyGeometry(bool document)
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();var recipe=Recipe();
        var error=await Assert.ThrowsAsync<CadValidationException>(async()=>
        {
            using var result=document?await kernel.EvaluateForDocumentAsync(recipe,assets):await kernel.EvaluateAsync(recipe,assets);
        });
        Assert.Contains("FromUntil",error.Message);Assert.Equal(0,assets.Count);
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task PreCancelledDisabledAuthorDoesNotEnterTheNativeQueue(bool document)
    {
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();var recipe=Recipe();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>
        {
            using var result=document?await kernel.EvaluateForDocumentAsync(recipe,assets,cancellation.Token):await kernel.EvaluateAsync(recipe,assets,cancellation.Token);
        });
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public async Task StoredResultConfirmationCannotReplayFromAsOrdinaryUntil()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();var recipe=Recipe();
        var error=await Assert.ThrowsAsync<CadValidationException>(()=>kernel.ConfirmFiniteSurfaceExtrusionAsync(recipe,recipe.Options!.LimitGeometry!,assets));
        Assert.Contains("FromUntil",error.Message);Assert.Equal(0,assets.Count);
    }

    private static ExtrudeRecipe Recipe()
    {
        var document=DocumentId.New();
        FiniteSurfaceReference Limit(char hash)
        {
            var geometry=new GeometryAssetRef(new(new string(hash,64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
            return new(new(document,FeatureId.New(),geometry.Revision,geometry.AssetId,new string(hash,64),1,HistoryShapeKind.Face,"data-only-test"),geometry,ExtrusionSurfaceBranch.Near);
        }
        var first=Limit('a');var last=Limit('b');
        return new(new([new(0,0),new(1,0),new(1,1),new(0,1)]),0,RigidTransform3d.Identity,
            new(Termination:ExtrusionTermination.FiniteSurface,LimitFace:last.Selection,LimitGeometry:last.Geometry,
                SurfaceBranch:last.Branch,FromSurface:first));
    }
}
