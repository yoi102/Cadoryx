using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The hole editor's standard, type, size and fit, the fastener's seat and the slot, and the thread on a picked cylinder, driven through
/// their view models on the real kernel (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2). The main view's pick is played by
/// <see cref="CadDocumentViewModel.ReceiveModelPick"/> with the exact face the view would report.
/// </summary>
public sealed class HoleStandardEditorTests
{
    private const double Block=40*30*20;

    [Fact]
    public async Task TheFormGoesStandardTypeSizeAndFitAndAHoleReopensAsItWasMade()
    {
        await using var f=await Fixture.Create();
        var quarter=ClearanceCatalogs.Find(ClearanceCatalogs.Inch,"1/4");
        await using(var editor=f.HoleEditor())
        {
            Assert.Equal(HoleKind.Custom,editor.Kind);Assert.True(editor.CanSetDiameter);Assert.False(editor.UseStandard);
            editor.Kind=HoleKind.Clearance;
            Assert.True(editor.UseStandard);Assert.False(editor.CanSetDiameter);Assert.Equal(29,editor.ClearanceSizes.Count);
            Assert.Equal(ClearanceCatalogs.Find(ClearanceCatalogs.Metric,editor.ClearanceSize!).NormalMm,editor.Diameter);
            editor.ClearanceSize="M10";editor.Fit=ClearanceFit.Close;Assert.Equal(10.5,editor.Diameter);Assert.Equal(10,editor.Nominal);
            // Another standard offers its own sizes and picks the usual one.
            editor.Standard=HoleStandard.UnifiedInch;
            Assert.Equal(18,editor.ClearanceSizes.Count);Assert.Equal("1/4",editor.ClearanceSize);Assert.Equal(0,editor.Nominal);
            Assert.Equal(quarter.CloseMm,editor.Diameter);
            await f.KeepAsync(editor);
        }
        var hole=f.Hole;var recipe=(HoleRecipe)hole.Recipe;
        Assert.Equal(new MetricClearanceSpec(0,ClearanceFit.Close){Catalog=ClearanceCatalogs.Inch,Size="1/4"},recipe.Standard);
        Assert.Equal(quarter.CloseMm,recipe.Diameter);
        Assert.Equal(Block-Math.PI*recipe.Diameter*recipe.Diameter/4*20,f.Body.Geometry.VolumeMm3,6);
        await using(var editor=f.HoleEditor(hole.Id))
        {
            Assert.Equal(HoleStandard.UnifiedInch,editor.Standard);Assert.Equal(HoleKind.Clearance,editor.Kind);
            Assert.Equal("1/4",editor.ClearanceSize);Assert.Equal(ClearanceFit.Close,editor.Fit);Assert.Equal(recipe.Diameter,editor.Diameter);
            // An ISO size the files before 2026-12-09 know keeps their form.
            editor.Standard=HoleStandard.IsoMetric;editor.ClearanceSize="M8";editor.Fit=ClearanceFit.Normal;
            await f.KeepAsync(editor);
        }
        Assert.Equal(new MetricClearanceSpec(8,ClearanceFit.Normal),((HoleRecipe)f.Hole.Recipe).Standard);Assert.Equal(9,((HoleRecipe)f.Hole.Recipe).Diameter);
    }

