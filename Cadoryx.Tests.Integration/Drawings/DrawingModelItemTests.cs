using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Xunit;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-09: model items, as SOLIDWORKS's Model Items brings them: the model's own driving dimensions shown on the views where they
/// can be drawn exactly, on the geometry that defines them: a sketch's dimensions where the sketch is seen face-on (from either side),
/// an extrusion's depth where its direction lies in the view, a revolution's angle where its axis is seen end-on, a hole's diameter
/// end-on and a blind hole's depth from the side. They follow the model, go stale when their source goes, are not added twice, and a
/// file keeps them.
/// </summary>
public sealed class DrawingModelItemTests
{
    private sealed class Model:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public ManagedSketchConstraintSolver Solver {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public DefinitionId Part {get;private set;}
        public Guid Sheet {get;private set;}
        public TechnicalDrawingSheet Value=>Session.Snapshot.DrawingSheets[Sheet];
        public static async Task<Model> Create(Func<Model,Task> build)
        {
            var (initial,part)=TestDocuments.SinglePart();var m=new Model{Part=part};
            m.Session=new(initial,m.Assets,m.Kernel,new InlineSessionDispatcher());
            await build(m);
            var sheet=DrawingSheetTemplate.Create("Sheet",DrawingStandard.ISO);m.Sheet=sheet.Id;
            await m.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            return m;
        }
        public async Task<TechnicalDrawingView> AddView(DrawingViewKind kind,Point2d at)
        {
            var id=Guid.NewGuid();await Session.ExecuteAsync(TechnicalDrawingCommands.AddView(Sheet,id,kind.ToString(),kind,at,1));
            return Value.Views.Single(v=>v.Id==id);
        }
        public Task Insert(Guid? view,DrawingModelItemSources sources)=>Session.ExecuteAsync(DrawingModelItemCommands.Insert(Sheet,view,sources));
        public async Task<string> Refused(Guid? view,DrawingModelItemSources sources)
        {
            var before=Value.ModelItems;var error=await Assert.ThrowsAnyAsync<Exception>(()=>Insert(view,sources));
            Assert.Equal(before.Select(i=>i.Id),Value.ModelItems.Select(i=>i.Id));
            return KeyOf(error);
        }
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    /// <summary>A 40 × 20 rectangle sketched on the part's XY plane and padded along its normal, linked to the sketch.</summary>
    private static async Task Pad(Model m,double depth=10,ExtrusionOptions? options=null,Action<SketchDraft>? more=null)
    {
        var draft=new SketchDraft(CadSketch.Create(m.Part,"Profile",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(40,20));more?.Invoke(draft);
        await m.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,m.Solver));var sketch=m.Session.Snapshot.Sketches[draft.Value.Id];
        var lines=sketch.Lines.Where(l=>!l.IsConstruction).Select(l=>l.Id).ToArray();
        await m.Session.ExecuteAsync(new AddExtrusionCommand(new(SketchProfileBuilder.Polygon(sketch,lines),depth,sketch.Plane,options??new(ExtrusionSide.Positive)),"Pad",m.Part,
            sketchSource:SketchProfileReference.Create(sketch,lines)));
    }
    private static string KeyOf(Exception error)=>((CadMessage)error.Data[CadMessage.DataKey]!).Key;
    private static bool Near(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<1e-6;
    private static string[] Texts(TechnicalDrawingSheet sheet)=>
        [..DrawingPageLayout.Create(sheet,1,1).Labels.Where(l=>l.ModelItem is not null).Select(l=>l.Text).Order(StringComparer.Ordinal)];
    private static object Key(DrawingModelItem i)=>(i.Id,i.ViewId,i.Sketch,i.Constraint,i.Feature,i.Property,i.TextOffset,i.Argb,i.Kind,i.Value,
        string.Join(";",i.Anchors),i.Direction,i.Radius,i.StaleReason);

    [Fact]
    public async Task ASketchsDimensionsAreShownOnItsPointsWhereTheSketchIsSeenFaceOnFromEitherSide()
    {
        await using var m=await Model.Create(m=>Pad(m));
        var sketch=m.Session.Snapshot.Sketches.Values.Single();
        var top=await m.AddView(DrawingViewKind.Top,new(80,80));var bottom=await m.AddView(DrawingViewKind.Bottom,new(80,200));
        var front=await m.AddView(DrawingViewKind.Front,new(220,80));
        // The sketch is seen edge-on from the front: none of its dimensions there.
        Assert.Equal("Commands.ModelItemsNone",await m.Refused(front.Id,DrawingModelItemSources.Sketch));

        await m.Insert(top.Id,DrawingModelItemSources.Sketch);
        var items=m.Value.ModelItems;Assert.Equal(2,items.Length);
        Assert.All(items,i=>{Assert.Equal(top.Id,i.ViewId);Assert.Equal(sketch.Id,i.Sketch);Assert.Null(i.Feature);Assert.Null(i.StaleReason);Assert.Equal(DrawingModelItemKind.Linear,i.Kind);});
        var width=sketch.Constraints.OfType<OffsetXConstraint>().Single();var height=sketch.Constraints.OfType<OffsetYConstraint>().Single();
        Assert.True(items.Select(i=>i.Constraint!.Value).ToHashSet().SetEquals([width.Id,height.Id]));
        // On the rectangle's own corners as the view draws them, measured along the sketch's axes; the value is the constraint's.
        foreach(var view in new[]{top,bottom})
        {
            if(view.Id==bottom.Id)await m.Insert(bottom.Id,DrawingModelItemSources.Sketch);
            var axes=DrawingProjectionAxes.Of(view);var x=m.Value.ModelItems.Single(i=>i.ViewId==view.Id&&i.Constraint==width.Id);
            var y=m.Value.ModelItems.Single(i=>i.ViewId==view.Id&&i.Constraint==height.Id);
            Assert.Equal(40,x.Value);Assert.Equal(20,y.Value);
            Assert.True(Near(axes.Project(Vector3d.Zero),x.Anchors[0])&&Near(axes.Project(new(40,0,0)),x.Anchors[1]),string.Join(";",x.Anchors));
            Assert.True(Near(axes.Project(Vector3d.Zero),y.Anchors[0])&&Near(axes.Project(new(0,20,0)),y.Anchors[1]),string.Join(";",y.Anchors));
            Assert.True(Near(axes.Project(new(1,0,0)),x.Direction)&&Near(axes.Project(new(0,1,0)),y.Direction));
        }
        Assert.Equal(4,m.Value.ModelItems.Length);
        Assert.Equal(new[]{"20 mm","20 mm","40 mm","40 mm"},Texts(m.Value));
        // The sketch view has no feature size: the pad runs out of the page there.
        Assert.Equal("Commands.ModelItemsNone",await m.Refused(top.Id,DrawingModelItemSources.Features));
    }

    [Fact]
    public async Task EveryKindOfSketchDimensionIsDrawnOnTheGeometryItConstrains()
    {
        // Construction geometry beside the profile, each piece with its dimension: a circle's radius, an arc's radius, a line's length,
        // the angle between two lines, a point's distance from a line and the distance between two points.
        await using var m=await Model.Create(m=>Pad(m,10,null,d=>
        {
            d.AddCircle(new(10,10),3,construction:true);
            d.AddArc(new(70,10),new(75,15),new(80,10),construction:true);var arc=d.Value.Arcs[^1].Id;
            d.AddLine(new(50,0),new(60,0),construction:true);var first=d.Value.Lines[^1].Id;
            d.AddLine(new(50,30),new(60,36),construction:true);var second=d.Value.Lines[^1].Id;
            d.AddPoint(new(55,14),true);var point=d.Value.Points[^1].Id;
            d.AddPoint(new(70,30),true);d.AddPoint(new(78,30),true);var a=d.Value.Points[^2].Id;var b=d.Value.Points[^1].Id;
            d.Change(s=>s with{Constraints=[..s.Constraints,new RadiusConstraint(SketchConstraintId.New(),arc,5),new LengthConstraint(SketchConstraintId.New(),first,10),
                new AngleConstraint(SketchConstraintId.New(),first,second,Math.PI/6),new PointLineDistanceConstraint(SketchConstraintId.New(),point,first,15),
                new DistanceConstraint(SketchConstraintId.New(),a,b,10)]});
        }));
        var sketch=m.Session.Snapshot.Sketches.Values.Single();var top=await m.AddView(DrawingViewKind.Top,new(120,100));
        await m.Insert(top.Id,DrawingModelItemSources.Sketch);
        Point2d P(SketchEntityId id)=>sketch.Points.Single(p=>p.Id==id).Position;
        // The top view draws the sketch's XY plane as it is: view coordinates are sketch coordinates.
        Assert.Equal(8,m.Value.ModelItems.Length);
        var circle=sketch.Circles.Single();var round=m.Value.ModelItems.Single(i=>i.Kind==DrawingModelItemKind.Diameter);
        Assert.Equal((6.0,3.0),(round.Value,round.Radius));Assert.True(Near(P(circle.Center),round.Anchors[0]));
        var arcItem=m.Value.ModelItems.Single(i=>i.Kind==DrawingModelItemKind.Radius);var arcGeometry=sketch.Arcs.Single();
        Assert.Equal(5,arcItem.Value);Assert.Equal(5,arcItem.Radius,6);
        Assert.Equal(5,double.Hypot(P(arcGeometry.Start).X-arcItem.Anchors[0].X,P(arcGeometry.Start).Y-arcItem.Anchors[0].Y),6);
        var line=sketch.Lines.Single(l=>l.IsConstruction&&sketch.Constraints.OfType<LengthConstraint>().Single().Line==l.Id);
        var length=m.Value.ModelItems.Single(i=>i.Constraint==sketch.Constraints.OfType<LengthConstraint>().Single().Id);
        Assert.Equal(10,length.Value);Assert.True(Near(P(line.Start),length.Anchors[0])&&Near(P(line.End),length.Anchors[1]));
        var distance=sketch.Constraints.OfType<DistanceConstraint>().Single();var apart=m.Value.ModelItems.Single(i=>i.Constraint==distance.Id);
        Assert.Equal(10,apart.Value);Assert.True(Near(P(distance.A),apart.Anchors[0])&&Near(P(distance.B),apart.Anchors[1]));
        // From the point to its foot on the line, at right angles to it.
        var offset=sketch.Constraints.OfType<PointLineDistanceConstraint>().Single();var away=m.Value.ModelItems.Single(i=>i.Constraint==offset.Id);
        Assert.Equal(15,away.Value);Assert.True(Near(P(offset.Point),away.Anchors[0]));
        Assert.Equal(15,double.Hypot(away.Anchors[1].X-away.Anchors[0].X,away.Anchors[1].Y-away.Anchors[0].Y),6);
        var s=P(line.Start);var e=P(line.End);Assert.Equal(0,(away.Anchors[1].X-away.Anchors[0].X)*(e.X-s.X)+(away.Anchors[1].Y-away.Anchors[0].Y)*(e.Y-s.Y),6);
        // The angle at the lines' crossing, between their directions.
        var angle=m.Value.ModelItems.Single(i=>i.Kind==DrawingModelItemKind.Angle);var turn=sketch.Constraints.OfType<AngleConstraint>().Single();
        Assert.Equal(30,angle.Value,9);
        double Bearing(Point2d to)=>Math.Atan2(to.Y-angle.Anchors[0].Y,to.X-angle.Anchors[0].X);
        Assert.Equal(Math.PI/6,Math.Abs(Math.IEEERemainder(Bearing(angle.Anchors[2])-Bearing(angle.Anchors[1]),Math.Tau)),6);
        var other=sketch.Lines.Single(l=>l.Id==turn.B);var o=P(other.Start);var q=P(other.End);
        Assert.Equal(0,(q.X-o.X)*(angle.Anchors[0].Y-o.Y)-(q.Y-o.Y)*(angle.Anchors[0].X-o.X),6);
        Assert.Equal(0,(e.X-s.X)*(angle.Anchors[0].Y-s.Y)-(e.Y-s.Y)*(angle.Anchors[0].X-s.X),6);
        Assert.Equal(new[]{"10 mm","10 mm","15 mm","20 mm","30°","40 mm","R5 mm","⌀6 mm"},Texts(m.Value));
    }

    [Theory]
    [InlineData(ExtrusionSide.Positive,0,10)]
    [InlineData(ExtrusionSide.Negative,-10,0)]
    [InlineData(ExtrusionSide.Symmetric,-5,5)]
    public async Task AnExtrusionsDepthRunsFromItsSketchPlaneToItsEndPlaneWhereItsDirectionLiesInTheView(ExtrusionSide side,double from,double to)
    {
        await using var m=await Model.Create(m=>Pad(m,10,new(side)));
        var front=await m.AddView(DrawingViewKind.Front,new(100,100));
        await m.Insert(front.Id,DrawingModelItemSources.Features);
        var depth=Assert.Single(m.Value.ModelItems);var pad=m.Session.Snapshot.Features.Values.Single();
        Assert.Equal((pad.Id,DrawingFeatureDimension.ExtrusionDepth,DrawingModelItemKind.Linear,10.0),(depth.Feature!.Value,depth.Property!.Value,depth.Kind,depth.Value));
        // The front view draws z upwards: the extension lines leave the profile's left edge at the two planes.
        Assert.True(Near(new(0,from),depth.Anchors[0])&&Near(new(0,to),depth.Anchors[1]),string.Join(";",depth.Anchors));
        Assert.True(Near(new(0,1),depth.Direction));
        Assert.Equal(new[]{"10 mm"},Texts(m.Value));
        // Both of the sources: the sketch is edge-on here, so only the depth, already shown.
        Assert.Equal("Commands.ModelItemsAlreadyShown",await m.Refused(front.Id,DrawingModelItemSources.Both));
    }

    [Fact]
    public async Task ARevolutionsAngleIsShownWhereItsAxisIsSeenEndOn()
    {
        await using var m=await Model.Create(m=>m.Session.ExecuteAsync(new AddBodyCommand(
            new RevolveRecipe(new SketchProfile([new(5,0),new(10,0),new(10,4),new(5,4)]),Math.PI/2,RigidTransform3d.Identity),"Turned",m.Part)));
        var top=await m.AddView(DrawingViewKind.Top,new(80,80));var front=await m.AddView(DrawingViewKind.Front,new(200,80));
        Assert.Equal("Commands.ModelItemsNone",await m.Refused(front.Id,DrawingModelItemSources.Features));
        await m.Insert(null,DrawingModelItemSources.Both);
        var angle=Assert.Single(m.Value.ModelItems);
        Assert.Equal((top.Id,DrawingFeatureDimension.RevolveAngle,DrawingModelItemKind.Angle),(angle.ViewId,angle.Property!.Value,angle.Kind));
        Assert.Equal(90,angle.Value,9);
        // From the axis to the profile's outer edge where the revolution starts and where it ends, a quarter turn on.
        Assert.True(Near(new(0,0),angle.Anchors[0])&&Near(new(10,0),angle.Anchors[1])&&Near(new(0,10),angle.Anchors[2]),string.Join(";",angle.Anchors));
        Assert.Equal(new[]{"90°"},Texts(m.Value));
    }

    [Fact]
    public async Task AHolesDiameterIsShownEndOnAndABlindHolesDepthFromTheSide()
    {
        await using var m=await Model.Create(async m=>
        {
            await m.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,20,10,RigidTransform3d.Identity),"Block",m.Part));
            var body=m.Session.Snapshot.Bodies.Values.Single(b=>b.IsVisible);
            await m.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,10),new(10,5),4,false,6),"Blind"));
            body=m.Session.Snapshot.Bodies.Values.Single(b=>b.IsVisible);
            await m.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,10),new(30,10),3,true,0),"Through"));
        });
        var top=await m.AddView(DrawingViewKind.Top,new(80,80));var front=await m.AddView(DrawingViewKind.Front,new(200,80));
        await m.Insert(top.Id,DrawingModelItemSources.Features);
        var diameters=m.Value.ModelItems;Assert.Equal(2,diameters.Length);
        Assert.All(diameters,d=>Assert.Equal((DrawingFeatureDimension.HoleDiameter,DrawingModelItemKind.Diameter),(d.Property!.Value,d.Kind)));
        var blind=diameters.Single(d=>d.Value==4);var through=diameters.Single(d=>d.Value==3);
        Assert.True(Near(new(10,5),blind.Anchors[0])&&blind.Radius==2&&Near(new(30,10),through.Anchors[0])&&through.Radius==1.5);
        // The depth of the blind hole only, beside its wall from the face it enters down to its bottom.
        await m.Insert(front.Id,DrawingModelItemSources.Features);
        var depth=m.Value.ModelItems.Single(i=>i.ViewId==front.Id);
        Assert.Equal((DrawingFeatureDimension.HoleDepth,DrawingModelItemKind.Linear,6.0),(depth.Property!.Value,depth.Kind,depth.Value));
        Assert.True(Near(new(12,10),depth.Anchors[0])&&Near(new(12,4),depth.Anchors[1])&&Near(new(0,-1),depth.Direction),string.Join(";",depth.Anchors));
        Assert.Equal(new[]{"6 mm","⌀3 mm","⌀4 mm"},Texts(m.Value));
    }

    [Fact]
    public async Task ModelItemsFollowTheModelGoStaleWhenTheirSourceGoesAndAreNotAddedTwice()
    {
        await using var m=await Model.Create(m=>Pad(m));
        var top=await m.AddView(DrawingViewKind.Top,new(80,80));var front=await m.AddView(DrawingViewKind.Front,new(220,80));
        await m.Insert(null,DrawingModelItemSources.Both);
        Assert.Equal(3,m.Value.ModelItems.Length);
        var ids=m.Value.ModelItems.Select(i=>i.Id).ToArray();
        // Nothing new in either view: refused, and nothing is added twice.
        Assert.Equal("Commands.ModelItemsAlreadyShown",await m.Refused(null,DrawingModelItemSources.Both));
        Assert.Equal("Commands.ModelItemsAlreadyShown",await m.Refused(top.Id,DrawingModelItemSources.Sketch));

        // The width driven to 50 and the pad to 15: the same items show the new values where the geometry now is.
        var sketch=m.Session.Snapshot.Sketches.Values.Single();var width=sketch.Constraints.OfType<OffsetXConstraint>().Single();
        var draft=new SketchDraft(sketch);draft.Change(s=>s with{Constraints=[..s.Constraints.Select(c=>c is OffsetXConstraint x?x with{Offset=50}:c)]});
        await m.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,m.Solver));
        var pad=m.Session.Snapshot.Features.Values.Single();
        await m.Session.ExecuteAsync(new RecomputeCommand(pad.Id,(ExtrudeRecipe)pad.Recipe with{Distance=15}));
        Assert.Equal(ids,m.Value.ModelItems.Select(i=>i.Id));Assert.All(m.Value.ModelItems,i=>Assert.Null(i.StaleReason));
        var x=m.Value.ModelItems.Single(i=>i.Constraint==width.Id);
        Assert.Equal(50,x.Value);Assert.True(Near(new(0,0),x.Anchors[0])&&Near(new(50,0),x.Anchors[1]),string.Join(";",x.Anchors));
        var depth=m.Value.ModelItems.Single(i=>i.ViewId==front.Id);
        Assert.Equal(15,depth.Value);Assert.True(Near(new(0,0),depth.Anchors[0])&&Near(new(0,15),depth.Anchors[1]));
        Assert.Equal(new[]{"15 mm","20 mm","50 mm"},Texts(m.Value));

        // The height made a reference dimension (2026-12-09): its item stays current and shows what the geometry measures.
        sketch=m.Session.Snapshot.Sketches.Values.Single();var height=sketch.Constraints.OfType<OffsetYConstraint>().Single();
        draft=new SketchDraft(sketch);draft.Change(s=>s with{Constraints=s.Constraints.Replace(height,SketchReferenceDimensions.SetReference(s,height,true))});
        await m.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,m.Solver));
        Assert.True(m.Session.Snapshot.Sketches.Values.Single().Constraints.OfType<OffsetYConstraint>().Single().IsReference);
        Assert.All(m.Value.ModelItems,i=>Assert.Null(i.StaleReason));Assert.Equal(new[]{"15 mm","20 mm","50 mm"},Texts(m.Value));

        // The width's constraint deleted: its item stays where it was, marked stale as a dimension whose geometry is gone; the others stay current.
        sketch=m.Session.Snapshot.Sketches.Values.Single();draft=new SketchDraft(sketch);
        draft.Change(s=>s with{Constraints=[..s.Constraints.Where(c=>c.Id!=width.Id)]});
        await m.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,m.Solver));
        var stale=m.Value.ModelItems.Single(i=>i.Constraint==width.Id);
        Assert.StartsWith("Model item is stale: ",stale.StaleReason);Assert.Equal(50,stale.Value);
        Assert.Equal(2,m.Value.ModelItems.Count(i=>i.StaleReason is null));
        Assert.Equal(new[]{"15 mm","20 mm","50 mm [STALE]"},Texts(m.Value));
        m.Session.Snapshot.Validate();

        // Removing a view's items, then deleting the other view, takes its items with it.
        await m.Session.ExecuteAsync(DrawingModelItemCommands.Remove(m.Sheet,top.Id));
        Assert.Equal(front.Id,Assert.Single(m.Value.ModelItems).ViewId);
        await Assert.ThrowsAnyAsync<Exception>(()=>m.Session.ExecuteAsync(DrawingModelItemCommands.Remove(m.Sheet,top.Id)));
        await m.Session.ExecuteAsync(TechnicalDrawingCommands.DeleteView(m.Sheet,front.Id));
        Assert.Empty(m.Value.ModelItems);
    }

    [Fact]
    public async Task AFileKeepsTheModelItemsBehindItsOwnCapabilityAndRefusesThemAltered()
    {
        await using var m=await Model.Create(m=>Pad(m));
        await m.AddView(DrawingViewKind.Top,new(80,80));await m.AddView(DrawingViewKind.Front,new(220,80));
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        // Without model items the file is written as before.
        var plain=files.PathFor("plain.cadoryx");await m.Session.SaveAsync(storage,plain);var manifest=CadoryxArchive.Manifest(plain);
        Assert.DoesNotContain(DrawingModelItemSection.Capability,manifest.RequiredCapabilities);Assert.NotEqual("0.7.25",manifest.ApplicationVersion);
        Assert.DoesNotContain(manifest.Sections,s=>s.Kind==DrawingModelItemSection.Kind);

        await m.Insert(null,DrawingModelItemSources.Both);
        var sheet=m.Value;var path=files.PathFor("items.cadoryx");await m.Session.SaveAsync(storage,path);manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(DrawingModelItemSection.Capability,manifest.RequiredCapabilities);
        Assert.True(manifest.Sections.Single(s=>s.Kind==DrawingModelItemSection.Kind).Required);
        Assert.Equal("0.7.25",manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.DrawingModelItemsVersion,manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(path,m.Assets))
        {
            var read=loaded.Snapshot.DrawingSheets[m.Sheet];
            Assert.Equal(sheet.ModelItems.Select(Key),read.ModelItems.Select(Key));
            Assert.Equal(DrawingPageLayout.Create(sheet,1,1).Lines.ToArray(),DrawingPageLayout.Create(read,1,1).Lines.ToArray());
        }

        // Refused before anything is published: the declaration taken away, the section made optional, a value or a source altered, none left.
        string Copy(string name,Action<string> edit){var copy=files.PathFor(name);File.Copy(path,copy);edit(copy);return copy;}
        static byte[] Edit(byte[] json,Action<JsonNode> edit){var node=JsonNode.Parse(json)!;edit(node);return Encoding.UTF8.GetBytes(node.ToJsonString());}
        var broken=new[]
        {
            Copy("undeclared.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{RequiredCapabilities=x.RequiredCapabilities.Remove(DrawingModelItemSection.Capability)})),
            Copy("optional.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{Sections=x.Sections.Select(s=>s.Kind==DrawingModelItemSection.Kind?s with{Required=false}:s).ToImmutableArray()})),
            Copy("value.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingModelItemSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]![0]!["items"]![0]!["value"]=41))),
            Copy("source.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingModelItemSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]![0]!["items"]![0]!["constraint"]=Guid.NewGuid().ToString()))),
            Copy("view.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingModelItemSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]![0]!["items"]![0]!["view"]=Guid.NewGuid().ToString()))),
            Copy("empty.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingModelItemSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]=new JsonArray())))
        };
        foreach(var file in broken)
        {
            int assets=m.Assets.Count;
            await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(file,m.Assets));Assert.Equal(assets,m.Assets.Count);
        }
        // A partition of a later version is not read: the file is newer than this reader.
        var later=Copy("version.cadoryx",p=>CadoryxArchive.RewriteManifest(p,x=>x with{Sections=x.Sections.Select(s=>s.Kind==DrawingModelItemSection.Kind?s with{SchemaVersion=2}:s).ToImmutableArray()}));
        await Assert.ThrowsAsync<NotSupportedException>(()=>storage.LoadAsync(later,m.Assets));
    }
}
