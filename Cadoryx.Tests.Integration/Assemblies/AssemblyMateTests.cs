using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;
using TopologySnapshot=global::Cadoryx.NativeOcct.Topology.TopologySnapshot;

namespace Cadoryx.Tests.Assemblies;

/// <summary>
/// 2026-12-06 (user: "装配配合要六次按钮加两次点选"): a mate is one command and two clicks. Before: "Pick reference", a click,
/// "Pick moving", a click, "Add geometric relation", "Preview assembly positions", "Confirm positions".
/// </summary>
public sealed class AssemblyMateTests
{
    private sealed class Scene:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public OccurrencePath First=null!,Second=null!;public BodyId Body;public string Fingerprint="";
        /// <summary>The faces of the box by their outward direction in the part.</summary>
        public Dictionary<(int X,int Y,int Z),int> Faces {get;}=[];
        public Scene(){Session=new(DocumentSnapshot.Create("Mate"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        public async Task Initialize()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,3,2,RigidTransform3d.Identity),"Shared box"));
            var body=Session.Snapshot.Bodies.Values.Single();Body=body.Id;First=Session.Snapshot.EnumerateOccurrences().Single().Path;
            var slot=ComponentSlotId.New();await Session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(Session.Snapshot.Id,[]),body.PartId,slot,"Second",RigidTransform3d.Translate(9,1,0.5)));
            Second=new OccurrencePath(Session.Snapshot.Id,[slot]);
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);Fingerprint=map.Fingerprint;
            foreach(var face in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                var datum=await Kernel.ResolveAssemblyDatumAsync(Session.Snapshot,First,body.Id,face.Selection.Index,map.Fingerprint,Assets);
                Assert.Equal(AssemblyDatumGeometry.PlaneFace,datum.Geometry);
                // The side of the box the face lies on: its point is on that side of the middle of the box.
                var from=datum.LocalPoint-new Vector3d(2,1.5,1);
                var side=Math.Abs(from.X)>Math.Abs(from.Y)&&Math.Abs(from.X)>Math.Abs(from.Z)?(Math.Sign(from.X),0,0):Math.Abs(from.Y)>Math.Abs(from.Z)?(0,Math.Sign(from.Y),0):(0,0,Math.Sign(from.Z));
                Faces[side]=face.Selection.Index;
            }
            Assert.Equal(6,Faces.Count);
        }
        public Vector3d Place(OccurrencePath path)=>Document.Scene.Items.First(i=>i.Path.Equals(path)).WorldTransform.Translation;
        public async ValueTask DisposeAsync(){Document.Detach();await Session.DisposeAsync();}
    }

    [Fact]
    public async Task OneCommandAndTwoClicksAddTheRelationAndSolveTheAssembly()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;
        var asked=new List<TopologyKind?>();editor.DatumPickRequested+=(_,kind)=>asked.Add(kind);
        var apart=s.Place(s.Second);Assert.Equal(new Vector3d(9,1,0.5),apart);

        // The command: the view is asked for the first click, and nothing is added yet.
        editor.StartMateCommand.Execute(null);
        Assert.True(editor.IsMating);Assert.Equal(new TopologyKind?[]{TopologyKind.Face},asked);Assert.Equal(Strings.AssemblyMatePickFirst,editor.Status);
        // The prompt is in the status bar too (the document's tool status is shown there), where it is seen while the view is clicked.
        Assert.Equal(Strings.AssemblyMatePickFirst,s.Document.ToolStatus);Assert.True(editor.IsPickPending);Assert.Equal(Strings.AssemblyMatePickFirst,s.Document.ToolPrompt);
        // The first click (the right side of the box that stays): the second click is asked for by itself.
        await editor.ReceiveDatumPickAsync(s.First,s.Body,s.Faces[(1,0,0)],s.Fingerprint);
        Assert.True(editor.IsMating);Assert.Equal(new TopologyKind?[]{TopologyKind.Face,TopologyKind.Face},asked);Assert.Equal(Strings.AssemblyMatePickSecond,editor.Status);
        Assert.Empty(s.Session.Snapshot.AssemblyConstraints);Assert.Equal(apart,s.Place(s.Second));Assert.Equal(Strings.AssemblyMatePickSecond,s.Document.ToolPrompt);
        // The second click (the left side of the box that moves): two flat faces are a planar mate, added and solved at once.
        await editor.ReceiveDatumPickAsync(s.Second,s.Body,s.Faces[(-1,0,0)],s.Fingerprint);
        Assert.False(editor.IsMating);Assert.Equal(2,asked.Count);
        // Nothing is asked for any more; what came of it is told (2026-12-16).
        Assert.Null(s.Document.ToolPrompt);Assert.NotEqual(Strings.AssemblyMatePickSecond,s.Document.ToolStatus);Assert.NotEqual(Strings.ToolStatusHint,s.Document.ToolStatus);
        var relation=Assert.Single(s.Session.Snapshot.AssemblyConstraints.Values);
        Assert.Equal(AssemblyConstraintKind.PlanarMate,relation.Kind);Assert.Equal(s.First,relation.PrimaryPath);Assert.Equal(s.Second,relation.SecondaryPath);
        Assert.False(editor.HasSolvePreview);Assert.Null(s.Document.PreviewScene);
        var together=s.Place(s.Second);
        Assert.True((together-apart).Length>1,$"The second box was not moved: {together}. {editor.Status}");
        // The faces lie in one plane now: the left side of the moved box is where the right side of the other is (x = 4).
        Assert.Equal(4,together.X,6);Assert.Equal(new Vector3d(0,0,0),s.Place(s.First));
        Assert.Equal(AssemblyConstraintStatus.Satisfied,Assert.Single(editor.Constraints).State);
        // Named in the user's language (review of 2026-12-06: "PlanarMate 1 · Satisfied" in the list, the step was "配合：点两个面").
        Assert.Equal(AssemblyConstraintsViewModel.RelationName(AssemblyConstraintKind.PlanarMate)+" 1",relation.Name);
        Assert.Contains(AssemblyConstraintsViewModel.StatusName(AssemblyConstraintStatus.Satisfied),editor.Constraints.Single().Display);
        Assert.DoesNotContain("Satisfied",editor.Constraints.Single().Display);
        Assert.Equal(Strings.AssemblyMateStep,s.Session.UndoNames[0]);
        Assert.Contains(AssemblyConstraintsViewModel.GeometryName(AssemblyDatumGeometry.PlaneFace),editor.MovingDatumLabel);Assert.DoesNotContain("PlaneFace",editor.MovingDatumLabel);
        Assert.Equal(AssemblyConstraintsViewModel.RelationName(AssemblyConstraintKind.Coaxial),editor.DatumRelationChoices.Single(c=>c.Value==AssemblyConstraintKind.Coaxial).Label);

        // The relation and the solve are one step: one undo takes both back.
        Assert.False(editor.IsPickPending);
        await s.Session.UndoAsync();Assert.Equal(apart,s.Place(s.Second));Assert.Empty(s.Session.Snapshot.AssemblyConstraints);
    }

    [Fact]
    public async Task AMateThatCannotBeMadeChangesNothingAndTheStepByStepPicksEndAMateThatWaits()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;
        var asked=0;editor.DatumPickRequested+=(_,_)=>asked++;
        // Both clicks on the same instance: no relation of a part with itself. Nothing is added, nothing is moved, and the reason is told.
        var before=s.Session.Snapshot;
        editor.StartMateCommand.Execute(null);
        await editor.ReceiveDatumPickAsync(s.First,s.Body,s.Faces[(1,0,0)],s.Fingerprint);
        await editor.ReceiveDatumPickAsync(s.First,s.Body,s.Faces[(-1,0,0)],s.Fingerprint);
        Assert.False(editor.IsMating);Assert.Same(before,s.Session.Snapshot);Assert.NotEqual("",editor.Status);

        // A click the view could not use keeps the mate waiting, says why and asks for the click again; Esc (CancelPick) gives it
        // up and lets the view pick bodies again.
        editor.StartMateCommand.Execute(null);Assert.True(editor.IsMating);int before2=asked;
        editor.ReportDatumPickFailure("not a flat face");
        Assert.True(editor.IsMating);Assert.StartsWith("not a flat face ",editor.Status);Assert.Contains(Strings.AssemblyMatePickFirst,editor.Status);Assert.Equal(before2+1,asked);
        var last=(TopologyKind?)TopologyKind.Edge;editor.DatumPickRequested+=(_,kind)=>last=kind;
        editor.CancelPick();Assert.False(editor.IsMating);Assert.False(editor.IsPickPending);Assert.Null(last);Assert.Equal(Strings.AssemblyMateCanceled,editor.Status);
        Assert.Null(s.Document.ToolPrompt);Assert.Equal(Strings.AssemblyMateCanceled,s.Document.ToolStatus);
        editor.CancelPick();Assert.Equal(Strings.AssemblyMateCanceled,editor.Status);
        // The step-by-step buttons are not a mate: one pick, and the relation is added with its own button as before.
        editor.StartMateCommand.Execute(null);editor.PickReferenceDatumCommand.Execute(null);Assert.False(editor.IsMating);
        int requests=asked;
        await editor.ReceiveDatumPickAsync(s.First,s.Body,s.Faces[(1,0,0)],s.Fingerprint);
        Assert.Equal(requests,asked);Assert.Equal(Strings.AssemblyDatumPickedPickOther,editor.Status);Assert.Same(before,s.Session.Snapshot);
    }

    /// <summary>
    /// Review of 2026-12-06: a mate that waits is given up when a tool, an editor or a sketch drawn in the view takes the view's
    /// clicks; it is refused while an editor holds the document; and one started from the ribbon ends a tool at work first.
    /// </summary>
    [Fact]
    public async Task AMateThatWaitsIsGivenUpByAToolAnEditorOrASketchAndIsRefusedWhileAnEditorHoldsTheDocument()
    {
        await using var s=new Scene();await s.Initialize();var editor=s.Document.AssemblyConstraints;
        TopologyKind? last=TopologyKind.Edge;editor.DatumPickRequested+=(_,kind)=>last=kind;
        // A tool started: the mate is given up and the view picks bodies again.
        editor.StartMateCommand.Execute(null);Assert.True(editor.IsMating);Assert.Equal(TopologyKind.Face,last);
        s.Document.StartTool("Box");
        Assert.False(editor.IsMating);Assert.False(editor.IsPickPending);Assert.Null(last);
        // A mate started while the tool is at work ends the tool first.
        editor.StartMateCommand.Execute(null);
        Assert.True(editor.IsMating);Assert.Equal(CadModelingMode.None,s.Document.ModelingMode);
        // A sketch drawn in the view gives it up too.
        s.Document.StartViewportSketch();Assert.False(editor.IsMating);s.Document.CancelViewportSketch();
        // An editor opened: given up; and while it holds the document, the mate is refused and nothing waits.
        editor.StartMateCommand.Execute(null);Assert.True(editor.IsMating);
        int refused=0;s.Document.EditRefused+=(_,_)=>refused++;
        s.Document.IsLockedByEditor=true;Assert.False(editor.IsMating);
        editor.StartMateCommand.Execute(null);Assert.False(editor.IsMating);Assert.False(editor.IsPickPending);Assert.Equal(1,refused);
        s.Document.IsLockedByEditor=false;
        editor.StartMateCommand.Execute(null);Assert.True(editor.IsMating);editor.CancelPick();
    }

    [Theory]
    [InlineData(AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.PlaneFace,AssemblyConstraintKind.PlanarMate)]
    [InlineData(AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.CylinderFace,AssemblyConstraintKind.Coaxial)]
    [InlineData(AssemblyDatumGeometry.CylinderFace,AssemblyDatumGeometry.CircleEdge,AssemblyConstraintKind.Coaxial)]
    [InlineData(AssemblyDatumGeometry.CircleEdge,AssemblyDatumGeometry.CircleEdge,AssemblyConstraintKind.Coaxial)]
    [InlineData(AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.CylinderFace,AssemblyConstraintKind.Tangent)]
    [InlineData(AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.SphereFace,AssemblyConstraintKind.Tangent)]
    public void TheRelationIsProposedFromWhatWasClicked(AssemblyDatumGeometry reference,AssemblyDatumGeometry moving,AssemblyConstraintKind expected)=>
        Assert.Equal(expected,AssemblyConstraintsViewModel.ProposeRelation(reference,moving));
}
