using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Commands;
using Cadoryx.Kernel.Abstractions;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Features;
namespace Cadoryx.Tests.Surfaces;
public sealed class FiniteSurfaceFromCommandPreflightTests
{
    public static IEnumerable<object[]> Invalid()=>from direct in new[]{false,true} from fault in new[]{"stale","suppressed","missing","revision","metadata","document","part"} select new object[]{direct,fault};
    [Theory][MemberData(nameof(Invalid))]
    public async Task InvalidBothLimitContextIsRejectedBeforeAnyNativeConfirmationOrEvaluation(bool direct,string fault)
    {
        var (doc,part,span)=Fixture();var id=span.From.Selection.FeatureId;var source=doc.Features[id];
        if(fault=="stale")doc=doc with{Features=doc.Features.SetItem(id,source with{IsStale=true})};
        if(fault=="suppressed")doc=doc with{Features=doc.Features.SetItem(id,source with{IsSuppressed=true})};
        if(fault=="missing")
        {
            var owner=(PartDefinition)doc.Definitions[part];
            doc=doc with{Features=doc.Features.Remove(id),Bodies=doc.Bodies.Remove(source.OutputBodyId),
                Definitions=doc.Definitions.SetItem(part,owner with{Features=owner.Features.Remove(id),Bodies=owner.Bodies.Remove(source.OutputBodyId)})};
        }
        if(fault=="revision")
        {
            var geometry=source.Result with{Revision=GeometryRevisionId.New()};
            doc=doc with{Features=doc.Features.SetItem(id,source with{Recipe=new ImportedRecipe(geometry),Result=geometry}),
                Bodies=doc.Bodies.SetItem(source.OutputBodyId,doc.Bodies[source.OutputBodyId] with{Geometry=geometry})};
        }
        if(fault=="metadata")span=span with{From=span.From with{Geometry=span.From.Geometry with{VolumeMm3=2}}};
        if(fault=="document")
        {
            var foreign=DocumentId.New();span=span with{From=span.From with{Selection=span.From.Selection with{DocumentId=foreign}},
                Until=span.Until with{Selection=span.Until.Selection with{DocumentId=foreign}}};
        }
        if(fault=="part")
        {
            part=DefinitionId.New();var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
            doc=doc with{Definitions=doc.Definitions.Add(part,new PartDefinition(part,"Other",[],[]))
                .SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),part,"Other",RigidTransform3d.Identity))})};
        }
        var kernel=new BoundaryKernel();var assets=new MemoryAssetStore();var context=new DocumentCommandContext(doc,0,assets,kernel);
        await Assert.ThrowsAsync<CadValidationException>(()=>Command(direct,Recipe(span),part).PrepareAsync(context,CancellationToken.None));
        Assert.Equal(0,kernel.Confirmations);Assert.Equal(0,kernel.Evaluations);Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task ValidBusinessReferencesReachKernelBoundaryWithoutPretendingNativeGeometryWasVerified(bool direct)
    {
        var (doc,part,span)=Fixture();var kernel=new BoundaryKernel();var assets=new MemoryAssetStore();
        await Assert.ThrowsAsync<KernelBoundaryReached>(()=>Command(direct,Recipe(span),part).PrepareAsync(new(doc,0,assets,kernel),CancellationToken.None));
        Assert.Equal(direct?0:2,kernel.Confirmations);Assert.Equal(1,kernel.Evaluations);Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task UnsupportedKernelRejectsBeforeConfirmingOrEvaluating(bool direct)
    {
        var (doc,part,span)=Fixture();var kernel=new BoundaryKernel{Supported=false};var assets=new MemoryAssetStore();
        await Assert.ThrowsAsync<CadValidationException>(()=>Command(direct,Recipe(span),part).PrepareAsync(new(doc,0,assets,kernel),CancellationToken.None));
        Assert.Equal(0,kernel.Confirmations);Assert.Equal(0,kernel.Evaluations);Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task PreCancelledFromCommandStopsBeforeNativeBoundary(bool direct)
    {
        var (doc,part,span)=Fixture();var kernel=new BoundaryKernel();var assets=new MemoryAssetStore();using var token=new CancellationTokenSource();token.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Command(direct,Recipe(span),part).PrepareAsync(new(doc,0,assets,kernel),token.Token));
        Assert.Equal(0,kernel.Confirmations);Assert.Equal(0,kernel.Evaluations);Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task StaleFromIsRejectedBeforeResolvingAnUnrelatedSketchAuthor(bool direct)
    {
        var (doc,part,span)=Fixture();var id=span.From.Selection.FeatureId;
        doc=doc with{Features=doc.Features.SetItem(id,doc.Features[id] with{IsStale=true})};
        var unavailable=new SketchProfileReference(SketchId.New(),Guid.NewGuid(),[]);
        var recipe=Recipe(span);ICadDocumentCommand command=direct?new AddBodyCommand(recipe,"Span",part,sketchSource:unavailable):
            new AddExtrusionCommand(recipe,"Span",part,sketchSource:unavailable);
        var kernel=new BoundaryKernel();var assets=new MemoryAssetStore();
        var error=await Assert.ThrowsAsync<CadValidationException>(()=>command.PrepareAsync(new(doc,0,assets,kernel),CancellationToken.None));
        Assert.Contains("From surface",error.Message);Assert.Equal(0,kernel.Confirmations);Assert.Equal(0,kernel.Evaluations);Assert.Equal(0,assets.Count);
    }
    private static ICadDocumentCommand Command(bool direct,ExtrudeRecipe recipe,DefinitionId part)=>direct?
        new AddBodyCommand(recipe,"Span",part):new AddExtrusionCommand(recipe,"Span",part);
    private static ExtrudeRecipe Recipe(FiniteSurfaceSpanReference span)=>new(new([new(0,0),new(1,0),new(1,1),new(0,1)]),0,RigidTransform3d.Identity,
        new(Termination:ExtrusionTermination.FiniteSurface,LimitFace:span.Until.Selection,LimitGeometry:span.Until.Geometry,SurfaceBranch:span.Until.Branch,FromSurface:span.From));
    private sealed class KernelBoundaryReached:Exception;
    private sealed class BoundaryKernel:IGeometryKernel,IExactTopologyResolver
    {
        public bool Supported=true;public int Confirmations,Evaluations;public string Version=>"managed boundary marker";
        public bool Supports(GeometryRecipe recipe)=>Supported;
        public Task ConfirmAsync(DocumentSnapshot document,ExactTopologySelection selection,IAssetStore assets,CancellationToken token=default){Confirmations++;return Task.CompletedTask;}
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken token=default){Evaluations++;return Task.FromException<GeometryResult>(new KernelBoundaryReached());}
        public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken token=default)=>throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot doc,IAssetStore assets,string path,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot doc,IAssetStore assets,string path,CadExportOptions options,CancellationToken token=default)=>throw new NotSupportedException();
    }
    private static (DocumentSnapshot,DefinitionId,FiniteSurfaceSpanReference) Fixture()
    {
        var doc=DocumentSnapshot.Create("From author data");var part=DefinitionId.New();
        var features=new List<FeatureId>();var bodies=new List<BodyId>();var references=new List<FiniteSurfaceReference>();
        foreach(char hash in new[]{'d','e'})
        {
            var geometry=new GeometryAssetRef(new(new string(hash,64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
            var id=FeatureId.New();var body=BodyId.New();features.Add(id);bodies.Add(body);
            var source=new FeatureDefinition(id,part,"Limit "+hash,new ImportedRecipe(geometry),[],body,geometry);
            doc=doc with{Features=doc.Features.Add(id,source),Bodies=doc.Bodies.Add(body,new(body,part,source.Name,geometry,id,doc.Layers.Keys.Single(),new()))};
            references.Add(new(new(doc.Id,id,geometry.Revision,geometry.AssetId,new string(hash,64),1,HistoryShapeKind.Face,"data-only-test"),geometry,ExtrusionSurfaceBranch.Near));
        }
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc=doc with{Definitions=doc.Definitions.Add(part,new PartDefinition(part,"Sources",bodies.ToImmutableArray(),features.ToImmutableArray()))
            .SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),part,"Sources",RigidTransform3d.Identity)]})};
        doc.Validate();return(doc,part,new(references[0],references[1]));
    }
}
