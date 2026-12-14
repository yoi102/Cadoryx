using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Tests;

public sealed class M6WorkspaceToolsTests
{
    [Fact] public async Task HistoryCountsSharedPayloadOnceAndTrimsWithoutChangingCurrentState()
    {
        var assets=new MemoryAssetStore();using var first=assets.Stage([1,2,3]);using var second=assets.Stage([4,5,6,7]);
        var initial=DocumentSnapshot.Create("History") with{RetainedAssets=[first.Id]};
        await using var session=Session(initial,assets);
        await session.ExecuteAsync(new EditDocumentCommand("Rename",s=>s with{Name="Renamed"}));
        Assert.Equal(0,session.HistoryUsage.AdditionalAssetBytes);
        await session.ExecuteAsync(new EditDocumentCommand("Replace",s=>s with{RetainedAssets=[second.Id]}));
        var current=session.Snapshot;var generation=session.Generation;
        Assert.Equal(3,session.HistoryUsage.AdditionalAssetBytes);Assert.Equal(1,session.HistoryUsage.AdditionalAssets);
        first.Dispose();second.Dispose();
        await session.ConfigureHistoryAsync(50,2);
        Assert.Same(current,session.Snapshot);Assert.Equal(generation,session.Generation);
        Assert.False(session.CanUndo);Assert.True(session.IsDirty);
        Assert.Equal(4,assets.SizeBytes);Assert.Equal(0,session.HistoryUsage.AdditionalAssetBytes);
    }

    [Fact] public async Task HistoryCountBudgetPreservesReachableUndoRedoChain()
    {
        await using var session=Session(DocumentSnapshot.Create("0"),new MemoryAssetStore());
        for(int i=1;i<=5;i++){string name=i.ToString();await session.ExecuteAsync(new EditDocumentCommand("Rename",s=>s with{Name=name}));}
        await session.UndoAsync();await session.UndoAsync();
        await session.ConfigureHistoryAsync(3,0);
        Assert.Equal(1,session.HistoryUsage.UndoEntries);Assert.Equal(2,session.HistoryUsage.RedoEntries);
        await session.UndoAsync();Assert.Equal("2",session.Snapshot.Name);Assert.False(session.CanUndo);
        await session.RedoAsync();await session.RedoAsync();await session.RedoAsync();
        Assert.Equal("5",session.Snapshot.Name);Assert.False(session.CanRedo);
    }

    [Fact] public async Task UndoReevaluatesAdditionalPayloadAndDropsUnaffordableRedo()
    {
        var assets=new MemoryAssetStore();using var blob=assets.Stage(new byte[16]);
        await using var session=Session(DocumentSnapshot.Create("History"),assets);
        await session.ConfigureHistoryAsync(50,0);
        await session.ExecuteAsync(new EditDocumentCommand("Attach",s=>s with{RetainedAssets=[blob.Id]}));
        blob.Dispose();Assert.True(session.CanUndo);Assert.Equal(0,session.HistoryUsage.AdditionalAssetBytes);
        await session.UndoAsync();Assert.Empty(session.Snapshot.ReferencedAssets());
        Assert.False(session.CanRedo);Assert.Equal(0,assets.Count);
    }

