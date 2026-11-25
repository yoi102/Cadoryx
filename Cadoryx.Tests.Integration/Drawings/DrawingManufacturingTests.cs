using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Drawings;

/// <summary>ISO 286 fits, interrupted views, axis and ordinate dimensions, centre lines, revision tables and weld fields.</summary>
public sealed class DrawingManufacturingTests
{
    // Limits from the ISO 286 tables, in micrometres.
    [Theory]
    [InlineData("H7",20,0,21)][InlineData("H7",100,0,35)][InlineData("H8",6,0,18)][InlineData("H11",50,0,160)][InlineData("H6",315,0,32)]
    [InlineData("g6",20,-20,-7)][InlineData("f7",40,-50,-25)][InlineData("h6",500,-40,0)][InlineData("h9",10,-36,0)][InlineData("e8",25,-73,-40)][InlineData("d9",65,-174,-100)]
    [InlineData("k6",25,2,15)][InlineData("m6",25,8,21)][InlineData("n6",25,15,28)][InlineData("p6",25,22,35)][InlineData("r6",60,41,60)][InlineData("s6",70,59,78)]
    [InlineData("js7",25,-10.5,10.5)][InlineData("JS7",25,-10.5,10.5)]
    [InlineData("F8",30,20,53)][InlineData("G7",30,7,28)][InlineData("E9",15,32,75)][InlineData("D10",8,40,98)]
    [InlineData("K7",25,-15,6)][InlineData("K8",25,-23,10)][InlineData("K6",25,-11,2)][InlineData("M8",25,-29,4)][InlineData("N7",40,-33,-8)][InlineData("N8",25,-36,-3)]
    [InlineData("P7",25,-35,-14)][InlineData("R7",60,-60,-30)][InlineData("S7",70,-78,-48)][InlineData("M7",2,-12,-2)][InlineData("N9",25,-52,0)][InlineData("P9",25,-74,-22)]
    [InlineData("K7",2,-10,0)][InlineData("M6",300,-41,-9)][InlineData("M7",300,-52,0)]
    public void FitsGiveTheTabulatedLimits(string code,double size,double lower,double upper)
    {
        var d=IsoFits.Deviations(code,size);Assert.Equal(lower/1000,d.Lower,9);Assert.Equal(upper/1000,d.Upper,9);
    }

    [Fact]
    public void UntabulatedFitsAreRefused()
    {
        foreach(var bad in new[]{"H4","H13","a11","H07","Hh7","x6","7","H","g6/H7","H7/H7","H7/g6/h6","K9"})
            Assert.Throws<CadValidationException>(()=>IsoFits.Validate(bad,25));
        Assert.Throws<CadValidationException>(()=>IsoFits.Validate("H7",600));IsoFits.Validate("H7/g6",25);
        Assert.Equal(" g6 (-0.007/-0.02)",IsoFits.Text("g6",20,1));Assert.Equal(" H7 (+0.021/0)",IsoFits.Text("H7",20,1));Assert.Equal(" H7/g6",IsoFits.Text("H7/g6",20,1));
    }

