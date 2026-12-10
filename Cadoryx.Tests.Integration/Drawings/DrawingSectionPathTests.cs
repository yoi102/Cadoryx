using System.Globalization;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): stepped and aligned sections, cut along a line of several segments
/// drawn on their parent, through the commands both drawing windows run. A stepped section cuts each cutting segment on its own
/// plane and draws them as one, with no line where the plane steps through material (ISO 128-44, ASME Y14.3); an aligned section
/// turns the cut of its second segment about the centre into the plane of the first, so it is drawn, and measured, true size.
/// </summary>
public sealed class DrawingSectionPathTests
{
    private sealed class Drawing:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public Guid Id {get;private set;}
        public TechnicalDrawingSheet Value=>Session.Snapshot.DrawingSheets[Id];
        /// <summary>The part, with round holes drilled through it (along z), on an empty sheet.</summary>
        public static async Task<Drawing> Create(GeometryRecipe recipe,params (double X,double Y,double Radius)[] holes)
        {
            var d=new Drawing();d.Session=new(DocumentSnapshot.Create("Section paths"),d.Assets,d.Kernel,new InlineSessionDispatcher());
            await d.Session.ExecuteAsync(new AddBodyCommand(recipe,"Plate"));
            var part=d.Session.Snapshot.Bodies.Values.Single().PartId;
            for(int i=0;i<holes.Length;i++)
            {
                var plate=d.Session.Snapshot.Bodies.Values.Single(b=>b.PartId==part);
                await d.Session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(holes[i].Radius,30,RigidTransform3d.Translate(holes[i].X,holes[i].Y,-10)),"Drill "+i,part));
                var drill=d.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Drill "+i);
                await d.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[plate.Id,drill.Id]));
            }
            var sheet=DrawingSheetTemplate.Create("Sheet",DrawingStandard.ISO,DrawingPaperFormat.A3);d.Id=sheet.Id;
            await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            return d;
        }
        public async Task<TechnicalDrawingView> AddView(DrawingViewKind kind,Point2d at,double scale=1)
        {
            var id=Guid.NewGuid();await Session.ExecuteAsync(TechnicalDrawingCommands.AddView(Id,id,kind.ToString(),kind,at,scale));
            return View(id);
        }
        public TechnicalDrawingView View(Guid id)=>Value.Views.Single(v=>v.Id==id);
        public TechnicalDrawingView Section=>Value.Views.Single(v=>v.Kind==DrawingViewKind.Section);
        public Task<DrawingSheetPick> Pick(Point2d at,DrawingMeasureKind kind,DrawingDatumSlotCache cache)=>
            DrawingSheetPicks.PickAsync(Session.Snapshot,Kernel,Assets,Value,at,kind,cache,CancellationToken.None);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    private static readonly BoxRecipe Plate=new(60,40,10,RigidTransform3d.Identity);

    /// <summary>The page point where a view draws a model point.</summary>
    private static Point2d Page(TechnicalDrawingView view,double x,double y,double z=0)=>
        DrawingViewMap.Create(view)!.ToPage(DrawingProjectionAxes.Of(view).Project(new(x,y,z)));
    private static Point2d[] Corners(TechnicalDrawingView view,params (double X,double Y)[] corners)=>[..corners.Select(c=>Page(view,c.X,c.Y))];
    /// <summary>The model millimetres a view draws, across and up.</summary>
    private static (double Width,double Height) Size(TechnicalDrawingView view)
    {
        var map=DrawingViewMap.Create(view)!;
        return(Math.Round(map.Maximum.X-map.Minimum.X,6),Math.Round(map.Maximum.Y-map.Minimum.Y,6));
    }
    /// <summary>The drawn (not hatched) straight pieces of a view, in its projection coordinates.</summary>
    private static IEnumerable<(Point2d A,Point2d B)> Edges(TechnicalDrawingView view)=>
        view.Strokes.Where(s=>s.Kind!=DrawingLineKind.SectionHatch&&!s.Hidden).SelectMany(s=>
            Enumerable.Range(1,s.Points.Length-(s.Closed?0:1)).Select(i=>(s.Points[i-1],s.Points[i%s.Points.Length])));
    /// <summary>Whether a line runs up the section at <paramref name="x"/> through the middle of the part's thickness (z = 5).</summary>
    private static bool Upright(TechnicalDrawingView view,double x)=>
        Edges(view).Any(e=>Math.Abs(e.A.X-x)<1e-5&&Math.Abs(e.B.X-x)<1e-5&&Math.Min(e.A.Y,e.B.Y)<5&&Math.Max(e.A.Y,e.B.Y)>5);
    private static (Point2d A,Point2d B)[] Hatches(TechnicalDrawingView view)=>
        [..view.Strokes.Where(s=>s.Kind==DrawingLineKind.SectionHatch).Select(s=>(s.Points[0],s.Points[^1]))];
    /// <summary>Whether a hatch line reaches into the open stretch between <paramref name="from"/> and <paramref name="to"/>.</summary>
    private static bool Into((Point2d A,Point2d B) hatch,double from,double to)=>Math.Max(hatch.A.X,hatch.B.X)>from+1e-6&&Math.Min(hatch.A.X,hatch.B.X)<to-1e-6;
    private static bool Within((Point2d A,Point2d B) hatch,double from,double to)=>Math.Min(hatch.A.X,hatch.B.X)>=from-1e-6&&Math.Max(hatch.A.X,hatch.B.X)<=to+1e-6;
    private static async Task Refused(Drawing d,ICadDocumentCommand command,string key)
    {
        var before=d.Session.Snapshot;
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>d.Session.ExecuteAsync(command));
        Assert.Equal(key,(error.Data[CadMessage.DataKey] as CadMessage)?.Key);
        Assert.Same(before,d.Session.Snapshot);
    }

    [Fact]
    public async Task ASteppedSectionCutsEachSegmentOnItsOwnPlaneAndDrawsNoLineWhereThePlaneSteps()
    {
        // A plate 60 × 40 × 10 with a ⌀8 hole on each cutting plane: at (15, 10) and at (45, 30).
        await using var d=await Drawing.Create(Plate,(15,10,4),(45,30,4));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        // Cut along y = 10, step at x = 30 to y = 30, cut on; placed below the top view, the section is seen from -y.
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-5,10),(30,10),(30,30),(65,30)),new(120,190)));
        var section=d.Section;
        Assert.Equal("A-A",section.Name);Assert.Equal(top.Id,section.ParentView);Assert.Null(section.StaleReason);
        Assert.Equal(new Point2d(120,190),section.CenterMm);Assert.Equal(top.Scale,section.Scale);
        var path=section.SectionPath!;Assert.Equal(DrawingSectionPathKind.Stepped,path.Kind);Assert.Equal(Vector3d.UnitZ,path.Direction);Assert.Equal(4,path.Points.Length);
        Assert.Equal(new Vector3d(0,-1,0),section.SectionNormal);Assert.Equal(-10,section.SectionOffsetMm,9);
        Assert.Equal((60d,10d),Size(section));
        // Both holes are cut, each on its own plane, and the plate's two ends drawn; where the plane steps inside the plate, no line.
        foreach(double x in new[]{0,11,19,41,49,60})Assert.True(Upright(section,x),FormattableString.Invariant($"a line at x = {x}"));
        Assert.False(Upright(section,30));
        // The three pieces of plate are hatched, the holes are not.
        var hatches=Hatches(section);
        foreach(var (from,to) in new[]{(0d,11d),(19d,41d),(49d,60d)})Assert.Contains(hatches,h=>Within(h,from,to));
        Assert.DoesNotContain(hatches,h=>Into(h,11,19)||Into(h,41,49));
        // The piece between the holes is one region, hatched straight across the step.
        Assert.Contains(hatches,h=>Within(h,19,41)&&Math.Min(h.A.X,h.B.X)<30&&Math.Max(h.A.X,h.B.X)>30);
        // A straight section along y = 10 does not reach the second hole: that is what the step is for.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddCutView(d.Id,top.Id,DrawingViewKind.Section,Page(top,-5,10),Page(top,65,10),new(260,190)));
        var straight=d.Value.Views.Single(v=>v.Kind==DrawingViewKind.Section&&v.Id!=section.Id);
        Assert.Equal("B-B",straight.Name);Assert.Null(straight.SectionPath);Assert.True(Upright(straight,11));Assert.False(Upright(straight,41));
        // Each is one undo step.
        await d.Session.UndoAsync();await d.Session.UndoAsync();Assert.DoesNotContain(d.Value.Views,v=>v.Kind==DrawingViewKind.Section);
    }

    [Fact]
    public async Task ASteppedSectionHatchesEachCutRegionByItsMaterial()
    {
        // Two blocks side by side, the left one of steel; the line steps at x = 45, inside the right one.
        await using var d=await Drawing.Create(new BoxRecipe(30,40,10,RigidTransform3d.Identity));
        var steel=new CadMaterial(MaterialId.New(),"Steel",7.85e-6);
        await d.Session.ExecuteAsync(ResourceCommands.AddMaterial(steel));
        var left=d.Session.Snapshot.Bodies.Values.Single();
        await d.Session.ExecuteAsync(DocumentEdits.SetBodyProperties(left.Id,left.Name,left.Appearance,left.IsVisible,left.LayerId,steel.Id));
        await d.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(30,40,10,RigidTransform3d.Translate(30,0,0)),"Right"));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-5,10),(45,10),(45,30),(65,30)),new(120,190)));
        var section=d.Section;
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.SetSectionHatching(d.Id,section.Id,new(new(30,2),false){Materials=[new(steel.Id,new(0,4))]}));
        section=d.View(section.Id);Assert.Null(section.StaleReason);
        // The steel is hatched level, every 4 mm on paper; the other block at 30°, every 2 mm, on both of its planes.
        var hatches=Hatches(section);Assert.Contains(hatches,h=>Within(h,0,30));Assert.Contains(hatches,h=>Within(h,30,45));Assert.Contains(hatches,h=>Within(h,45,60));
        foreach(var (a,b) in hatches)
        {
            if(Math.Max(a.X,b.X)<=30+1e-6)
            {
                Assert.InRange(Math.Abs(b.Y-a.Y),0,1e-8);double grid=a.Y*section.Scale/4;Assert.InRange(Math.Abs(grid-Math.Round(grid)),0,1e-8);
            }
            else
            {
                Assert.True(Math.Min(a.X,b.X)>=30-1e-6);Assert.InRange(Math.Abs((b.Y-a.Y)-Math.Tan(Math.PI/6)*(b.X-a.X)),0,1e-8);
                double grid=(-a.X*.5+a.Y*Math.Sqrt(.75))*section.Scale/2;Assert.InRange(Math.Abs(grid-Math.Round(grid)),0,1e-8);
            }
        }
        // The blocks meet at x = 30; the right block's step at x = 45 draws nothing.
        Assert.True(Upright(section,30));Assert.False(Upright(section,45));Assert.Equal((60d,10d),Size(section));
    }

    [Fact]
    public async Task AnAlignedSectionTurnsItsSecondSegmentIntoThePlaneOfTheFirstSoItIsDrawnAndMeasuredTrueSize()
    {
        // A disc ⌀60 × 10 with two ⌀6 holes on a 40 mm circle, 120° apart: at 0° and at 120°.
        double c=20*Math.Cos(2*Math.PI/3),s=20*Math.Sin(2*Math.PI/3);
        await using var d=await Drawing.Create(new CylinderRecipe(30,10,RigidTransform3d.Identity),(20,0,3),(c,s,3));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        // From beyond the rim at 0° to the centre, then out through the second hole; placed below, seen from -y.
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Aligned,
            Corners(top,(40,0),(0,0),(2*c,2*s)),new(120,200)));
        var section=d.Section;Assert.Null(section.StaleReason);
        Assert.Equal(DrawingSectionPathKind.Aligned,section.SectionPath!.Kind);Assert.Equal(new Vector3d(0,-1,0),section.SectionNormal);Assert.Equal(0,section.SectionOffsetMm,9);
        var turn=DrawingSectionPaths.TurnOf(section)!.Value;Assert.Equal(Math.PI/3,turn.AngleRad,9);
        // The whole width of the disc; the second hole drawn 20 mm left of the centre, ⌀6, as the first is 20 mm right; no line at the bend.
        Assert.Equal((60d,10d),Size(section));
        foreach(double x in new[]{-30,-23,-17,17,23,30})Assert.True(Upright(section,x),FormattableString.Invariant($"a line at x = {x}"));
        foreach(double x in new[]{0,-13,-7})Assert.False(Upright(section,x),FormattableString.Invariant($"no line at x = {x}"));
        // The two parts are one region, hatched straight across the bend.
        var hatches=Hatches(section);Assert.Contains(hatches,h=>Within(h,-17,17)&&Math.Min(h.A.X,h.B.X)<0&&Math.Max(h.A.X,h.B.X)>0);
        Assert.DoesNotContain(hatches,h=>Into(h,-23,-17)||Into(h,17,23));
        Assert.True(DrawingSectionPaths.IsTurned(section,new(c,s,5)));Assert.False(DrawingSectionPaths.IsTurned(section,new(20,0,5)));

        // Sizes picked on the section are measured where it draws them: the holes 40 mm apart, not the 34.64 mm between them in the part.
        var cache=new DrawingDatumSlotCache();
        var kept=await d.Pick(Page(section,17,0,5),DrawingMeasureKind.Length,cache);var turned=await d.Pick(Page(section,-17,0,5),DrawingMeasureKind.Length,cache);
        Assert.Equal(AssemblyDatumGeometry.CylinderFace,kept.Datum.Geometry);Assert.Equal(AssemblyDatumGeometry.CylinderFace,turned.Datum.Geometry);
        Assert.Equal(DrawingTurnSide.Turned,DrawingSectionPaths.Side(turn,turned.Datum,RigidTransform3d.Identity));
        DrawingSheetPicks.CheckLength(d.Session.Snapshot,kept.Datum,turned.Datum,d.Value,section.Id);
        var length=new TechnicalDrawingDimension(Guid.NewGuid(),section.Id,DrawingMeasureKind.Length,kept.Datum,turned.Datum,new(120,220),0);
        var across=new TechnicalDrawingDimension(Guid.NewGuid(),section.Id,DrawingMeasureKind.Horizontal,kept.Datum,turned.Datum,new(120,230),0);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,length));
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,across));
        Assert.All(d.Value.Dimensions,size=>{Assert.Null(size.StaleReason);Assert.Equal(40,size.Value,6);});
        var diameter=await d.Pick(Page(section,-23,0,5),DrawingMeasureKind.Diameter,cache);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,new(Guid.NewGuid(),section.Id,DrawingMeasureKind.Diameter,diameter.Datum,null,new(80,215),0)));
        Assert.Equal(6,d.Value.Dimensions[^1].Value,6);
        // The same holes in the top view are where the part has them.
        var plain=new TechnicalDrawingDimension(Guid.NewGuid(),top.Id,DrawingMeasureKind.Length,kept.Datum,turned.Datum,new(200,60),0);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,plain));
        Assert.Equal(Math.Sqrt(1200),d.Value.Dimensions.Single(x=>x.Id==plain.Id).Value,6);
    }

    [Fact]
    public async Task ACuttingLineIsDrawnAgainInPlaceKeepingTheSectionItsNameItsPlaceAndItsSizes()
    {
        await using var d=await Drawing.Create(Plate,(15,10,4),(45,30,4));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        // A straight section first, as before: along y = 10, through the first hole only.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddCutView(d.Id,top.Id,DrawingViewKind.Section,Page(top,-5,10),Page(top,65,10),new(120,190)));
        var straight=d.Section;Assert.Null(straight.SectionPath);Assert.False(Upright(straight,41));
        // A size between the plate's two ends, picked on it.
        var cache=new DrawingDatumSlotCache();
        var left=await d.Pick(Page(straight,0,0,5),DrawingMeasureKind.Horizontal,cache);var right=await d.Pick(Page(straight,60,0,5),DrawingMeasureKind.Horizontal,cache);
        await d.Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(d.Id,new(Guid.NewGuid(),straight.Id,DrawingMeasureKind.Horizontal,left.Datum,right.Datum,new(120,215),0)));
        Assert.Equal(60,d.Value.Dimensions.Single().Value,9);
        // Drawn again stepped: the same section, through both holes now.
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.RedrawLine(d.Id,straight.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-5,10),(30,10),(30,30),(65,30)),new(120,190)));
        var stepped=d.View(straight.Id);Assert.Single(d.Value.Views,v=>v.Kind==DrawingViewKind.Section);
        Assert.Equal((straight.Name,straight.CenterMm,straight.Scale),(stepped.Name,stepped.CenterMm,stepped.Scale));Assert.Null(stepped.StaleReason);
        Assert.Equal(DrawingSectionPathKind.Stepped,stepped.SectionPath!.Kind);Assert.True(Upright(stepped,41));Assert.True(Upright(stepped,11));
        var size=d.Value.Dimensions.Single();Assert.Null(size.StaleReason);Assert.Equal(60,size.Value,9);
        // Undo goes back to the straight line.
        await d.Session.UndoAsync();Assert.Null(d.View(straight.Id).SectionPath);Assert.False(Upright(d.View(straight.Id),41));
        await d.Session.RedoAsync();Assert.NotNull(d.View(straight.Id).SectionPath);
        // Drawn straight again, along y = 30: an ordinary section once more.
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.RedrawLine(d.Id,straight.Id,null,[Page(top,-5,30),Page(top,65,30)],new(120,190)));
        var again=d.View(straight.Id);Assert.Null(again.SectionPath);Assert.Equal(-30,again.SectionOffsetMm,9);Assert.Equal(new Vector3d(0,-1,0),again.SectionNormal);
        Assert.True(Upright(again,41));Assert.False(Upright(again,11));Assert.NotNull(DrawingSectionLines.Line(top,again));
        Assert.Equal(60,d.Value.Dimensions.Single().Value,9);
        // Only a section has a cutting line; a straight line has two ends.
        await Refused(d,DrawingSectionPathCommands.RedrawLine(d.Id,top.Id,null,[Page(top,-5,30),Page(top,65,30)],new(120,190)),"Commands.RedrawLineNeedsSection");
        await Refused(d,DrawingSectionPathCommands.RedrawLine(d.Id,straight.Id,null,Corners(top,(-5,10),(30,10),(30,30)),new(120,190)),"Commands.StraightSectionTwoPoints");
    }

    [Fact]
    public async Task ALineThatCannotCutExactlyIsRefusedWithItsReason()
    {
        await using var d=await Drawing.Create(Plate);
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));var below=new Point2d(120,190);
        ICadDocumentCommand Line(DrawingSectionPathKind kind,params (double X,double Y)[] corners)=>
            DrawingSectionPathCommands.AddSection(d.Id,top.Id,kind,Corners(top,corners),below);
        const DrawingSectionPathKind stepped=DrawingSectionPathKind.Stepped,aligned=DrawingSectionPathKind.Aligned;
        // A cutting segment beside the part, steps that fold back or are not square, a line ending on a step.
        await Refused(d,Line(stepped,(-5,10),(30,10),(30,50),(65,50)),"Kernel.SectionPathSegmentMissesPart");
        await Refused(d,Line(stepped,(-5,10),(30,10),(30,30),(10,30)),"Db.SectionPathFoldsBack");
        await Refused(d,Line(stepped,(-5,10),(30,10),(35,30),(65,30)),"Db.SectionPathStepNotSquare");
        await Refused(d,Line(stepped,(-5,10),(30,10),(30,30),(65,31)),"Db.SectionPathStepNotSquare");
        await Refused(d,Line(stepped,(-5,10),(30,10),(30,30)),"Db.SectionPathSteppedShape");
        await Refused(d,Line(stepped,(-5,10),(30,10),(30,10),(65,10)),"Db.SectionPathSegmentTooShort");
        // An aligned line straight on (0° of turn) or back along its first segment (180°), or of three segments.
        await Refused(d,Line(aligned,(65,20),(30,20),(-5,20)),"Db.SectionPathAlignedAngle");
        await Refused(d,Line(aligned,(65,20),(30,20),(50,20)),"Db.SectionPathAlignedAngle");
        await Refused(d,Line(aligned,(65,20),(30,20),(30,45),(0,45)),"Db.SectionPathAlignedShape");
        // A view placed on the line of the first segment has no side to be seen from.
        await Refused(d,DrawingSectionPathCommands.AddSection(d.Id,top.Id,stepped,Corners(top,(-5,10),(30,10),(30,30),(65,30)),Page(top,100,10)),"Commands.CutViewPlaceBeside");
        // The windows check a line before the click that places it, so a refused line stays to be corrected.
        var error=Assert.Throws<CadValidationException>(()=>DrawingSectionPathCommands.CheckLine(top,stepped,Corners(top,(-5,10),(30,10),(30,30),(10,30)),below));
        Assert.Equal("Db.SectionPathFoldsBack",(error.Data[CadMessage.DataKey] as CadMessage)?.Key);
        DrawingSectionPathCommands.CheckLine(top,stepped,Corners(top,(-5,10),(30,10),(30,30),(65,30)),below);
        DrawingSectionPathCommands.CheckLine(top,aligned,Corners(top,(65,20),(30,20),(30,45)),below);
        Assert.DoesNotContain(d.Value.Views,v=>v.Kind==DrawingViewKind.Section);
    }

    [Fact]
    public async Task ASteppedSectionFollowsTheModelAndIsMarkedStaleWhenASegmentNoLongerCutsIt()
    {
        await using var d=await Drawing.Create(Plate);
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-5,10),(30,10),(30,30),(65,30)),new(120,190)));
        var id=d.Section.Id;Assert.Equal((60d,10d),Size(d.Section));Assert.False(Upright(d.Section,30));
        var feature=Assert.Single(d.Session.Snapshot.Features.Values);
        await d.Session.ExecuteAsync(new RecomputeCommand(feature.Id,new BoxRecipe(70,40,12,RigidTransform3d.Identity)));
        var section=d.View(id);Assert.Null(section.StaleReason);Assert.Equal((70d,12d),Size(section));
        Assert.Equal(d.Session.Snapshot.Bodies[feature.OutputBodyId].Geometry.Revision,section.Sources[0].Revision);
        // The second cutting segment no longer meets the part: the section keeps its lines and says why.
        await d.Session.ExecuteAsync(new RecomputeCommand(feature.Id,new BoxRecipe(70,20,12,RigidTransform3d.Identity)));
        section=d.View(id);Assert.NotNull(section.StaleReason);Assert.Contains("Segment 3 of the cutting line misses the part.",section.StaleReason);
        Assert.Equal((70d,12d),Size(section));
        await d.Session.UndoAsync();Assert.Null(d.View(id).StaleReason);
    }

    [Fact]
    public async Task AFileKeepsTheCuttingLinesAndOnlyAFileWithOneDeclaresThem()
    {
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        await using var d=await Drawing.Create(Plate,(15,10,4),(45,30,4));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        // A straight section only: written as before this version.
        await d.Session.ExecuteAsync(DrawingViewWorkflow.AddCutView(d.Id,top.Id,DrawingViewKind.Section,Page(top,-5,20),Page(top,65,20),new(260,40)));
        var plainPath=files.PathFor("straight.cadoryx");await d.Session.SaveAsync(storage,plainPath);var plain=CadoryxArchive.Manifest(plainPath);
        Assert.DoesNotContain(DrawingSectionPathCapability.Name,plain.RequiredCapabilities);Assert.NotEqual(ExtendedModelingCapability.DrawingDataVersion,plain.ApplicationVersion);
        using(var loaded=await storage.LoadAsync(plainPath,d.Assets))Assert.All(loaded.Snapshot.DrawingSheets[d.Id].Views,v=>Assert.Null(v.SectionPath));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-5,10),(30,10),(30,30),(65,30)),new(120,190)));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Aligned,
            Corners(top,(65,20),(30,20),(30,45)),new(260,190)));
        var path=files.PathFor("paths.cadoryx");await d.Session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(DrawingSectionPathCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.DrawingDataVersion,manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        using(var loaded=await storage.LoadAsync(path,new MemoryAssetStore()))
            foreach(var view in d.Value.Views)
            {
                var read=loaded.Snapshot.DrawingSheets[d.Id].Views.Single(v=>v.Id==view.Id);
                Assert.Equal(view.SectionPath,read.SectionPath);Assert.Equal(view.SectionNormal,read.SectionNormal);Assert.Equal(view.SectionOffsetMm,read.SectionOffsetMm);
                Assert.Equal(view.Strokes.Length,read.Strokes.Length);Assert.Equal(view.Name,read.Name);
            }
        Assert.Equal(3,d.Value.Views.Count(v=>v.Kind==DrawingViewKind.Section));
        // What the file holds and what it declares must agree: either one alone is refused.
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(DrawingSectionPathCapability.Name)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,d.Assets));
        CadoryxArchive.RewriteManifest(plainPath,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add(DrawingSectionPathCapability.Name)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(plainPath,d.Assets));
    }

    [Fact]
    public async Task TheCuttingLineIsThickAtItsEndsAndBendsWithArrowsAndLettersOnThePagePdfDxfAndDwg()
    {
        using var files=new TestFiles();
        double c=20*Math.Cos(2*Math.PI/3),s=20*Math.Sin(2*Math.PI/3);
        await using var d=await Drawing.Create(new CylinderRecipe(30,10,RigidTransform3d.Identity),(20,0,3),(c,s,3));
        var top=await d.AddView(DrawingViewKind.Top,new(120,90));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Stepped,
            Corners(top,(-40,-10),(-5,-10),(-5,10),(40,10)),new(120,200)));
        await d.Session.ExecuteAsync(DrawingSectionPathCommands.AddSection(d.Id,top.Id,DrawingSectionPathKind.Aligned,
            Corners(top,(40,0),(0,0),(2*c,2*s)),new(260,200)));
        var sheet=d.Value;var stepped=sheet.Views.Single(v=>v.Name=="A-A");var aligned=sheet.Views.Single(v=>v.Name=="B-B");
        Assert.All(sheet.Views,v=>Assert.Null(v.StaleReason));
        var layout=DrawingPageLayout.Create(sheet,1,1);var map=DrawingViewMap.Create(top)!;
        foreach(var section in new[]{stepped,aligned})
        {
            var line=DrawingSectionPaths.Line(top,section)!.Value;var page=line.Points.Select(map.ToPage).ToArray();
            Assert.Equal(section.SectionPath!.Points.Length,page.Length);
            static bool Near(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<1e-6;
            // A thin chain line along every segment.
            for(int i=1;i<page.Length;i++)Assert.Contains(layout.Lines,l=>l.Centre&&l.WidthMm==.18&&Near(l.A,page[i-1])&&Near(l.B,page[i]));
            // Thick along both segments at every bend, and at both ends.
            for(int i=1;i<page.Length-1;i++)Assert.Equal(2,layout.Lines.Count(l=>!l.Centre&&l.WidthMm==.5&&Near(l.A,page[i])));
            foreach(var end in new[]{page[0],page[^1]})
            {
                Assert.Single(layout.Lines,l=>!l.Centre&&l.WidthMm==.5&&Near(l.A,end));
                // An arrow square to its end segment, the way the section is seen.
                var shaft=Assert.Single(layout.Lines,l=>l.WidthMm==.25&&Near(l.A,end));
                var inner=end==page[0]?page[1]:page[^2];
                double sx=shaft.B.X-shaft.A.X,sy=shaft.B.Y-shaft.A.Y,ex=inner.X-end.X,ey=inner.Y-end.Y;
                Assert.InRange(Math.Abs(sx*ex+sy*ey)/(double.Hypot(sx,sy)*double.Hypot(ex,ey)),0,1e-9);
            }
            Assert.Equal(2,layout.Labels.Count(l=>l.Text==DrawingSectionLines.Letter(section.Name)));
        }
        // Both sections are seen from -y: on the page (y down) the arrows at the stepped line's ends point up.
        var stepLine=DrawingSectionPaths.Line(top,stepped)!.Value;var first=map.ToPage(stepLine.Points[0]);
        var arrow=layout.Lines.Single(l=>l.WidthMm==.25&&double.Hypot(l.A.X-first.X,l.A.Y-first.Y)<1e-6);Assert.True(arrow.B.Y<arrow.A.Y);
        // The aligned line's last arrow is square to its second segment: turned back with it.
        var alignedLine=DrawingSectionPaths.Line(top,aligned)!.Value;
        Assert.InRange(Math.Abs(alignedLine.LastSight.X*(alignedLine.Points[2].X-alignedLine.Points[1].X)+alignedLine.LastSight.Y*(alignedLine.Points[2].Y-alignedLine.Points[1].Y)),0,1e-9);

        // PDF, R12 DXF and DWG are drawn from the same page: every line and both letters.
        var pdf=files.PathFor("paths.pdf");TechnicalDrawingPdf.Write(d.Session.Snapshot,pdf);Assert.True(new FileInfo(pdf).Length>1000);
        var dxf=TechnicalDrawingDxf.Create(d.Session.Snapshot);
        string N(double value)=>value.ToString("0.######",CultureInfo.InvariantCulture);
        foreach(var bend in DrawingSectionPaths.Line(top,stepped)!.Value.Points.Skip(1).SkipLast(1).Select(map.ToPage))
            Assert.Contains($"10\r\n{N(bend.X)}\r\n20\r\n{N(layout.HeightMm-bend.Y)}\r\n30\r\n0\r\n",dxf);
        Assert.Equal(2,dxf.Split("\r\n1\r\nA\r\n").Length-1);Assert.Equal(2,dxf.Split("\r\n1\r\nB\r\n").Length-1);
        var dwg=files.PathFor("paths.dwg");TechnicalDrawingDwg.Write(d.Session.Snapshot,dwg);
        using var stream=File.OpenRead(dwg);var document=DwgReader.Read(stream);
        Assert.Equal(layout.Lines.Length,document.Entities.OfType<Line>().Count());
        Assert.Equal(2,document.Entities.OfType<TextEntity>().Count(t=>t.Value=="A"));Assert.Equal(2,document.Entities.OfType<TextEntity>().Count(t=>t.Value=="B"));
    }
}
