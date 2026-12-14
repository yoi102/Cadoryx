using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The first batch after the comparison with other CAD programs (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md): one extrude with its end
/// conditions in the tool form (P5, P6), an added or cut extrusion or revolution as one feature (P11), faces and edges selected in the main view taken by
/// the editors (P9), the feature of a face found for a double click (P10), a sketch on a selected face (P2), and the relation buttons and
/// the value typed beside a dimension in the sketch editor (P3, P4).
/// </summary>
public sealed class PartWorkflowBatchOneTests
{
    private sealed class Part:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}
        public CadDocumentViewModel Document {get;}
        public DefinitionId PartId {get;}
        public Part()
        {
            var(initial,part)=TestDocuments.SinglePart();PartId=part;
            Session=new(initial,Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());
        }
        public Task Block()=>Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block",PartId));
        /// <summary>A 10 × 10 square drawn in the view on the XY plane, from (10, 10).</summary>
        public async Task Square()
        {
            Document.StartViewportSketch("Rectangle");
            Document.ViewportSketchPointer(new(10,10,0),true);Document.ViewportSketchPointer(new(20,20,0),true);
            Assert.True(await Document.FinishViewportSketchAsync(),Document.ToolStatus);
            Document.Selection.Replace([]);
        }
        public CadBody Body=>Assert.Single(Session.Snapshot.Bodies.Values);
        /// <summary>A face of the only body, chosen by its bounds, as the main view reports it.</summary>
        public ModelSubshape Face(Func<ModelBounds,bool> predicate)
        {
            var body=Body;using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var row=map.Topology.Single(t=>{if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);return predicate(face.GetBoundingBox());});
            var path=Session.Snapshot.EnumerateOccurrences().First(o=>Session.Snapshot.Definitions[o.DefinitionId] is PartDefinition d&&d.Bodies.Contains(body.Id)).Path;
            return new(path,body.Id,row.Selection.Index,map.Fingerprint,TopologyKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        }
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }
    private static bool Flat(double a,double b,double at)=>Math.Abs(a-at)<1e-5&&Math.Abs(b-at)<1e-5;

    [Fact]
    public async Task ACutFromASketchIsOneFeature()
    {
        await using var p=new Part();await p.Block();await p.Square();
        int before=p.Session.Snapshot.Features.Count;
        p.Document.StartSketchFeature("Extrude");p.Document.SketchFeatureResult="Cut";p.Document.SizeZ=5;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(before+1,p.Session.Snapshot.Features.Count);
        var cut=p.Session.Snapshot.Features[p.Body.Producer!.Value];
        Assert.Equal(ExtrusionOperation.Cut,Assert.IsType<ExtrudeRecipe>(cut.Recipe).Options!.Operation);
        Assert.Equal(40*30*20-10*10*5,p.Body.Geometry.VolumeMm3,3);
    }

    [Fact]
    public async Task AThroughCutGoesThroughTheBlock()
    {
        await using var p=new Part();await p.Block();await p.Square();
        p.Document.StartSketchFeature("Extrude");p.Document.SketchFeatureResult="Cut";
        Assert.Contains(p.Document.ExtrusionEnds,e=>e.Key=="Through");
        p.Document.ExtrusionEnd="Through";Assert.False(p.Document.UsesExtrusionDistance);p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(40*30*20-10*10*20,p.Body.Geometry.VolumeMm3,3);
    }

    [Theory][InlineData("Symmetric",10,0,-5,5)][InlineData("TwoSides",6,4,-4,6)][InlineData("Blind",7,0,0,7)]
    public async Task ANewBodyEndsAsTheFormSays(string end,double depth,double backward,double low,double high)
    {
        await using var p=new Part();await p.Square();
        p.Document.StartSketchFeature("Extrude");
        // A new body is not cut through, nor up to the next face.
        Assert.DoesNotContain(p.Document.ExtrusionEnds,e=>e.Key is "Through" or "Next");
        p.Document.ExtrusionEnd=end;p.Document.SizeZ=depth;if(backward>0)p.Document.ExtrusionBackward=backward;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var bounds=p.Body.Geometry.Bounds;
        Assert.Equal(low,bounds.Min.Z,5);Assert.Equal(high,bounds.Max.Z,5);
    }

    [Fact]
    public async Task FacesSelectedInTheMainViewBecomeTheShellsOpenFaces()
    {
        await using var p=new Part();await p.Block();
        var top=p.Face(b=>Flat(b.Minimum.Z,b.Maximum.Z,20));
        p.Document.ReceivePreselection([top]);
        Assert.Equal(top,p.Document.PreselectedSketchFace);
        await using var editor=new FaceFeatureEditorViewModel(p.Document,p.Kernel,FaceFeatureKind.Shell);
        var face=Assert.Single(editor.ClosingFaces);Assert.Equal(top.Index,face.FullTopologyIndex);
        // A face selected while the editor is open joins it.
        var bottom=p.Face(b=>Flat(b.Minimum.Z,b.Maximum.Z,0));
        p.Document.ReceivePreselection([top,bottom]);
        Assert.Equal(2,editor.ClosingFaces.Count);
    }

    [Fact]
    public async Task ADraftTakesARowForEachSelectedFace()
    {
        await using var p=new Part();await p.Block();
        p.Document.ReceivePreselection([p.Face(b=>Flat(b.Minimum.X,b.Maximum.X,0)),p.Face(b=>Flat(b.Minimum.X,b.Maximum.X,40))]);
        await using var editor=new FaceFeatureEditorViewModel(p.Document,p.Kernel,FaceFeatureKind.Draft);
        Assert.Equal(2,editor.Programs.Count);
    }

    [Fact]
    public async Task ASelectionHoldsOnlyForTheStateItWasMadeIn()
    {
        await using var p=new Part();await p.Block();
        p.Document.ReceivePreselection([p.Face(b=>Flat(b.Minimum.Z,b.Maximum.Z,20))]);
        Assert.Single(p.Document.PreselectedSubshapes);
        await p.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(100,0,0)),"Other",p.PartId));
        Assert.Empty(p.Document.PreselectedSubshapes);Assert.Null(p.Document.PreselectedSketchFace);
    }

    [Fact]
    public async Task TheFeatureOfAFaceIsTheOneThatMadeIt()
    {
        await using var p=new Part();await p.Block();
        var block=p.Body.Producer!.Value;var top=p.Face(b=>Flat(b.Minimum.Z,b.Maximum.Z,20));
        var source=p.Session.Snapshot.Features[block];
        var exact=new ExactTopologySelection(p.Session.Snapshot.Id,block,source.Result.Revision,source.Result.AssetId,top.Fingerprint,top.Index,HistoryShapeKind.Face,top.AdapterVersion);
        await p.Session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new ShellRecipe(source.Result,[exact],1),"Shell"));
        var shell=p.Body.Producer!.Value;Assert.NotEqual(block,shell);
        var snapshot=p.Session.Snapshot;
        // The outer wall was the block's; the inner wall and the inner floor are the shell's.
        Assert.Equal(block,await p.Kernel.FindFaceOriginAsync(snapshot,p.Body.Id,new(0,15,10),p.Assets));
        Assert.Equal(shell,await p.Kernel.FindFaceOriginAsync(snapshot,p.Body.Id,new(1,15,10),p.Assets));
        Assert.Equal(shell,await p.Kernel.FindFaceOriginAsync(snapshot,p.Body.Id,new(20,15,1),p.Assets));
        // A point off the body is on no face.
        Assert.Null(await p.Kernel.FindFaceOriginAsync(snapshot,p.Body.Id,new(500,500,500),p.Assets));
        // Double-clicking the inner wall opens the shell's editor; the outer wall, the block's form.
        FeatureId? requested=null;p.Document.FaceFeatureEditRequested+=(_,id)=>requested=id;
        await p.Document.EditFeatureAtAsync(p.Body.Id,new(1,15,10));
        Assert.Equal(shell,requested);
        await p.Document.EditFeatureAtAsync(p.Body.Id,new(0,15,10));
        Assert.Equal(block,p.Document.EditingFeature);
    }

    [Fact]
    public async Task ASketchOnAFaceUsesThePlaneTheFaceHasAlready()
    {
        await using var p=new Part();await p.Block();
        var top=p.Face(b=>Flat(b.Minimum.Z,b.Maximum.Z,20));
        var first=await p.Document.CreateFaceDatumAsync(top.Path,top.Body,top.Index,top.Fingerprint);
        int planes=p.Session.Snapshot.Datums.Planes.Count;
        var again=await p.Document.CreateFaceDatumAsync(top.Path,top.Body,top.Index,top.Fingerprint);
        Assert.Equal(first,again);Assert.Equal(planes,p.Session.Snapshot.Datums.Planes.Count);
        Assert.Equal(20,p.Session.Snapshot.Datums.Planes[first].Frame.Translation.Z,6);
    }

    [Fact]
    public async Task ARelationButtonAddsADimensionWithTheLengthTheLineHas()
    {
        await using var p=new Part();
        var sketch=CadSketch.Create(p.PartId,"Draft",RigidTransform3d.Identity);
        await using var editor=new SketchEditorViewModel(p.Document,p.Kernel,new ManagedSketchConstraintSolver(),sketch,true);
        editor.Mutate(d=>d.AddRectangle(new(0,0),new(40,30)));
        var line=editor.Sketch.Lines.First(l=>Math.Abs(editor.Sketch.Points.Single(x=>x.Id==l.Start).Position.Y-editor.Sketch.Points.Single(x=>x.Id==l.End).Position.Y)<1e-9);
        Assert.Contains("Select",editor.RelationChoicesHint,StringComparison.OrdinalIgnoreCase);
        editor.Select(line.Id);
        Assert.Contains(editor.RelationChoices,c=>c.Key=="Length");
        SketchConstraintId? opened=null;editor.DimensionEditRequested+=(_,id)=>opened=id;
        int before=editor.Sketch.Constraints.Length;
        editor.AddRelationCommand.Execute("Length");
        Assert.Equal(before+1,editor.Sketch.Constraints.Length);
        var length=Assert.IsType<LengthConstraint>(editor.Sketch.Constraints[^1]);
        Assert.Equal(40,length.Length,9);Assert.Equal(length.Id,opened);Assert.Equal(length.Id,editor.SelectedConstraint?.Id);
        // The value typed beside it, then taken back with Esc, leaves the dimension as it was.
        editor.DimensionValue=55;editor.RevertDimensionInput();Assert.Equal(40,editor.DimensionValue,9);
        editor.DimensionValue=55;editor.ApplyDimensionCommand.Execute(null);
        Assert.Equal(55,editor.Sketch.Constraints.OfType<LengthConstraint>().Single(c=>c.Id==length.Id).Length,9);
        // Double-clicking it on the canvas opens it again.
        opened=null;editor.SelectedConstraint=null;editor.EditDimension(length.Id);
        Assert.Equal(length.Id,opened);Assert.Equal(length.Id,editor.SelectedConstraint?.Id);
        editor.CancelCommand.Execute(null);
    }

    /// <summary>
    /// 2026-12-14 audit: insertion in series had no way in from the interface. With Insert in series on (the rollback bar's menu), a
    /// revolution added to the block at the bar carries the cut that was built on the block: the cut is made from it. Off, the same
    /// insertion is a branch and the cut stays on the block.
    /// </summary>
    [Fact]
    public async Task AFeatureAddedAtTheRollbackBarInSeriesCarriesTheLaterFeatures()
    {
        await using var p=new Part();await p.Block();await p.Square();
        var block=p.Body.Producer!.Value;
        p.Document.StartSketchFeature("Extrude");p.Document.SketchFeatureResult="Cut";p.Document.SizeZ=5;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var cut=p.Body.Producer!.Value;Assert.NotEqual(block,cut);Assert.Equal(block,Assert.Single(p.Session.Snapshot.Features[cut].Inputs));
        async Task<FeatureDefinition> InsertRevolution(bool serial)
        {
            await p.Session.RollbackFeaturesAsync(p.PartId,1);Assert.True(p.Session.IsRolledBack);
            p.Document.InsertsInSeries=serial;
            p.Document.StartSketchFeature("Revolve");p.Document.SketchFeatureResult="Add";p.Document.UseTypedValues();
            await p.Document.ApplyToolCommand.ExecuteAsync(null);
            Assert.False(p.Session.IsRolledBack,p.Document.ToolStatus);
            var inserted=p.Session.Snapshot;inserted.Validate();
            Assert.Equal(3,((PartDefinition)inserted.Definitions[p.PartId]).Features.Length);
            return inserted.Features.Values.Single(f=>f.Recipe is RevolveRecipe);
        }
        var branch=await InsertRevolution(false);
        Assert.Equal(block,Assert.Single(p.Session.Snapshot.Features[cut].Inputs));
        Assert.Equal(block,Assert.Single(branch.Inputs));
        await p.Session.UndoAsync();
        var series=await InsertRevolution(true);
        var after=p.Session.Snapshot;
        Assert.Equal(new[]{block,series.Id,cut},((PartDefinition)after.Definitions[p.PartId]).Features.ToArray());
        Assert.Equal(series.Id,Assert.Single(after.Features[cut].Inputs));
        Assert.Equal(after.Features[series.Id].Result,((ExtrudeRecipe)after.Features[cut].Recipe).Options!.Source);
        Assert.False(after.Features[cut].IsStale);Assert.Equal(cut,p.Body.Producer);
    }

    [Fact]
    public async Task ARevolutionCutFromABodyIsOneFeatureThatFollowsItsSource()
    {
        await using var p=new Part();await p.Block();await p.Square();
        var block=p.Body.Producer!.Value;int before=p.Session.Snapshot.Features.Count;
        // The square, 10 to 20 from the axis and 10 to 20 along it, turned all the way round: a ring about the Z axis, a quarter of it in the block.
        double ring=Math.PI*(20*20-10*10)*10;
        p.Document.StartSketchFeature("Revolve");p.Document.SketchFeatureResult="Cut";p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.True(before+1==p.Session.Snapshot.Features.Count,p.Document.ToolStatus);
        var revolution=p.Body.Producer!.Value;var feature=p.Session.Snapshot.Features[revolution];
        var recipe=Assert.IsType<RevolveRecipe>(feature.Recipe);
        Assert.Equal(ExtrusionOperation.Cut,recipe.Operation);Assert.Equal(block,Assert.Single(feature.Inputs));
        Assert.Equal(p.Session.Snapshot.Features[block].Result,recipe.Source);
        Assert.Equal(40*30*20-ring/4,p.Body.Geometry.VolumeMm3,3);
        // The block's faces are followed through it: a wall it left is the block's, the ring's inner face is the revolution's.
        var cut=p.Session.Snapshot;Assert.NotNull(cut.Features[revolution].TopologyHistory);
        Assert.Equal(block,await p.Kernel.FindFaceOriginAsync(cut,p.Body.Id,new(0,25,5),p.Assets));
        Assert.Equal(revolution,await p.Kernel.FindFaceOriginAsync(cut,p.Body.Id,new(6,8,15),p.Assets));
        // Edited in the form, the cut becomes an addition in the same feature.
        p.Document.EditFeature(revolution);Assert.Equal("Cut",p.Document.SketchFeatureResult);Assert.True(p.Document.CanChooseSketchFeatureResult);
        p.Document.SketchFeatureResult="Add";
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(ExtrusionOperation.Fuse,((RevolveRecipe)p.Session.Snapshot.Features[revolution].Recipe).Operation);
        Assert.Equal(revolution,p.Body.Producer);Assert.Equal(40*30*20+ring*3/4,p.Body.Geometry.VolumeMm3,3);
        // A longer block is recomputed under it.
        await p.Session.ExecuteAsync(new RecomputeCommand(block,new BoxRecipe(50,30,20,RigidTransform3d.Identity)));
        var longer=p.Session.Snapshot;
        Assert.Equal(longer.Features[block].Result,((RevolveRecipe)longer.Features[revolution].Recipe).Source);
        Assert.Equal(50*30*20+ring*3/4,p.Body.Geometry.VolumeMm3,3);
        // Between a body of its own and one added to or cut from a body it cannot change: the inputs differ.
        var own=((RevolveRecipe)longer.Features[revolution].Recipe) with{Operation=ExtrusionOperation.NewBody,Source=null};
        var refused=await Assert.ThrowsAsync<CadValidationException>(()=>p.Session.ExecuteAsync(new RecomputeCommand(revolution,own,longer.Features[revolution].SketchSource)));
        Assert.Equal("Commands.ChangingRevolutionOperationRequires",Assert.IsType<CadMessage>(refused.Data[CadMessage.DataKey]).Key);Assert.Same(longer,p.Session.Snapshot);
        p.Document.EditFeature(revolution);p.Document.SketchFeatureResult="NewBody";
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Same(longer,p.Session.Snapshot);Assert.False(string.IsNullOrEmpty(p.Document.ToolStatus));
        p.Document.CancelModeling();
        // Saved and opened again, it keeps what it does and the result it is made from.
        using var files=new TestFiles();var path=files.PathFor("revolution.cadoryx");var storage=new CadDocumentStorage();
        await p.Session.SaveAsync(storage,path);
        using(var loaded=await storage.LoadAsync(path,p.Assets))
        {
            loaded.Snapshot.Validate();var reopened=(RevolveRecipe)loaded.Snapshot.Features[revolution].Recipe;
            Assert.Equal(ExtrusionOperation.Fuse,reopened.Operation);
            Assert.Equal((longer.Features[block].Result.AssetId,longer.Features[block].Result.Revision),(reopened.Source!.AssetId,reopened.Source.Revision));
            Assert.Equal(block,Assert.Single(loaded.Snapshot.Features[revolution].Inputs));
        }
        // Undo takes back the longer block, then the change to an addition.
        await p.Session.UndoAsync();await p.Session.UndoAsync();Assert.Same(cut,p.Session.Snapshot);
        Assert.Equal(40*30*20-ring/4,p.Body.Geometry.VolumeMm3,3);
    }
}
