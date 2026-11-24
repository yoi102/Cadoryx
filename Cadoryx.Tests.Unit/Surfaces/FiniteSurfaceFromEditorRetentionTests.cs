using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
namespace Cadoryx.Tests.Surfaces;
public sealed class FiniteSurfaceFromEditorRetentionTests
{
    [Theory][InlineData(false)][InlineData(true)]
    public async Task ExistingFromReferenceCannotBecomeOrdinaryUntilOrDistanceThroughEditor(bool changeTermination)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();var kernel=new MarkerKernel();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);
                    if(changeTermination)editor.Termination=ExtrusionTermination.Distance;
                    await editor.PreviewCommand.ExecuteAsync(null);
                    Assert.Equal(0,kernel.Calls);
                    if(changeTermination)Assert.False(editor.CanConfirm);
                    else{Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(Cadoryx.Lang.Strings.Strings.ExtrusionFromUnverifiedPreview,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);Assert.True(session.Snapshot.Features[id].IsStale);}
                    var retained=Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe);
                    Assert.Equal(original,retained.Options!.FromSurface);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Fact]
    public async Task ChoosingProfilePlaneExplicitlyDetachesFromRatherThanLosingItImplicitly()
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,_)=Fixture(assets,held);var kernel=new MarkerKernel{AllowOrdinary=true,AcceptedResult=snapshot.Features[id].Result};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);
                    Assert.Equal(ExtrusionStartReference.FiniteSurface,editor.StartReference);Assert.NotNull(editor.SelectedFromSurface);
                    editor.StartReference=ExtrusionStartReference.ProfilePlane;
                    await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                    Assert.Null(Assert.IsType<ExtrudeRecipe>(kernel.LastRecipe).Options!.FromSurface);
                    await editor.ConfirmCommand.ExecuteAsync(null);
                    Assert.Null(Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe).Options!.FromSurface);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Fact]
    public async Task NewFromControlsFollowKernelCapabilityWithoutEvaluatingGeometry()
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();var kernel=new MarkerKernel();
        try
        {
            var (snapshot,id,from)=Fixture(assets,held);
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel);
                    var until=Assert.IsType<ExtrudeRecipe>(snapshot.Features[id].Recipe).Options!;
                    editor.Surfaces.Add(new(new(until.LimitFace!,until.LimitGeometry!,ExtrusionSurfaceKind.General),"Until"));
                    editor.Surfaces.Add(new(new(from.Selection,from.Geometry,ExtrusionSurfaceKind.General),"From"));
                    editor.Termination=ExtrusionTermination.FiniteSurface;
                    Assert.False(editor.ShowStartReference);kernel.SupportsFrom=true;Assert.True(editor.ShowStartReference);Assert.Equal(0,kernel.Calls);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Fact]
    public async Task FlatRoundAndCylindricalFacesAreNotOfferedAsAStart()
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();var kernel=new MarkerKernel{SupportsFrom=true};
        try
        {
            var (snapshot,id,from)=Fixture(assets,held);
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    var until=Assert.IsType<ExtrudeRecipe>(snapshot.Features[id].Recipe).Options!;
                    await using(var fresh=new ExtrusionEditorViewModel(document,kernel))
                    {
                        foreach(var kind in new[]{ExtrusionSurfaceKind.Plane,ExtrusionSurfaceKind.Sphere,ExtrusionSurfaceKind.Cylinder})
                            fresh.Surfaces.Add(new(new(until.LimitFace!,until.LimitGeometry!,kind),kind.ToString()));
                        fresh.Surfaces.Add(new(new(from.Selection,from.Geometry,ExtrusionSurfaceKind.General),"Freeform"));
                        fresh.Termination=ExtrusionTermination.FiniteSurface;
                        Assert.Equal(4,fresh.Surfaces.Count);Assert.Equal("Freeform",Assert.Single(fresh.FromSurfaces).Label);
                        // One freeform face cannot be both ends.
                        Assert.False(fresh.ShowStartReference);
                        fresh.Surfaces.Add(new(new(until.LimitFace!,until.LimitGeometry!,ExtrusionSurfaceKind.General),"Other"));
                        Assert.Equal(2,fresh.FromSurfaces.Count);Assert.True(fresh.ShowStartReference);
                        fresh.Surfaces.Clear();Assert.Empty(fresh.FromSurfaces);
                    }
                    // Ending a surface start at a plane says why, before the kernel is asked.
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);
                    Assert.Contains(editor.SelectedFromSurface!,editor.FromSurfaces);
                    var plane=new ExtrusionSurfaceChoice(new(until.LimitFace!,until.LimitGeometry!,ExtrusionSurfaceKind.Plane),"Plane");
                    editor.Surfaces.Add(plane);editor.SelectedSurface=plane;
                    int before=kernel.Calls;await editor.PreviewCommand.ExecuteAsync(null);
                    Assert.Contains(Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ExtrusionFromNeedsFreeform",Cadoryx.Lang.Strings.Strings.Culture)!,editor.Status);
                    Assert.Equal(before,kernel.Calls);Assert.False(editor.CanConfirm);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Fact]
    public async Task UnknownStartModeCannotSilentlyRemoveAnExistingFromReference()
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();var kernel=new MarkerKernel();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);editor.StartReference=(ExtrusionStartReference)123;
                    await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);Assert.Equal(0,kernel.Calls);
                    Assert.Equal(original,Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe).Options!.FromSurface);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task ReloadKeepsOnlyTheExactCurrentFromSelectionAndNeverFallsBackToAnotherFace(bool changedRevision)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);var until=Assert.IsType<ExtrudeRecipe>(snapshot.Features[id].Recipe).Options!;
            var enumerated=changedRevision?original with{Selection=original.Selection with{Revision=GeometryRevisionId.New()}}:original;
            var kernel=new MarkerKernel{Limits=[new(enumerated.Selection,enumerated.Geometry,ExtrusionSurfaceKind.General),new(until.LimitFace!,until.LimitGeometry!,ExtrusionSurfaceKind.General)]};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);await editor.LoadFacesCommand.ExecuteAsync(null);
                    if(changedRevision){Assert.Equal(original.Selection,editor.SelectedFromSurface!.Limit.Selection);Assert.Contains(Cadoryx.Lang.Strings.Strings.ExtrusionSurfaceInventoryChanged,editor.Status);}
                    else Assert.Equal(original.Selection,editor.SelectedFromSurface!.Limit.Selection);
                    Assert.Equal(ExtrusionStartReference.FiniteSurface,editor.StartReference);Assert.Equal(0,kernel.Calls);
                    Assert.Equal(original,Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe).Options!.FromSurface);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData("en-US")][InlineData("zh-CN")][InlineData("ja-JP")]
    public async Task RetainedFromPreviewExplainsFrozenGeometryInEachLanguage(string culture)
    {
        var previous=Cadoryx.Lang.Strings.Strings.Culture;
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            Cadoryx.Lang.Strings.Strings.Culture=System.Globalization.CultureInfo.GetCultureInfo(culture);
            var (snapshot,id,_)=Fixture(assets,held);var kernel=new MarkerKernel();
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);
                    Assert.Equal(Cadoryx.Lang.Strings.Strings.ExtrusionStartAtSurface,editor.StartReferences.Single(c=>c.Value==ExtrusionStartReference.FiniteSurface).Label);
                    await editor.PreviewCommand.ExecuteAsync(null);
                    Assert.Equal(Cadoryx.Lang.Strings.Strings.ExtrusionFromUnverifiedPreview,editor.Status);
                    Assert.NotEqual(Cadoryx.Lang.Strings.Strings.ParameterPreviewReady,editor.Status);Assert.Equal(0,kernel.Calls);
                }
                finally{document.Detach();}
            }
        }
        finally{Cadoryx.Lang.Strings.Strings.Culture=previous;foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task LateSurfaceInventoryCannotReplaceFromSelectionAfterCancelOrDispose(bool close)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);var kernel=new MarkerKernel{HoldInventory=true};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());var editor=new ExtrusionEditorViewModel(document,kernel,id);
                Task? closing=null;
                try
                {
                    var before=editor.SelectedFromSurface;var pending=editor.LoadFacesCommand.ExecuteAsync(null);
                    await kernel.InventoryEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    if(close)closing=editor.DisposeAsync().AsTask();else editor.CancelCommand.Execute(null);
                    kernel.InventoryResult.TrySetResult([new(original.Selection with{Revision=GeometryRevisionId.New()},original.Geometry,ExtrusionSurfaceKind.General)]);
                    await pending.WaitAsync(TimeSpan.FromSeconds(5));if(closing is not null)await closing.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Same(before,editor.SelectedFromSurface);Assert.False(editor.CanConfirm);Assert.Equal(0,kernel.Calls);
                    Assert.Equal(original,Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe).Options!.FromSurface);
                }
                finally
                {
                    kernel.InventoryResult.TrySetResult([]);await editor.DisposeAsync();document.Detach();
                }
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task LateInventoryFailureCannotPublishAfterCancelOrDispose(bool close)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);var kernel=new MarkerKernel{HoldInventory=true};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());var editor=new ExtrusionEditorViewModel(document,kernel,id);
                try
                {
                    var pending=editor.LoadFacesCommand.ExecuteAsync(null);
                    await kernel.InventoryEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Task? closing=null;
                    if(close)closing=editor.DisposeAsync().AsTask();else editor.CancelCommand.Execute(null);
                    var status=editor.Status;var selected=editor.SelectedFromSurface;
                    kernel.InventoryResult.TrySetException(new InvalidOperationException("Late inventory failure"));
                    await pending.WaitAsync(TimeSpan.FromSeconds(5));if(closing is not null)await closing.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(status,editor.Status);Assert.Same(selected,editor.SelectedFromSurface);Assert.False(editor.CanConfirm);
                    Assert.Equal(original,Assert.IsType<ExtrudeRecipe>(session.Snapshot.Features[id].Recipe).Options!.FromSurface);
                }
                finally{kernel.InventoryResult.TrySetResult([]);await editor.DisposeAsync();document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    [Theory][InlineData("document")][InlineData("asset")][InlineData("missing")][InlineData("metadata")][InlineData("wire")]
    public async Task InvalidInventoryIsRejectedAtomicallyWithoutReplacingExistingAuthors(string fault)
    {
        var assets=new MemoryAssetStore();var held=new List<IAssetLease>();
        try
        {
            var (snapshot,id,original)=Fixture(assets,held);var selected=original.Selection;var geometry=original.Geometry;
            selected=fault switch{"document"=>selected with{DocumentId=DocumentId.New()},"asset"=>selected with{Asset=new(new string('f',64))},"missing"=>selected with{FeatureId=FeatureId.New()},_=>selected};
            if(fault=="metadata")geometry=geometry with{VolumeMm3=2};
            if(fault=="wire")
            {
                // Keep the existing author valid. The resolver's bad candidate
                // is a separate current wire feature, not a corrupt From input
                // that would prevent the session from opening in the first place.
                var lease=assets.Stage([4]);held.Add(lease);
                geometry=new(lease.Id,GeometryRevisionId.New(),BodyKind.Wire,new(new(0,0,0),new(1,1,1)),0);
                var part=(PartDefinition)snapshot.Definitions[snapshot.Features[original.Selection.FeatureId].PartId];
                var feature=FeatureId.New();var body=BodyId.New();
                snapshot=snapshot with{Features=snapshot.Features.Add(feature,new(feature,part.Id,"Wire inventory",new ImportedRecipe(geometry),[],body,geometry)),
                    Bodies=snapshot.Bodies.Add(body,new(body,part.Id,"Wire inventory",geometry,feature,snapshot.Layers.Keys.Single(),new())),
                    Definitions=snapshot.Definitions.SetItem(part.Id,part with{Features=part.Features.Add(feature),Bodies=part.Bodies.Add(body)})};
                selected=new(snapshot.Id,feature,geometry.Revision,geometry.AssetId,lease.Id.Sha256,1,HistoryShapeKind.Face,"managed-data-only");
            }
            var kernel=new MarkerKernel{Limits=[new(selected,geometry,ExtrusionSurfaceKind.General)]};
            await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    await using var editor=new ExtrusionEditorViewModel(document,kernel,id);var from=editor.SelectedFromSurface;var until=editor.SelectedSurface;var choices=editor.Surfaces.ToArray();
                    await editor.LoadFacesCommand.ExecuteAsync(null);
                    Assert.Same(from,editor.SelectedFromSurface);Assert.Same(until,editor.SelectedSurface);Assert.Equal(choices,editor.Surfaces);
                    Assert.Contains(Cadoryx.Lang.Strings.Strings.ExtrusionSurfaceInventoryChanged,editor.Status);Assert.Equal(0,kernel.Calls);
                }
                finally{document.Detach();}
            }
        }
        finally{foreach(var lease in held)lease.Dispose();}
        Assert.Equal(0,assets.Count);
    }
    internal static (DocumentSnapshot,FeatureId,FiniteSurfaceReference) Fixture(MemoryAssetStore assets,List<IAssetLease> held)
    {
        var doc=DocumentSnapshot.Create("Retained From editor");var part=DefinitionId.New();var ids=new List<FeatureId>();var bodies=new List<BodyId>();var limits=new List<FiniteSurfaceReference>();
        for(byte i=1;i<=2;i++)
        {
            var lease=assets.Stage([i]);held.Add(lease);
            var geometry=new GeometryAssetRef(lease.Id,GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
            var id=FeatureId.New();var body=BodyId.New();ids.Add(id);bodies.Add(body);
            doc=doc with{Features=doc.Features.Add(id,new(id,part,"Limit "+i,new ImportedRecipe(geometry),[],body,geometry)),
                Bodies=doc.Bodies.Add(body,new(body,part,"Limit "+i,geometry,id,doc.Layers.Keys.Single(),new()))};
            limits.Add(new(new(doc.Id,id,geometry.Revision,geometry.AssetId,lease.Id.Sha256,1,HistoryShapeKind.Face,"managed-data-only"),geometry,ExtrusionSurfaceBranch.Near));
        }
        var output=assets.Stage([3]);held.Add(output);var result=new GeometryAssetRef(output.Id,GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
        var feature=FeatureId.New();var produced=BodyId.New();ids.Add(feature);bodies.Add(produced);
        var options=new ExtrusionOptions(Termination:ExtrusionTermination.FiniteSurface,LimitFace:limits[1].Selection,LimitGeometry:limits[1].Geometry,SurfaceBranch:limits[1].Branch,FromSurface:limits[0]);
        var recipe=new ExtrudeRecipe(new([new(0,0),new(1,0),new(1,1),new(0,1)]),0,RigidTransform3d.Identity,options);
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc=doc with{Features=doc.Features.Add(feature,new(feature,part,"Span",recipe,[],produced,result)),
            Bodies=doc.Bodies.Add(produced,new(produced,part,"Span",result,feature,doc.Layers.Keys.Single(),new())),
            Definitions=doc.Definitions.Add(part,new PartDefinition(part,"Limits",bodies.ToImmutableArray(),ids.ToImmutableArray()))
                .SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),part,"Limits",RigidTransform3d.Identity)]})};
        doc.Validate();return(doc,feature,limits[0]);
    }
    internal sealed class MarkerKernel:IGeometryKernel,IExactTopologyResolver,IFiniteSurfaceExtrusionResolver
    {
        public int Calls;public bool AllowOrdinary,SupportsFrom;public GeometryAssetRef? AcceptedResult;public GeometryRecipe? LastRecipe;public string Version=>"managed marker, no BRep construction";
        public bool Supports(GeometryRecipe recipe)=>SupportsFrom||recipe is not ExtrudeRecipe{Options.FromSurface:not null};
        public Task ConfirmAsync(DocumentSnapshot doc,ExactTopologySelection selection,IAssetStore assets,CancellationToken token=default){Calls++;return AllowOrdinary?Task.CompletedTask:Task.FromException(new InvalidOperationException("Native boundary must not be reached"));}
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken token=default){Calls++;LastRecipe=recipe;return AllowOrdinary&&AcceptedResult is {} result?Task.FromResult(new GeometryResult(result,assets.Acquire(result.AssetId))):Task.FromException<GeometryResult>(new InvalidOperationException("Native boundary must not be reached"));}
        public IReadOnlyList<ExactSurfaceLimit> Limits=[];
        public bool HoldInventory;
        public TaskCompletionSource InventoryEntered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IReadOnlyList<ExactSurfaceLimit>> InventoryResult=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<ExactSurfaceLimit>> EnumerateSurfaceLimitsAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token=default)
        {
            InventoryEntered.TrySetResult();return HoldInventory?InventoryResult.Task:Task.FromResult(Limits);
        }
        public Task ConfirmFiniteSurfaceExtrusionAsync(ExtrudeRecipe recipe,GeometryAssetRef result,IAssetStore assets,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken token=default)=>throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot doc,IAssetStore assets,string path,CancellationToken token=default)=>throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot doc,IAssetStore assets,string path,CadExportOptions options,CancellationToken token=default)=>throw new NotSupportedException();
    }
}
