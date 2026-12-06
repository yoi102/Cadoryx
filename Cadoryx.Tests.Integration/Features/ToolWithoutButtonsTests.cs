using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-05 (user, of the Calculate preview, Confirm and Cancel buttons and the status line under the tool's values:
/// "不要这些吧、都没用的"): the form has none of them. A changed value is previewed by itself, Enter keeps the result, and what
/// the tool says is told in the status bar. Here the document's part of it, with the real kernel.
/// </summary>
public sealed class ToolWithoutButtonsTests
{
    private static BoxRecipe Box(CadDocumentSession session,FeatureId feature)=>(BoxRecipe)session.Snapshot.Features[feature].Recipe;

    [Fact]
    public async Task AChangedValueIsPreviewedByItselfAndEnterKeepsTheResult()
    {
        var(initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();var log=new CadMessageLog();
        await using(var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher()))
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block",part));
            var feature=session.Snapshot.Features.Values.Single().Id;var baseline=session.Snapshot;
            var vm=new CadDocumentViewModel(session,kernel,log);
            try
            {
                int Errors()=>log.Entries.Count(entry=>entry.Level==CadMessageLevel.Error);

                // A feature opened for editing has its own values: nothing is to be previewed, and the form's preview does nothing.
                vm.EditFeature(feature);
                Assert.Equal(CadModelingMode.Tool,vm.ModelingMode);Assert.False(vm.IsPreviewWanted);
                // The form says under the tool's name how the values are kept, there being no buttons for it.
                Assert.Equal(Strings.ModelingEditHint,vm.ModelingHint);Assert.Contains("Enter",vm.ModelingHint);Assert.Contains("Esc",vm.ModelingHint);
                await vm.PreviewChangedValuesAsync();Assert.False(vm.HasPreview);Assert.False(vm.IsWorking);
                // Enter on it closes it again; nothing is committed, not even an unchanged copy.
                await vm.ApplyToolCommand.ExecuteAsync(null);
                Assert.Null(vm.EditingFeature);Assert.Equal(CadModelingMode.None,vm.ModelingMode);Assert.Same(baseline,session.Snapshot);Assert.False(session.CanUndo&&session.Snapshot!=baseline);

                // A value is changed: a preview is wanted, and the form's preview calculates it. The document is as it was.
                vm.EditFeature(feature);vm.SizeX=55;
                Assert.True(vm.IsPreviewWanted);Assert.False(vm.HasPreview);
                await vm.PreviewChangedValuesAsync();
                Assert.True(vm.HasPreview,vm.ToolStatus);Assert.False(vm.IsPreviewWanted);Assert.Equal(Strings.PreviewReadyStatus,vm.ToolStatus);Assert.Same(baseline,session.Snapshot);
                // The status bar's hints begin with the two keys while the preview waits.
                var hints=ViewportInputHints.For(vm,CadoryxNavigationStyle.Cadoryx);
                Assert.Equal(new[]{("Enter",Strings.HintConfirm),("Esc",Strings.HintCancel)},hints.Take(2).Select(hint=>(hint.Keys,hint.Action)));
                // Asked again without a change: the preview stays, nothing is calculated twice.
                var preview=vm.PreviewScene;await vm.PreviewChangedValuesAsync();Assert.Same(preview,vm.PreviewScene);

                // Another change drops the preview and wants a new one; Enter does not wait for it: it previews and keeps.
                vm.SizeX=60;Assert.False(vm.HasPreview);Assert.True(vm.IsPreviewWanted);
                await vm.ApplyToolCommand.ExecuteAsync(null);
                Assert.Equal(60,Box(session,feature).X);Assert.Null(vm.EditingFeature);Assert.Equal(CadModelingMode.None,vm.ModelingMode);Assert.False(vm.IsPreviewWanted);Assert.False(vm.HasPreview);
                Assert.Equal(Strings.CommittedStatus,vm.ToolStatus);
                Assert.DoesNotContain(ViewportInputHints.For(vm,CadoryxNavigationStyle.Cadoryx),hint=>hint.Keys=="Enter");
                await session.UndoAsync();Assert.Same(baseline,session.Snapshot);

                // With a preview there, Enter confirms that preview.
                vm.EditFeature(feature);vm.SizeZ=45;await vm.PreviewChangedValuesAsync();Assert.True(vm.HasPreview,vm.ToolStatus);
                await vm.ApplyToolCommand.ExecuteAsync(null);Assert.Equal(45,Box(session,feature).Z);
                var changed=session.Snapshot;

                // A value that cannot be: the form's preview says why in the status and logs no error, the user being still at it.
                vm.EditFeature(feature);int errors=Errors();vm.SizeX=-5;
                await vm.PreviewChangedValuesAsync();
                Assert.False(vm.HasPreview);Assert.False(vm.IsPreviewWanted);Assert.Equal(errors,Errors());
                Assert.False(string.IsNullOrWhiteSpace(vm.ToolStatus));Assert.NotEqual(Strings.PreviewReadyStatus,vm.ToolStatus);Assert.NotEqual(Strings.CalculatingPreview,vm.ToolStatus);
                // Enter on it is the user asking: the fault is reported, nothing is committed, and the feature stays open.
                vm.SizeX=-6;await vm.ApplyToolCommand.ExecuteAsync(null);
                Assert.Equal(errors+1,Errors());Assert.Same(changed,session.Snapshot);Assert.Equal(feature,vm.EditingFeature);
                // Esc (the Cancel command) ends it; nothing is wanted any more.
                vm.CancelCommand.Execute(null);
                Assert.Null(vm.EditingFeature);Assert.False(vm.IsPreviewWanted);Assert.False(vm.HasPreview);Assert.Same(changed,session.Snapshot);
            }
            finally{vm.Detach();}
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public async Task AToolDrawnInTheViewWantsNoPreviewAndTypedValuesAreKeptWithEnter()
    {
        var(initial,_)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using(var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher()))
        {
            var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
            try
            {
                // Started from the ribbon it is drawn in the view: its values are the drawing's, nothing is previewed from the form, and
                // Enter does not make a body of the values it happens to show.
                vm.StartTool("Box");
                Assert.True(vm.IsViewportConstructing);Assert.Equal(CadModelingMode.Tool,vm.ModelingMode);Assert.False(vm.IsPreviewWanted);
                // While it is drawn the form says how to draw; with typed values, how they are kept.
                Assert.Equal(vm.ViewportDrawingHint,vm.ModelingHint);var told=new List<string>();vm.PropertyChanged+=(_,e)=>told.Add(e.PropertyName!);
                vm.SizeX=25;Assert.False(vm.IsPreviewWanted);
                await vm.PreviewChangedValuesAsync();Assert.False(vm.HasPreview);
                await vm.ApplyToolCommand.ExecuteAsync(null);
                Assert.Empty(session.Snapshot.Bodies);Assert.True(vm.IsViewportConstructing);

                // Drawing given up for typed values: a value typed wants its preview, and Enter makes the body with the values shown.
                vm.CancelViewportConstruction();Assert.Equal(CadModelingMode.Tool,vm.ModelingMode);
                Assert.Equal(Strings.ModelingValuesHint,vm.ModelingHint);Assert.Contains(nameof(vm.ModelingHint),told);Assert.Contains("Enter",vm.ModelingHint);
                vm.SizeX=25;vm.SizeY=15;vm.SizeZ=10;Assert.True(vm.IsPreviewWanted);
                await vm.ApplyToolCommand.ExecuteAsync(null);
                var made=(BoxRecipe)session.Snapshot.Features.Values.Single().Recipe;
                Assert.Equal((25d,15d,10d),(made.X,made.Y,made.Z));Assert.Equal(CadModelingMode.None,vm.ModelingMode);Assert.False(vm.IsPreviewWanted);

                // With no tool at work Enter and the form's preview do nothing.
                var after=session.Snapshot;
                await vm.ApplyToolCommand.ExecuteAsync(null);await vm.PreviewChangedValuesAsync();
                Assert.Same(after,session.Snapshot);Assert.False(vm.HasPreview);
            }
            finally{vm.Detach();}
        }
        Assert.Equal(0,assets.Count);
    }

    /// <summary>
    /// 2026-12-05 (user, of the Confirm and Cancel buttons under "Difference: the result is previewed": "布尔运算的、也不需要这个
    /// 确认吧"): a union, difference or intersection of the selected bodies is done at once; Undo takes it back.
    /// </summary>
    [Theory]
    // 10 x 10 x 10 and 5 x 10 x 10 at the same corner: together 1000, the first less the second 500, what they share 500.
    [InlineData("Fuse",1000)][InlineData("Cut",500)][InlineData("Common",500)]
    public async Task AUnionDifferenceOrIntersectionIsDoneAtOnceAndUndoTakesItBack(string operation,double volume)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();var log=new CadMessageLog();
        await using(var session=new CadDocumentSession(DocumentSnapshot.Create("Boolean"),assets,kernel,new InlineSessionDispatcher()))
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"A"));
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,10,10,RigidTransform3d.Identity),"B"));
            var two=session.Snapshot;
            var vm=new CadDocumentViewModel(session,kernel,log);
            try
            {
                vm.Selection.Replace(vm.Scene.Items.OrderByDescending(item=>item.Geometry.VolumeMm3).Select(item=>new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)));
                Assert.True(vm.CombineBodiesCommand.CanExecute(operation));
                await vm.CombineBodiesCommand.ExecuteAsync(operation);
                // Done: one body of the expected volume, no preview waiting, no mode of its own, and the status says so.
                Assert.Equal(volume,Assert.Single(session.Snapshot.Bodies.Values).Geometry.VolumeMm3,5);
                Assert.False(vm.HasPreview);Assert.Null(vm.PreviewScene);Assert.Equal(CadModelingMode.None,vm.ModelingMode);Assert.False(vm.IsWorking);
                Assert.Equal(Strings.CommittedStatus,vm.ToolStatus);
                Assert.DoesNotContain(ViewportInputHints.For(vm,CadoryxNavigationStyle.Cadoryx),hint=>hint.Keys=="Enter");
                // One step back, and forward again.
                await session.UndoAsync();Assert.Same(two,session.Snapshot);
                await session.RedoAsync();Assert.Equal(volume,Assert.Single(session.Snapshot.Bodies.Values).Geometry.VolumeMm3,5);
                await session.UndoAsync();

                // With one body selected nothing can be combined: it is reported, and nothing is changed or left waiting.
                int errors=log.Entries.Count(entry=>entry.Level==CadMessageLevel.Error);
                vm.Selection.Replace(vm.Scene.Items.Take(1).Select(item=>new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)));
                await vm.CombineBodiesCommand.ExecuteAsync(operation);
                Assert.Same(two,session.Snapshot);Assert.False(vm.HasPreview);Assert.Equal(errors+1,log.Entries.Count(entry=>entry.Level==CadMessageLevel.Error));
                // A tool that was open makes way for it, as before.
                vm.StartTool("Box");Assert.True(vm.IsViewportConstructing);
                vm.Selection.Replace(vm.Scene.Items.OrderByDescending(item=>item.Geometry.VolumeMm3).Select(item=>new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)));
                await vm.CombineBodiesCommand.ExecuteAsync(operation);
                Assert.False(vm.IsViewportConstructing);Assert.Single(session.Snapshot.Bodies);
                await session.UndoAsync();
            }
            finally{await vm.StopToolsAsync();vm.Detach();}
        }
        Assert.Equal(0,assets.Count);
    }
    /// <summary>
    /// 2026-12-06: a tool starts waiting to be drawn in the view. Since the form lost its "Calculate preview" button (12-05), a
    /// size typed in the form then did nothing: no preview came, Enter was ignored, and drawing the shape with the mouse
    /// overwrote what was typed. Typed values end the drawing: "Box, three sizes, Enter" makes the box, in a new document too.
    /// </summary>
    [Fact]
    public async Task ValuesTypedWhileTheToolWaitsToBeDrawnAreTheToolsAndEnterKeepsThem()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();var log=new CadMessageLog();
        // A new document: it has no part yet.
        await using(var session=new CadDocumentSession(DocumentSnapshot.Create("New"),assets,kernel,new InlineSessionDispatcher()))
        {
            var vm=new CadDocumentViewModel(session,kernel,log);
            try
            {
                vm.StartTool("Box");
                Assert.True(vm.IsViewportConstructing);Assert.False(vm.IsPreviewWanted);
                // Enter while the tool only waits to be drawn does nothing, as before.
                await vm.ApplyToolCommand.ExecuteAsync(null);Assert.Empty(session.Snapshot.Bodies);Assert.True(vm.IsViewportConstructing);
                // The sizes typed: what the form does when a value is changed with the keyboard in it.
                vm.SizeX=100;vm.SizeY=50;vm.SizeZ=25;vm.UseTypedValues();
                Assert.False(vm.IsViewportConstructing);Assert.True(vm.IsPreviewWanted);Assert.Equal(CadModelingMode.Tool,vm.ModelingMode);
                Assert.Equal(Strings.ModelingValuesHint,vm.ModelingHint);
                // They are previewed by themselves, and Enter keeps them.
                await vm.PreviewChangedValuesAsync();Assert.True(vm.HasPreview,vm.ToolStatus);Assert.Empty(session.Snapshot.Bodies);
                await vm.ApplyToolCommand.ExecuteAsync(null);
                var box=Assert.IsType<BoxRecipe>(Assert.Single(session.Snapshot.Features.Values).Recipe);
                Assert.Equal((100d,50d,25d),(box.X,box.Y,box.Z));
                // One Enter, without waiting for the preview, does the same.
                vm.StartTool("Cylinder");Assert.True(vm.IsViewportConstructing);
                vm.UseTypedValues();await vm.ApplyToolCommand.ExecuteAsync(null);
                Assert.Equal(2,session.Snapshot.Bodies.Count);
                // Nothing to give up when no tool waits: a feature that is edited stays as it is.
                vm.UseTypedValues();Assert.Equal(2,session.Snapshot.Bodies.Count);
                Assert.Equal(0,log.Entries.Count(entry=>entry.Level==CadMessageLevel.Error));
            }
            finally{vm.Detach();}
        }
    }
    /// <summary>
    /// 2026-12-06: a cut from a sketch with nothing selected takes the one solid of the part. Before, it failed with "Select the one
    /// body to add to or cut from", and the body could not be selected while the tool was at work.
    /// </summary>
    [Fact]
    public async Task ACutFromASketchTakesTheOnlySolidOfThePartWhenNothingIsSelected()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block",part));
            vm.StartViewportSketch("Rectangle");
            vm.ViewportSketchPointer(new(10,10,0),true);vm.ViewportSketchPointer(new(20,20,0),true);
            Assert.True(await vm.FinishViewportSketchAsync(),vm.ToolStatus);
            vm.Selection.Replace([]);
            // Extrude sketch, a cut, the distance typed, Enter.
            vm.StartSketchFeature("Extrude");vm.SketchFeatureResult="Cut";vm.SizeZ=5;vm.UseTypedValues();
            await vm.ApplyToolCommand.ExecuteAsync(null);
            // The block less the 10 × 10 × 5 cut: one body, smaller than the block.
            var body=Assert.Single(session.Snapshot.Bodies.Values);
            Assert.InRange(body.Geometry.VolumeMm3,40*30*20-10*10*5-1e-6,40*30*20-1);
        }
        finally{vm.Detach();}
    }
}
