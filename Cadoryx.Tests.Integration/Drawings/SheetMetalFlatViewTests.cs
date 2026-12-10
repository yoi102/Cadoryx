using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeFixtures;
using Cadoryx.ViewModels;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): flat-pattern views of sheet-metal bodies developed by the kernel, their bend
/// lines checked against the flat body and the K-factor, their turns, bend table and sizes, how they follow the model and go stale, the
/// file round trip and the flat DXF.
/// </summary>
public sealed class SheetMetalFlatViewTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    /// <summary>A 100 × 60 tray, 2 mm thick, inner radius 1, its far wall bent down and the others up, with a Ø10 hole at (20, 30).</summary>
    private static SheetMetalRecipe Tray(double k=.44,double length=20)=>new(Rectangle,2,1,k,
        [..Enumerable.Range(0,4).Select(i=>new SheetMetalFlange(i,length,90,i==2?SheetMetalBendDirection.Down:SheetMetalBendDirection.Up))],
        RigidTransform3d.Identity){RoundCutouts=[new(new(20,30),5)]};
    private static double Allowance(double k)=>Math.PI/2*(1+k*2);

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}internal Guid Sheet {get;private set;}internal Guid View {get;}=Guid.NewGuid();
        internal Fixture(){Session=new(DocumentSnapshot.Create("Flat pattern"),Assets,Kernel,new InlineSessionDispatcher());}
        internal async Task AddSheet()
        {
            var sheet=DrawingSheetTemplate.Create("Flat");Sheet=sheet.Id;
            await Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        }
        internal async Task Init(SheetMetalRecipe recipe)
        {
            await Session.ExecuteAsync(new AddBodyCommand(recipe,"Tray"));await AddSheet();
            await Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(Sheet,View,"Flat",new(100,80),.5,null,null));
        }
        internal TechnicalDrawingSheet Page=>Session.Snapshot.DrawingSheets[Sheet];
        internal TechnicalDrawingView Flat=>Page.Views.Single(v=>v.Id==View);
        internal SheetMetalFlatPattern Blank=>Flat.FlatPattern!;
        internal FeatureId Feature=>Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalRecipe).Id;
        internal string[] Labels=>[..DrawingPageLayout.Create(Page,1,1).Labels.Select(l=>l.Text)];
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }

    private static double Gap(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    /// <summary>How far <paramref name="point"/> is from the nearest curve of the blank's outline.</summary>
    private static double FromOutline(SheetMetalFlatPattern blank,Point2d point)=>
        blank.Loops.Single(l=>l.Outer).Curves.Min(c=>Gap(c.Nearest(point),point));
    /// <summary>The area inside a loop of lines and arcs (shoelace over its ends plus each arc's segment).</summary>
    private static double Area(FlatPatternLoop loop)
    {
        if(loop.Curves is [{Kind:FlatPatternCurveKind.Circle} circle])return Math.PI*circle.Radius*circle.Radius;
        double area=0;
        foreach(var c in loop.Curves)
        {
            area+=(c.Start.X*c.End.Y-c.End.X*c.Start.Y)/2;
            if(c.Kind==FlatPatternCurveKind.Arc)area+=c.Radius*c.Radius*(c.Sweep-Math.Sin(c.Sweep))/2;
            Assert.NotEqual(FlatPatternCurveKind.Spline,c.Kind);
        }
        return Math.Abs(area);
    }

    [Fact]
    public async Task TheViewDrawsTheDevelopedBlankWithBendLinesAtTheKFactorDistance()
    {
        await using var f=new Fixture();await f.Init(Tray());
        var view=f.Flat;var blank=f.Blank;double ba=Allowance(.44);
        Assert.Null(view.StaleReason);Assert.Equal(DrawingViewKind.FlatPattern,view.Kind);view.Validate(f.Session.Snapshot.Id);
        // The model stays folded: the body is the folded tray.
        var folded=f.Session.Snapshot.Bodies.Values.Single();Assert.Equal(23,folded.Geometry.Bounds.Max.Z,4);
        // The outline is the flat body's: the walls laid out 20 + BA beyond the base, and the hole as a circle.
        GeometryAssetRef flat;
        using(var result=await f.Kernel.EvaluateAsync(Tray() with{Flat=true},new MemoryAssetStore()))flat=result.Geometry;
        var (low,high)=blank.Extent();
        Assert.Equal(-(20+ba),low.X,9);Assert.Equal(100+20+ba,high.X,9);Assert.Equal(-(20+ba),low.Y,9);Assert.Equal(60+20+ba,high.Y,9);
        Assert.Equal(flat.Bounds.Min.X,low.X,4);Assert.Equal(flat.Bounds.Max.Y,high.Y,4);
        var hole=Assert.Single(blank.Loops,l=>!l.Outer).Curves.Single();
        Assert.Equal((FlatPatternCurveKind.Circle,5.0),(hole.Kind,hole.Radius));Assert.Equal(20,hole.Center.X,9);Assert.Equal(30,hole.Center.Y,9);
        Assert.Equal(flat.VolumeMm3/2,blank.Loops.Sum(l=>l.Outer?Area(l):-Area(l)),4);
        // Each bend line runs along its edge BA/2 outside the base (the middle of the bend region), from one side of the strip to the other.
        Assert.Equal(4,blank.Bends.Length);
        var expected=new[]{(new Point2d(0,-ba/2),new Point2d(100,-ba/2)),(new Point2d(100+ba/2,0),new Point2d(100+ba/2,60)),
            (new Point2d(100,60+ba/2),new Point2d(0,60+ba/2)),(new Point2d(-ba/2,60),new Point2d(-ba/2,0))};
        foreach(var (bend,(a,b)) in blank.Bends.Zip(expected))
        {
            Assert.True(Gap(bend.Start,a)<1e-9&&Gap(bend.End,b)<1e-9||Gap(bend.Start,b)<1e-9&&Gap(bend.End,a)<1e-9,$"{bend.Start} {bend.End}");
            Assert.True(FromOutline(blank,bend.Start)<1e-9&&FromOutline(blank,bend.End)<1e-9);
            Assert.Equal((90.0,1.0,.44),(bend.AngleDegrees,bend.InnerRadius,bend.KFactor));Assert.Equal(ba,bend.Allowance,12);
        }
        Assert.Equal(new[]{SheetMetalBendDirection.Up,SheetMetalBendDirection.Up,SheetMetalBendDirection.Down,SheetMetalBendDirection.Up},blank.Bends.Select(b=>b.Direction));
        Assert.Equal(3,view.Strokes.Count(s=>s.Kind==DrawingLineKind.BendUp));Assert.Equal(1,view.Strokes.Count(s=>s.Kind==DrawingLineKind.BendDown));
        Assert.Equal(3,f.Labels.Count(t=>t=="UP 90° R1"));Assert.Equal(1,f.Labels.Count(t=>t=="DOWN 90° R1"));
        // The view can be the sheet's only view, at any scale.
        Assert.Single(f.Page.Views);
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.EditView(f.Sheet,f.View,new(150,100),2));Assert.Null(f.Flat.StaleReason);
    }

    [Fact]
    public async Task ItTurnsFlipsTakesABendTableAndSizesAndFollowsTheModel()
    {
        await using var f=new Fixture();await f.Init(Tray());double ba=Allowance(.44);
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddOverallSizes(f.Sheet,f.View));
        var sizes=f.Page.FlatSizes;Assert.Equal(2,sizes.Length);
        Assert.Equal(100+2*(20+ba),sizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).Value,9);
        Assert.Equal(60+2*(20+ba),sizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallHeight).Value,9);
        // Between the bend lines of the opposite long walls: the base plus BA.
        var between=new DrawingFlatSize(Guid.NewGuid(),f.View,DrawingFlatSizeKind.Length,DrawingFlatPick.Bend(0),DrawingFlatPick.Bend(2),new(60,20),0);
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddSize(f.Sheet,between));
        Assert.Equal(60+ba,f.Page.FlatSizes.Single(s=>s.Id==between.Id).Value,9);
        // Turned a quarter, the width is the height; flipped, the up bends read down.
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.SetOrientation(f.Sheet,f.View,f.Flat.FlatOrientation.Turned(1)));
        Assert.Equal(60+2*(20+ba),f.Page.FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).Value,9);
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.SetOrientation(f.Sheet,f.View,f.Flat.FlatOrientation.Flip()));
        Assert.Equal(new FlatPatternOrientation(3,true),f.Flat.FlatOrientation);
        Assert.Equal(1,f.Flat.Strokes.Count(s=>s.Kind==DrawingLineKind.BendUp));Assert.Equal(3,f.Labels.Count(t=>t=="DOWN 90° R1"));
        // The bend table tags the bends on their lines and lists them.
        var table=new DrawingBendTable(Guid.NewGuid(),f.View,"Bends",new(160,15));
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(f.Sheet,table));
        var labels=f.Labels;
        Assert.Contains("Bends · mm",labels);foreach(var tag in new[]{"A","B","C","D"})Assert.True(labels.Count(t=>t==tag)>=2,tag);
        Assert.DoesNotContain("UP 90° R1",labels);Assert.Contains(SheetMetalFlatViews.Rows(SheetMetalFlatViews.Shown(f.Flat)!,DrawingCaptionLanguage.English,1)[0][5],labels);
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(f.Sheet,table with{Id=Guid.NewGuid()})));
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(f.Sheet,table with{PositionMm=new(150,20)},true));
        Assert.Equal(new Point2d(150,20),f.Page.BendTables.Single().PositionMm);
        // Longer walls and another K-factor: the view and its sizes follow; the size between bend lines keeps its lines.
        var recipe=(SheetMetalRecipe)f.Session.Snapshot.Features[f.Feature].Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Feature,recipe with{KFactor=.3,Flanges=[..recipe.Flanges.Select(g=>g with{Length=25})]}));
        double next=Allowance(.3);
        Assert.Null(f.Flat.StaleReason);Assert.All(f.Page.FlatSizes,s=>Assert.Null(s.StaleReason));
        Assert.Equal(60+2*(25+next),f.Page.FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).Value,9);
        Assert.Equal(60+next,f.Page.FlatSizes.Single(s=>s.Id==between.Id).Value,9);
        Assert.All(f.Blank.Bends,b=>Assert.Equal(next,b.Allowance,12));
        // A wall taken away changes the bend lines: the size picked on them is stale until it is picked again, with a translated reason.
        recipe=(SheetMetalRecipe)f.Session.Snapshot.Features[f.Feature].Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Feature,recipe with{Flanges=recipe.Flanges.RemoveAt(1)}));
        var stale=f.Page.FlatSizes.Single(s=>s.Id==between.Id);Assert.NotNull(stale.StaleReason);
        Assert.Equal("展开图上拾取的线已改变，请重新拾取。",InCulture("zh-CN",()=>DrawingStaleText.Of(stale.StaleReason!)));
        Assert.Null(f.Page.FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).StaleReason);
        // Deleting the view takes its table and sizes with it.
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.DeleteView(f.Sheet,f.View));
        Assert.Empty(f.Page.BendTables);Assert.Empty(f.Page.FlatSizes);
    }

    private static T InCulture<T>(string culture,Func<T> run)
    {
        var previous=System.Globalization.CultureInfo.CurrentUICulture;System.Globalization.CultureInfo.CurrentUICulture=System.Globalization.CultureInfo.GetCultureInfo(culture);
        try{return run();}finally{System.Globalization.CultureInfo.CurrentUICulture=previous;}
    }

    [Fact]
    public async Task TheViewGoesStaleWhenItsBodyIsNoLongerSheetMetalAndOtherToolsAreRefused()
    {
        await using var f=new Fixture();await f.Init(Tray());
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddOverallSizes(f.Sheet,f.View));
        await f.Session.ExecuteAsync(new SetFeatureSuppressionCommand(f.Feature,true));
        Assert.NotNull(f.Flat.StaleReason);Assert.NotNull(f.Flat.FlatPattern);
        Assert.Equal("The sheet-metal feature of the flat-pattern view is suppressed; restore it to show the blank again.",f.Flat.StaleReason);
        Assert.Equal("展开图视图的钣金特征已被抑制；恢复该特征后将重新显示展开坯料。",InCulture("zh-CN",()=>DrawingStaleText.Of(f.Flat.StaleReason!)));
        Assert.All(f.Page.FlatSizes,s=>Assert.Equal("The flat-pattern view is stale.",s.StaleReason));
        await f.Session.ExecuteAsync(new SetFeatureSuppressionCommand(f.Feature,false));
        Assert.Null(f.Flat.StaleReason);Assert.All(f.Page.FlatSizes,s=>Assert.Null(s.StaleReason));
        // Model sizes, symbols, child views and hole tables belong to views of the folded body.
        var refused=await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(
            TechnicalDrawingCommands.AddView(f.Sheet,Guid.NewGuid(),"Projected",DrawingViewKind.Right,new(200,80),.5,parentView:f.View)));
        Assert.Equal("Commands.FlatPatternViewNoChildren",Assert.IsType<CadMessage>(refused.Data[CadMessage.DataKey]).Key);
        var auto=await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(f.Sheet,f.View)));
        Assert.Equal("Db.FlatPatternViewTools",Assert.IsType<CadMessage>(auto.Data[CadMessage.DataKey]).Key);
        // A body that is not sheet metal is refused, and a flange on a curved edge, which is flattened only approximately.
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(200,0,0)),"Box"));
        var box=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Box").Id;
        var notSheet=await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(f.Sheet,Guid.NewGuid(),"Box",new(200,80),1,null,box)));
        Assert.Equal("Kernel.FlatPatternNotSheetMetal",Assert.IsType<CadMessage>(notSheet.Data[CadMessage.DataKey]).Key);
        var curved=new SheetMetalRecipe(Rectangle,2,1,.44,[new SheetMetalFlange(1,20)],RigidTransform3d.Translate(0,200,0)){Bulges=[0,1,0,0]};
        await f.Session.ExecuteAsync(new AddBodyCommand(curved,"Curved"));
        var arc=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Curved").Id;
        var approximate=await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(f.Sheet,Guid.NewGuid(),"Curved",new(200,80),1,null,arc)));
        Assert.Equal("Kernel.FlatPatternCurvedFlange",Assert.IsType<CadMessage>(approximate.Data[CadMessage.DataKey]).Key);
        // Deleting the body is refused while the view shows it.
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new DeleteBodyCommand(f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Tray").Id)));
    }

    /// <summary>A body unfolded by the surface Unfold has a flat-pattern view too: its bend lines are the middles of the strips unfolding lays down.</summary>
    [Fact]
    public async Task AnUnfoldedBodyHasAFlatPatternView()
    {
        await using var f=new Fixture();double k=.44,ba=Allowance(k);
        var folded=new SheetMetalRecipe(Rectangle,2,1,k,[..new[]{0,1,2,3}.Select(i=>new SheetMetalFlange(i,20,90,SheetMetalBendDirection.Up,StartInset:3,EndInset:3))],RigidTransform3d.Identity);
        using(var shape=f.Kernel.SheetMetalShape(folded,CancellationToken.None))
        {
            using var stored=OcctGeometryBridge.StoreShape(shape,f.Assets);
            await f.Session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"Imported"));
        }
        await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Unfold,[f.Session.Snapshot.Bodies.Values.Single().Id],k,0,"Flat"));
        await f.AddSheet();
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(f.Sheet,f.View,"Unfolded",new(100,80),.5,null,null));
        var blank=f.Blank;Assert.Null(f.Flat.StaleReason);
        Assert.Equal(1,blank.Loops.Count(l=>l.Outer));
        Assert.Equal((folded with{Flat=true}).FlatArea,blank.Loops.Sum(l=>l.Outer?Area(l):-Area(l)),4);
        Assert.Equal(4,blank.Bends.Length);
        Assert.All(blank.Bends,b=>{Assert.Equal(90,b.AngleDegrees,9);Assert.Equal(ba,b.Allowance,6);Assert.Equal(k,b.KFactor);
            Assert.True(FromOutline(blank,b.Start)<1e-6&&FromOutline(blank,b.End)<1e-6);});
        Assert.Single(blank.Bends.Select(b=>b.Direction).Distinct());
        // The bend lines of opposite walls are parallel, the base plus BA apart (each BA/2 outside the base).
        Assert.Equal(new[]{54.0,54,94,94},blank.Bends.Select(b=>Math.Round(b.Length,6)).Order());
        var gaps=new List<double>();
        for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)
        {
            var a=blank.Bends[i];var b=blank.Bends[j];
            double dx=a.End.X-a.Start.X,dy=a.End.Y-a.Start.Y,length=double.Hypot(dx,dy);
            if(Math.Abs((dx*(b.End.Y-b.Start.Y)-dy*(b.End.X-b.Start.X))/length)>1e-6)continue;
            gaps.Add(Math.Round(Math.Abs((b.Start.X-a.Start.X)*dy-(b.Start.Y-a.Start.Y)*dx)/length,6));
        }
        Assert.Equal(new[]{Math.Round(60+ba,6),Math.Round(100+ba,6)},gaps.Order());
    }

    [Fact]
    public async Task TheViewIsSavedWithItsCapabilityAndReadBack()
    {
        await using var f=new Fixture();await f.Init(Tray());using var files=new TestFiles();var storage=new CadDocumentStorage();
        // Without a flat-pattern view the file neither declares the capability nor needs the new writer.
        string plain=files.PathFor("plain.cadoryx");await f.Session.ExecuteAsync(TechnicalDrawingCommands.DeleteView(f.Sheet,f.View));
        await f.Session.SaveAsync(storage,plain);
        Assert.DoesNotContain(SheetMetalFlatViewCapability.Name,CadoryxArchive.Manifest(plain).RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.DrawingDataVersion,CadoryxArchive.Manifest(plain).ApplicationVersion);
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(f.Sheet,f.View,"Flat",new(100,80),.5,null,null,new(1,true)));
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddOverallSizes(f.Sheet,f.View));
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.AddSize(f.Sheet,new(Guid.NewGuid(),f.View,DrawingFlatSizeKind.Diameter,new DrawingFlatPick(1,0),null,new(40,40),0)));
        await f.Session.ExecuteAsync(SheetMetalFlatViewCommands.PutBendTable(f.Sheet,new(Guid.NewGuid(),f.View,"Bends",new(160,15))));
        string path=files.PathFor("flat.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalFlatViewCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal("0.7.27",manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        using var loaded=await storage.LoadAsync(path,f.Assets);loaded.Snapshot.Validate();
        var before=f.Page;var after=loaded.Snapshot.DrawingSheets[f.Sheet];var view=after.Views.Single();
        Assert.Equal(DrawingViewKind.FlatPattern,view.Kind);Assert.Equal(new FlatPatternOrientation(1,true),view.FlatOrientation);
        var saved=before.Views.Single().FlatPattern!;var read=view.FlatPattern!;
        Assert.Equal(saved.Bends.ToArray(),read.Bends.ToArray());Assert.Equal(saved.Loops.Length,read.Loops.Length);
        foreach(var (a,b) in saved.Loops.Zip(read.Loops))
        {
            Assert.Equal(a.Outer,b.Outer);Assert.Equal(a.Curves.Length,b.Curves.Length);
            foreach(var (x,y) in a.Curves.Zip(b.Curves))Assert.Equal((x.Kind,x.Start,x.End,x.Center,x.Radius,x.StartAngle,x.Sweep),(y.Kind,y.Start,y.End,y.Center,y.Radius,y.StartAngle,y.Sweep));
        }
        Assert.Equal(before.Views.Single().Strokes.Length,view.Strokes.Length);
        Assert.Equal(before.BendTables.ToArray(),after.BendTables.ToArray());Assert.Equal(before.FlatSizes.ToArray(),after.FlatSizes.ToArray());
        Assert.Equal(10,after.FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.Diameter).Value,9);
        // Without the declaration the file is refused, not read without its flat-pattern data.
        string undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=[..m.RequiredCapabilities.Where(c=>c!=SheetMetalFlatViewCapability.Name)]});
        await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(undeclared,f.Assets));
    }

    /// <summary>The flat DXF of the developed blank, read back: 1:1 outline size, the hole as a circle, the bend lines on their layers.</summary>
    [Fact]
    public async Task TheFlatDxfOfTheDevelopedBlankReadsBack()
    {
        await using var f=new Fixture();await f.Init(Tray());double ba=Allowance(.44);
        using var files=new TestFiles();string path=files.PathFor("tray.dxf");
        var blank=await f.Kernel.DevelopFlatPatternAsync(f.Session.Snapshot,f.Session.Snapshot.Bodies.Values.Single().Id,f.Assets);
        SheetMetalFlatDxf.Write(blank,DrawingCaptionLanguage.English,path);
        ACadSharp.CadDocument document;using(var stream=File.OpenRead(path))document=DxfReader.Read(stream);var entities=document.Entities.ToArray();
        var outline=entities.Where(e=>e.Layer.Name==SheetMetalFlatDxf.OutlineLayer).ToArray();
        var ends=outline.OfType<Line>().SelectMany(l=>new[]{l.StartPoint,l.EndPoint}).ToArray();
        Assert.Equal(100+2*(20+ba),ends.Max(p=>p.X)-ends.Min(p=>p.X),9);Assert.Equal(60+2*(20+ba),ends.Max(p=>p.Y)-ends.Min(p=>p.Y),9);
        var circle=Assert.Single(outline.OfType<Circle>().Where(c=>c is not Arc));Assert.Equal(5,circle.Radius,9);Assert.Equal(20,circle.Center.X,9);Assert.Equal(30,circle.Center.Y,9);
        Assert.Equal(3,entities.OfType<Line>().Count(l=>l.Layer.Name==SheetMetalFlatDxf.BendUpLayer));
        var down=Assert.Single(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.BendDownLayer));
        Assert.Equal(60+ba/2,down.StartPoint.Y,9);Assert.Equal(60+ba/2,down.EndPoint.Y,9);
        Assert.Equal(4,entities.OfType<TextEntity>().Count(t=>t.Layer.Name==SheetMetalFlatDxf.NotesLayer));
        Assert.All(entities,e=>Assert.True(e is Line or Circle or Spline or TextEntity,e.GetType().Name));
    }
}
