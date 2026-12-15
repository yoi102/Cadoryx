using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics) through the forms: the revolution's ends in the tool form with a vertex
/// clicked in the main view, the helix and spring tools with a round face clicked in the view and their edit from the tree, the face fillet
/// and full round in the face editor, and the fillet window giving way to it.
/// </summary>
public sealed class PartBasicsFormTests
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
            Document.SelectedTargetPart=part;
        }
        public Task Add(GeometryRecipe recipe,string name)=>Session.ExecuteAsync(new AddBodyCommand(recipe,name,PartId));
        /// <summary>A 10 × 10 square drawn in the view on the XY plane, from (10, 10): 10 to 20 from the revolution's axis and 10 to 20 along it.</summary>
        public async Task Square()
        {
            Document.StartViewportSketch("Rectangle");
            Document.ViewportSketchPointer(new(10,10,0),true);Document.ViewportSketchPointer(new(20,20,0),true);
            Assert.True(await Document.FinishViewportSketchAsync(),Document.ToolStatus);
            Document.Selection.Replace([]);
        }
        public CadBody Body(string name)=>Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
        public CadBody Made<T>() where T:GeometryRecipe=>Session.Snapshot.Bodies.Values.Single(b=>b.Producer is {} p&&Session.Snapshot.Features[p].Recipe is T);
        /// <summary>The click on the one face or edge of the named body within the bounds, at the given point of the part.</summary>
        public ModelPick Pick(string body,global::OCCT.TopAbs_ShapeEnum kind,Func<ModelBounds,bool> where,Vector3d at)
        {
            var b=Body(body);
            using var shape=OcctGeometryBridge.ReadShape(b.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var row=Assert.Single(map.Topology,t=>{if(t.Kind!=kind)return false;using var sub=map.CopySubshape(t.Selection);return where(sub.GetBoundingBox());});
            var path=Session.Snapshot.EnumerateOccurrences().First(o=>o.DefinitionId==PartId).Path;
            return new(path,b.Id,row.Selection.Index,map.Fingerprint,at,at,kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE?TopologyKind.Edge:TopologyKind.Face);
        }
        /// <summary>Hands the pick to the view once the form waits for one.</summary>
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
    // The square turned all the way round about the Y axis.
    private static readonly double Ring=Math.PI*(20*20-10*10)*10;

    [Fact]
    public async Task TheRevolveFormTurnsBothWaysMidPlaneAndTheOtherWayAndKeepsItInTheTree()
    {
        await using var p=new Part();await p.Square();
        p.Document.StartSketchFeature("Revolve");p.Document.SketchFeatureResult="NewBody";
        Assert.True(p.Document.UsesRevolveAngle);Assert.False(p.Document.UsesRevolveSecondAngle);Assert.False(p.Document.UsesRevolveLimitPick);
        p.Document.RevolveEnd="TwoSides";Assert.True(p.Document.UsesRevolveSecondAngle);Assert.False(p.Document.CanReverseRevolve);
        p.Document.AngleDegrees=90;p.Document.RevolveSecondAngle=45;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var id=p.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RevolveRecipe).Id;
        var recipe=(RevolveRecipe)p.Session.Snapshot.Features[id].Recipe;
        Assert.Equal(ExtrusionSide.TwoSides,recipe.Side);Assert.Equal(Math.PI/4,recipe.SecondAngleRadians,12);
        Assert.Equal(Ring*135/360,p.Made<RevolveRecipe>().Geometry.VolumeMm3,3);
        // Opened from the tree, the form shows both angles; mid-plane turns the 90° half each way.
        p.Document.EditFeature(id);Assert.Equal("TwoSides",p.Document.RevolveEnd);Assert.Equal(45,p.Document.RevolveSecondAngle,9);
        p.Document.RevolveEnd="Symmetric";
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var mid=p.Made<RevolveRecipe>().Geometry;
        Assert.Equal(ExtrusionSide.Symmetric,((RevolveRecipe)p.Session.Snapshot.Features[id].Recipe).Side);Assert.Equal(Ring/4,mid.VolumeMm3,3);
        Assert.Equal(mid.Bounds.Max.Y,-mid.Bounds.Min.Y,3);
        // Reversed, the same angle turns the other way.
        p.Document.EditFeature(id);Assert.Equal("Symmetric",p.Document.RevolveEnd);
        p.Document.RevolveEnd="Angle";p.Document.RevolveReversed=true;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var reversed=(RevolveRecipe)p.Session.Snapshot.Features[id].Recipe;
        Assert.Equal(ExtrusionSide.Negative,reversed.Side);Assert.Equal(Ring/4,p.Made<RevolveRecipe>().Geometry.VolumeMm3,3);
        p.Document.EditFeature(id);Assert.True(p.Document.RevolveReversed);Assert.Equal("Angle",p.Document.RevolveEnd);
        // A second angle beyond a full turn is refused in the form, with nothing changed.
        var before=p.Session.Snapshot;
        p.Document.RevolveEnd="TwoSides";p.Document.RevolveSecondAngle=400;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Same(before,p.Session.Snapshot);Assert.False(string.IsNullOrEmpty(p.Document.ToolStatus));
        p.Document.CancelModeling();
    }

    [Fact]
    public async Task TheRevolveFormTurnsUpToAVertexClickedInTheViewAtItsExactAngle()
    {
        await using var p=new Part();
        await p.Add(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block");
        await p.Square();
        p.Document.StartSketchFeature("Revolve");p.Document.SketchFeatureResult="NewBody";
        // Choosing "up to vertex" waits for the click; a click near the top of the block's edge at (40, 30) takes the corner (40, 30, 20).
        var edge=p.Pick("Block",global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,b=>Near(b.Minimum.X,40)&&Near(b.Maximum.X,40)&&Near(b.Minimum.Y,30)&&Near(b.Maximum.Y,30),new(40,30,19));
        p.Document.RevolveEnd="Point";Assert.True(p.Document.UsesRevolveLimitPick);Assert.False(p.Document.UsesRevolveAngle);
        await p.Click(edge);
        await p.Document.PickRevolveLimitCommand.ExecutionTask!;
        Assert.Contains("40",p.Document.RevolveLimitText);
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var id=p.Session.Snapshot.Features.Values.Single(f=>f.Recipe is RevolveRecipe).Id;
        var recipe=(RevolveRecipe)p.Session.Snapshot.Features[id].Recipe;
        var limit=Assert.IsType<RevolveLimit>(recipe.Limit);Assert.Equal(RevolveLimitKind.Vertex,limit.Kind);
        Assert.Equal(40,limit.Point.X,9);Assert.Equal(30,limit.Point.Y,9);Assert.Equal(20,limit.Point.Z,9);
        // The corner is atan(30 / 40) about the Z axis from the profile's half-plane one way, the rest of the turn the other way.
        double near=Math.Atan2(30,40),angle=RevolveEnds.LimitAngle(recipe);
        Assert.True(Math.Abs(angle-near)<1e-9||Math.Abs(angle-(Math.Tau-near))<1e-9,angle.ToString());
        Assert.Equal(Ring*angle/Math.Tau,p.Made<RevolveRecipe>().Geometry.VolumeMm3,3);
        // Reversed in the form opened from the tree, it turns the other part of the turn, to the same vertex.
        p.Document.EditFeature(id);Assert.Equal("Point",p.Document.RevolveEnd);Assert.True(p.Document.CanReverseRevolve);
        p.Document.RevolveReversed=!p.Document.RevolveReversed;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var other=RevolveEnds.LimitAngle((RevolveRecipe)p.Session.Snapshot.Features[id].Recipe);
        Assert.Equal(Math.Tau,angle+other,9);
        Assert.Equal(Ring*other/Math.Tau,p.Made<RevolveRecipe>().Geometry.VolumeMm3,3);
    }

    [Fact]
    public async Task TheHelixAndSpringToolsMakeExactCurvesAndSolidsAndEditThemFromTheTree()
    {
        await using var p=new Part();
        p.Document.StartTool("Helix");
        Assert.True(p.Document.IsHelixTool);Assert.False(p.Document.IsSpringTool);Assert.Equal("Origin",p.Document.SelectedHelixPlane!.Key);
        Assert.True(p.Document.UsesHelixPitch);Assert.True(p.Document.UsesHelixTurns);Assert.False(p.Document.UsesHelixHeight);
        p.Document.HelixDefinedBy=nameof(HelixInput.HeightAndRevolutions);Assert.True(p.Document.UsesHelixHeight);Assert.False(p.Document.UsesHelixPitch);
        p.Document.HelixRadius=8;p.Document.HelixHeight=6;p.Document.HelixTurns=2;p.Document.HelixLeftHanded=true;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var id=Assert.Single(p.Session.Snapshot.Features.Values).Id;
        var helix=Assert.IsType<HelixRecipe>(p.Session.Snapshot.Features[id].Recipe);
        Assert.Equal(8,helix.Radius);Assert.Equal(3,helix.Pitch,12);Assert.Equal(2,helix.Revolutions);Assert.True(helix.LeftHanded);Assert.Equal(HelixInput.HeightAndRevolutions,helix.Input);
        var curve=p.Made<HelixRecipe>();Assert.Equal(BodyKind.Wire,curve.Geometry.Kind);
        Assert.Equal(-8,curve.Geometry.Bounds.Min.X,3);Assert.Equal(8,curve.Geometry.Bounds.Max.X,3);Assert.Equal(6,curve.Geometry.Bounds.Max.Z,3);
        // Opened from the tree, the form holds its values; one more turn makes it longer.
        p.Document.EditFeature(id);Assert.Equal("Helix",p.Document.ToolKind);Assert.Equal(8,p.Document.HelixRadius);Assert.True(p.Document.HelixLeftHanded);
        Assert.Equal(nameof(HelixInput.HeightAndRevolutions),p.Document.HelixDefinedBy);
        p.Document.HelixTurns=3;p.Document.HelixHeight=9;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(3,((HelixRecipe)p.Session.Snapshot.Features[id].Recipe).Revolutions);Assert.Equal(9,p.Made<HelixRecipe>().Geometry.Bounds.Max.Z,3);
        // A flat spiral grows by its pitch each turn.
        p.Document.StartTool("Helix");p.Document.HelixShape="Spiral";Assert.True(p.Document.IsSpiral);Assert.False(p.Document.UsesHelixTaper);
        p.Document.HelixRadius=2;p.Document.HelixPitch=1.5;p.Document.HelixTurns=2;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var spiral=p.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<HelixRecipe>().Single(h=>h.Kind==HelixKind.Spiral);
        Assert.Equal(2,spiral.Radius);Assert.Equal(1.5,spiral.Pitch);
        // A spring of round wire holds the volume of the wire along its helix.
        p.Document.StartTool("Spring");Assert.True(p.Document.IsSpringTool);Assert.True(p.Document.UsesSpringWire);Assert.Equal("Wire",p.Document.SelectedSpringProfile!.Key);
        p.Document.HelixRadius=6;p.Document.HelixPitch=2.5;p.Document.HelixTurns=4;p.Document.SpringWireDiameter=1;p.Document.UseTypedValues();
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var springId=p.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SpringRecipe).Id;
        var spring=(SpringRecipe)p.Session.Snapshot.Features[springId].Recipe;Assert.Equal(1,spring.WireDiameter);
        Assert.Equal(Math.PI*.25*4*Math.Sqrt(Math.Pow(Math.Tau*6,2)+2.5*2.5),p.Made<SpringRecipe>().Geometry.VolumeMm3,2);
        p.Document.EditFeature(springId);Assert.Equal("Spring",p.Document.ToolKind);Assert.Equal(1,p.Document.SpringWireDiameter);Assert.Equal(6,p.Document.HelixRadius);
        p.Document.SpringWireDiameter=.8;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Equal(.8,((SpringRecipe)p.Session.Snapshot.Features[springId].Recipe).WireDiameter);
        // A value that makes no helix is refused in the form, with nothing changed.
        p.Document.StartTool("Helix");p.Document.HelixDefinedBy=nameof(HelixInput.HeightAndPitch);p.Document.HelixHeight=0;p.Document.UseTypedValues();
        var before=p.Session.Snapshot;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        Assert.Same(before,p.Session.Snapshot);Assert.False(string.IsNullOrEmpty(p.Document.ToolStatus));
        p.Document.CancelModeling();
    }

    [Fact]
    public async Task AHelixWindsOnARoundFaceOrAboutARoundEdgeClickedInTheView()
    {
        await using var p=new Part();
        await p.Add(new CylinderRecipe(5,10,RigidTransform3d.Translate(100,0,0)),"Pin");
        p.Document.StartTool("Helix");p.Document.HelixRadius=1;
        var side=p.Pick("Pin",global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,b=>b.Maximum.Z-b.Minimum.Z>5,new(105,0,5));
        var pending=p.Document.PickHelixFaceCommand.ExecuteAsync(null);
        await p.Click(side);await pending;
        Assert.Equal(5,p.Document.HelixRadius,9);Assert.Contains("Pin",p.Document.HelixPlacementText);Assert.Null(p.Document.SelectedHelixPlane);
        p.Document.HelixPitch=2;p.Document.HelixTurns=3;
        await p.Document.ApplyToolCommand.ExecuteAsync(null);
        var wound=p.Made<HelixRecipe>().Geometry.Bounds;
        Assert.Equal(95,wound.Min.X,3);Assert.Equal(105,wound.Max.X,3);Assert.Equal(-5,wound.Min.Y,3);Assert.Equal(5,wound.Max.Y,3);
        // The pin's top circle gives the same axis and radius; a flat face is refused with a message and leaves the form as it was.
        p.Document.StartTool("Helix");p.Document.HelixRadius=1;
        var top=p.Pick("Pin",global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,b=>Near(b.Minimum.Z,10)&&Near(b.Maximum.Z,10),new(105,0,10));
        pending=p.Document.PickHelixAxisCommand.ExecuteAsync(null);
        await p.Click(top);await pending;
        Assert.Equal(5,p.Document.HelixRadius,9);
        var flat=p.Pick("Pin",global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,b=>Near(b.Minimum.Z,10)&&Near(b.Maximum.Z,10),new(100,0,10));
        p.Document.HelixRadius=2;
        pending=p.Document.PickHelixFaceCommand.ExecuteAsync(null);
        await p.Click(flat);await pending;
        Assert.Equal(2,p.Document.HelixRadius);Assert.False(string.IsNullOrEmpty(p.Document.ToolStatus));
        p.Document.CancelModeling();
    }

    [Fact]
    public async Task TheFaceEditorFilletsTwoFaceSetsAndMakesAFullRound()
    {
        await using var p=new Part();
        await p.Add(new BoxRecipe(10,12,15,RigidTransform3d.Identity),"Box");
        var source=p.Session.Snapshot.Features.Values.Single();
        ExactTopologySelection Face(Func<ModelBounds,bool> where)
        {
            using var shape=OcctGeometryBridge.ReadShape(source.Result,p.Assets);using var map=TopologySnapshot.Create(shape);
            var row=Assert.Single(map.Topology,t=>{if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);return where(face.GetBoundingBox());});
            return new(p.Session.Snapshot.Id,source.Id,source.Result.Revision,source.Result.AssetId,map.Fingerprint,row.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        }
        var top=Face(b=>Near(b.Minimum.Z,15)&&Near(b.Maximum.Z,15));var left=Face(b=>Near(b.Minimum.X,0)&&Near(b.Maximum.X,0));var right=Face(b=>Near(b.Minimum.X,10)&&Near(b.Maximum.X,10));
        await using(var editor=new FaceFeatureEditorViewModel(p.Document,p.Kernel,FaceFeatureKind.FaceFillet))
        {
            Assert.True(editor.UsesBlendSets);Assert.True(editor.IsFaceFillet);Assert.False(editor.UsesFaceList);Assert.Equal(2,editor.BlendSets.Count);
            editor.PickExact(top);editor.ActiveBlendSet=2;editor.PickExact(left);
            Assert.Equal(new[]{0,2},editor.BlendRows.Select(r=>r.Set));Assert.Same(editor.BlendRows[1],editor.SelectedBlendRow);
            // A face clicked into the wrong set is taken out again.
            editor.PickExact(right);Assert.Equal(3,editor.BlendRows.Count);editor.RemoveFaceCommand.Execute(null);Assert.Equal(2,editor.BlendRows.Count);
            editor.BlendRadius=1;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal(10*12*15-(1-Math.PI/4)*12,p.Document.PreviewScene!.Items.Single().Geometry.VolumeMm3,4);
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var fillet=p.Session.Snapshot.Features.Values.Single(f=>f.Recipe is FaceFilletRecipe);
        var recipe=(FaceFilletRecipe)fillet.Recipe;Assert.Equal(1,recipe.Radius);Assert.Equal(top,Assert.Single(recipe.FirstFaces));Assert.Equal(left,Assert.Single(recipe.SecondFaces));
        // Opened from the tree, the editor shows both sets and the radius.
        FeatureId? requested=null;p.Document.FaceFeatureEditRequested+=(_,id)=>requested=id;p.Document.EditFeature(fillet.Id);Assert.Equal(fillet.Id,requested);
        await using(var edit=new FaceFeatureEditorViewModel(p.Document,p.Kernel,FaceFeatureKind.FaceFillet,fillet.Id))
        {
            Assert.Equal(1,edit.BlendRadius);Assert.Equal(new[]{0,2},edit.BlendRows.Select(r=>r.Set));
            edit.CancelCommand.Execute(null);
        }
        await p.Session.UndoAsync();
        // A full round: the two sides and the top between them, each click going on to the next set.
        await using(var round=new FaceFeatureEditorViewModel(p.Document,p.Kernel,FaceFeatureKind.FullRound))
        {
            Assert.True(round.IsFullRound);Assert.Equal(3,round.BlendSets.Count);
            round.PickExact(left);Assert.Equal(1,round.ActiveBlendSet);round.PickExact(top);Assert.Equal(2,round.ActiveBlendSet);round.PickExact(right);
            Assert.Equal(new[]{0,1,2},round.BlendRows.Select(r=>r.Set));
            await round.PreviewCommand.ExecuteAsync(null);Assert.True(round.CanConfirm,round.Status);
            Assert.Equal(10*12*15-2*25*(1-Math.PI/4)*12,p.Document.PreviewScene!.Items.Single().Geometry.VolumeMm3,4);
            await round.ConfirmCommand.ExecuteAsync(null);
        }
        Assert.Single(p.Session.Snapshot.Features.Values,f=>f.Recipe is FullRoundFilletRecipe);
    }

    [Fact]
    public async Task ChoosingAFaceFilletOrFullRoundInTheFilletWindowGivesWayToTheFaceEditor()
    {
        await using var p=new Part();
        await p.Add(new BoxRecipe(10,12,15,RigidTransform3d.Identity),"Box");
        await using(var chamfer=new ContourLocalEditorViewModel(p.Document,p.Kernel,LocalFeatureOperation.Chamfer))Assert.False(chamfer.CanChooseFilletType);
        foreach(var (type,kind) in new[]{("Faces",FaceFeatureKind.FaceFillet),("FullRound",FaceFeatureKind.FullRound)})
        {
            await using var editor=new ContourLocalEditorViewModel(p.Document,p.Kernel,LocalFeatureOperation.Fillet);
            Assert.True(editor.CanChooseFilletType);Assert.Equal("Edges",editor.FilletType);Assert.Equal(3,editor.FilletTypes.Count);
            FaceFeatureKind? requested=null;bool closed=false;
            editor.FaceBlendRequested+=(_,k)=>requested=k;editor.CloseRequested+=(_,_)=>closed=true;
            var before=p.Session.Snapshot;
            editor.FilletType=type;
            Assert.Equal(kind,requested);Assert.True(closed);Assert.Same(before,p.Session.Snapshot);
        }
    }

    /// <summary>
    /// 2026-12-16: a drop-down list bound to the fillet's kind writes "nothing chosen" while its window is made (Avalonia's ComboBox, when
    /// it gets its items) and the kind again afterwards. Everything but "Edges" was taken as a request, so that null asked for a full
    /// round, which the main window opened after every new fillet.
    /// </summary>
    [Fact]
    public async Task OnlyAFaceFilletOrAFullRoundChosenInTheFilletWindowIsARequestForTheFaceEditor()
    {
        await using var p=new Part();
        await p.Add(new BoxRecipe(10,12,15,RigidTransform3d.Identity),"Box");
        await using var editor=new ContourLocalEditorViewModel(p.Document,p.Kernel,LocalFeatureOperation.Fillet);
        int requests=0,closes=0;
        editor.FaceBlendRequested+=(_,_)=>requests++;editor.CloseRequested+=(_,_)=>closes++;
        // What the list writes while its window is made, then a value that is no kind at all, then the edges again.
        foreach(string? written in new[]{null,"Edges",""," ","edges","Round","Edges"})
        {
            editor.FilletType=written!;
            Assert.True(requests==0&&closes==0,$"\"{written??"<null>"}\" asked for the face editor ({requests}) or closed the window ({closes}).");
        }
        Assert.True(editor.CanChooseFilletType);Assert.Equal("Edges",editor.FilletType);
        editor.FilletType="FullRound";
        Assert.Equal((1,1),(requests,closes));
    }
}