    [Fact] public async Task ClearingHistoryPreservesSavedStateAndCapturedAssets()
    {
        var assets=new MemoryAssetStore();using var blob=assets.Stage([1,2,3,4]);
        var initial=DocumentSnapshot.Create("Saved") with{RetainedAssets=[blob.Id]};
        await using var session=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher(),"saved.cadoryx");
        using var capture=session.Capture();blob.Dispose();
        await session.ExecuteAsync(new EditDocumentCommand("Remove",s=>s with{RetainedAssets=[]}));
        await session.UndoAsync();Assert.False(session.IsDirty);
        await session.ClearHistoryAsync();Assert.False(session.CanUndo);Assert.False(session.CanRedo);Assert.False(session.IsDirty);
        Assert.Equal(4,assets.SizeBytes);
        await session.DisposeAsync();Assert.Equal(4,assets.SizeBytes);capture.Dispose();Assert.Equal(0,assets.Count);
    }

    [Fact] public async Task NewEditDropsRedoPayloadAndInvalidLimitsDoNotApply()
    {
        var assets=new MemoryAssetStore();using var blob=assets.Stage([7,8,9]);
        await using var session=Session(DocumentSnapshot.Create("History"),assets);
        await session.ExecuteAsync(new EditDocumentCommand("Attach",s=>s with{RetainedAssets=[blob.Id]}));blob.Dispose();
        await session.UndoAsync();Assert.Equal(3,session.HistoryUsage.AdditionalAssetBytes);
        await session.ExecuteAsync(new EditDocumentCommand("Branch",s=>s with{Name="Branch"}));
        Assert.Equal(0,assets.Count);Assert.False(session.CanRedo);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>session.ConfigureHistoryAsync(0,12));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(()=>session.ConfigureHistoryAsync(12,-1));
        Assert.Equal(50,session.HistoryLimit);
    }

    [Fact] public void SearchDistinguishesRepeatedDeepInstancesAndCapsResults()
    {
        var (snapshot,_,_)=Fixture();
        var result=ModelTreeSearch.Find(snapshot,"needle");
        Assert.Equal(2,result.Hits.Count);Assert.False(result.Truncated);
        Assert.NotEqual(result.Hits[0].Path,result.Hits[1].Path);
        Assert.Equal("Left / Insert / Needle",result.Hits[0].Breadcrumb);
        var limited=ModelTreeSearch.Find(snapshot,"needle",1);Assert.True(limited.Truncated);Assert.Single(limited.Hits);
        Assert.Empty(ModelTreeSearch.Find(snapshot," ").Hits);
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>ModelTreeSearch.Find(snapshot,"missing",200,cancel.Token));
    }

    [Fact] public async Task SearchLocateMaterializesOnlyChosenBranchAndRejectsStaleResults()
    {
        var (snapshot,body,bytes)=Fixture();var assets=new MemoryAssetStore();using var blob=assets.Stage(bytes);
        await using var session=Session(snapshot,assets);var vm=new CadDocumentViewModel(session,new OcctGeometryKernel(),new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        try
        {
            tree.Bind(vm);tree.SearchText="needle";await tree.SearchCommand.ExecuteAsync(null);
            Assert.All(tree.Items,n=>Assert.False(n.IsExpanded));Assert.Equal(2,tree.SearchResults.Count);
            // 2026-12-06: a hit that is chosen in the list (a click) is shown and selected at once, and the list stays open.
            var hit=tree.SearchResults[1];Assert.True(tree.HasCurrentSearch);tree.SelectedSearchHit=hit;
            Assert.True(tree.ShowSearchResults);Assert.True(tree.Items[1].IsExpanded);Assert.Equal(hit.Body,Assert.Single(vm.Selection.Items));
            // The command still shows the chosen hit and closes the list.
            tree.LocateSearchResultCommand.Execute(null);Assert.False(tree.ShowSearchResults);
            Assert.False(tree.Items[0].IsExpanded);Assert.True(tree.Items[1].IsExpanded);
            Assert.Equal(hit.Body,Assert.Single(vm.Selection.Items));
            var row=tree.Items[1].Children.Single().Children.Single();Assert.True(row.IsSelected);Assert.Equal(body.Id,row.Target!.BodyId);
            await session.ExecuteAsync(new EditDocumentCommand("Rename",s=>s with{Name="Changed"}));
            Assert.Empty(tree.SearchResults);tree.SelectedSearchHit=hit;tree.LocateSearchResultCommand.Execute(null);Assert.Null(tree.SelectedSearchHit);
            Assert.Null(tree.Reveal(new(DocumentId.New(),hit.Path.Slots)));
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public async Task SelectingAFeatureRowOnlySelectsItAndEditingIsExplicit()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Tree edit"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,3,4,RigidTransform3d.Identity),"Box"));
        var feature=session.Snapshot.Features.Values.Single();
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        try
        {
            tree.Bind(vm);
            static IEnumerable<ModelTreeItemViewModel> Expand(IEnumerable<ModelTreeItemViewModel> items)
            {foreach(var item in items.ToArray()){item.IsExpanded=true;yield return item;foreach(var child in Expand(item.Children))yield return child;}}
            var row=Expand(tree.Items).Single(item=>item.Feature==feature.Id);
            tree.Select(row);
            Assert.Null(vm.EditingFeature);
            Assert.Equal(feature.PartId,vm.SelectedTargetPart);
            Assert.True(tree.EditFeature(row));
            Assert.Equal(feature.Id,vm.EditingFeature);
            Assert.False(tree.EditFeature(tree.Items[0]));
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public async Task TreeRenamesAndDeletesWhatItsCommandsSupportAndUndoRestoresIt()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Tree names"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,3,4,RigidTransform3d.Identity),"Box"));
        var featureId=session.Snapshot.Features.Values.Single().Id;var bodyId=session.Snapshot.Bodies.Keys.Single();
        var sketch=CadSketch.Create(session.Snapshot.Features[featureId].PartId,"Sketch",RigidTransform3d.Identity);
        await session.ExecuteAsync(new EditDocumentCommand("Add sketch",s=>s with{Sketches=s.Sketches.Add(sketch.Id,sketch)}));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        static IEnumerable<ModelTreeItemViewModel> Expand(IEnumerable<ModelTreeItemViewModel> items)
        {foreach(var item in items.ToArray()){item.IsExpanded=true;yield return item;foreach(var child in Expand(item.Children))yield return child;}}
        ModelTreeItemViewModel Row(Func<ModelTreeItemViewModel,bool> match)=>Expand(tree.Items).Single(match);
        async Task Rename(Func<ModelTreeItemViewModel,bool> match,string name)
        {var row=Row(match);Assert.True(tree.BeginRename(row));Assert.True(row.IsRenaming);row.EditName=name;await tree.CommitRenameAsync(row);Assert.False(row.IsRenaming);}
        try
        {
            tree.Bind(vm);
            var history=Row(r=>r.Kind==Cadoryx.Lang.Strings.Strings.FeatureHistory);
            Assert.False(tree.CanRename(history));Assert.False(tree.CanDelete(history));
            Assert.True(tree.CanDelete(Row(r=>r.Feature==featureId)));Assert.True(tree.CanDelete(Row(r=>r.Target?.BodyId==bodyId)));

            await Rename(r=>r.Feature==featureId,"  Base block ");
            Assert.Equal("Base block",session.Snapshot.Features[featureId].Name);
            await Rename(r=>r.Target?.BodyId==bodyId,"Block body");
            Assert.Equal("Block body",session.Snapshot.Bodies[bodyId].Name);
            await Rename(r=>r.Sketch==sketch.Id,"Profile");
            Assert.Equal("Profile",session.Snapshot.Sketches[sketch.Id].Name);
            await Rename(ModelTreeToolboxViewModel.IsInstanceRow,"Bracket");
            var root=(AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId];
            Assert.Equal("Bracket",root.Children.Single().Name);

            // Esc and an empty name change nothing.
            var named=session.Snapshot.StateId;
            var cancelled=Row(r=>r.Feature==featureId);tree.BeginRename(cancelled);cancelled.EditName="Other";tree.CancelRename(cancelled);
            await tree.CommitRenameAsync(cancelled);
            await Rename(r=>r.Feature==featureId,"   ");
            Assert.Equal(named,session.Snapshot.StateId);

            Assert.True(await tree.DeleteAsync(Row(r=>r.Sketch==sketch.Id)));
            Assert.False(session.Snapshot.Sketches.ContainsKey(sketch.Id));
            await session.UndoAsync();Assert.True(session.Snapshot.Sketches.ContainsKey(sketch.Id));
            Assert.True(await tree.DeleteAsync(Row(ModelTreeToolboxViewModel.IsInstanceRow)));
            Assert.Empty(((AssemblyDefinition)session.Snapshot.Definitions[session.Snapshot.RootAssemblyId]).Children);
            await session.UndoAsync();Assert.Equal(named,session.Snapshot.StateId);
            Assert.True(await tree.DeleteAsync(Row(r=>r.Feature==featureId)));
            Assert.Empty(session.Snapshot.Features);Assert.Empty(session.Snapshot.Bodies);
            await session.UndoAsync();Assert.Equal(named,session.Snapshot.StateId);
            Assert.True(await tree.DeleteAsync(Row(r=>r.Target?.BodyId==bodyId)));
            Assert.Empty(session.Snapshot.Features);Assert.Empty(session.Snapshot.Bodies);
            await session.UndoAsync();Assert.Equal(named,session.Snapshot.StateId);
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public async Task TreeEyeHidesBodiesAndCtrlClickAndCtrlABuildTheSelection()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Eye"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Identity),"A"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(3,0,0)),"B",part));
        BodyId Body(string name)=>session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id;
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        static IEnumerable<ModelTreeItemViewModel> Expand(IEnumerable<ModelTreeItemViewModel> items)
        {foreach(var item in items.ToArray()){item.IsExpanded=true;yield return item;foreach(var child in Expand(item.Children))yield return child;}}
        ModelTreeItemViewModel Row(string name)=>Expand(tree.Items).Single(r=>r.Target?.BodyId==Body(name));
        try
        {
            tree.Bind(vm);
            Assert.True(Row("A").IsShown);

            // The eye hides the body as one undoable change.
            Row("A").IsShown=false;
            await Task.Yield();
            Assert.False(session.Snapshot.Bodies[Body("A")].IsVisible);
            Assert.False(Row("A").IsShown);
            await session.UndoAsync();
            Assert.True(session.Snapshot.Bodies[Body("A")].IsVisible);
            Assert.True(Row("A").IsShown);

            // Ctrl+click adds rows to the selection and takes them out again.
            tree.ToggleInSelection(Row("A"));tree.ToggleInSelection(Row("B"));
            Assert.Equal(new[]{Body("A"),Body("B")}.ToHashSet(),vm.Selection.Items.Select(i=>i.BodyId).ToHashSet());
            Assert.Null(vm.SelectedBodyFeature);
            tree.ToggleInSelection(Row("A"));
            Assert.Equal(Body("B"),Assert.Single(vm.Selection.Items).BodyId);
            Assert.Equal(session.Snapshot.Bodies[Body("B")].Producer,vm.SelectedBodyFeature);

            // Ctrl+A selects the visible bodies only.
            Row("B").IsShown=false;await Task.Yield();
            vm.SelectAllBodies();
            Assert.Equal(Body("A"),Assert.Single(vm.Selection.Items).BodyId);
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public async Task TreeNestsSketchesUnderFeaturesAndDragsFeaturesAndTheRollbackBar()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var draft=new Cadoryx.Editor.Sketches.SketchDraft(CadSketch.Create(part,"Profile",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(4,3));
        await session.ExecuteAsync(new Cadoryx.Commands.Sketches.UpsertSketchCommand(draft.Value,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        var sketch=session.Snapshot.Sketches[draft.Value.Id];var profile=SketchProfileReference.Create(sketch,sketch.Lines.Select(l=>l.Id));
        await session.ExecuteAsync(new AddBodyCommand(profile.Resolve(session.Snapshot,part,new ExtrudeRecipe(new([]),2,sketch.Plane)),"Pad",part,sketchSource:profile));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(10,0,0)),"Block",part));
        var loose=CadSketch.Create(part,"Loose",RigidTransform3d.Identity);
        await session.ExecuteAsync(new EditDocumentCommand("Add sketch",s=>s with{Sketches=s.Sketches.Add(loose.Id,loose)}));
        FeatureId Feature(string name)=>session.Snapshot.Features.Values.Single(f=>f.Name==name).Id;
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        static IEnumerable<ModelTreeItemViewModel> Expand(IEnumerable<ModelTreeItemViewModel> items)
        {foreach(var item in items.ToArray()){item.IsExpanded=true;yield return item;foreach(var child in Expand(item.Children))yield return child;}}
        ModelTreeItemViewModel[] History()=>Expand(tree.Items).Single(r=>r.Kind==Cadoryx.Lang.Strings.Strings.FeatureHistory).Children.ToArray();
        ModelTreeItemViewModel Row(string name)=>History().Single(r=>r.Feature==Feature(name));
        try
        {
            tree.Bind(vm);
            // Opening the part opens its feature history with it (2026-12-06); a history that is folded stays folded when the tree is built again.
            ModelTreeItemViewModel OpenHistory(){var p=Assert.Single(tree.Items);p.IsExpanded=true;return Assert.Single(p.Children,r=>r.Kind==Cadoryx.Lang.Strings.Strings.FeatureHistory);}
            Assert.True(OpenHistory().IsExpanded);Assert.Contains(OpenHistory().Children,r=>r.Feature==Feature("Pad"));
            OpenHistory().IsExpanded=false;tree.RefreshCommand.Execute(null);Assert.False(OpenHistory().IsExpanded);
            OpenHistory().IsExpanded=true;tree.RefreshCommand.Execute(null);Assert.True(OpenHistory().IsExpanded);
            // The profile sketch is under its feature; the unused sketch stays at part level; the bar ends the history.
            Assert.Equal(new[]{"Pad","Block",null},History().Select(r=>r.IsRollbackBar?null:r.Name));
            Assert.Equal(sketch.Id,Assert.Single(Row("Pad").Children).Sketch);
            var partLevel=Expand(tree.Items).Where(r=>r.Sketch is not null).ToArray();
            Assert.Equal(2,partLevel.Length);
            Assert.False(ModelTreeToolboxViewModel.IsInstanceRow(History()[^1]));
            Assert.False(tree.CanRename(History()[^1]));Assert.False(tree.CanDelete(History()[^1]));

            // Dropping Block on the upper half of Pad moves it first.
            Assert.True(tree.CanDropOnFeature(Row("Block"),Row("Pad")));
            await tree.MoveFeatureToAsync(Row("Block"),Row("Pad"),after:false);
            Assert.Equal(new[]{Feature("Block"),Feature("Pad")},((PartDefinition)session.Snapshot.Definitions[part]).Features);

            // Dropping the bar on the upper half of Pad rolls back before it; on its lower half returns to the end.
            var bar=History().Single(r=>r.IsRollbackBar);
            Assert.True(tree.CanDropOnFeature(bar,Row("Pad")));Assert.False(tree.CanInsertInSeries(bar));
            await tree.MoveRollbackBarAsync(Row("Pad"),after:false);
            Assert.True(session.IsRolledBack);
            Assert.Equal(new[]{"Block",null,"Pad"},History().Select(r=>r.IsRollbackBar?null:r.Name));
            Assert.True(Row("Pad").IsAfterCursor);
            // 2026-12-14: rolled back, the bar is still dragged on and its menu offers insertion in series; a feature waits for the end.
            var rolled=History().Single(r=>r.IsRollbackBar);
            Assert.True(tree.CanDropOnFeature(rolled,Row("Pad")));Assert.False(tree.CanDropOnFeature(Row("Block"),Row("Pad")));
            Assert.True(tree.CanInsertInSeries(rolled));Assert.False(tree.InsertsInSeries);
            tree.InsertsInSeries=true;Assert.True(vm.InsertsInSeries);tree.InsertsInSeries=false;Assert.False(vm.InsertsInSeries);
            await tree.MoveRollbackBarAsync(Row("Pad"),after:true);
            Assert.False(session.IsRolledBack);
            Assert.Null(History()[^1].IsRollbackBar?null:"not the bar");
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public async Task UndoListGoesBackAndForwardToAChosenStep()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Steps"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        using var history=new SessionHistoryViewModel(vm);
        try
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Identity),"A"));
            var part=session.Snapshot.Bodies.Values.Single().PartId;
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(3,0,0)),"B",part));
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(6,0,0)),"C",part));
            Assert.Equal(new[]{(1,false),(2,false),(3,false)},history.Steps.Select(s=>(s.Count,s.IsRedo)));
            Assert.Contains("C",history.Steps[0].Name);

            // Going to the second step undoes B and C together.
            await history.GoToCommand.ExecuteAsync(history.Steps[1]);
            Assert.Equal("A",Assert.Single(session.Snapshot.Bodies.Values).Name);
            Assert.Equal(new[]{(2,true),(1,true),(1,false)},history.Steps.Select(s=>(s.Count,s.IsRedo)));
            // The top (dimmed) entry redoes both again.
            await history.GoToCommand.ExecuteAsync(history.Steps[0]);
            Assert.Equal(3,session.Snapshot.Bodies.Count);
        }
        finally{vm.Detach();}
    }

    [Fact] public async Task ModelTreeAndViewportSelectionStayInSync()
    {
        var (snapshot,body,bytes)=Fixture();var assets=new MemoryAssetStore();using var blob=assets.Stage(bytes);
        await using var session=Session(snapshot,assets);
        var vm=new CadDocumentViewModel(session,new OcctGeometryKernel(),new CadMessageLog());
        var tree=new ModelTreeToolboxViewModel(new Icons());
        try
        {
            tree.Bind(vm);
            var target=snapshot.EnumerateOccurrences()
                .Where(o=>o.DefinitionId==body.PartId)
                .Select(o=>new SelectionTarget(o.Path,body.Id,body.Geometry.Revision)).Last();
            vm.Selection.Replace([target]);
            var selected=tree.Items.SelectMany(n=>n.Children).SelectMany(n=>n.Children)
                .Single(n=>n.IsSelected);
            Assert.Equal(target,selected.Target);
            Assert.True(selected.IsChecked);
            tree.Select(tree.Items[0]);
            Assert.Equal(tree.Items[0].Path,vm.Selection.Occurrence);
            Assert.Empty(vm.Selection.Items);
            Assert.True(tree.Items[0].IsSelected);
            vm.Selection.SelectOccurrence(null);
            Assert.DoesNotContain(tree.Items,n=>n.IsSelected);
        }
        finally{tree.Bind(null);vm.Detach();}
    }

    [Fact] public void MeasurementUsesNestedWorldTransformsAndCountsRepeatedInstances()
    {
        var (snapshot,body,_)=Fixture();var targets=Targets(snapshot,body);
        var measure=SelectionMeasurement.Measure(snapshot,targets.Append(targets[0]))!;
        Assert.Equal(2,measure.BodyInstances);Assert.Equal(48,measure.VolumeSumMm3);Assert.Equal(0.048,measure.MassSumKg!.Value,10);
        // Parent rotations rotate both the local offset and the non-cubic local box.
        Assert.Equal(7,measure.WorldEnvelope.Min.X,9);Assert.Equal(0,measure.WorldEnvelope.Min.Y,9);
        Assert.Equal(24,measure.WorldEnvelope.Max.X,9);Assert.Equal(3,measure.WorldEnvelope.Max.Y,9);
        Assert.Equal(4,measure.WorldEnvelope.Max.Z,9);
        Assert.Equal(Math.Sqrt(14.5*14.5+0.5*0.5),measure.EnvelopeCenterDistanceMm!.Value,9);
    }

    [Fact] public void MeasurementRejectsStaleForeignAndMismatchedSelections()
    {
        var (snapshot,body,_)=Fixture();var target=Targets(snapshot,body)[0];
        Assert.Throws<CadValidationException>(()=>SelectionMeasurement.Measure(snapshot,[target with{GeometryRevision=GeometryRevisionId.New()}]));
        Assert.Throws<CadValidationException>(()=>SelectionMeasurement.Measure(snapshot,[target with{Path=new(DocumentId.New(),target.Path.Slots)}]));
        Assert.Throws<CadValidationException>(()=>SelectionMeasurement.Measure(snapshot,[target with{Path=new(snapshot.Id,[ComponentSlotId.New()])}]));
        Assert.Null(SelectionMeasurement.Measure(snapshot,[]));
    }

    [Fact] public void MeasurementDistinguishesMissingMaterialAndNonVolumetricBodies()
    {
        var (snapshot,body,_)=Fixture();var targets=Targets(snapshot,body);
        snapshot=snapshot with{Bodies=snapshot.Bodies.SetItem(body.Id,body with{MaterialId=null})};
        Assert.Null(SelectionMeasurement.Measure(snapshot,targets)!.MassSumKg);
        snapshot=snapshot with{Bodies=snapshot.Bodies.SetItem(body.Id,body with{Geometry=body.Geometry with{Kind=BodyKind.Sheet}})};
        var result=SelectionMeasurement.Measure(snapshot,targets)!;
        Assert.Null(result.MassSumKg);Assert.Equal(0,result.VolumeSumMm3);Assert.Equal(0,result.VolumetricInstances);
    }

    [Fact] public async Task PropertiesMeasurementsRespectDocumentUnitsAndRefreshAfterUndo()
    {
        var (snapshot,body,bytes)=Fixture();var assets=new MemoryAssetStore();using var blob=assets.Stage(bytes);
        snapshot=snapshot with{Settings=snapshot.Settings with{DisplayUnit=LengthUnit.Centimeter,DecimalPlaces=2}};
        await using var session=Session(snapshot,assets);var vm=new CadDocumentViewModel(session,new OcctGeometryKernel(),new CadMessageLog());
        var panel=new PropertiesToolboxViewModel(new Icons());
        try
        {
            panel.Bind(vm);vm.Selection.Replace(Targets(snapshot,body));
            Assert.Contains(panel.Measurements,r=>r.Value.EndsWith(" cm"));Assert.Contains(panel.Measurements,r=>r.Value.Contains(" cm³"));
            await session.ExecuteAsync(DocumentEdits.SetSettings(snapshot.Settings with{DisplayUnit=LengthUnit.Inch}));
            Assert.Contains(panel.Measurements,r=>r.Value.EndsWith(" in"));
            await session.UndoAsync();Assert.Contains(panel.Measurements,r=>r.Value.EndsWith(" cm"));
        }
        finally{panel.Bind(null);vm.Detach();}
    }

    /// <summary>
    /// Two bodies selected (2026-12-03: the panel said "2 selected" and changed only the first). What the user changes goes
    /// to both in one undo step, each keeps its other values and its name, and the name and feature are not offered.
    /// </summary>
    [Fact] public async Task PropertiesChangeEverySelectedBodyAndOnlyTheChangedValue()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Two"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"First"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(20,0,0)),"Second"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());var panel=new PropertiesToolboxViewModel(new Icons());
        try
        {
            panel.Bind(vm);
            var bodies=session.Snapshot.Bodies.Values.OrderBy(b=>b.Name).ToArray();
            // Each body has its own colour and is not coloured by its layer; a change of "by layer" must leave the colours.
            await session.ExecuteAsync(DocumentEdits.SetBodyProperties(bodies[0].Id,"First",new(0xFF445566),true,bodies[0].LayerId,null));
            await session.ExecuteAsync(DocumentEdits.SetBodyProperties(bodies[1].Id,"Second",new(0xFF112233),true,bodies[1].LayerId,null));
            vm.Selection.Replace([vm.Scene.Items.Single(i=>i.BodyId==bodies[0].Id) is var a?new SelectionTarget(a.Path,a.BodyId,a.Geometry.Revision):null!]);
            Assert.False(panel.EditsSeveral);
            vm.Selection.Replace(vm.Scene.Items.Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)).ToArray());
            Assert.True(panel.EditsSeveral);
            const uint firstColor=0xFF445566;
            panel.ByLayer=true;await panel.PendingApply;
            var now=session.Snapshot.Bodies;
            Assert.All(bodies,b=>Assert.True(now[b.Id].Appearance.ByLayer));
            Assert.Equal(0xFF112233u,now[bodies[1].Id].Appearance.Argb);Assert.Equal(firstColor,now[bodies[0].Id].Appearance.Argb);
            Assert.Equal("First",now[bodies[0].Id].Name);Assert.Equal("Second",now[bodies[1].Id].Name);
            await session.UndoAsync();
            Assert.All(bodies,b=>Assert.False(session.Snapshot.Bodies[b.Id].Appearance.ByLayer));

            Assert.True(panel.EditsSeveral);
            panel.Argb=0xFF00C060;await panel.PendingApply;
            Assert.All(bodies,b=>Assert.Equal(0xFF00C060u,session.Snapshot.Bodies[b.Id].Appearance.Argb));
            await session.UndoAsync();
            Assert.Equal(0xFF112233u,session.Snapshot.Bodies[bodies[1].Id].Appearance.Argb);Assert.Equal(firstColor,session.Snapshot.Bodies[bodies[0].Id].Appearance.Argb);
        }
        finally{panel.Bind(null);vm.Detach();}
    }

    private static CadDocumentSession Session(DocumentSnapshot snapshot,IAssetStore assets)=>new(snapshot,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
    private static SelectionTarget[] Targets(DocumentSnapshot snapshot,CadBody body)=>snapshot.EnumerateOccurrences()
        .Where(o=>o.DefinitionId==body.PartId).Select(o=>new SelectionTarget(o.Path,body.Id,body.Geometry.Revision)).ToArray();
    private static (DocumentSnapshot Snapshot,CadBody Body,byte[] Bytes) Fixture()
    {
        byte[] bytes=[21,22,23];var store=new MemoryAssetStore();using var blob=store.Stage(bytes);
        var snapshot=DocumentSnapshot.Create("Assembly");var part=DefinitionId.New();var group=DefinitionId.New();var bodyId=BodyId.New();
        var material=MaterialId.New();var child=ComponentSlotId.New();
        var body=new CadBody(bodyId,part,"Needle",new(blob.Id,GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(2,3,4)),24),
            null,snapshot.Layers.Keys.Single(),new(),MaterialId:material);
        snapshot=snapshot with
        {
            Bodies=snapshot.Bodies.Add(bodyId,body),Materials=snapshot.Materials.Add(material,new(material,"Test material",0.001)),
            Definitions=snapshot.Definitions.Add(part,new PartDefinition(part,"Part",[bodyId],[]))
                .Add(group,new AssemblyDefinition(group,"Group",[new(child,part,"Insert",RigidTransform3d.Translate(1,0,0))]))
                .SetItem(snapshot.RootAssemblyId,new AssemblyDefinition(snapshot.RootAssemblyId,"Root",[
                    new(ComponentSlotId.New(),group,"Left",new(new(10,0,0),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/2))),
                    new(ComponentSlotId.New(),group,"Right",RigidTransform3d.Translate(21,0,0))]))
        };
        snapshot.Validate();return(snapshot,body,bytes);
    }
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}
}
