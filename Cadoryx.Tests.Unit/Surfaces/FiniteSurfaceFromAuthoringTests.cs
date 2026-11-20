using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Surfaces;

public sealed class FiniteSurfaceFromAuthoringTests
{
    [Fact]
    public void InspectionAndContractExposeBothExactAuthorRoles()
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,from)=FiniteSurfaceFromEditorRetentionTests.Fixture(assets,held);
            var author=CadModelAuthoring.Author(snapshot,snapshot.Features[id]);
            Assert.Equal("FiniteSurface",author["startReference"]);Assert.Equal("Near",author["fromSurfaceBranch"]);
            Assert.Equal(JsonSerializer.Serialize(CadDatumJson.Selection(from.Selection)),JsonSerializer.Serialize(author["fromFace"]));
            using var contract=JsonDocument.Parse(CadModelContract.Read("extrude"));var properties=contract.RootElement.GetProperty("schema").GetProperty("properties");
            foreach(string field in new[]{"startReference","fromFace","fromSurfaceBranch","limitFace","surfaceBranch"})Assert.True(properties.TryGetProperty(field,out _));
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task EditOmissionRetainsFromAndOnlyExplicitProfilePlaneDetaches(bool detach)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,from)=FiniteSurfaceFromEditorRetentionTests.Fixture(assets,held);
            var kernel=new FiniteSurfaceFromEditorRetentionTests.MarkerKernel{AllowOrdinary=detach,AcceptedResult=snapshot.Features[id].Result};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    var author=CadModelAuthoring.Author(snapshot,snapshot.Features[id]);RemoveFrom(author);
                    if(detach)author["startReference"]="ProfilePlane";else author["side"]="Negative";
                    await Edit(document,snapshot,id,author);
                    var recipe=Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe);
                    if(detach){Assert.Null(recipe.Options!.FromSurface);Assert.Null(Assert.IsType<ExtrudeRecipe>(kernel.LastRecipe).Options!.FromSurface);}
                    else{Assert.Equal(from,recipe.Options!.FromSurface);Assert.Equal(ExtrusionSide.Negative,recipe.Options.Side);Assert.True(session.Snapshot.Features[id].IsStale);Assert.Equal(0,kernel.Calls);}
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData("branch")][InlineData("mode")][InlineData("distance")][InlineData("foreign")]
    public async Task InvalidFromCompanionsOrImplicitTerminationChangeCannotMutateTheDocument(string fault)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,from)=FiniteSurfaceFromEditorRetentionTests.Fixture(assets,held);
            var kernel=new FiniteSurfaceFromEditorRetentionTests.MarkerKernel();
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    var author=CadModelAuthoring.Author(snapshot,snapshot.Features[id]);
                    switch(fault)
                    {
                        case "branch":author.Remove("fromSurfaceBranch");break;
                        case "mode":author["startReference"]="ProfilePlane";break;
                        // Selection JSON is scoped by the outer document, so
                        // an actual foreign address must have an absent feature.
                        case "foreign":author["fromFace"]=CadDatumJson.Selection(from.Selection with{FeatureId=FeatureId.New()});break;
                        case "distance":RemoveFrom(author);author["termination"]="Distance";author["distance"]=2;author.Remove("limitFace");author.Remove("surfaceBranch");break;
                    }
                    int count=assets.Count;var history=session.HistoryUsage;
                    await Assert.ThrowsAsync<ArgumentException>(()=>Edit(document,snapshot,id,author));
                    Assert.Same(snapshot,session.Snapshot);Assert.Equal(count,assets.Count);Assert.Equal(history,session.HistoryUsage);Assert.Equal(0,kernel.Calls);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    private static void RemoveFrom(Dictionary<string,object> author)
    {author.Remove("startReference");author.Remove("fromFace");author.Remove("fromSurfaceBranch");}
    private static async Task Edit(CadDocumentViewModel document,DocumentSnapshot before,FeatureId id,Dictionary<string,object> author)
    {
        using var args=JsonDocument.Parse(JsonSerializer.Serialize(new{action="edit",id=id.ToString(),revision=before.Features[id].Result.Revision.ToString(),authorJson=JsonSerializer.Serialize(author)}));
        await CadModelAuthoring.ApplyAsync(document,new(before.Id,before.StateId),args.RootElement,false,CancellationToken.None);
    }
}