    [Fact]
    public async Task AFastenersSeatGivesTheHeadUntilItIsSetBackToNone()
    {
        await using var f=await Fixture.Create();
        var seat=FastenerSeats.Find(FastenerSeats.SocketHeadCapScrew,"M6")!;
        await using(var editor=f.HoleEditor())
        {
            Assert.False(editor.CanChooseSeat);
            editor.Kind=HoleKind.Clearance;editor.ClearanceSize="M6";editor.Head=HoleHead.Counterbore;
            Assert.True(editor.CanChooseSeat);Assert.Contains(editor.Seats,s=>s.Fastener==FastenerSeats.SocketHeadCapScrew);
            Assert.Equal("",editor.SeatChoice);Assert.True(editor.CanSetHeadSizes);
            editor.SeatChoice=FastenerSeats.SocketHeadCapScrew;
            Assert.Equal(FastenerSeats.SocketHeadCapScrew,editor.SeatFastener);Assert.False(editor.CanSetHeadSizes);
            // The seat of a clearance hole is the hole's size.
            Assert.False(editor.CanChooseSeatSize);Assert.Equal(seat.DiameterMm,editor.HeadDiameter);Assert.Equal(seat.DepthMm,editor.HeadDepth);
            Assert.Contains(FastenerSeats.SocketHeadCapScrew+" M6",editor.SeatDescription);
            await f.KeepAsync(editor);
        }
        var recipe=(HoleRecipe)f.Hole.Recipe;
        Assert.Equal(new HoleSeatSpec(FastenerSeats.Catalog,FastenerSeats.SocketHeadCapScrew,"M6"),recipe.Seat);
        Assert.Equal((HoleHead.Counterbore,seat.DiameterMm,seat.DepthMm),(recipe.Head,recipe.HeadDiameter,recipe.HeadDepth));
        double bore=Math.PI*recipe.Diameter*recipe.Diameter/4*(20-seat.DepthMm)+Math.PI*seat.DiameterMm*seat.DiameterMm/4*seat.DepthMm;
        Assert.Equal(Block-bore,f.Body.Geometry.VolumeMm3,6);
        await using(var editor=f.HoleEditor(f.Hole.Id))
        {
            Assert.Equal(FastenerSeats.SocketHeadCapScrew,editor.SeatChoice);Assert.False(editor.CanSetHeadSizes);
            editor.SeatChoice="";
            Assert.Null(editor.SeatFastener);Assert.True(editor.CanSetHeadSizes);Assert.Equal(seat.DiameterMm,editor.HeadDiameter);
            editor.HeadDiameter=12;await f.KeepAsync(editor);
        }
        recipe=(HoleRecipe)f.Hole.Recipe;Assert.Null(recipe.Seat);Assert.Equal(12,recipe.HeadDiameter);Assert.Equal(seat.DepthMm,recipe.HeadDepth);
        // A hole of a size of one's own takes the seat of the size chosen for it.
        await using(var editor=f.HoleEditor())
        {
            editor.Head=HoleHead.Countersink;editor.SeatChoice=FastenerSeats.HexagonSocketCountersunk;
            Assert.True(editor.CanChooseSeatSize);editor.SeatSize="M4";
            var countersunk=FastenerSeats.Find(FastenerSeats.HexagonSocketCountersunk,"M4")!;
            Assert.Equal(countersunk.DiameterMm,editor.HeadDiameter);Assert.Equal(countersunk.AngleDegrees,editor.HeadAngle);
            // The block is no longer a box feature's output: the frame is typed, in a corner clear of the counterbore.
            editor.Diameter=4.5;editor.OriginZ=20;editor.U=6;editor.V=6;await f.KeepAsync(editor);
            var made=f.Session.Snapshot.Features.Values.Where(x=>x.Recipe is HoleRecipe).Select(x=>(HoleRecipe)x.Recipe).Single(r=>r.Head==HoleHead.Countersink);
            Assert.Equal(new HoleSeatSpec(FastenerSeats.Catalog,FastenerSeats.HexagonSocketCountersunk,"M4"),made.Seat);
            Assert.Equal(countersunk.AngleDegrees*Math.PI/180,made.HeadAngle,12);
        }
    }

    [Fact]
    public async Task ASlotIsMadeInTheFormAndATappedHoleHasNone()
    {
        await using var f=await Fixture.Create();
        await using(var editor=f.HoleEditor())
        {
            editor.Kind=HoleKind.Clearance;editor.ClearanceSize="M6";
            Assert.True(editor.CanMakeSlot);Assert.False(editor.ShowsSlot);
            editor.IsSlot=true;Assert.True(editor.ShowsSlot);Assert.Equal(19.8,editor.SlotLength,9);
            editor.SlotLength=16;editor.SlotAngle=30;
            editor.Kind=HoleKind.Tapped;Assert.False(editor.CanMakeSlot);Assert.False(editor.ShowsSlot);
            editor.Kind=HoleKind.Clearance;Assert.True(editor.ShowsSlot);
            await f.KeepAsync(editor);
        }
        var recipe=(HoleRecipe)f.Hole.Recipe;
        Assert.True(recipe.IsSlot);Assert.Equal(16,recipe.SlotLength);Assert.Equal(Math.PI/6,recipe.SlotAngle,12);Assert.Equal(6.6,recipe.Diameter);
        Assert.Equal(Block-((16-6.6)*6.6+Math.PI*6.6*6.6/4)*20,f.Body.Geometry.VolumeMm3,5);
        await using(var editor=f.HoleEditor(f.Hole.Id))
        {
            Assert.True(editor.IsSlot);Assert.Equal(16,editor.SlotLength);Assert.Equal(30,editor.SlotAngle,9);
            editor.SlotLength=20;await f.KeepAsync(editor);
        }
        Assert.Equal(20,((HoleRecipe)f.Hole.Recipe).SlotLength);
    }

