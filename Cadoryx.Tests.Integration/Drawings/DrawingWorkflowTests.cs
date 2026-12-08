using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-09 (comparison D1, D2, D4, D5): views, sizes and parts lists made as other CAD drawings make them, through the commands
/// the drawing windows of both interfaces run: the three standard views in one step, a projected view from a click beside its
/// parent, a section from a line drawn on its parent, a size from lines picked on the sheet, the parts list from the bill of
/// materials with automatic balloons, and what of this a file keeps.
/// </summary>
public sealed class DrawingWorkflowTests
{
    private sealed class Drawing:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public Guid Id {get;private set;}
        public TechnicalDrawingSheet Value=>Session.Snapshot.DrawingSheets[Id];
        public static async Task<Drawing> Create(GeometryRecipe recipe,DrawingStandard standard=DrawingStandard.ISO)
        {
            var d=new Drawing();d.Session=new(DocumentSnapshot.Create("Workflow"),d.Assets,d.Kernel,new InlineSessionDispatcher());
            await d.Session.ExecuteAsync(new AddBodyCommand(recipe,"Block"));
            var sheet=DrawingSheetTemplate.Create("Sheet",standard);d.Id=sheet.Id;
            await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            return d;
        }
        public async Task<TechnicalDrawingView> AddView(DrawingViewKind kind,Point2d at,double scale=1)
        {
            var id=Guid.NewGuid();await Session.ExecuteAsync(TechnicalDrawingCommands.AddView(Id,id,kind.ToString(),kind,at,scale));
            return View(id);
        }
        public TechnicalDrawingView View(Guid id)=>Value.Views.Single(v=>v.Id==id);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    private static readonly BoxRecipe Block=new(40,20,10,RigidTransform3d.Identity);
    /// <summary>The model millimetres a view draws, across and up.</summary>
    private static (double Width,double Height) Size(TechnicalDrawingView view)
    {
        var map=DrawingViewMap.Create(view)!;
        return(Math.Round(map.Maximum.X-map.Minimum.X,6),Math.Round(map.Maximum.Y-map.Minimum.Y,6));
    }
    /// <summary>Where a view is drawn on the page (y runs down the page).</summary>
    private static (double Left,double Top,double Right,double Bottom) Box(TechnicalDrawingView view)
    {
        var map=DrawingViewMap.Create(view)!;var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
        return(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
    }

    [Theory][InlineData(DrawingStandard.ISO)][InlineData(DrawingStandard.ASME)]
    public async Task TheStandardViewsComeInOneStepLinedUpInTheSheetsProjectionAtTheLargestScaleThatFits(DrawingStandard standard)
    {
        await using var d=await Drawing.Create(Block,standard);
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddStandardViews(d.Id,null));
        var sheet=d.Value;bool third=standard==DrawingStandard.ASME;
        Assert.Equal(third?DrawingProjectionMethod.ThirdAngle:DrawingProjectionMethod.FirstAngle,DrawingViewAlignment.Method(sheet));
        Assert.Equal([DrawingViewKind.Front,DrawingViewKind.Top,third?DrawingViewKind.Right:DrawingViewKind.Left],sheet.Views.Select(v=>v.Kind));
        var (front,top,side)=(sheet.Views[0],sheet.Views[1],sheet.Views[2]);
        Assert.All(sheet.Views,v=>Assert.Null(v.StaleReason));
        Assert.False(front.AlignedToParent);Assert.True(top.AlignedToParent&&side.AlignedToParent&&top.ParentView==front.Id&&side.ParentView==front.Id);
        Assert.Equal((40d,10d),Size(front));Assert.Equal((40d,20d),Size(top));Assert.Equal((20d,10d),Size(side));
        // The top view shares the front's column, the side view its row, the side view to the right; the top view above the front in third angle, below it in first.
        var (f,t,s)=(Box(front),Box(top),Box(side));
        Assert.Equal(f.Left,t.Left,9);Assert.Equal(f.Right,t.Right,9);Assert.Equal(f.Top,s.Top,9);Assert.Equal(f.Bottom,s.Bottom,9);
        Assert.True(s.Left>f.Right);Assert.True(third?t.Bottom<f.Top:t.Top>f.Bottom);
        // At one preferred scale, all three inside the paper for views; the next larger one would not fit.
        Assert.Contains(front.Scale,DrawingViewWorkflow.StandardScales);Assert.True(top.Scale==front.Scale&&side.Scale==front.Scale);
        var area=DrawingViewWorkflow.ViewArea(sheet);
        Assert.All(new[]{f,t,s},b=>Assert.True(b.Left>=area.Left-1e-9&&b.Right<=area.Right+1e-9&&b.Top>=area.Top-1e-9&&b.Bottom<=area.Bottom+1e-9));
        int index=DrawingViewWorkflow.StandardScales.IndexOf(front.Scale);
        if(index>0)
        {
            double larger=DrawingViewWorkflow.StandardScales[index-1];
            Assert.True(larger*60+DrawingViewWorkflow.StandardGapMm>area.Right-area.Left||larger*30+DrawingViewWorkflow.StandardGapMm>area.Bottom-area.Top);
        }
        // One undo step takes all three away.
        await d.Session.UndoAsync();Assert.Empty(d.Value.Views);
    }

