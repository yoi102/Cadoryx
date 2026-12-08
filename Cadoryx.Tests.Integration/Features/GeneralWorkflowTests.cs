using System.Reflection;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The general part of the third batch after the comparison with other CAD programs (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md):
/// a feature that could not be rebuilt is marked in the tree and says why (G1), a feature is deleted with the features built on it
/// when the user agrees (G2), and the tree's search finds features and sketches (G3).
/// </summary>
public sealed class GeneralWorkflowTests
{
    private sealed class Part:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}
        public CadDocumentViewModel Document {get;}
        public DefinitionId PartId {get;}
        public ModelTreeToolboxViewModel Tree {get;}
        public List<string> Questions {get;}=[];
        public bool Answer {get;set;}=true;
        public Part(bool dialogs=true)
        {
            var(initial,part)=TestDocuments.SinglePart();PartId=part;
            Session=new(initial,Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());
            Tree=new(new Icons(),dialogs?Proxy<IDialogService>((method,args)=>method.Name=="ConfirmAsync"?
                Ask((string)args![0]!):throw new InvalidOperationException("Unexpected dialog "+method.Name)):null);
            Tree.Bind(Document);
        }
        private Task<bool> Ask(string message){Questions.Add(message);return Task.FromResult(Answer);}
        /// <summary>A block and a 1 mm shell open at its top face: the shell is built on the block.</summary>
        public async Task<(FeatureId Block,FeatureId Shell)> BlockAndShell()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block",PartId));
            var body=Assert.Single(Session.Snapshot.Bodies.Values);var block=body.Producer!.Value;var source=Session.Snapshot.Features[block];
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var top=map.Topology.Single(t=>{if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);
                var b=face.GetBoundingBox();return Math.Abs(b.Minimum.Z-20)<1e-5&&Math.Abs(b.Maximum.Z-20)<1e-5;});
            var exact=new ExactTopologySelection(Session.Snapshot.Id,block,source.Result.Revision,source.Result.AssetId,map.Fingerprint,top.Selection.Index,
                HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
            await Session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new ShellRecipe(source.Result,[exact],1),"Shell"));
            return(block,Assert.Single(Session.Snapshot.Bodies.Values).Producer!.Value);
        }
        /// <summary>Every row of the tree, opened.</summary>
        public IReadOnlyList<ModelTreeItemViewModel> Rows()
        {
            var rows=new List<ModelTreeItemViewModel>();
            void Open(IEnumerable<ModelTreeItemViewModel> items){foreach(var item in items.ToArray()){item.IsExpanded=true;rows.Add(item);Open(item.Children);}}
            Open(Tree.Items);return rows;
        }
        public ModelTreeItemViewModel Row(FeatureId feature)=>Rows().Single(r=>r.Feature==feature);
        public async ValueTask DisposeAsync(){Tree.Bind(null);Document.Detach();await Session.DisposeAsync();}
    }
    private sealed class Icons:IToolboxIconProvider
    {public object ModelTree=>"";public object Properties=>"";public object Modeling=>"";public object Messages=>"";}
    private static T Proxy<T>(Func<MethodInfo,object?[]?,object?> handler) where T:class
    {var value=DispatchProxy.Create<T,ServiceProxy>();((ServiceProxy)(object)value).Handler=handler;return value;}
    public class ServiceProxy:DispatchProxy
    {
        internal Func<MethodInfo,object?[]?,object?> Handler=null!;
        protected override object? Invoke(MethodInfo? targetMethod,object?[]? args)=>Handler(targetMethod!,args);
    }

    [Fact]
    public async Task AFeatureThatCannotBeRebuiltIsMarkedAndSaysWhy()
    {
        await using var p=new Part();var (block,shell)=await p.BlockAndShell();
        Assert.Equal(FeatureProblemKind.None,p.Row(shell).Problem);Assert.Equal(p.Row(shell).Kind,p.Row(shell).Tip);
        // The block made larger: the face the shell left open is another face now, and the shell is not rebuilt.
        await p.Session.ExecuteAsync(new RecomputeCommand(block,new BoxRecipe(41,30,20,RigidTransform3d.Identity)));
        Assert.True(p.Session.Snapshot.Features[shell].IsStale);
        var row=p.Row(shell);
        Assert.Equal(FeatureProblemKind.Error,row.Problem);Assert.True(row.IsFailed);Assert.False(row.IsWarned);
        Assert.Equal(Strings.FeatureProblemGeometry,row.ProblemText);Assert.Contains(Strings.FeatureProblemGeometry,row.Tip);
        Assert.Equal(FeatureProblemKind.None,p.Row(block).Problem);
        // Undone, the shell is whole again; with the block suppressed, the shell waits for it and says so in yellow.
        await p.Session.UndoAsync();Assert.Equal(FeatureProblemKind.None,p.Row(shell).Problem);
        await p.Session.ExecuteAsync(new SetFeatureSuppressionCommand(block,true));
        row=p.Row(shell);Assert.True(row.IsWarned);Assert.False(row.IsFailed);
        Assert.Equal(string.Format(Strings.FeatureProblemInputSuppressedFormat,p.Session.Snapshot.Features[block].Name),row.ProblemText);
        // A suppressed feature is shown as suppressed, not as failed.
        Assert.Equal(FeatureProblemKind.None,p.Row(block).Problem);Assert.True(p.Row(block).IsSuppressed);
    }

    [Fact]
    public async Task AFeatureIsDeletedWithTheFeaturesBuiltOnItWhenTheUserAgrees()
    {
        await using var p=new Part();var (block,shell)=await p.BlockAndShell();
        var snapshot=p.Session.Snapshot;
        Assert.Equal([shell],DeleteFeatureWithDependentsCommand.Dependents(snapshot,block));Assert.Empty(DeleteFeatureWithDependentsCommand.Dependents(snapshot,shell));
        // Asked, and declined: nothing changes.
        p.Answer=false;Assert.False(await p.Tree.DeleteAsync(p.Row(block)));
        var question=Assert.Single(p.Questions);
        Assert.Equal(string.Format(Strings.DeleteFeatureWithDependentsFormat,snapshot.Features[block].Name,"\""+snapshot.Features[shell].Name+"\""),question);
        Assert.Same(snapshot,p.Session.Snapshot);
        // Agreed: both go in one step, and one undo brings both back.
        p.Answer=true;Assert.True(await p.Tree.DeleteAsync(p.Row(block)));
        Assert.Empty(p.Session.Snapshot.Features);Assert.Empty(p.Session.Snapshot.Bodies);
        await p.Session.UndoAsync();
        Assert.True(p.Session.Snapshot.Features.ContainsKey(block));Assert.True(p.Session.Snapshot.Features.ContainsKey(shell));
        // The last feature has nothing built on it: no question.
        p.Questions.Clear();Assert.True(await p.Tree.DeleteAsync(p.Row(shell)));Assert.Empty(p.Questions);
        Assert.False(p.Session.Snapshot.Features.ContainsKey(shell));Assert.True(p.Session.Snapshot.Features.ContainsKey(block));
    }

    [Fact]
    public async Task WithNoOneToAskAFeatureOthersAreBuiltOnIsRefused()
    {
        await using var p=new Part(dialogs:false);var (block,shell)=await p.BlockAndShell();
        var snapshot=p.Session.Snapshot;
        Assert.False(await p.Tree.DeleteAsync(p.Row(block)));
        Assert.Same(snapshot,p.Session.Snapshot);
    }

    [Fact]
    public async Task TheTreeSearchFindsFeaturesAndSketches()
    {
        await using var p=new Part();var (block,shell)=await p.BlockAndShell();
        var sketch=CadSketch.Create(p.PartId,"Needle outline",RigidTransform3d.Identity);var draft=new SketchDraft(sketch);draft.AddRectangle(new(0,0),new(5,5));
        await p.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        var snapshot=p.Session.Snapshot;var shellName=snapshot.Features[shell].Name;
        var found=ModelTreeSearch.Find(snapshot,shellName);
        var hit=Assert.Single(found.Hits,h=>h.Feature==shell);Assert.Null(hit.Body);Assert.EndsWith(" / "+shellName,hit.Breadcrumb);
        Assert.Equal(sketch.Id,Assert.Single(ModelTreeSearch.Find(snapshot,"needle").Hits).Sketch);
        // Chosen in the list, the feature's row is shown and selected, as a click on it selects it.
        p.Tree.SearchText=shellName;await p.Tree.SearchCommand.ExecuteAsync(null);
        p.Tree.SelectedSearchHit=p.Tree.SearchResults.Single(h=>h.Feature==shell);
        var selected=Assert.Single(AllRows(p.Tree.Items),r=>r.IsSelected);Assert.Equal(shell,selected.Feature);
        Assert.Equal(p.PartId,p.Document.SelectedTargetPart);Assert.Null(p.Document.EditingFeature);
        // The sketch: its row at the part, and it becomes the selected sketch.
        p.Tree.SearchText="needle";await p.Tree.SearchCommand.ExecuteAsync(null);
        p.Tree.SelectedSearchHit=Assert.Single(p.Tree.SearchResults);
        selected=Assert.Single(AllRows(p.Tree.Items),r=>r.IsSelected);Assert.Equal(sketch.Id,selected.Sketch);
        Assert.Equal(sketch.Id,p.Document.SelectedSketchId);
    }
    private static IEnumerable<ModelTreeItemViewModel> AllRows(IEnumerable<ModelTreeItemViewModel> items)
    {foreach(var item in items){yield return item;foreach(var child in AllRows(item.Children))yield return child;}}
}
