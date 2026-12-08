using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Editors;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): what the advanced editors took as typed numbers is picked or taken from the model. A
/// joint's or loop's origin and axis from an edge clicked in the main view, the weldment path's points from edges (the nearer end of a
/// straight edge, the centre of a round one), the sheet's outline and cut-outs from a sketch, and a cam's lift table as rows.
/// </summary>
public sealed class MainViewPickTests
{
    private sealed class Bench:IAsyncDisposable
    {
        public OcctGeometryKernel Kernel {get;}=new();
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}
        public CadDocumentViewModel Document {get;}
        public DefinitionId PartId {get;}
        public Bench()
        {
            var(initial,part)=TestDocuments.SinglePart();PartId=part;
            Session=new(initial,Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());
            Document.SelectedTargetPart=part;
        }
        /// <summary>A 40 × 30 × 20 block at the origin and a cylinder of radius 5 and height 10 standing at (100, 0, 0).</summary>
        public async Task Bodies()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block",PartId));
            await Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,10,RigidTransform3d.Translate(100,0,0)),"Pin",PartId));
        }
        /// <summary>The click on the one edge of the named body within the bounds, at the given point of the part.</summary>
        public ModelPick Edge(string body,Func<ModelBounds,bool> where,Vector3d at)
        {
            var b=Session.Snapshot.Bodies.Values.Single(x=>x.Name==body);
            using var shape=OcctGeometryBridge.ReadShape(b.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var row=Assert.Single(map.Topology,t=>{if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return false;using var edge=map.CopySubshape(t.Selection);return where(edge.GetBoundingBox());});
            var path=Session.Snapshot.EnumerateOccurrences().First(o=>o.DefinitionId==PartId).Path;
            return new(path,b.Id,row.Selection.Index,map.Fingerprint,at,at);
        }
        /// <summary>The block's edge along X on the bottom front, and the cylinder's top circle.</summary>
        public ModelPick BlockEdge(double x)=>Edge("Block",e=>Near(e.Minimum.Y,0)&&Near(e.Maximum.Y,0)&&Near(e.Minimum.Z,0)&&Near(e.Maximum.Z,0),new(x,0,0));
        public ModelPick PinTop()=>Edge("Pin",e=>Near(e.Minimum.Z,10)&&Near(e.Maximum.Z,10),new(105,0,10));
        /// <summary>Hands the pick to the view once the editor waits for one.</summary>
        public async Task Click(ModelPick pick)
        {
            await Until(()=>Document.IsModelPickPending);
            Document.ReceiveModelPick(pick);
        }
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }
    private static bool Near(double a,double b)=>Math.Abs(a-b)<1e-5;
    private static async Task Until(Func<bool> condition)
    {
        for(int i=0;i<1000&&!condition();i++)await Task.Delay(10);
        Assert.True(condition());
    }

    [Fact]
    public async Task AJointsOriginAndAxisArePickedOnAStraightOrARoundEdge()
    {
        await using var b=new Bench();await b.Bodies();
        await using var editor=new MechanismEditorViewModel(b.Document,b.Kernel);
        editor.AddJointCommand.Execute(null);var joint=Assert.Single(editor.Joints);
        Assert.True(editor.PickJointAxisCommand.CanExecute(null));
        // A straight edge: its start and its direction to its other end.
        var picking=editor.PickJointAxisCommand.ExecuteAsync(null);
        Assert.True(editor.IsPicking);
        await b.Click(b.BlockEdge(35));await picking;
        Assert.False(editor.IsPicking);
        Assert.Equal(1,Math.Abs(joint.AxisX),9);Assert.Equal(0,joint.AxisY,9);Assert.Equal(0,joint.AxisZ,9);
        Assert.Equal(0,joint.OriginY,9);Assert.Equal(0,joint.OriginZ,9);
        Assert.Contains(joint.OriginX,new[]{0d,40d});Assert.Contains(joint.OriginX+40*joint.AxisX,new[]{0d,40d});
        // A round edge: its centre and its axis.
        picking=editor.PickJointAxisCommand.ExecuteAsync(null);
        await b.Click(b.PinTop());await picking;
        Assert.Equal((100d,0d,10d),(joint.OriginX,joint.OriginY,joint.OriginZ));
        Assert.Equal(1,Math.Abs(joint.AxisZ),9);Assert.Equal(0,joint.AxisX,9);Assert.Equal(0,joint.AxisY,9);
        // Esc gives it up and leaves the joint as it was.
        picking=editor.PickJointAxisCommand.ExecuteAsync(null);
        await Until(()=>b.Document.IsModelPickPending);b.Document.CancelModelPick();await picking;
        Assert.Equal((100d,0d,10d),(joint.OriginX,joint.OriginY,joint.OriginZ));Assert.False(editor.IsPicking);
    }

    [Fact]
    public async Task ALoopsAxisIsPickedAsAJointsIs()
    {
        await using var b=new Bench();await b.Bodies();
        await using var editor=new MechanismEditorViewModel(b.Document,b.Kernel);
        editor.AddLoopCommand.Execute(null);var loop=Assert.Single(editor.Loops);
        var picking=editor.PickLoopAxisCommand.ExecuteAsync(null);
        await b.Click(b.PinTop());await picking;
        Assert.Equal((100d,0d,10d),(loop.OriginX,loop.OriginY,loop.OriginZ));Assert.Equal(1,Math.Abs(loop.AxisZ),9);
    }

    [Fact]
    public async Task ThePathsPointsArePickedOneAfterAnotherUntilEsc()
    {
        await using var b=new Bench();await b.Bodies();
        await using var editor=new WeldmentEditorViewModel(b.Document,b.Kernel);
        Assert.True(editor.UsesPath);int example=editor.PathPoints.Count;Assert.True(example>=2);
        var picking=editor.PickPathPointsCommand.ExecuteAsync(null);
        Assert.True(editor.IsPickingPoints);
        // Near the end at x = 40 of the block's edge: that end; the example path gives way to it.
        await b.Click(b.BlockEdge(38));
        await Until(()=>editor.PathPoints.Count==1&&b.Document.IsModelPickPending);
        Assert.Equal((40d,0d,0d),(editor.PathPoints[0].X,editor.PathPoints[0].Y,editor.PathPoints[0].Z));
        // The round edge: its centre, after the point before.
        await b.Click(b.PinTop());
        await Until(()=>editor.PathPoints.Count==2&&b.Document.IsModelPickPending);
        Assert.Equal((100d,0d,10d),(editor.PathPoints[1].X,editor.PathPoints[1].Y,editor.PathPoints[1].Z));
        // Near the other end of the block's edge: that end.
        await b.Click(b.BlockEdge(1));
        await Until(()=>editor.PathPoints.Count==3&&b.Document.IsModelPickPending);
        Assert.Equal((0d,0d,0d),(editor.PathPoints[2].X,editor.PathPoints[2].Y,editor.PathPoints[2].Z));
        b.Document.CancelModelPick();await picking;
        Assert.False(editor.IsPickingPoints);Assert.Equal("40,0,0; 100,0,10; 0,0,0",editor.Path);
    }

    [Fact]
    public async Task TheSheetsOutlineAndCutOutsComeFromASketchOnItsPlane()
    {
        await using var b=new Bench();
        var draft=new SketchDraft(CadSketch.Create(b.PartId,"Plate",RigidTransform3d.Translate(0,0,5)));
        draft.AddRectangle(new(0,0),new(80,50));draft.AddRectangle(new(10,10),new(30,20));draft.AddCircle(new(60,25),5);
        await b.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        await using var editor=new SheetMetalEditorViewModel(b.Document,b.Kernel);
        Assert.False(editor.UseSketchOutlineCommand.CanExecute(null));
        editor.SelectedOutlineSketch=Assert.Single(editor.OutlineSketches);
        editor.UseSketchOutlineCommand.Execute(null);
        Assert.Equal(4,editor.OutlinePoints.Count);Assert.Equal(5,editor.PositionZ,9);
        var recipe=editor.BuildRecipe();
        Assert.True(recipe.OutlineSignedArea>0);
        Assert.Equal(80*50-20*10-Math.PI*25,recipe.BaseArea,6);
        Assert.Equal(5,recipe.Placement.Translation.Z,9);
        Assert.Contains("60,25,5",editor.Cutouts);
    }

    [Fact]
    public async Task ACamsLiftTableIsEditedAsRows()
    {
        await using var b=new Bench();
        await using var editor=new MechanismEditorViewModel(b.Document,b.Kernel);
        var cam=new MechanismRelationViewModel{Kind=MechanismRelationKind.Cam};
        Assert.True(cam.IsCam);Assert.Equal(4,cam.CamPoints.Count);
        editor.Relations.Add(cam);editor.SelectedRelation=cam;
        // A row after the selected one, halfway to the next angle, with the lift before it.
        editor.SelectedCamPoint=cam.CamPoints[1];editor.AddCamPointCommand.Execute(null);
        Assert.Equal("0:0; 90:10; 135:10; 180:10; 270:0",cam.Cam);Assert.Same(cam.CamPoints[2],editor.SelectedCamPoint);
        // A value changed in the table writes the line; the line typed fills the table.
        cam.CamPoints[2].Y=12;Assert.Equal("0:0; 90:10; 135:12; 180:10; 270:0",cam.Cam);
        Assert.Equal([new CamPoint(0,0),new(90,10),new(135,12),new(180,10),new(270,0)],cam.Value.Cam.ToArray());
        cam.Cam="0:0; 180:20";Assert.Equal(2,cam.CamPoints.Count);Assert.Equal(20,cam.CamPoints[1].Y);
        // Two rows are the fewest.
        editor.SelectedCamPoint=cam.CamPoints[1];Assert.False(editor.RemoveCamPointCommand.CanExecute(null));
        editor.AddCamPointCommand.Execute(null);Assert.Equal("0:0; 180:20; 210:20",cam.Cam);
        Assert.True(editor.RemoveCamPointCommand.CanExecute(null));editor.RemoveCamPointCommand.Execute(null);
        Assert.Equal("0:0; 180:20",cam.Cam);
    }
}
