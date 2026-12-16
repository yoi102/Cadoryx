using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Point2d=Cadoryx.Db.Features.Point2d;
using CadBody=Cadoryx.Db.CadBody;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The Sketched bend tool (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5) as both windows drive it: the ribbon's button starts it,
/// a click on the face the bend lines are drawn on finds their sketch and says which side stays, the sheet's radius and K-factor are taken,
/// Enter bends and Esc ends; a sketch selected in the model tree is taken; the model tree's Edit opens the tool again with the feature's values.
/// </summary>
public sealed class SketchedBendToolTests
{
    private sealed class Bench:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}
        public CadDocumentViewModel Document {get;}
        public DefinitionId Part {get;}
        public Bench()
        {
            var (initial,part)=TestDocuments.SinglePart();Part=part;
            Session=new(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());
        }
        public async ValueTask DisposeAsync(){Document.SketchedBend.Stop();await Document.StopToolsAsync();Document.Detach();await Session.DisposeAsync();}
        public CadBody Body(string name)=>Session.Snapshot.Bodies.Values.Single(b=>b.Name==name&&b.IsVisible);
        /// <summary>A click on the body at a point of its part (the view's exact pick, as the windows hand it over).</summary>
        public void Click(CadBody body,Vector3d at)
        {
            var path=Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==body.PartId).Path;
            Document.ReceiveModelPick(new ModelPick(path,body.Id,0,"",at,at));
        }
    }
    private static async Task Until(Func<bool> condition,string what)
    {
        // Up to a minute: a bend is made in under a second alone, but a long integration batch has taken more than ten (2026-12-10).
        for(int i=0;i<6000;i++){if(condition())return;await Task.Delay(10);}
        Assert.Fail("Timed out waiting for "+what+".");
    }
    private static string Text(string key)=>Strings.ResourceManager.GetString(key,Strings.Culture)!;

    [Fact]
    public async Task TheToolBendsWhereTheFaceIsClickedTakesTheTreesSketchAndReopensWithTheFeaturesValues()
    {
        await using var b=new Bench();var document=b.Document;var tool=document.SketchedBend;
        // A 100 x 60 sheet 2 mm thick with an inner bend radius of 1.5 and K = 0.45, and a sketch on its top face with one line across it at x = 40.
        await b.Session.ExecuteAsync(new AddBodyCommand(new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1.5,.45,[],RigidTransform3d.Identity),"Plate",b.Part));
        var draft=new SketchDraft(CadSketch.Create(b.Part,"Bend lines",RigidTransform3d.Translate(0,0,2)));draft.AddLine(new(40,0),new(40,60));
        await b.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        var sketch=draft.Value.Id;document.SelectedSketchId=null;
        await b.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(200,0,0)),"Box",b.Part));

        // The ribbon's button starts the tool: its values take the Properties panel and the view waits for a face.
        tool.StartCommand.Execute(null);
        Assert.True(tool.IsActive);Assert.True(document.IsSketchedBendActive);Assert.True(document.IsModelPickPending);
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolStatus,document.ToolPrompt);
        Assert.Null(tool.Sketch);Assert.Equal(Text("SketchedBendNoSketch"),tool.SketchText);Assert.True(tool.ShowsName);
        // Enter before anything is chosen says what is missing and keeps the tool.
        Assert.True(tool.HandleKey(true));
        await Until(()=>tool.Status==Text("SketchedBendNeedsSketch"),"the tool to ask for the bend lines");
        Assert.True(tool.IsActive);

        // A box is not sheet metal.
        await Until(()=>document.IsModelPickPending,"the pick");
        b.Click(b.Body("Box"),new(205,5,10));
        await Until(()=>tool.Status==Text("SketchedBendNeedsSheetMetal"),"the box to be refused");
        // The bottom face has no sketch.
        await Until(()=>document.IsModelPickPending,"the pick");
        b.Click(b.Body("Plate"),new(10,10,0));
        await Until(()=>tool.Status==Text("SketchedBendNoSketchOnFace"),"the bottom face to be refused");
        // The top face holds the sketch: it is taken, the click is the side that stays, and the sheet's radius and K-factor are the bend's.
        await Until(()=>document.IsModelPickPending,"the pick");
        b.Click(b.Body("Plate"),new(10,10,2));
        await Until(()=>tool.FixedPoint is not null,"the face to be taken");
        Assert.Equal(sketch,tool.Sketch);Assert.Equal(new Point2d(10,10),tool.FixedPoint);Assert.Equal(b.Body("Plate").Id,tool.Body);
        Assert.Equal(1.5,tool.BendRadius);Assert.Equal(.45,tool.KFactor);Assert.Equal("",tool.Status);
        Assert.Equal(string.Format(Text("SketchedBendSketchFormat"),"Bend lines",1),tool.SketchText);Assert.Equal("Plate",tool.BodyText);
        Assert.Equal(Text("SketchedBendFixedPicked"),tool.FixedText);
        Assert.Equal(4,tool.Positions.Count);
        tool.SelectedPosition=tool.Positions.Single(p=>p.Position==SheetMetalBendPosition.MaterialOutside);

        // Enter bends, one undo step, and the tool ends.
        Assert.True(tool.HandleKey(true));
        await Until(()=>!tool.IsActive,"the bend to be made");
        Assert.False(document.IsSketchedBendActive);Assert.False(document.IsModelPickPending);
        var feature=Assert.Single(b.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalSketchedBendRecipe);
        var recipe=(SheetMetalSketchedBendRecipe)feature.Recipe;
        Assert.Equal(string.Format(Text("SketchedBendNameFormat"),1),feature.Name);
        Assert.Equal((sketch,new Point2d(10,10),90.0,SheetMetalBendDirection.Up,SheetMetalBendPosition.MaterialOutside,1.5,.45),
            (recipe.Sketch,recipe.FixedPoint,recipe.AngleDegrees,recipe.Direction,recipe.Position,recipe.BendRadius,recipe.KFactor));
        Assert.Equal(string.Format(Text("SketchedBendMadeFormat"),feature.Name),document.ToolStatus);Assert.Null(document.ToolPrompt);
        // Material outside: the turned wall's inner face passes through the line, so it stands at x = 40 to 42.
        var bounds=b.Body("Plate").Geometry.Bounds;Assert.Equal(42,bounds.Max.X,4);

        // The model tree's Edit opens the tool again with the feature's values; Enter changes the feature, not a new one.
        document.EditFeature(feature.Id);
        Assert.True(tool.IsActive);Assert.Equal(feature.Id,tool.Editing);Assert.Equal(Text("SketchedBendEditTitle"),tool.Title);Assert.False(tool.ShowsName);
        Assert.Equal((sketch,(Point2d?)new Point2d(10,10),90.0,false,SheetMetalBendPosition.MaterialOutside,1.5,.45),
            (tool.Sketch,tool.FixedPoint,tool.Angle,tool.Flip,tool.SelectedPosition!.Position,tool.BendRadius,tool.KFactor));
        tool.Angle=45;tool.Flip=true;
        Assert.True(tool.HandleKey(true));
        await Until(()=>!tool.IsActive,"the bend to be changed");
        var changed=(SheetMetalSketchedBendRecipe)Assert.Single(b.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalSketchedBendRecipe).Recipe;
        Assert.Equal((45.0,SheetMetalBendDirection.Down),(changed.AngleDegrees,changed.Direction));
        Assert.Equal(string.Format(Text("SketchedBendChangedFormat"),feature.Name),document.ToolStatus);
        Assert.True(b.Body("Plate").Geometry.Bounds.Min.Z<-1);

        // A sketch selected in the model tree while the tool runs is taken, and the side that stays is asked for again; Esc ends without a bend.
        tool.StartCommand.Execute(null);
        Assert.Null(tool.Sketch);
        document.SelectedSketchId=sketch;
        Assert.Equal(sketch,tool.Sketch);Assert.Null(tool.FixedPoint);Assert.Equal(Text("SketchedBendNeedsFixedSide"),tool.Status);
        Assert.True(tool.HandleKey(false));
        Assert.False(tool.IsActive);Assert.False(document.IsModelPickPending);
        Assert.Single(b.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalSketchedBendRecipe);
        // Started with the sketch selected, the tool takes it at once.
        tool.StartCommand.Execute(null);
        Assert.Equal(sketch,tool.Sketch);
        tool.Stop();Assert.False(tool.IsActive);
    }
}