    [Fact]
    public async Task AProjectedViewIsTheViewSeenFromTheSideItIsPlacedOnAndStaysInLineWithItsParent()
    {
        // Which view a click beside a view of a box adds: first angle shows what is seen from the other side, third angle from the same side.
        var plain=new TechnicalDrawingView(Guid.NewGuid(),"Front",DrawingViewKind.Front,null,new(100,100),1,[],[],null);
        var first=DrawingProjectionMethod.FirstAngle;var third=DrawingProjectionMethod.ThirdAngle;
        Assert.Equal(DrawingViewKind.Left,DrawingViewAlignment.ProjectedKind(plain,new(1,0),first));
        Assert.Equal(DrawingViewKind.Right,DrawingViewAlignment.ProjectedKind(plain,new(1,0),third));
        Assert.Equal(DrawingViewKind.Right,DrawingViewAlignment.ProjectedKind(plain,new(-1,0),first));
        Assert.Equal(DrawingViewKind.Bottom,DrawingViewAlignment.ProjectedKind(plain,new(0,1),first));
        Assert.Equal(DrawingViewKind.Top,DrawingViewAlignment.ProjectedKind(plain,new(0,1),third));
        Assert.Equal(DrawingViewKind.Top,DrawingViewAlignment.ProjectedKind(plain,new(0,-1),first));
        Assert.Equal(DrawingViewKind.Back,DrawingViewAlignment.ProjectedKind(plain with{Kind=DrawingViewKind.Left},new(1,0),first));
        Assert.Equal(DrawingViewKind.Back,DrawingViewAlignment.ProjectedKind(plain with{Kind=DrawingViewKind.Right},new(1,0),third));
        Assert.Equal(DrawingViewKind.Front,DrawingViewAlignment.ProjectedKind(plain with{Kind=DrawingViewKind.Top},new(0,-1),third));
        // Beside a top view no view of a box lines up with it, and a pictorial view has no sides.
        Assert.Null(DrawingViewAlignment.ProjectedKind(plain with{Kind=DrawingViewKind.Top},new(1,0),first));
        Assert.Null(DrawingViewAlignment.ProjectedKind(plain with{Kind=DrawingViewKind.Isometric},new(1,0),first));
        Assert.Equal(new Point2d(1,0),DrawingViewAlignment.Side(plain,new(130,104)));Assert.Equal(new Point2d(0,1),DrawingViewAlignment.Side(plain,new(102,60)));
        Assert.Equal(new Point2d(-1,0),DrawingViewAlignment.Side(plain,new(60,90)));Assert.Equal(new Point2d(0,-1),DrawingViewAlignment.Side(plain,new(95,150)));

        await using var d=await Drawing.Create(Block);
        var front=await d.AddView(DrawingViewKind.Front,new(100,120));
        // Right of the front view (first angle): the left view, in the front's row whatever height was clicked.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,front.Id,new(170,123)));
        var left=d.Value.Views[1];
        Assert.Equal(DrawingViewKind.Left,left.Kind);Assert.True(left.AlignedToParent);Assert.Equal(front.Id,left.ParentView);Assert.Equal(front.Scale,left.Scale);
        Assert.Null(left.StaleReason);Assert.Equal((20d,10d),Size(left));Assert.Equal(Box(front).Top,Box(left).Top,9);Assert.Equal(170,left.CenterMm.X,9);
        // Above it: the bottom view, in its column; right of the left view: the back view.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,front.Id,new(103,60)));
        var bottom=d.Value.Views[2];
        Assert.Equal(DrawingViewKind.Bottom,bottom.Kind);Assert.Equal((40d,20d),Size(bottom));Assert.Equal(Box(front).Left,Box(bottom).Left,9);
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,left.Id,new(240,118)));
        var back=d.Value.Views[3];
        Assert.Equal(DrawingViewKind.Back,back.Kind);Assert.Equal(left.Id,back.ParentView);Assert.Equal((40d,10d),Size(back));Assert.Equal(Box(front).Top,Box(back).Top,9);
        // Refused, and nothing changes: beside a bottom view, and from a pictorial view.
        var before=d.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,bottom.Id,new(Box(bottom).Right+40,bottom.CenterMm.Y))));
        Assert.Same(before,d.Session.Snapshot);
        var pictorial=await d.AddView(DrawingViewKind.Isometric,new(240,60));before=d.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,pictorial.Id,new(280,60))));
        Assert.Same(before,d.Session.Snapshot);

        // Moving the front view takes its projected views along; an aligned view moves only along its row and keeps its parent's scale.
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.EditView(d.Id,front.Id,new(110,130),1));
        front=d.View(front.Id);left=d.View(left.Id);bottom=d.View(bottom.Id);back=d.View(back.Id);
        Assert.Equal(180,left.CenterMm.X,9);Assert.Equal(Box(front).Top,Box(left).Top,9);Assert.Equal(Box(front).Left,Box(bottom).Left,9);Assert.Equal(Box(front).Top,Box(back).Top,9);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.EditView(d.Id,left.Id,new(200,40),2));
        left=d.View(left.Id);Assert.Equal(200,left.CenterMm.X,9);Assert.Equal(Box(front).Top,Box(left).Top,9);Assert.Equal(front.Scale,left.Scale);
        await d.Session.UndoAsync();
        // A new scale of the front view is the scale of its projected views too, still in line.
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.EditView(d.Id,front.Id,front.CenterMm,2));
        front=d.View(front.Id);left=d.View(left.Id);bottom=d.View(bottom.Id);back=d.View(back.Id);
        Assert.All(new[]{left,bottom,back},v=>Assert.Equal(2,v.Scale));
        Assert.Equal(Box(front).Top,Box(left).Top,9);Assert.Equal(Box(front).Left,Box(bottom).Left,9);Assert.Equal(Box(front).Bottom,Box(back).Bottom,9);
    }

    [Fact]
    public async Task ASectionIsCutAlongTheLineDrawnOnItsParentAndSeenFromTheSideItIsPlacedOn()
    {
        await using var d=await Drawing.Create(Block);
        var front=await d.AddView(DrawingViewKind.Front,new(100,120));var b=Box(front);double middle=(b.Top+b.Bottom)/2;
        // A line across the front view half way up, the view placed above it: the cut is the plane z = 5, seen from above.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddCutView(d.Id,front.Id,DrawingViewKind.Section,new(b.Left-5,middle),new(b.Right+5,middle),new(100,60)));
        var section=d.Value.Views.Single(v=>v.Kind==DrawingViewKind.Section);
        Assert.Equal("A-A",section.Name);Assert.Equal(front.Id,section.ParentView);Assert.Null(section.StaleReason);Assert.Equal(front.Scale,section.Scale);
        Assert.Equal(new Vector3d(0,0,1),section.SectionNormal);Assert.Equal(5,section.SectionOffsetMm,9);Assert.Equal(new Point2d(100,60),section.CenterMm);
        Assert.Equal((40d,20d),Size(section));Assert.Contains(section.Strokes,s=>s.Kind==DrawingLineKind.SectionHatch);
        // The cutting line is drawn on the parent where it was drawn.
        var line=DrawingSectionLines.Line(front,section)!.Value;Assert.Equal(5,line.Start.Y,9);Assert.Equal(5,line.End.Y,9);
        // A second line, up the view 10 mm from its left end, the view placed to the right: B-B, the plane x = 10 seen from +x.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddCutView(d.Id,front.Id,DrawingViewKind.Section,new(b.Left+10,b.Top-5),new(b.Left+10,b.Bottom+5),new(200,120)));
        var second=d.Value.Views.Single(v=>v.Kind==DrawingViewKind.Section&&v.Id!=section.Id);
        Assert.Equal("B-B",second.Name);Assert.Equal(new Vector3d(1,0,0),second.SectionNormal);Assert.Equal(10,second.SectionOffsetMm,9);Assert.Equal((20d,10d),Size(second));
        // Each is one undo step.
        await d.Session.UndoAsync();Assert.Single(d.Value.Views,v=>v.Kind==DrawingViewKind.Section);

        // Refused, and nothing changes: a view placed on its line, a line of no length, a kind not cut from a line, a pictorial parent.
        var pictorial=await d.AddView(DrawingViewKind.Isometric,new(240,60));var before=d.Session.Snapshot;
        foreach(var refused in new[]{
            DrawingViewWorkflow.AddCutView(d.Id,front.Id,DrawingViewKind.Section,new(b.Left-5,middle),new(b.Right+5,middle),new(b.Right+30,middle)),
            DrawingViewWorkflow.AddCutView(d.Id,front.Id,DrawingViewKind.Section,new(b.Left,middle),new(b.Left,middle),new(100,60)),
            DrawingViewWorkflow.AddCutView(d.Id,front.Id,DrawingViewKind.Front,new(b.Left-5,middle),new(b.Right+5,middle),new(100,60)),
            DrawingViewWorkflow.AddCutView(d.Id,pictorial.Id,DrawingViewKind.Section,new(220,60),new(260,60),new(240,30))})
        {
            await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(refused));
            Assert.Same(before,d.Session.Snapshot);
        }
        Assert.Equal("B-B",DrawingSectionLines.NextName(d.Value));Assert.Equal("A",DrawingSectionLines.Letter("A-A"));Assert.Equal("Section 2",DrawingSectionLines.Letter("Section 2"));
    }

    [Fact]
    public async Task ASizeIsPickedOnTheLinesOfAViewOnlyWhereTheModelDrawsThemExactly()
    {
        await using var d=await Drawing.Create(Block);
        var front=await d.AddView(DrawingViewKind.Front,new(100,120));var b=Box(front);double middle=(b.Top+b.Bottom)/2;
        var cache=new DrawingDatumSlotCache();
        Task<DrawingSheetPick> Pick(Drawing on,Point2d at,DrawingMeasureKind kind=DrawingMeasureKind.Length)=>
            DrawingSheetPicks.PickAsync(on.Session.Snapshot,on.Kernel,on.Assets,on.Value,at,kind,cache,CancellationToken.None);
        // The two ends of the front view are the box's two end faces, seen edge-on.
        var left=await Pick(d,new(b.Left+.5,middle));var right=await Pick(d,new(b.Right-.5,middle));
        Assert.Equal(front.Id,left.ViewId);Assert.Equal(AssemblyDatumGeometry.PlaneFace,left.Datum.Geometry);Assert.Equal(AssemblyDatumGeometry.PlaneFace,right.Datum.Geometry);
        DrawingSheetPicks.CheckLength(d.Session.Snapshot,left.Datum,right.Datum);
        var size=new TechnicalDrawingDimension(Guid.NewGuid(),front.Id,DrawingMeasureKind.Length,left.Datum,right.Datum,new(100,140),0);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,size));
        Assert.Equal(40,d.Value.Dimensions.Single().Value,9);Assert.Null(d.Value.Dimensions.Single().StaleReason);
        // A length between an end face and the top face has no size square to both.
        var top=await Pick(d,new((b.Left+b.Right)/2,b.Top));
        Assert.Throws<CadValidationException>(()=>DrawingSheetPicks.CheckLength(d.Session.Snapshot,left.Datum,top.Datum));
        // Beside every line, and on a pictorial view: refused.
        await Assert.ThrowsAsync<CadValidationException>(()=>Pick(d,new(b.Left+10,middle)));
        var pictorial=await d.AddView(DrawingViewKind.Isometric,new(240,60));var p=Box(pictorial);
        await Assert.ThrowsAsync<CadValidationException>(()=>Pick(d,new(p.Left,(p.Top+p.Bottom)/2)));

        // A box turned 30° about z: its upright edges are drawn by no face seen edge-on, so they are refused, not guessed.
        await using var turned=await Drawing.Create(new BoxRecipe(40,20,10,new(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/6))));
        var slanted=await turned.AddView(DrawingViewKind.Front,new(100,120));var t=Box(slanted);
        await Assert.ThrowsAsync<CadValidationException>(()=>Pick(turned,new(t.Left,(t.Top+t.Bottom)/2)));
        Assert.Equal(AssemblyDatumGeometry.PlaneFace,(await Pick(turned,new((t.Left+t.Right)/2,t.Top))).Datum.Geometry);
    }

    [Fact]
    public async Task ThePartsListComesFromTheBillOfMaterialsAndTheBalloonsTakeTheirNumbersFromIt()
    {
        await using var d=await Drawing.Create(Block);
        var pin=DefinitionId.New();await d.Session.ExecuteAsync(ResourceCommands.AddPart(pin,"Pin"));
        await d.Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,30,RigidTransform3d.Translate(60,10,0)),"Pin",pin));
        // Without a view there is nothing to list.
        await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(d.Id,new(30,30))));
        var front=await d.AddView(DrawingViewKind.Front,new(150,110));
        // Automatic balloons take their numbers from the list, so they wait for it.
        await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(DrawingAutoBalloons.AutoBalloon(d.Id,front.Id)));
        await d.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(d.Id,new(30,30)));
        var sheet=d.Value;var bom=BillOfMaterials.Create(d.Session.Snapshot,false).Parts;
        Assert.Equal(bom.Select(p=>p.DefinitionId),sheet.PartsList.Select(r=>r.Definition));Assert.Equal([1,2],sheet.PartsList.Select(r=>r.ItemNumber));
        Assert.All(sheet.PartsList,r=>Assert.Equal(1,r.Quantity));Assert.Contains(sheet.PartsList,r=>r.Name=="Pin"&&r.Definition==pin);
        Assert.Equal(new Point2d(30,30),sheet.PartsTablePositionMm);Assert.Contains(DrawingPageLayout.Create(sheet,1,1).Labels,l=>l.Text=="Pin");
        // One balloon for each part the view draws, numbered from the list, outside the view.
        await d.Session.ExecuteAsync(DrawingAutoBalloons.AutoBalloon(d.Id,front.Id));
        sheet=d.Value;Assert.Equal(2,sheet.Balloons.Length);var box=Box(front);
        foreach(var balloon in sheet.Balloons)
        {
            Assert.Null(balloon.StaleReason);Assert.Equal(front.Id,balloon.ViewId);
            Assert.Equal(DrawingPartsLists.ItemNumber(sheet,balloon.Source.DefinitionId),balloon.ItemNumber);
            Assert.False(balloon.PositionMm.X>box.Left&&balloon.PositionMm.X<box.Right&&balloon.PositionMm.Y>box.Top&&balloon.PositionMm.Y<box.Bottom);
        }
        Assert.Equal([1,2],sheet.Balloons.Select(b=>b.ItemNumber).Order());
        // Again: every part already has one.
        var before=d.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>d.Session.ExecuteAsync(DrawingAutoBalloons.AutoBalloon(d.Id,front.Id)));Assert.Same(before,d.Session.Snapshot);
        // A part not on the list has no number; a renamed part is renamed in the list.
        Assert.Throws<CadValidationException>(()=>DrawingPartsLists.ItemNumber(sheet,DefinitionId.New()));
        await d.Session.ExecuteAsync(ResourceCommands.RenamePart(pin,"Dowel"));
        Assert.Contains(d.Value.PartsList,r=>r.Name=="Dowel"&&r.Definition==pin);
        // A balloon on a part the list no longer holds keeps a number after the list's and is marked stale.
        sheet=d.Value;var fewer=DrawingPartsLists.With(sheet,[sheet.PartsList.Single(r=>r.Definition!=pin) with{ItemNumber=1}]);
        var left=fewer.Balloons.Single(b=>b.Source.DefinitionId==pin);Assert.Equal(2,left.ItemNumber);Assert.NotNull(left.StaleReason);
        Assert.Equal(1,fewer.Balloons.Single(b=>b.Source.DefinitionId!=pin).ItemNumber);fewer.Validate(d.Session.Snapshot.Id);
        // Removing the table removes the list; undo brings both back.
        await d.Session.ExecuteAsync(DrawingAnnotationCommands.SetPartsTable(d.Id,null));Assert.Empty(d.Value.PartsList);Assert.Null(d.Value.PartsTablePositionMm);
        await d.Session.UndoAsync();Assert.Equal(2,d.Value.PartsList.Length);
    }

    [Fact]
    public async Task AlignedViewsAndThePartsListAreKeptUnderTheirCapabilityAndAFileWithoutThemReadsAsBefore()
    {
        await using var d=await Drawing.Create(Block);
        var front=await d.AddView(DrawingViewKind.Front,new(100,110));
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        // Without the new data the file is written as before, and read with none of it.
        var plain=files.PathFor("plain.cadoryx");await d.Session.SaveAsync(storage,plain);
        var manifest=CadoryxArchive.Manifest(plain);
        Assert.DoesNotContain(DrawingWorkflowSection.Capability,manifest.RequiredCapabilities);Assert.DoesNotContain(ExtendedModelingCapability.ProjectedViews,manifest.RequiredCapabilities);
        Assert.DoesNotContain(manifest.Sections,s=>s.Kind==DrawingWorkflowSection.Kind);Assert.NotEqual(ExtendedModelingCapability.DrawingWorkflowVersion,manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(plain,d.Assets))
        {var read=loaded.Snapshot.DrawingSheets[d.Id];Assert.Empty(read.PartsList);Assert.False(Assert.Single(read.Views).AlignedToParent);}

        // A left view lined up with the front and a parts list: declared, required, and read back as they were.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddProjectedView(d.Id,front.Id,new(170,111)));
        await d.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(d.Id,new(30,30)));
        var sheet=d.Value;var path=files.PathFor("workflow.cadoryx");await d.Session.SaveAsync(storage,path);
        manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(DrawingWorkflowSection.Capability,manifest.RequiredCapabilities);Assert.Contains(ExtendedModelingCapability.ProjectedViews,manifest.RequiredCapabilities);
        Assert.True(manifest.Sections.Single(s=>s.Kind==DrawingWorkflowSection.Kind).Required);Assert.Equal("0.7.24",manifest.ApplicationVersion);
        Assert.Equal(CadDocumentStorage.NewestWriterVersion,manifest.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(path,d.Assets))
        {
            var read=loaded.Snapshot.DrawingSheets[d.Id];
            Assert.Equal(sheet.Views.Select(v=>(v.Id,v.Kind,v.AlignedToParent,v.ParentView,v.CenterMm,v.Scale)),read.Views.Select(v=>(v.Id,v.Kind,v.AlignedToParent,v.ParentView,v.CenterMm,v.Scale)));
            Assert.Equal(sheet.PartsList.ToArray(),read.PartsList.ToArray());Assert.Equal(sheet.PartsTablePositionMm,read.PartsTablePositionMm);
            Assert.Equal(DrawingPageLayout.Create(sheet,1,1).Lines.ToArray(),DrawingPageLayout.Create(read,1,1).Lines.ToArray());
        }

        // Refused before anything is published: a declaration taken away or added, a partition of another version, rows that refer to a missing view.
        string Copy(string name,Action<string> edit){var copy=files.PathFor(name);File.Copy(path,copy);edit(copy);return copy;}
        var broken=new[]
        {
            Copy("undeclared.cadoryx",p=>CadoryxArchive.RewriteManifest(p,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(DrawingWorkflowSection.Capability)})),
            Copy("no-projected.cadoryx",p=>CadoryxArchive.RewriteManifest(p,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.ProjectedViews)})),
            Copy("optional.cadoryx",p=>CadoryxArchive.RewriteManifest(p,m=>m with{Sections=m.Sections.Select(s=>s.Kind==DrawingWorkflowSection.Kind?s with{Required=false}:s).ToImmutableArray()})),
            Copy("missing-view.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingWorkflowSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]![0]!["alignedViews"]![0]=Guid.NewGuid().ToString()))),
            Copy("numbering.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingWorkflowSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]![0]!["parts"]![0]!["item"]=2))),
            Copy("empty.cadoryx",p=>CadoryxArchive.RewriteSection(p,DrawingWorkflowSection.Kind,bytes=>Edit(bytes,n=>n["sheets"]=new JsonArray())))
        };
        Assert.Equal(2,(int)JsonNode.Parse(ReadSection(broken[^2],DrawingWorkflowSection.Kind))!["sheets"]![0]!["parts"]![0]!["item"]!);
        foreach(var file in broken)
        {
            int assets=d.Assets.Count;
            await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(file,d.Assets));Assert.Equal(assets,d.Assets.Count);
        }
        // A partition of a later version is not read: the file is newer than this reader.
        var later=Copy("version.cadoryx",p=>CadoryxArchive.RewriteManifest(p,m=>m with{Sections=m.Sections.Select(s=>s.Kind==DrawingWorkflowSection.Kind?s with{SchemaVersion=2}:s).ToImmutableArray()}));
        await Assert.ThrowsAsync<NotSupportedException>(()=>storage.LoadAsync(later,d.Assets));
    }

    private static byte[] Edit(byte[] json,Action<JsonNode> edit){var node=JsonNode.Parse(json)!;edit(node);return Encoding.UTF8.GetBytes(node.ToJsonString());}
    private static byte[] ReadSection(string path,string kind)
    {
        using var zip=System.IO.Compression.ZipFile.OpenRead(path);var entry=CadoryxArchive.ReadManifest(zip).Sections.Single(s=>s.Kind==kind);
        using var input=zip.GetEntry(entry.Path)!.Open();using var copy=new MemoryStream();input.CopyTo(copy);return copy.ToArray();
    }
}