    [Fact]
    public async Task PipeThreadsAreOnlyDrawnAndTheInchStandardOffersNpt()
    {
        await using var f=await Fixture.Create();
        await using(var editor=f.HoleEditor())
        {
            editor.Kind=HoleKind.Tapped;editor.ThreadRepresentation=ThreadHoleRepresentation.Modeled;Assert.True(editor.CanModelThread);
            editor.Kind=HoleKind.Pipe;
            Assert.True(editor.IsPipe);Assert.False(editor.CanModelThread);Assert.Equal(ThreadHoleRepresentation.Symbolic,editor.ThreadRepresentation);
            Assert.Equal("G 1/4",editor.ThreadSize);Assert.All(editor.ThreadSizes,s=>Assert.DoesNotContain("NPT",s));
            var g=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 1/4");Assert.Equal(g.PilotMm,editor.Diameter);
            editor.Standard=HoleStandard.UnifiedInch;
            Assert.All(editor.ThreadSizes,s=>Assert.EndsWith("NPT",s));Assert.Equal("1/4-18 NPT",editor.ThreadSize);
            Assert.Contains("1:16",editor.ThreadDescription);
            editor.Standard=HoleStandard.IsoMetric;editor.ThreadSize="Rp 3/8";
            await f.KeepAsync(editor);
        }
        var thread=((HoleRecipe)f.Hole.Recipe).Thread!;
        Assert.Equal(("Rp 3/8",ThreadHoleRepresentation.Symbolic),(thread.Size,thread.Representation));
        await using(var editor=f.HoleEditor(f.Hole.Id))
        {Assert.Equal(HoleKind.Pipe,editor.Kind);Assert.Equal(HoleStandard.IsoMetric,editor.Standard);Assert.Equal("Rp 3/8",editor.ThreadSize);}
    }