    private sealed class Sheet:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public Guid Id {get;private set;}
        public Guid View {get;private set;}
        public DocumentSnapshot Doc=>Session.Snapshot;
        public TechnicalDrawingSheet Value=>Doc.DrawingSheets[Id];
        public CadBody Body=>Doc.Bodies.Values.Single();
        public OccurrencePath Path=>Doc.EnumerateOccurrences().Single().Path;
        public static async Task<Sheet> Create(GeometryRecipe recipe,DrawingViewKind kind=DrawingViewKind.Front,double scale=1)
        {
            var s=new Sheet();s.Session=new(DocumentSnapshot.Create("Drawing"),s.Assets,s.Kernel,new InlineSessionDispatcher());
            await s.Session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));
            var sheet=DrawingSheetTemplate.Create("Sheet");s.Id=sheet.Id;s.View=Guid.NewGuid();
            await s.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await s.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(s.Id,s.View,"View",kind,new(130,100),scale));
            return s;
        }
        public int Face(Func<ModelBounds,OCCT.GeomAbs_SurfaceType,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            return map.Topology.Single(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var f=map.CopySubshape(t.Selection);return choose(f.GetBoundingBox(),f.GetFaceSurfaceSnapshot().SurfaceType);}).Selection.Index;
        }
        private string Fingerprint{get{using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);return map.Fingerprint;}}
        public Task<AssemblyDatumReference> Datum(int face)=>Kernel.ResolveAssemblyDatumAsync(Doc,Path,Body.Id,face,Fingerprint,Assets);
        public Task<DrawingTopologyReference> Reference(int face)=>Kernel.ResolveDrawingTopologyAsync(Doc,Path,Body.Id,face,Fingerprint,Assets);
        public async Task<TechnicalDrawingDimension> Add(DrawingMeasureKind kind,AssemblyDatumReference first,AssemblyDatumReference? second,Point2d at,string? fit=null)
        {
            var d=new TechnicalDrawingDimension(Guid.NewGuid(),View,kind,first,second,at,0){Fit=fit};await Session.ExecuteAsync(TechnicalDrawingCommands.AddDimension(Id,d));
            return Value.Dimensions.Single(x=>x.Id==d.Id);
        }
        public DrawingPageLayout Page=>DrawingPageLayout.Create(Value,1,1);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    [Fact]
    public async Task HorizontalVerticalAndOrdinateDimensionsMeasureAlongTheView()
    {
        // Tilted faces are refused; a box gives its sizes and signed coordinates.
        await using var s=await Sheet.Create(new BoxRecipe(60,20,30,RigidTransform3d.Identity));
        var left=await s.Datum(s.Face((b,_)=>b.Maximum.X<.1));var right=await s.Datum(s.Face((b,_)=>b.Minimum.X>59.9));
        var bottom=await s.Datum(s.Face((b,_)=>b.Maximum.Z<.1));var top=await s.Datum(s.Face((b,_)=>b.Minimum.Z>29.9));
        var width=await s.Add(DrawingMeasureKind.Horizontal,left,right,new(130,130));Assert.Equal(60,width.Value,9);
        var height=await s.Add(DrawingMeasureKind.Vertical,bottom,top,new(180,100));Assert.Equal(30,height.Value,9);
        var ordinate=await s.Add(DrawingMeasureKind.OrdinateX,right,left,new(95,140));Assert.Equal(-60,ordinate.Value,9);
        await Assert.ThrowsAsync<CadValidationException>(()=>s.Add(DrawingMeasureKind.Horizontal,left,top,new(130,130)));
        await Assert.ThrowsAsync<CadValidationException>(()=>s.Add(DrawingMeasureKind.Vertical,left,right,new(130,130)));
        var page=s.Page;Assert.Contains(page.Labels,l=>l.Text=="60 mm");Assert.Contains(page.Labels,l=>l.Text=="-60");Assert.Contains(page.Labels,l=>l.Text=="0");
        // The dimension line of the width is as long as the box on paper and lies at the text's height.
        Assert.Contains(page.Lines,l=>Math.Abs(l.A.Y-130)<1e-9&&Math.Abs(l.B.Y-130)<1e-9&&Math.Abs(Math.Abs(l.B.X-l.A.X)-60)<1e-9);
        // The next ordinate stands on the same line; a baseline dimension stands further out.
        Assert.Equal(140,TechnicalDrawingCommands.NextInSet(s.Value,ordinate,right,120).TextPositionMm.Y);
        Assert.Equal(138,TechnicalDrawingCommands.NextInSet(s.Value,width,right,120).TextPositionMm.Y);
        Assert.Equal(188,TechnicalDrawingCommands.NextInSet(s.Value,height,top,90).TextPositionMm.X);
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingCommands.NextInSet(s.Value,width with{Kind=DrawingMeasureKind.Length},right,0));
    }

    [Fact]
    public async Task AnInterruptedViewClosesItsGapButKeepsItsSizes()
    {
        await using var s=await Sheet.Create(new BoxRecipe(200,20,30,RigidTransform3d.Identity));
        var left=await s.Datum(s.Face((b,_)=>b.Maximum.X<.1));var right=await s.Datum(s.Face((b,_)=>b.Minimum.X>199.9));
        var width=await s.Add(DrawingMeasureKind.Horizontal,left,right,new(130,130));
        var before=DrawingViewMap.Create(s.Value.Views.Single())!;Assert.Equal(200,before.ToPage(new(200,0)).X-before.ToPage(new(0,0)).X,9);
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(s.Id,s.View,DrawingViewGap.Parse("x 40..160")));
        var map=DrawingViewMap.Create(s.Value.Views.Single())!;
        Assert.Equal(84,map.ToPage(new(200,0)).X-map.ToPage(new(0,0)).X,9);Assert.Equal(4,map.ToPage(new(160,0)).X-map.ToPage(new(40,0)).X,9);
        foreach(double x in new[]{0d,20,40,100,160,170,200})Assert.Equal(x,map.ToView(map.ToPage(new(x,7))).X,9);
        Assert.Equal(200,s.Value.Dimensions.Single().Value,9);
        // Nothing is drawn inside the gap but the break lines.
        double from=map.ToPage(new(40,0)).X,to=map.ToPage(new(160,0)).X;
        Assert.DoesNotContain(s.Page.Lines,l=>l.WidthMm>.15&&l.A.Y is >80 and <116&&(l.A.X>from+.1&&l.A.X<to-.1||l.B.X>from+.1&&l.B.X<to-.1));
        Assert.Equal(2,map.BreakLines().Count());Assert.Equal("x 40..160",DrawingViewGap.Format(s.Value.Views.Single().Gaps));
        foreach(var bad in new[]{"x 10..12","x 10..50; x 40..90","z 1..9","x 1-9"})
            await Assert.ThrowsAsync<CadValidationException>(async()=>await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(s.Id,s.View,DrawingViewGap.Parse(bad))));
        await s.Session.UndoAsync();Assert.Empty(s.Value.Views.Single().Gaps);await s.Session.RedoAsync();
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(s.Id,s.View,[]));Assert.Empty(s.Value.Views.Single().Gaps);
    }

    [Fact]
    public void SegmentsAreCutAtEveryGap()
    {
        var view=new TechnicalDrawingView(Guid.NewGuid(),"V",DrawingViewKind.Front,null,new(0,0),1,[],
            [new(DrawingLineKind.Sharp,false,[new(0,0),new(100,50)])]){Gaps=[new(false,20,40),new(false,60,80),new(true,5,15)]};
        var map=DrawingViewMap.Create(view)!;
        var kept=map.Keep(new(0,0),new(100,50)).ToArray();
        // x gaps remove t in (.2,.4) and (.6,.8); the y gap removes t in (.1,.3).
        Assert.Equal([(0,.1),(.4,.6),(.8,1)],kept.Select(k=>(Math.Round(k.A.X/100,9),Math.Round(k.B.X/100,9))));
        Assert.Empty(map.Keep(new(30,0),new(30,3)));Assert.Single(map.Keep(new(50,20),new(50,30)));
    }

    [Fact]
    public async Task CentreLinesMarkCompleteCylinders()
    {
        await using var end=await Sheet.Create(new CylinderRecipe(10,40,RigidTransform3d.Identity),DrawingViewKind.Top);
        await end.Session.ExecuteAsync(DrawingAutoCentreLines.AddAll(end.Id,end.View));
        var mark=Assert.Single(end.Value.CentreMarks);Assert.Equal(20,mark.Size!.DiameterMm,9);Assert.Null(mark.StaleReason);
        var centre=end.Page.Lines.Where(l=>l.Centre).ToArray();Assert.Equal(2,centre.Length);Assert.All(centre,l=>Assert.Equal(26,double.Hypot(l.B.X-l.A.X,l.B.Y-l.A.Y),6));
        await Assert.ThrowsAsync<CadValidationException>(()=>end.Session.ExecuteAsync(DrawingAutoCentreLines.AddAll(end.Id,end.View)));
        Assert.Contains("CENTER",TechnicalDrawingDxf.Create(end.Doc));
        await end.Session.ExecuteAsync(DrawingAnnotationCommands.Delete(end.Id,mark.Id));Assert.Empty(end.Value.CentreMarks);
        // Seen from the side: one chain line along the axis.
        await using var side=await Sheet.Create(new CylinderRecipe(10,40,RigidTransform3d.Identity));
        var face=side.Face((_,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder);
        await side.Session.ExecuteAsync(DrawingAnnotationCommands.PutCentreMark(side.Id,new(Guid.NewGuid(),side.View,await side.Reference(face),null){StaleReason="Not measured yet."}));
        var axis=Assert.Single(side.Page.Lines,l=>l.Centre);Assert.Equal(46,Math.Abs(axis.B.Y-axis.A.Y),6);Assert.Equal(axis.A.X,axis.B.X,6);
        // Deleting the view takes its marks along.
        await side.Session.ExecuteAsync(TechnicalDrawingCommands.DeleteView(side.Id,side.View));Assert.Empty(side.Value.CentreMarks);
        // A box has no cylinder.
        await using var box=await Sheet.Create(new BoxRecipe(10,10,10,RigidTransform3d.Identity));
        var plane=box.Face((b,_)=>b.Maximum.Z<.1);
        await Assert.ThrowsAsync<CadValidationException>(async()=>await box.Session.ExecuteAsync(DrawingAnnotationCommands.PutCentreMark(box.Id,new(Guid.NewGuid(),box.View,await box.Reference(plane),null){StaleReason="Not measured yet."})));
    }

    [Fact]
    public async Task EverythingPersistsWithItsCapabilityAndUndoes()
    {
        await using var s=await Sheet.Create(new CylinderRecipe(10,100,RigidTransform3d.Identity));
        var wall=await s.Datum(s.Face((_,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder));
        var diameter=await s.Add(DrawingMeasureKind.Diameter,wall,null,new(150,60));
        using var files=new TestFiles();var path=files.PathFor("plain.cadoryx");await s.Session.SaveAsync(new CadDocumentStorage(),path);
        Assert.DoesNotContain(DrawingManufacturingSection.Capability,CadoryxArchive.Manifest(path).RequiredCapabilities);
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetDimensionFit(s.Id,diameter.Id,"h6"));
        Assert.Contains(s.Page.Labels,l=>l.Text=="⌀20 h6 (0/-0.013) mm");
        await Assert.ThrowsAsync<CadValidationException>(()=>s.Session.ExecuteAsync(TechnicalDrawingCommands.SetDimensionFit(s.Id,diameter.Id,"H99")));
        // Reselecting keeps the fit; a plain tolerance replaces it.
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.ReselectDimension(s.Id,diameter with{Fit=null}));Assert.Equal("h6",s.Value.Dimensions.Single().Fit);
        await s.Session.ExecuteAsync(DrawingAutoCentreLines.AddAll(s.Id,s.View));
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(s.Id,s.View,DrawingViewGap.Parse("y 20..80")));
        var rows=DrawingRevision.Parse("A | First issue | 2026-11-25 | XY\nB | Length changed");
        await s.Session.ExecuteAsync(DrawingAnnotationCommands.SetRevisions(s.Id,rows,new Point2d(30,15)));
        Assert.Contains(s.Page.Labels,l=>l.Text=="Length changed");Assert.Equal(18,s.Value.RevisionTableHeightMm);
        await Assert.ThrowsAsync<CadValidationException>(()=>s.Session.ExecuteAsync(DrawingAnnotationCommands.SetRevisions(s.Id,[rows[0],rows[0]],new Point2d(30,15))));
        await Assert.ThrowsAsync<CadValidationException>(()=>s.Session.ExecuteAsync(DrawingAnnotationCommands.SetRevisions(s.Id,rows,new Point2d(5000,15))));
        var sheet=s.Value;path=files.PathFor("made.cadoryx");await s.Session.SaveAsync(new CadDocumentStorage(),path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Contains(DrawingManufacturingSection.Capability,manifest.RequiredCapabilities);Assert.Equal("0.7.20",manifest.ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,s.Assets))
        {
            var read=loaded.Snapshot.DrawingSheets[s.Id];Assert.Equal(sheet.Views.Single().Gaps.ToArray(),read.Views.Single().Gaps.ToArray());
            Assert.Equal("h6",read.Dimensions.Single().Fit);Assert.Equal(sheet.Revisions.ToArray(),read.Revisions.ToArray());Assert.Equal(sheet.RevisionTablePositionMm,read.RevisionTablePositionMm);
            var mark=Assert.Single(read.CentreMarks);Assert.Equal(sheet.CentreMarks[0].Id,mark.Id);Assert.Equal(sheet.CentreMarks[0].Source,mark.Source);
            Assert.Equal(DrawingPageLayout.Create(sheet,1,1).Lines.ToArray(),DrawingPageLayout.Create(read,1,1).Lines.ToArray());
        }
        await s.Session.ExecuteAsync(TechnicalDrawingCommands.SetDimensionTolerance(s.Id,diameter.Id,.1,.2));Assert.Null(s.Value.Dimensions.Single().Fit);
        await s.Session.UndoAsync();Assert.Same(sheet,s.Value);
        var pdf=files.PathFor("sheet.pdf");TechnicalDrawingPdf.Write(s.Doc,pdf);Assert.True(new FileInfo(pdf).Length>1000);
    }

    [Fact]
    public void WeldFieldsAreCheckedAndDrawn()
    {
        new DrawingWeldDetail(DrawingWeldKind.VButt,DrawingWeldSide.Both,3,40,20,true,DrawingWeldContour.Flat,"111").Validate();
        Assert.Equal("3×40(20)",new DrawingWeldDetail(Count:3,LengthMm:40,PitchMm:20).LengthText);Assert.Equal("40",new DrawingWeldDetail(LengthMm:40).LengthText);
        foreach(var bad in new[]{new DrawingWeldDetail(Count:3),new(LengthMm:40,PitchMm:20),new(LengthMm:-1),new(Tail:new string('x',50)),new((DrawingWeldKind)99)})
            Assert.Throws<CadValidationException>(bad.Validate);
    }
}

