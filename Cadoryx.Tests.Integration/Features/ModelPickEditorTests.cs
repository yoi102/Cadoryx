using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Features;

/// <summary>
/// Positions and directions an editor used to take as typed numbers are picked in the main view (2026-12-01): the hole on a planar face
/// at the clicked point, the pattern direction, axis or mirror plane from an edge or face, the standard part at the clicked point. The
/// view's part is played by <see cref="CadDocumentViewModel.ReceiveModelPick"/> with the exact face or edge the view would report.
/// </summary>
public sealed class ModelPickEditorTests
{
    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();public CadDocumentSession Session {get;}public CadDocumentViewModel Document {get;}
        public Fixture(){Session=new(DocumentSnapshot.Create("Picking"),Assets,Kernel,new InlineSessionDispatcher());Document=new(Session,Kernel,new CadMessageLog());}
        /// <summary>A 40 × 30 × 10 block at the origin and a pin of radius 3 standing at (60, 0).</summary>
        public async Task Initialize()
        {
            await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,10,RigidTransform3d.Identity),"Block"));
            var part=Session.Snapshot.Bodies.Values.Single().PartId;
            await Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,5,RigidTransform3d.Translate(60,0,0)),"Pin",part));
        }
        public CadBody Body(string name)=>Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
        public OccurrencePath Path=>Session.Snapshot.EnumerateOccurrences().Single().Path;
        /// <summary>Every face or edge of a body with what a pick of it gives (null when it gives nothing usable).</summary>
        public async Task<(int Index,string Fingerprint,PickedGeometry? Geometry)[]> Topology(string body,string kind)
        {
            var b=Body(body);var snapshot=Session.Snapshot;var result=new List<(int,string,PickedGeometry?)>();
            var page=await Kernel.InspectDatumSourcesAsync(snapshot,b.Producer!.Value,b.Geometry.Revision,Assets,0,50);
            foreach(var slot in page.Items.Where(s=>s.Selection is not null&&s.ShapeKind.Contains(kind,StringComparison.OrdinalIgnoreCase)))
            {
                PickedGeometry? geometry=null;
                try{geometry=await Kernel.ResolvePickedGeometryAsync(snapshot,Path,b.Id,slot.Index,slot.Selection!.Fingerprint,Assets);}catch(CadValidationException){}
                result.Add((slot.Index,slot.Selection!.Fingerprint,geometry));
            }
            return [..result];
        }
        public async Task<ModelPick> Face(string body,Vector3d normal,Vector3d clicked)
        {
            var face=(await Topology(body,"face")).Single(f=>f.Geometry is {Kind:PickedGeometryKind.Plane} g&&(g.Direction-normal).Length<1e-9);
            return new(Path,Body(body).Id,face.Index,face.Fingerprint,clicked,clicked);
        }
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();Document.Detach();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
    private static Vector3d Axis(double rx,double ry,double rz,Vector3d local)=>Quaterniond.FromEulerDegrees(rx,ry,rz).Rotate(local);
    private static bool Same(Vector3d a,Vector3d b,double tolerance=1e-9)=>(a-b).Length<tolerance;

    [Fact]
    public async Task PickedFacesAndEdgesGiveOutwardPlanesTheirAxesAndTheirLines()
    {
        await using var f=new Fixture();await f.Initialize();
        var planes=(await f.Topology("Block","face")).Select(t=>t.Geometry!).ToArray();
        Assert.All(planes,p=>Assert.Equal(PickedGeometryKind.Plane,p.Kind));
        // Each face of the block faces outward: its normal points away from the block's middle (20, 15, 5).
        foreach(var (normal,offset) in new[]{(new Vector3d(0,0,1),10.0),(new Vector3d(0,0,-1),0),(new Vector3d(1,0,0),40),(new Vector3d(-1,0,0),0),(new Vector3d(0,1,0),30),(new Vector3d(0,-1,0),0)})
            Assert.Single(planes,p=>Same(p.Direction,normal)&&Math.Abs(p.Point.Dot(normal)-offset*(normal.X+normal.Y+normal.Z))<1e-9);
        var lines=(await f.Topology("Block","edge")).Select(t=>t.Geometry!).ToArray();
        Assert.Equal(12,lines.Length);Assert.All(lines,l=>{Assert.Equal(PickedGeometryKind.Line,l.Kind);Assert.Equal(1,Math.Abs(l.Direction.X)+Math.Abs(l.Direction.Y)+Math.Abs(l.Direction.Z),9);});
        var pin=(await f.Topology("Pin","face")).Select(t=>t.Geometry).ToArray();
        var round=Assert.Single(pin,g=>g?.Kind==PickedGeometryKind.Axis)!;
        Assert.True(Math.Abs(Math.Abs(round.Direction.Z)-1)<1e-9&&Math.Abs(round.Point.X-60)<1e-9&&Math.Abs(round.Point.Y)<1e-9,round.ToString());
        Assert.All((await f.Topology("Pin","edge")).Select(t=>t.Geometry).Where(g=>g?.Kind==PickedGeometryKind.Axis),g=>Assert.Equal(60,g!.Point.X,9));
        // A sphere has no axis to give.
        await f.Session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(4,RigidTransform3d.Translate(0,60,0)),"Ball",f.Body("Block").PartId));
        var ball=(await f.Topology("Ball","face")).Single();Assert.Null(ball.Geometry);
    }

    [Fact]
    public async Task AHolePickedOnTheTopKeepsTheBoxFrameAndOnASideTakesTheSide()
    {
        await using var f=new Fixture();await f.Initialize();
        await using(var editor=new HoleEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==f.Body("Block").Id);
            Assert.Equal((10.0,20.0,15.0),(editor.OriginZ,editor.U,editor.V));
            var picking=editor.PickPositionCommand.ExecuteAsync(null);
            Assert.True(f.Document.IsModelPickPending);Assert.True(editor.IsPicking);Assert.Equal(Strings.HolePickHint,editor.Status);
            // A click beside the model keeps the pick waiting and says so.
            f.Document.RejectModelPick();Assert.True(f.Document.IsModelPickPending);Assert.Equal(Strings.ModelPickMissed,f.Document.ToolStatus);
            // On the top: the frame of the box top stays and the click is U/V, to the thousandth.
            f.Document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(5.0004,6,10)));
            await picking;Assert.True(editor.CanConfirm,editor.Status);
            Assert.False(f.Document.IsModelPickPending);Assert.False(editor.IsPicking);
            Assert.Equal((5.0,6.0),(editor.U,editor.V));Assert.Equal((0.0,0.0,10.0,0.0,0.0,0.0),(editor.OriginX,editor.OriginY,editor.OriginZ,editor.RotationX,editor.RotationY,editor.RotationZ));

            // On the side at x = 40: the side becomes the entry plane, drilled along -X; U runs along Y and V along Z.
            picking=editor.PickPositionCommand.ExecuteAsync(null);
            f.Document.ReceiveModelPick(await f.Face("Block",new(1,0,0),new(40,10,4)));
            await picking;Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(40,editor.OriginX);
            Assert.Equal((10.0,4.0),(editor.U,editor.V));
            Assert.True(Same(Axis(editor.RotationX,editor.RotationY,editor.RotationZ,Vector3d.UnitZ),new(1,0,0),1e-9));
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var drilled=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is HoleRecipe);var hole=(HoleRecipe)drilled.Recipe;var block=drilled.OutputBodyId;
        Assert.True(Same(hole.Frame.Rotation.Rotate(Vector3d.UnitZ),new(1,0,0),1e-12));Assert.True(Same(hole.Frame.Translation,new(40,0,0),1e-12));
        Assert.Equal(new Point2d(10,4),hole.Position);
        Assert.Equal(12000-40*Math.PI*hole.Diameter*hole.Diameter/4,f.Session.Snapshot.Bodies[block].Geometry.VolumeMm3,3);

        // A curved face cannot carry a hole; a pick still waiting ends with the editor.
        await using(var editor=new HoleEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);
            var pin=(await f.Topology("Pin","face")).Single(t=>t.Geometry?.Kind==PickedGeometryKind.Axis);
            var picking=editor.PickPositionCommand.ExecuteAsync(null);
            f.Document.ReceiveModelPick(new(f.Path,f.Body("Pin").Id,pin.Index,pin.Fingerprint,new(63,0,2),new(63,0,2)));
            await picking;Assert.Equal(Strings.HolePickPlanar,editor.Status);
            Assert.Equal(block,editor.SelectedSource!.Body);Assert.False(editor.CanConfirm);
            picking=editor.PickPositionCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
        }
        Assert.False(f.Document.IsModelPickPending);
    }

    /// <summary>
    /// 2026-12-16: what a pick asks for is the status bar's as long as it waits. "Click where the hole goes" and the pattern's "click a straight
    /// edge" stayed there after the click, after Esc and after the editor had closed, as if the next click were still theirs.
    /// </summary>
    [Fact]
    public async Task WhatAPickAsksForGoesWithTheClickWithEscAndWithTheEditor()
    {
        await using var f=new Fixture();await f.Initialize();var document=f.Document;var block=f.Body("Block").Id;
        void Idle(){Assert.Null(document.ToolPrompt);Assert.False(document.IsToolWaiting);Assert.Equal(Strings.ToolStatusHint,document.ToolStatus);}
        void Asks(string text){Assert.Equal(text,document.ToolPrompt);Assert.Equal(text,document.ToolStatus);}
        Idle();
        await using(var editor=new HoleEditorViewModel(document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);Idle();
            var picking=editor.PickPositionCommand.ExecuteAsync(null);Asks(Strings.HolePickHint);
            // A click beside the model: told why, and it still waits.
            document.RejectModelPick();Asks(Strings.ModelPickMissed);
            document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(5,6,10)));await picking;Assert.True(editor.CanConfirm,editor.Status);Idle();
            // Esc in the view.
            picking=editor.PickPositionCommand.ExecuteAsync(null);Asks(Strings.HolePickHint);
            document.CancelModelPick();await picking;Idle();
            // One more, which still waits when the editor is closed.
            picking=editor.PickPositionCommand.ExecuteAsync(null);Asks(Strings.HolePickHint);
        }
        Assert.False(document.IsModelPickPending);Idle();
        await using(var editor=new RepetitionEditorViewModel(document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);editor.Kind=RepetitionKind.Linear;
            var edge=(await f.Topology("Block","edge")).First(t=>Math.Abs(t.Geometry!.Direction.Y)>0.999);
            var picking=editor.PickReferenceCommand.ExecuteAsync("Edge");Asks(Strings.RepetitionPickLinearHint);
            document.ReceiveModelPick(new(f.Path,block,edge.Index,edge.Fingerprint,null,null));await picking;Idle();
            picking=editor.PickReferenceCommand.ExecuteAsync("Edge");Asks(Strings.RepetitionPickLinearHint);
            document.CancelModelPick();await picking;Idle();
        }
        // Something else said meanwhile is not taken back with the prompt.
        var waiting=document.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);Asks(Strings.HolePickHint);
        document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(5,6,10)));document.ToolStatus=Strings.CommittedStatus;
        Assert.NotNull(await waiting);Assert.Equal(Strings.CommittedStatus,document.ToolStatus);Assert.Null(document.ToolPrompt);
    }

    /// <summary>
    /// 2026-12-14 audit of the hole editor's other holes. "Add position" picks another hole on the entry plane (it added the main position
    /// again, which no hole feature allows); a pick off that plane or on a place that has a hole is refused. The list shows millimetres in
    /// the user's culture, not the record. A pick that moves the entry plane to another face takes the other holes along: on a parallel face
    /// they stay where they were, on a face at an angle they keep their places around the first hole.
    /// </summary>
    [Fact]
    public async Task OtherHolesArePickedOnTheEntryPlaneShownInMillimetresAndFollowANewFace()
    {
        await using var f=new Fixture();await f.Initialize();FeatureId drilled;
        await using(var editor=new HoleEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==f.Body("Block").Id);
            Assert.Equal((10.0,20.0,15.0),(editor.OriginZ,editor.U,editor.V));
            editor.ImportSketchPointsCommand.Execute(null);Assert.Equal(Strings.HoleSketchPointsNone,editor.Status);

            var picking=editor.AddPositionCommand.ExecuteAsync(null);
            Assert.True(f.Document.IsModelPickPending);Assert.Equal(Strings.HoleAddPositionHint,editor.Status);
            f.Document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(5.0004,6,10)));
            await picking;Assert.True(editor.CanConfirm,editor.Status);
            var added=Assert.Single(editor.AdditionalPositions);Assert.Equal(new Point2d(5,6),added.Position);
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.HolePositionFormat,5.0,6.0),added.Label);
            Assert.DoesNotContain("Point2d",added.Label);
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.HoleAdditionalPositionsSummary,1,2),editor.AdditionalPositionsSummary);

            // The main position, and one already in the list, are refused; so is a face off the entry plane.
            foreach(var (normal,clicked,status) in new[]{(new Vector3d(0,0,1),new Vector3d(20,15,10),Strings.HoleAddPositionTaken),
                (new Vector3d(0,0,1),new Vector3d(5,6,10),Strings.HoleAddPositionTaken),(new Vector3d(1,0,0),new Vector3d(40,10,4),Strings.HoleAddPositionOffPlane)})
            {
                picking=editor.AddPositionCommand.ExecuteAsync(null);
                f.Document.ReceiveModelPick(await f.Face("Block",normal,clicked));
                await picking;Assert.Equal(status,editor.Status);Assert.Single(editor.AdditionalPositions);
            }

            // The first hole moves to the bottom face, parallel to the top: the other one stays at (5, 6) seen from above.
            picking=editor.PickPositionCommand.ExecuteAsync(null);
            f.Document.ReceiveModelPick(await f.Face("Block",new(0,0,-1),new(30,20,0)));
            await picking;Assert.True(editor.CanConfirm,editor.Status);Assert.Equal(0,editor.OriginZ);
            await editor.ConfirmCommand.ExecuteAsync(null);
            drilled=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is HoleRecipe).Id;
        }
        var hole=(HoleRecipe)f.Session.Snapshot.Features[drilled].Recipe;
        Assert.True(Same(hole.Frame.Apply(new(hole.Position.X,hole.Position.Y,0)),new(30,20,0),1e-9));
        var other=Assert.Single(hole.AdditionalPositions);Assert.True(Same(hole.Frame.Apply(new(other.X,other.Y,0)),new(5,6,0),1e-9));
        Assert.Equal(12000-2*10*Math.PI*hole.Diameter*hole.Diameter/4,f.Session.Snapshot.Features[drilled].Result.VolumeMm3,3);

        // On the side at x = 40, at an angle to the bottom: the other hole keeps its place around the first one.
        var drilledBody=f.Session.Snapshot.Bodies[f.Session.Snapshot.Features[drilled].OutputBodyId].Name;
        await using(var editor=new HoleEditorViewModel(f.Document,f.Kernel,drilled))
        {
            var first=new Point2d(editor.U,editor.V);var offset=(X:other.X-first.X,Y:other.Y-first.Y);
            var picking=editor.PickPositionCommand.ExecuteAsync(null);
            f.Document.ReceiveModelPick(await f.Face(drilledBody,new(1,0,0),new(40,10,4)));
            await picking;Assert.Equal((10.0,4.0),(editor.U,editor.V));
            Assert.Equal(new Point2d(PickedFrames.Clicked(10+offset.X),PickedFrames.Clicked(4+offset.Y)),Assert.Single(editor.AdditionalPositions).Position);
        }
    }

    [Fact]
    public async Task APatternTakesItsDirectionAxisOrMirrorPlaneFromThePick()
    {
        await using var f=new Fixture();await f.Initialize();var block=f.Body("Block").Id;
        // Linear along a straight edge in Y.
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);editor.Kind=RepetitionKind.Linear;editor.Step=40;
            var edge=(await f.Topology("Block","edge")).First(t=>Math.Abs(t.Geometry!.Direction.Y)>0.999);
            Assert.True(editor.PickReferenceCommand.CanExecute("Edge"));
            var picking=editor.PickReferenceCommand.ExecuteAsync("Edge");Assert.True(f.Document.IsModelPickPending);Assert.Equal(Strings.RepetitionPickLinearHint,editor.Status);
            f.Document.ReceiveModelPick(new(f.Path,block,edge.Index,edge.Fingerprint,null,null));
            await picking;Assert.True(editor.CanConfirm,editor.Status);
            Assert.True(Same(Axis(editor.RotationX,editor.RotationY,editor.RotationZ,new(1,0,0)),edge.Geometry!.Direction,1e-9));
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var linear=f.Session.Snapshot.Features.Values.Select(x=>x.Recipe).OfType<RepetitionRecipe>().Single();
        Assert.True(Math.Abs(Math.Abs(linear.Frame.Rotation.Rotate(new(1,0,0)).Y)-1)<1e-12);
        await f.Session.UndoAsync();

        // Circular about the pin's axis; a plane is not an axis.
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);editor.Kind=RepetitionKind.Circular;
            var picking=editor.PickReferenceCommand.ExecuteAsync("Face");
            f.Document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(5,5,10)));
            await picking;Assert.Equal(Strings.RepetitionPickNeedsAxis,editor.Status);
            var pin=(await f.Topology("Pin","face")).Single(t=>t.Geometry?.Kind==PickedGeometryKind.Axis);
            picking=editor.PickReferenceCommand.ExecuteAsync("Face");
            f.Document.ReceiveModelPick(new(f.Path,f.Body("Pin").Id,pin.Index,pin.Fingerprint,null,null));
            await picking;Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal((60.0,0.0,0.0),(editor.OriginX,editor.OriginY,editor.OriginZ));
            Assert.True(Math.Abs(Math.Abs(Axis(editor.RotationX,editor.RotationY,editor.RotationZ,Vector3d.UnitZ).Z)-1)<1e-9);
        }

        // A mirror takes a plane only: the side at x = 40.
        await using(var editor=new RepetitionEditorViewModel(f.Document,f.Kernel))
        {
            editor.SelectedSource=editor.Sources.Single(s=>s.Body==block);editor.Kind=RepetitionKind.Mirror;
            Assert.False(editor.PickReferenceCommand.CanExecute("Edge"));Assert.True(editor.PickReferenceCommand.CanExecute("Face"));
            Assert.Equal(Strings.RepetitionPickMirror,editor.PickLabel);
            var picking=editor.PickReferenceCommand.ExecuteAsync("Face");
            f.Document.ReceiveModelPick(await f.Face("Block",new(1,0,0),new(40,3,3)));
            await picking;Assert.True(editor.CanConfirm,editor.Status);
            Assert.Equal((40.0,0.0,0.0),(editor.OriginX,editor.OriginY,editor.OriginZ));
            Assert.True(Same(Axis(editor.RotationX,editor.RotationY,editor.RotationZ,Vector3d.UnitZ),new(1,0,0),1e-9));
            await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var mirror=f.Session.Snapshot.Features.Values.Select(x=>x.Recipe).OfType<RepetitionRecipe>().Single();
        Assert.True(Same(mirror.Frame.Translation,new(40,0,0),1e-12));Assert.True(Same(mirror.Frame.Rotation.Rotate(Vector3d.UnitZ),new(1,0,0),1e-12));
    }

    [Fact]
    public async Task AnAssemblyPatternMirrorsInThePickedPlane()
    {
        await using var f=new Fixture();await f.Initialize();
        await using var editor=new AssemblyRepetitionEditorViewModel(f.Document,f.Kernel,f.Path);
        editor.Kind=RepetitionKind.Mirror;Assert.False(editor.PickReferenceCommand.CanExecute("Edge"));
        var picking=editor.PickReferenceCommand.ExecuteAsync("Face");
        f.Document.ReceiveModelPick(await f.Face("Block",new(0,1,0),new(10,30,5)));
        await picking;Assert.True(editor.CanConfirm,editor.Status);
        Assert.Equal((0.0,30.0,0.0),(editor.OriginX,editor.OriginY,editor.OriginZ));
        Assert.True(Same(Axis(editor.RotationX,editor.RotationY,editor.RotationZ,Vector3d.UnitZ),new(0,1,0),1e-9));
    }

    [Fact]
    public async Task TheStandardPartStandsOnThePickedFaceAndAClosedWindowEndsThePick()
    {
        await using var f=new Fixture();await f.Initialize();
        var library=new StandardPartViewModel(f.Document);
        // On the side at x = 40 the part's Z axis is the face's outward normal: a bolt's head sits on the face and its shank goes in.
        var picking=library.PickPositionCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
        f.Document.ReceiveModelPick(await f.Face("Block",new(1,0,0),new(40,12.34567,5)));
        await picking;
        Assert.Equal((40.0,12.346,5.0),(library.PositionX,library.PositionY,library.PositionZ));
        Assert.True(Same(library.Placement.Rotation.Rotate(Vector3d.UnitZ),new(1,0,0),1e-12));
        Assert.True(Same(Axis(library.RotationX,library.RotationY,library.RotationZ,Vector3d.UnitZ),new(1,0,0),1e-9));
        Assert.Equal(Strings.StandardPickedOnPlane,library.Status);
        // On the round face of the pin only the position is taken; the part keeps its rotation.
        var pin=(await f.Topology("Pin","face")).Single(t=>t.Geometry?.Kind==PickedGeometryKind.Axis);
        picking=library.PickPositionCommand.ExecuteAsync(null);
        f.Document.ReceiveModelPick(new(f.Path,f.Body("Pin").Id,pin.Index,pin.Fingerprint,new(63,0,2),new(63,0,2)));
        await picking;
        Assert.Equal((63.0,0.0,2.0),(library.PositionX,library.PositionY,library.PositionZ));Assert.True(Same(library.Placement.Rotation.Rotate(Vector3d.UnitZ),new(1,0,0),1e-12));
        // The instance is placed as shown.
        await library.InsertCommand.ExecuteAsync(null);
        var slot=((AssemblyDefinition)f.Session.Snapshot.Definitions[f.Session.Snapshot.RootAssemblyId]).Children.Last();
        Assert.Equal(library.Placement,slot.LocalTransform);
        // Closing the window ends a pick still waiting.
        picking=library.PickPositionCommand.ExecuteAsync(null);Assert.True(f.Document.IsModelPickPending);
        library.EndPick();Assert.False(f.Document.IsModelPickPending);
        await picking;Assert.False(library.IsPicking);Assert.Equal(63,library.PositionX);
    }

    [Fact]
    public async Task GridSnapRoundsPickedHoleAndStandardPartPositionsOnPlanes()
    {
        await using var f=new Fixture();await f.Initialize();
        await f.Session.ExecuteAsync(DocumentEdits.SetGrid(f.Session.Snapshot.Settings.Grid with{Snap=true,SpacingMm=5}));
        Assert.True(f.Document.SnapToGrid);Assert.Equal(5,f.Document.GridSpacingMm);
        await using(var hole=new HoleEditorViewModel(f.Document,f.Kernel))
        {
            hole.SelectedSource=hole.Sources.Single(s=>s.Body==f.Body("Block").Id);
            var picking=hole.PickPositionCommand.ExecuteAsync(null);
            f.Document.ReceiveModelPick(await f.Face("Block",new(0,0,1),new(12.3,17.8,10)));
            await picking;Assert.Equal((10.0,20.0),(hole.U,hole.V));
        }
        var part=new StandardPartViewModel(f.Document);
        var partPick=part.PickPositionCommand.ExecuteAsync(null);
        f.Document.ReceiveModelPick(await f.Face("Block",new(1,0,0),new(40,12.3,7.8)));
        await partPick;
        Assert.Equal((40.0,10.0,10.0),(part.PositionX,part.PositionY,part.PositionZ));
    }

    [Fact]
    public async Task ContourAndFaceEditorsAutoSwitchSelectionLevelAndPickDirectlyInMainView()
    {
        await using var f=new Fixture();await f.Initialize();
        var block=f.Body("Block");
        Assert.Equal(CadSelectionLevel.Entity,f.Document.Review.SelectionLevel);
        var edge=(await f.Topology("Block","edge")).First(e=>Math.Abs(e.Geometry!.Direction.Z)>0.999&&e.Geometry.Point.X>39.9);
        var topFace=(await f.Topology("Block","face")).Single(t=>t.Geometry is {Kind:PickedGeometryKind.Plane} g&&(g.Direction-Vector3d.UnitZ).Length<1e-9);
        var sideFace=(await f.Topology("Block","face")).Single(t=>t.Geometry is {Kind:PickedGeometryKind.Plane} g&&(g.Direction-new Vector3d(1,0,0)).Length<1e-9);

        await using(var chamfer=new ContourLocalEditorViewModel(f.Document,f.Kernel,LocalFeatureOperation.Chamfer))
        {
            Assert.Equal(CadSelectionLevel.Edge,f.Document.Review.SelectionLevel);
            var picking=chamfer.PickInMainViewCommand.ExecuteAsync(null);
            Assert.True(f.Document.IsModelPickPending);
            // AdjacentFace auto-populates the chamfer's support face when picking directly from the 3D main view.
            f.Document.ReceiveModelPick(new(f.Path,block.Id,edge.Index,edge.Fingerprint,null,null,TopologyKind.Edge,AdapterVersion:OcctGeometryKernel.HistoryAdapterVersion,AdjacentFace:sideFace.Index));
            for(int i=0;i<100&&chamfer.Programs.Count==0;i++)await Task.Delay(20);
            Assert.Single(chamfer.Programs);Assert.NotNull(chamfer.Programs[0].SupportFace);
            f.Document.CancelModelPick();await picking;
            Assert.True(chamfer.CanConfirm,chamfer.Status);Assert.NotNull(f.Document.PreviewScene);
            // Clicking on the previewed result body must not be treated as a new baseline source edge.
            var otherEdge=(await f.Topology("Block","edge")).Last(e=>e.Index!=edge.Index);
            f.Document.ReceivePreselection([new ModelSubshape(f.Path,block.Id,otherEdge.Index,otherEdge.Fingerprint,TopologyKind.Edge,OcctGeometryKernel.HistoryAdapterVersion)]);
            Assert.Single(chamfer.Programs);
        }
        Assert.Equal(CadSelectionLevel.Entity,f.Document.Review.SelectionLevel);

        await using(var shell=new FaceFeatureEditorViewModel(f.Document,f.Kernel,FaceFeatureKind.Shell))
        {
            Assert.Equal(CadSelectionLevel.Face,f.Document.Review.SelectionLevel);
            var picking=shell.PickInMainViewCommand.ExecuteAsync(null);
            Assert.True(f.Document.IsModelPickPending);
            f.Document.ReceiveModelPick(new(f.Path,block.Id,topFace.Index,topFace.Fingerprint,new(20,15,10),new(20,15,10),TopologyKind.Face,AdapterVersion:OcctGeometryKernel.HistoryAdapterVersion));
            for(int i=0;i<100&&shell.ClosingFaces.Count==0;i++)await Task.Delay(20);
            Assert.Single(shell.ClosingFaces);
            f.Document.CancelModelPick();await picking;
            Assert.True(shell.CanConfirm,shell.Status);Assert.NotNull(f.Document.PreviewScene);
            var pinId=f.Body("Pin").Id;
            Assert.True(f.Document.PreviewScene!.Items.Single(i=>i.BodyId!=pinId).Geometry.VolumeMm3<block.Geometry.VolumeMm3);
            // Preselection while previewing is ignored.
            f.Document.ReceivePreselection([new ModelSubshape(f.Path,block.Id,sideFace.Index,sideFace.Fingerprint,TopologyKind.Face,OcctGeometryKernel.HistoryAdapterVersion)]);
            Assert.Single(shell.ClosingFaces);
        }
        Assert.Equal(CadSelectionLevel.Entity,f.Document.Review.SelectionLevel);
    }
}