    [Fact]
    public async Task TheThreadEditorPicksAShaftOffersTheSizesThatFitAndKeepsTheThread()
    {
        await using var f=await Fixture.Create(new CylinderRecipe(5,30,RigidTransform3d.Translate(80,0,0)));
        var shaft=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Shaft");double volume=shaft.Geometry.VolumeMm3;
        await using(var editor=new ThreadFeatureEditorViewModel(f.Document,f.Kernel))
        {
            Assert.True(editor.IsNew);Assert.False(editor.HasFace);Assert.False(editor.HasSizes);Assert.Equal(Strings.ThreadFeatureNoFace,editor.FaceDescription);
            await f.PickAsync(editor,shaft,new(85,0,29));
            Assert.True(editor.HasFace);Assert.Contains("M10",editor.Sizes);Assert.Contains("M10x1.25",editor.Sizes);Assert.DoesNotContain("M8",editor.Sizes);
            Assert.Equal(string.Format(Strings.ThreadFeatureShaft,"10","30"),editor.FaceDescription);
            editor.Size="M10";editor.Length=12;editor.ObjectName="Shaft thread";
            await f.KeepAsync(editor);
        }
        var feature=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is ThreadFeatureRecipe);var recipe=(ThreadFeatureRecipe)feature.Recipe;
        Assert.Equal(("M10",true,12d,ThreadHoleRepresentation.Symbolic),(recipe.Size.Size,recipe.External,recipe.Thread.DepthMm,recipe.Thread.Representation));
        Assert.Equal("Shaft thread",feature.Name);
        // A drawn thread keeps the body; it starts at the end nearer the click.
        Assert.Equal(volume,f.Session.Snapshot.Bodies[feature.OutputBodyId].Geometry.VolumeMm3,9);Assert.Equal(30,recipe.Frame.Translation.Z,9);
        await using(var editor=new ThreadFeatureEditorViewModel(f.Document,f.Kernel,feature.Id))
        {
            Assert.False(editor.IsNew);Assert.Equal("M10",editor.Size);Assert.Equal(12,editor.Length);
            editor.Length=8;editor.Hand=ThreadHand.Left;await f.KeepAsync(editor);
        }
        recipe=(ThreadFeatureRecipe)f.Session.Snapshot.Features[feature.Id].Recipe;Assert.Equal((8d,ThreadHand.Left),(recipe.Thread.DepthMm,recipe.Thread.Hand));
        // A plane is not a thread's face.
        await using(var editor=new ThreadFeatureEditorViewModel(f.Document,f.Kernel))
        {
            var body=f.Session.Snapshot.Bodies[f.Session.Snapshot.Features[feature.Id].OutputBodyId];
            await f.PickAsync(editor,body,new(80,0,30),plane:true);
            Assert.False(editor.HasFace);Assert.False(editor.CanConfirm);Assert.NotEqual("",editor.Status);
        }
    }

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;private set;}=null!;internal CadDocumentViewModel Document {get;private set;}=null!;
        /// <summary>The block, or what a feature made of it (a feature's output body takes the feature's name).</summary>
        internal CadBody Body=>Session.Snapshot.Bodies.Values.Single(b=>b.Name!="Shaft");
        internal FeatureDefinition Hole=>Session.Snapshot.Features.Values.Single(x=>x.Recipe is HoleRecipe);
        /// <summary>A 40 × 30 × 20 block at the origin, and the other body of the test.</summary>
        internal static async Task<Fixture> Create(GeometryRecipe? other=null)
        {
            var f=new Fixture();f.Session=new(DocumentSnapshot.Create("Part basics"),f.Assets,f.Kernel,new InlineSessionDispatcher());
            f.Document=new(f.Session,f.Kernel,new CadMessageLog());
            try
            {
                await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
                if(other is not null)await f.Session.ExecuteAsync(new AddBodyCommand(other,"Shaft",f.Body.PartId));
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        /// <summary>The hole editor on the block: a new hole goes through its top, in its middle.</summary>
        internal HoleEditorViewModel HoleEditor(FeatureId? feature=null)
        {
            var editor=new HoleEditorViewModel(Document,Kernel,feature);
            if(feature is null)editor.SelectedSource=editor.Sources.Single(s=>s.Body==Body.Id);
            return editor;
        }
        internal async Task KeepAsync(HoleEditorViewModel editor)
        {
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        }
        internal async Task KeepAsync(ThreadFeatureEditorViewModel editor)
        {
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        }
        /// <summary>Picks the round face of <paramref name="body"/> (or one of its planes) at <paramref name="click"/>, given in the part's coordinates.</summary>
        internal async Task PickAsync(ThreadFeatureEditorViewModel editor,CadBody body,Vector3d click,bool plane=false)
        {
            int index;string fingerprint;
            using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,Assets))using(var map=TopologySnapshot.Create(shape))
            {
                fingerprint=map.Fingerprint;var path=Session.Snapshot.EnumerateOccurrences().Single().Path;var faces=new List<int>();
                for(int i=0;i<map.Topology.Count;i++)if(map.Topology[i].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)faces.Add(i);
                var kinds=new List<(int Index,PickedGeometryKind Kind)>();
                foreach(int i in faces)kinds.Add((i,(await Kernel.ResolvePickedGeometryAsync(Session.Snapshot,path,body.Id,i,fingerprint,Assets)).Kind));
                index=kinds.First(k=>k.Kind==(plane?PickedGeometryKind.Plane:PickedGeometryKind.Axis)).Index;
                var picking=editor.PickFaceCommand.ExecuteAsync(null);
                Assert.True(Document.IsModelPickPending);
                Document.ReceiveModelPick(new(path,body.Id,index,fingerprint,click,click));
                await picking;
            }
        }
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();Document?.Detach();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
}