public sealed partial class DrawingAnnotationTests
{
    [Fact] public async Task WeldSymbolsCarryKindSideLengthAndTail()
    {
        var (f,weld,plate,_)=await WeldedDrawing();await using var __=f;
        // A butt weld symbol needs no bead feature and keeps its authored size; a fillet still reads its bead.
        var butt=new DrawingWeldSymbol(Guid.NewGuid(),f.View,await f.Reference(bodyId:plate,plane:true),new(150,40),8,false){Detail=new(DrawingWeldKind.VButt,DrawingWeldSide.Other,2,30,10,true,DrawingWeldContour.Convex,"135")};
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutWeldSymbol(f.Sheet,butt));
        var fillet=new DrawingWeldSymbol(Guid.NewGuid(),f.View,await f.Reference(bodyId:weld,plane:true),new(150,60),1,true){Detail=new(Side:DrawingWeldSide.Both)};
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutWeldSymbol(f.Sheet,fillet));
        var sheet=f.Session.Snapshot.DrawingSheets[f.Sheet];Assert.Equal(8,sheet.WeldSymbols[0].LegMm);Assert.Equal(5,sheet.WeldSymbols[1].LegMm);
        var page=DrawingPageLayout.Create(sheet,1,1);
        Assert.Contains(page.Labels,l=>l.Text=="s8");Assert.Contains(page.Labels,l=>l.Text=="2×30(10)");Assert.Contains(page.Labels,l=>l.Text=="135");
        Assert.Equal(2,page.Labels.Count(l=>l.Text=="a3.54 z5"));
        // The other side stands on a dashed line; both sides need none.
        Assert.Contains(page.Lines,l=>l.Hidden&&Math.Abs(l.A.Y-41.5)<1e-9);Assert.DoesNotContain(page.Lines,l=>l.Hidden&&Math.Abs(l.A.Y-61.5)<1e-9&&l.A.X>149);
        using var files=new TestFiles();var path=files.PathFor("weld.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,f.Assets);
        Assert.Equal(sheet.WeldSymbols.Select(w=>w.Detail),loaded.Snapshot.DrawingSheets[f.Sheet].WeldSymbols.Select(w=>w.Detail));
    }
}
