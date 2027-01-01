using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The pattern editor's "Repeat features" (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09) on a 60 x 60 x 5 mm plate: the
/// features ticked are previewed in two directions, at sketch points, at table rows and over a picked face; a copy is left out by a click in
/// the view and stays out when the count changes; the pattern opens again in the editor from the tree. The view's part is played by
/// <see cref="CadDocumentViewModel.ReceiveModelPick"/>.
/// </summary>
public sealed class FeaturePatternEditorTests
{
    private const double Plate=60*60*5,Square=2*2*2,Hole=Math.PI*1*1*5;

    [Fact] public async Task TwoDirectionsArePreviewedACopyClickedInTheViewIsLeftOutAndStaysOutWhenEditedAgain()
    {
        await using var f=new Fixture();await f.Initialize();await f.AddSquareCut();await f.AddHole(20,20);
        var before=f.Session.Snapshot;
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            // The plate's own box is no seed; its cut and its hole are, the hole (the body's last feature) ticked.
            Assert.Equal(["Square","Hole"],editor.Seeds.Select(s=>s.Label).ToArray());
            Assert.Equal([false,true],editor.Seeds.Select(s=>s.IsChosen).ToArray());
            Assert.True(editor.ReplayHole);
            editor.RepeatFeatures=true;
            Assert.False(editor.ReplayHole);Assert.False(editor.CanSetReplay);Assert.False(editor.CanSetOutput);Assert.Equal(Strings.FeaturePatternHint,editor.Hint);
            Assert.True(editor.ShowsSeeds);Assert.True(editor.ShowsLayoutFrame);Assert.False(editor.ShowsBodyKinds);Assert.True(editor.ShowsSecondDirectionExtras);
            editor.Seeds[0].IsChosen=true;Assert.Equal(2,editor.ChosenSeedCount);
            editor.ObjectName="Grid";editor.Count=3;editor.Step=10;editor.SecondCount=2;editor.SecondStep=10;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);Assert.Same(before,f.Session.Snapshot);
            Assert.Equal(5,editor.Copies.Count);
            // The far copy of the second row, clicked in the view, is left out and the preview follows; Esc ends the picks.
            var far=editor.Copies.Single(c=>Same(c.Position-Anchor(editor),new(20,10,0)));
            var picking=editor.PickCopiesCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
            f.Document.ReceiveModelPick(new(f.Path,f.Body.Id,0,"",far.Position+new Vector3d(0.5,0.5,0),far.Position+new Vector3d(0.5,0.5,0)));
            await WaitFor(()=>f.Document.IsModelPickPending&&!editor.IsWorking);
            Assert.True(editor.Copies.Single(c=>c.Id==far.Id).IsSkipped);Assert.Equal(1,editor.SkippedCount);Assert.True(editor.CanConfirm,editor.Status);
            f.Document.CancelModelPick();await picking;
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var committed=f.Session.Snapshot;committed.Validate();
        var feature=committed.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe);var recipe=(FeaturePatternRecipe)feature.Recipe;
        Assert.Equal(Plate-5*(Square+Hole),f.Body.Geometry.VolumeMm3,4);Assert.Single(recipe.Skipped);Assert.Equal(2,recipe.Second!.Count);
        // Double-clicked in the tree, the pattern opens in this editor, with its seeds fixed.
        FeatureId? requested=null;f.Document.RepetitionEditRequested+=(_,id)=>requested=id;f.Document.EditFeature(feature.Id);Assert.Equal(feature.Id,requested);
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel,feature.Id))
        {
            Assert.True(editor.RepeatFeatures);Assert.Equal(FeaturePatternKind.Linear,editor.PatternKind);Assert.Equal(3,editor.Count);Assert.Equal(2,editor.SecondCount);
            Assert.False(editor.CanChooseSeeds);Assert.All(editor.Seeds,s=>Assert.True(s.IsChosen));Assert.False(editor.CanSetRepeatFeatures);
            editor.Count=4;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal(7,editor.Copies.Count);Assert.Single(editor.Copies,c=>c.IsSkipped&&c.Id==recipe.Skipped[0]);
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        f.Session.Snapshot.Validate();Assert.Equal(Plate-7*(Square+Hole),f.Body.Geometry.VolumeMm3,4);
        await f.Session.UndoAsync();Assert.Same(committed,f.Session.Snapshot);await f.Session.UndoAsync();Assert.Same(before,f.Session.Snapshot);
    }

    [Fact] public async Task TheSecondDirectionIsPickedOnAnEdge()
    {
        await using var f=new Fixture();await f.Initialize();await f.AddHole(30,30);
        await using var editor=new RepetitionEditorViewModel(f.Document,f.Kernel);
        editor.RepeatFeatures=true;editor.Count=2;editor.Step=10;editor.SecondStep=10;
        var picking=editor.PickSecondDirectionCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
        f.Document.ReceiveModelPick(await f.Edge(new(0,1,0),new(0,30,5)));await picking;
        Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(2,editor.SecondCount);Assert.Equal(3,editor.Copies.Count);
        Assert.All(editor.Copies,c=>Assert.Equal(0,c.Position.Z-Anchor(editor).Z,9));
        Assert.Contains(editor.Copies,c=>Math.Abs(Math.Abs(c.Position.Y-Anchor(editor).Y)-10)<1e-9&&Math.Abs(c.Position.X-Anchor(editor).X)<1e-9);
        await editor.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(Plate-4*Hole,f.Body.Geometry.VolumeMm3,4);
    }

    [Fact] public async Task SketchPointsAndTableRowsTakeCopiesAndARowCanBePastedOrPlaceAPickedPoint()
    {
        await using var f=new Fixture();await f.Initialize();await f.AddHole(20,20);
        var points=ImmutableArray.Create(new SketchPoint(SketchEntityId.New(),new(40,40)),new SketchPoint(SketchEntityId.New(),new(50,40)));
        var sketch=CadSketch.Create(f.Body.PartId,"Positions",RigidTransform3d.Translate(0,0,5))with{Points=points};
        await f.Session.ExecuteAsync(new UpsertSketchCommand(sketch,new ManagedSketchConstraintSolver()));
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.RepeatFeatures=true;editor.PatternKind=FeaturePatternKind.Sketch;
            Assert.True(editor.UsesOwnLayout);Assert.False(editor.ShowsLayoutFrame);Assert.False(editor.IsArray);Assert.False(editor.CanSetFrame);Assert.True(editor.ShowsReference);
            Assert.Equal("Positions",editor.SelectedPatternSketch?.Label);
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(2,editor.Copies.Count);
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        Assert.Equal(Plate-3*Hole,f.Body.Geometry.VolumeMm3,4);
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.RepeatFeatures=true;editor.PatternKind=FeaturePatternKind.Table;
            Assert.True(editor.IsTablePattern);Assert.True(editor.IsTableFrameFixed);Assert.True(editor.CanSetFrame);Assert.Single(editor.TableRows);
            editor.Seeds.Single(s=>s.Label=="Hole").IsChosen=true;editor.TableRows[0].X=10;editor.TableRows[0].Y=10;
            // Rows copied from a spreadsheet: a heading is passed over, the angle is in degrees.
            Assert.Equal(1,editor.PasteRows("X\tY\tAngle\r\n30\t10\t45\r\n"));Assert.Equal(0,editor.PasteRows("none"));Assert.Equal(Strings.FeaturePatternPasteNothing,editor.Status);
            Assert.Equal(Math.PI/4,editor.TableRows[1].AngleRadians,12);
            // The reference point is picked on an edge: the plate's corner goes to each row.
            var picking=editor.PickReferencePointCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
            f.Document.ReceiveModelPick(await f.Edge(new(1,0,0),new(1,0,5)));await picking;
            Assert.Equal(PatternReferenceKind.Vertex,editor.Reference);Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal(2,editor.Copies.Count);Assert.True(Same(editor.Copies[0].Position,new(10,10,5)),editor.Copies[0].Position.ToString());
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        f.Session.Snapshot.Validate();Assert.Equal(Plate-5*Hole,f.Body.Geometry.VolumeMm3,4);
        var table=(FeaturePatternRecipe)f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe{Kind:FeaturePatternKind.Table}).Recipe;
        Assert.Equal(PatternReferenceKind.Vertex,table.Reference);Assert.True(Same(table.ReferenceWorld!.Value,new(0,0,5)));
    }

    [Fact] public async Task APickedFaceIsFilledWithStandardCutsAndACopyTickedInTheListIsLeftOut()
    {
        await using var f=new Fixture();await f.Initialize();
        await using var editor=new RepetitionEditorViewModel(f.Document,f.Kernel);
        editor.RepeatFeatures=true;editor.PatternKind=FeaturePatternKind.Fill;editor.FillShape=PatternFillShape.Circle;
        editor.FillSize=4;editor.FillSpacing=10;editor.FillMargin=1;
        Assert.False(editor.ShowsSeeds);Assert.False(editor.ShowsReference);Assert.True(editor.ShowsFillSize);Assert.False(editor.ShowsFillSides);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);Assert.Contains(Strings.FeaturePatternChooseRegion,editor.Status);
        var picking=editor.PickFillFaceCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
        f.Document.ReceiveModelPick(await f.Face(new(0,0,1),new(12,47,5)));await picking;
        Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(25,editor.Copies.Count);Assert.NotEmpty(editor.FillFaceDescription);
        editor.Copies[0].IsSkipped=true;Assert.False(editor.CanConfirm);
        await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(25,editor.Copies.Count);
        await editor.ConfirmCommand.ExecuteAsync(null);
        f.Session.Snapshot.Validate();Assert.Equal(Plate-24*Math.PI*4*5,f.Body.Geometry.VolumeMm3,3);
    }

    [Fact] public async Task FeaturePatternDimensionsLinkToParametersAndRecomputePreservingSkippedCopies()
    {
        await using var f=new Fixture();await f.Initialize();await f.AddHole(10,10);
        var cols=new CadParameter(Guid.NewGuid(),"cols",ParameterDimension.Scalar,"3");
        var pitch=new CadParameter(Guid.NewGuid(),"pitch",ParameterDimension.Length,"10 mm");
        var rows=new CadParameter(Guid.NewGuid(),"rows",ParameterDimension.Scalar,"2");
        var rowPitch=new CadParameter(Guid.NewGuid(),"row_pitch",ParameterDimension.Length,"10 mm");
        await f.Session.ExecuteAsync(new SetParametersCommand(new([cols,pitch,rows,rowPitch],[])));
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.RepeatFeatures=true;
            editor.ObjectName="ParamGrid";
            editor.Count=3;editor.CountLink.Typed("cols");
            editor.Step=10;editor.StepLink.Typed("pitch");
            editor.SecondCount=2;editor.SecondCountLink.Typed("rows");
            editor.SecondStep=10;editor.SecondStepLink.Typed("row_pitch");
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal(5,editor.Copies.Count);
            editor.Copies[0].IsSkipped=true;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var feature=f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe);
        var targets=ParameterTargets.All(f.Session.Snapshot).Where(t=>t.Owner==feature.Id.Value).Select(t=>t.Property).ToArray();
        Assert.Contains("Count",targets);Assert.Contains("Spacing",targets);Assert.Contains("SecondCount",targets);Assert.Contains("SecondSpacing",targets);
        Assert.Equal(4,f.Session.Snapshot.Parameters.Bindings.Count(b=>b.Target.Owner==feature.Id.Value));
        var skippedId=((FeaturePatternRecipe)feature.Recipe).Skipped.Single();
        Assert.Equal(Plate-5*Hole,f.Body.Geometry.VolumeMm3,3);

        // Changing the driven parameter recomputes the feature pattern and preserves its skipped copy identity.
        await f.Session.ExecuteAsync(new SetParametersCommand(f.Session.Snapshot.Parameters with
        {
            Parameters=[cols with{Expression="4"},pitch,rows,rowPitch]
        }));
        var updated=(FeaturePatternRecipe)f.Session.Snapshot.Features[feature.Id].Recipe;
        Assert.Equal(4,updated.Layout!.Count);Assert.Equal(2,updated.Second!.Count);Assert.Equal(skippedId,Assert.Single(updated.Skipped));
        Assert.Equal(Plate-7*Hole,f.Body.Geometry.VolumeMm3,3);

        // Reopening the pattern in the editor loads its linked parameter expressions.
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel,feature.Id))
        {
            Assert.Equal("cols",editor.CountLink.Link);
            Assert.Equal("pitch",editor.StepLink.Link);
            Assert.Equal("rows",editor.SecondCountLink.Link);
            Assert.Equal("row_pitch",editor.SecondStepLink.Link);
        }
    }

    private static Vector3d Anchor(RepetitionEditorViewModel editor)=>editor.CopiesAnchor!.Value;
    private static bool Same(Vector3d a,Vector3d b)=>(a-b).Length<1e-9;
    private static async Task WaitFor(Func<bool> done)
    {
        for(int i=0;i<600&&!done();i++)await Task.Delay(50);
        Assert.True(done());
    }

    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public Fixture(){Session=new(DocumentSnapshot.Create("Feature pattern editor"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public CadBody Body=>Session.Snapshot.Bodies.Values.Single();
        public OccurrencePath Path=>Session.Snapshot.EnumerateOccurrences().Single().Path;
        public Task Initialize()=>Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,60,5,RigidTransform3d.Identity),"Plate"));
        public Task AddSquareCut()
        {
            var body=Body;var options=new ExtrusionOptions(ExtrusionSide.Negative,0,ExtrusionOperation.Cut,body.Geometry);
            return Session.ExecuteAsync(new AddExtrusionCommand(new(new SketchProfile([new(0,0),new(2,0),new(2,2),new(0,2)]),2,RigidTransform3d.Translate(5,5,5),options),
                "Square",targetBody:body.Id));
        }
        public Task AddHole(double x,double y)=>Session.ExecuteAsync(new AddHoleCommand(Body.Id,new(Body.Geometry,RigidTransform3d.Translate(0,0,5),new(x,y),2,true,0),"Hole"));
        /// <summary>The face or edge of the plate that a pick of it gives as a plane of that normal or a line along that direction.</summary>
        private async Task<ModelPick> Pick(string kind,Func<PickedGeometry,bool> wanted,Vector3d clicked,TopologyKind topology)
        {
            var b=Body;var snapshot=Session.Snapshot;
            var slots=new List<DatumSourceSlot>();
            for(int offset=0,total=1;offset<total;offset+=50)
            {
                var page=await Kernel.InspectDatumSourcesAsync(snapshot,b.Producer!.Value,b.Geometry.Revision,Assets,offset,50);
                total=page.Total;slots.AddRange(page.Items);
            }
            foreach(var slot in slots.Where(s=>s.Selection is not null&&s.ShapeKind.Contains(kind,StringComparison.OrdinalIgnoreCase)))
            {
                PickedGeometry geometry;
                try{geometry=await Kernel.ResolvePickedGeometryAsync(snapshot,Path,b.Id,slot.Index,slot.Selection!.Fingerprint,Assets);}catch(CadValidationException){continue;}
                if(wanted(geometry)&&(topology==TopologyKind.Face||geometry.End is {} end&&Near(clicked,geometry.Point,end)))
                    return new(Path,b.Id,slot.Index,slot.Selection!.Fingerprint,clicked,clicked,topology);
            }
            throw new InvalidOperationException("No such "+kind);
        }
        private static bool Near(Vector3d clicked,Vector3d start,Vector3d end)
        {
            var along=(end-start).Normalized();var t=(clicked-start).Dot(along);
            return t>=-1e-9&&t<=(end-start).Length+1e-9&&(start+along*t-clicked).Length<1e-6;
        }
        public Task<ModelPick> Face(Vector3d normal,Vector3d clicked)=>Pick("face",g=>g.Kind==PickedGeometryKind.Plane&&(g.Direction-normal).Length<1e-9,clicked,TopologyKind.Face);
        public Task<ModelPick> Edge(Vector3d direction,Vector3d clicked)=>Pick("edge",g=>g.Kind==PickedGeometryKind.Line&&Math.Abs(Math.Abs(g.Direction.Dot(direction))-1)<1e-9,clicked,TopologyKind.Edge);
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();Document.Detach();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
}
