using System.Collections.Immutable;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the developed blank of a flat-pattern view, its turns and flip, the sizes
/// measured on it, its bend notes and table rows, and the flat DXF read back.
/// </summary>
[Collection("Interface language")]
public sealed class SheetMetalFlatViewTests
{
    private static Point2d P(double x,double y)=>new(x,y);
    private static readonly FlatPatternCurve Corner=FlatPatternCurve.Arc(P(90,40),10,0,Math.PI/2);
    /// <summary>
    /// A 100 × 50 blank with a round corner R10 at the top right, a hole Ø10 at (20, 25), a cutout closed by a rational quadratic
    /// spline, an up bend at x = 30 and a down bend at x = 70.
    /// </summary>
    internal static SheetMetalFlatPattern Blank()
    {
        FlatPatternCurve[] outline=[FlatPatternCurve.Line(P(0,0),P(100,0)),FlatPatternCurve.Line(P(100,0),P(100,40)),Corner,
            FlatPatternCurve.Line(P(90,50),P(0,50)),FlatPatternCurve.Line(P(0,50),P(0,0))];
        var spline=FlatPatternCurve.Spline(2,[0,0,0,1,1,1],[P(60,10),P(50,20),P(40,10)],[1,Math.Sqrt(.5),1]);
        return new(2,.44,[new(true,[..outline]),new(false,[FlatPatternCurve.Circle(P(20,25),5)]),
                new(false,[FlatPatternCurve.Line(P(40,10),P(60,10)),spline])],
            [new(P(30,0),P(30,50),SheetMetalBendDirection.Up,90,1,1,Math.PI/2*(1+.44*2),.44),
             new(P(70,0),P(70,50),SheetMetalBendDirection.Down,45,2,2,Math.PI/4*(2+.44*2),.44)]);
    }
    private static DrawingFlatSize Size(DrawingFlatSizeKind kind,DrawingFlatPick? first=null,DrawingFlatPick? second=null)=>
        new(Guid.NewGuid(),Guid.NewGuid(),kind,first,second,P(0,0),0);

    [Fact]
    public void TheBlankIsValidAndItsExtentIsExact()
    {
        var blank=Blank();blank.Validate();
        Assert.Equal((P(0,0),P(100,50)),blank.Extent());
        Assert.Equal((P(90,40),P(100,50)),Corner.Bounds());
        // The spline's bulge (the middle of the rational quadratic is at y = 10 + 10·√½/(1 + √½)) is found, not its poles.
        var (low,high)=blank.Loops[2].Curves[1].Bounds();
        Assert.Equal(40,low.X,9);Assert.Equal(60,high.X,9);Assert.Equal(10+10*Math.Sqrt(.5)/(1+Math.Sqrt(.5)),high.Y,6);
        Assert.Throws<CadValidationException>(()=>(blank with{Loops=[..blank.Loops.Skip(1)]}).Validate());
        Assert.Throws<CadValidationException>(()=>(Blank() with{KFactor=2}).Validate());
        Assert.Throws<CadValidationException>(()=>FlatPatternCurve.Spline(2,[0,0,1,1,1],[P(0,0),P(1,1),P(2,0)],[1,1,1]).Validate());
    }

    [Fact]
    public void TurnsAndFlipsKeepTheBlankExact()
    {
        var blank=Blank();
        var turned=blank.Oriented(new FlatPatternOrientation(1,false));
        Assert.Equal((P(-50,0),P(0,100)),turned.Extent());
        // A quarter turn counter-clockwise takes the bend at x = 30 to y = 30; the arc keeps its radius and turns with the blank.
        Assert.Equal(P(0,30),turned.Bends[0].Start);Assert.Equal(P(-50,30),turned.Bends[0].End);
        var arc=turned.Loops[0].Curves[2];Assert.Equal(10,arc.Radius);Assert.Equal(-40,arc.Center.X,12);Assert.Equal(90,arc.Center.Y,12);
        Assert.Equal(-50,arc.End.X,9);Assert.Equal(90,arc.End.Y,9);
        // Seen from the other face the blank is mirrored and an up bend is a down bend.
        var flipped=blank.Oriented(new FlatPatternOrientation(0,false).Flip());
        Assert.Equal((P(-100,0),P(0,50)),flipped.Extent());
        Assert.Equal(SheetMetalBendDirection.Down,flipped.Bends[0].Direction);Assert.Equal(SheetMetalBendDirection.Up,flipped.Bends[1].Direction);
        Assert.Equal(-Corner.Sweep,flipped.Loops[0].Curves[2].Sweep);
        // Flip after a turn mirrors about the sheet's vertical: turning back and flipping again gives the blank as it was.
        var orientation=new FlatPatternOrientation(0,false).Turned(1).Flip();
        Assert.Equal(new FlatPatternOrientation(3,true),orientation);Assert.Equal(new FlatPatternOrientation(0,false),orientation.Flip().Turned(-1));
        foreach(var corner in new[]{P(0,0),P(100,0),P(90,50)})
            Assert.Equal(new FlatPatternOrientation(1,false).Apply(corner) is var t?P(-t.X,t.Y):default,orientation.Apply(corner));
        Assert.Throws<CadValidationException>(()=>new FlatPatternOrientation(4,false).Validate());
    }

    [Fact]
    public void SizesAreMeasuredOnTheBlankOrRefused()
    {
        var blank=Blank();
        Assert.Equal(100,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.OverallWidth)));
        Assert.Equal(50,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.OverallHeight)));
        var hole=new DrawingFlatPick(1,0);var bottom=new DrawingFlatPick(0,0);var top=new DrawingFlatPick(0,3);var left=new DrawingFlatPick(0,4);
        Assert.Equal(10,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Diameter,hole)));
        Assert.Equal(10,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Radius,new DrawingFlatPick(0,2))));
        Assert.Equal(100,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Length,bottom,bottom)));
        Assert.Equal(50,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Length,bottom,top)));
        Assert.Equal(25,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Length,hole,bottom)));
        Assert.Equal(20,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Horizontal,left,hole)));
        // Between the two bend lines, and from the left edge to the up bend: the bend lines are where the blank is folded.
        Assert.Equal(40,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Horizontal,DrawingFlatPick.Bend(0),DrawingFlatPick.Bend(1))));
        Assert.Equal(30,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Length,left,DrawingFlatPick.Bend(0))));
        Assert.Equal(50,SheetMetalFlatViews.Measure(blank,Size(DrawingFlatSizeKind.Length,DrawingFlatPick.Bend(0),DrawingFlatPick.Bend(0))));
        // What the blank cannot give exactly is refused, never measured on something else.
        string Refused(DrawingFlatSize size)=>Assert.IsType<CadMessage>(Assert.Throws<CadValidationException>(()=>SheetMetalFlatViews.Measure(blank,size)).Data[CadMessage.DataKey]).Key;
        Assert.Equal("Db.FlatSizeFreeCurve",Refused(Size(DrawingFlatSizeKind.Length,new DrawingFlatPick(2,1),bottom)));
        Assert.Equal("Db.FlatSizeNeedsArc",Refused(Size(DrawingFlatSizeKind.Diameter,bottom)));
        Assert.Equal("Db.FlatSizeLinesNotParallel",Refused(Size(DrawingFlatSizeKind.Length,bottom,left)));
        Assert.Equal("Db.FlatSizeLineNotSquare",Refused(Size(DrawingFlatSizeKind.Horizontal,bottom,hole)));
        Assert.Equal("Db.FlatSizeLineGone",Refused(Size(DrawingFlatSizeKind.Diameter,new DrawingFlatPick(7,0))));
        // Turned a quarter, the overall width is the blank's height.
        Assert.Equal(50,SheetMetalFlatViews.Measure(blank.Oriented(new(1,false)),Size(DrawingFlatSizeKind.OverallWidth)));
    }

    [Fact]
    public void LinesArePickedAndDrawnFromTheBlank()
    {
        var blank=Blank();
        Assert.Equal(DrawingFlatPick.Bend(0),SheetMetalFlatViews.Pick(blank,P(30.2,20),1));
        Assert.Equal(new DrawingFlatPick(1,0),SheetMetalFlatViews.Pick(blank,P(25.3,25),1));
        Assert.Null(SheetMetalFlatViews.Pick(blank,P(50,40),1));
        var strokes=SheetMetalFlatViews.Strokes(blank);
        Assert.Equal(blank.Loops.Sum(l=>l.Curves.Length)+2,strokes.Length);
        Assert.Equal(new[]{DrawingLineKind.BendUp,DrawingLineKind.BendDown},strokes.TakeLast(2).Select(s=>s.Kind));
        var circle=strokes[5];Assert.True(circle.Closed);
        Assert.All(circle.Points,p=>Assert.Equal(5,double.Hypot(p.X-20,p.Y-25),9));
        Assert.All(strokes,s=>s.Validate());
    }

    [Fact]
    public void BendNotesAndTableRowsAreTranslated()
    {
        var blank=Blank();
        Assert.Equal("UP 90° R1",SheetMetalFlatViews.Note(blank.Bends[0],DrawingCaptionLanguage.English));
        Assert.Equal("向下 45° R2",SheetMetalFlatViews.Note(blank.Bends[1],DrawingCaptionLanguage.Chinese));
        Assert.Equal("上曲げ 90° R1",SheetMetalFlatViews.Note(blank.Bends[0],DrawingCaptionLanguage.Japanese));
        var conical=blank.Bends[0] with{EndInnerRadius=3};
        Assert.Equal("UP 90° R1–3",SheetMetalFlatViews.Note(conical,DrawingCaptionLanguage.English));
        var rows=SheetMetalFlatViews.Rows(blank,DrawingCaptionLanguage.English,1);
        Assert.Equal(new[]{"A","UP","90°","R1","50",(Math.PI/2*(1+.44*2)).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)},rows[0]);
        Assert.Equal("B",rows[1][0]);Assert.Equal("AA",SheetMetalFlatViews.Tag(26));Assert.Equal("BA",SheetMetalFlatViews.Tag(52));
        Assert.Equal(SheetMetalFlatViews.ColumnsMm.Length,SheetMetalFlatViews.Headings(DrawingCaptionLanguage.Chinese).Length);
    }

    [Fact]
    public void AStaleReasonIsShownInTheInterfaceLanguage()
    {
        var reason=CadMessage.Failure("Db.FlatSizeViewStale","The flat-pattern view is stale.").Message;
        Assert.Equal("展开图视图已过期。",InCulture("zh-CN",()=>DrawingStaleText.Of(reason)));
        Assert.Equal(reason,InCulture("en-US",()=>DrawingStaleText.Of(reason)));
        Assert.Equal("A reason no refusal has",InCulture("zh-CN",()=>DrawingStaleText.Of("A reason no refusal has")));
    }

    /// <summary>The flat DXF is read back with ACadSharp: its outline size, circle, arc, spline, bend lines on their layers and notes.</summary>
    [Fact]
    public void TheFlatDxfReadsBackExactly()
    {
        var blank=Blank();
        var bytes=SheetMetalFlatDxf.Create(blank,DrawingCaptionLanguage.Chinese);
        using var stream=new MemoryStream(bytes);var document=DxfReader.Read(stream);
        Assert.Equal(ACadVersion.AC1021,document.Header.Version);Assert.Equal(ACadSharp.Types.Units.UnitsType.Millimeters,document.Header.InsUnits);
        var entities=document.Entities.ToArray();
        var outline=entities.Where(e=>e.Layer.Name==SheetMetalFlatDxf.OutlineLayer).ToArray();
        Assert.Equal(blank.Loops.Sum(l=>l.Curves.Length),outline.Length);
        var lines=outline.OfType<Line>().ToArray();
        Assert.Equal(0,lines.Min(l=>Math.Min(l.StartPoint.X,l.EndPoint.X)));Assert.Equal(100,lines.Max(l=>Math.Max(l.StartPoint.X,l.EndPoint.X)));
        Assert.Equal(0,lines.Min(l=>Math.Min(l.StartPoint.Y,l.EndPoint.Y)));Assert.Equal(50,lines.Max(l=>Math.Max(l.StartPoint.Y,l.EndPoint.Y)));
        var circle=Assert.Single(outline.OfType<Circle>().Where(c=>c is not Arc));Assert.Equal((20.0,25.0,5.0),(circle.Center.X,circle.Center.Y,circle.Radius));
        var arc=Assert.Single(outline.OfType<Arc>());Assert.Equal((90.0,40.0,10.0,0.0),(arc.Center.X,arc.Center.Y,arc.Radius,arc.StartAngle));
        Assert.Equal(Math.PI/2,arc.EndAngle,12);
        var spline=Assert.Single(outline.OfType<Spline>());
        Assert.Equal(2,spline.Degree);Assert.Equal(new[]{0.0,0,0,1,1,1},spline.Knots);Assert.Equal(Math.Sqrt(.5),spline.Weights[1],15);
        Assert.Equal(50,spline.ControlPoints[1].X);Assert.Equal(20,spline.ControlPoints[1].Y);
        Assert.All(entities,e=>Assert.True(e is Line or Circle or Spline or TextEntity,e.GetType().Name));
        var up=Assert.Single(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.BendUpLayer));
        Assert.Equal((30.0,0.0,30.0,50.0),(up.StartPoint.X,up.StartPoint.Y,up.EndPoint.X,up.EndPoint.Y));
        var down=Assert.Single(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.BendDownLayer));Assert.Equal(70,down.StartPoint.X);
        var notes=entities.OfType<TextEntity>().Where(t=>t.Layer.Name==SheetMetalFlatDxf.NotesLayer).Select(t=>t.Value).ToArray();
        Assert.Equal(new[]{"向上 90° R1","向下 45° R2"},notes);
        Assert.Equal("CENTER",document.Layers[SheetMetalFlatDxf.BendUpLayer].LineType.Name);Assert.Equal("DASHED",document.Layers[SheetMetalFlatDxf.BendDownLayer].LineType.Name);
        // A clockwise arc is written counter-clockwise from its end: the same arc.
        var clockwise=blank with{Loops=[blank.Loops[0] with{Curves=blank.Loops[0].Curves.SetItem(2,FlatPatternCurve.Arc(P(90,40),10,Math.PI/2,-Math.PI/2))}]};
        using var again=new MemoryStream(SheetMetalFlatDxf.Create(clockwise,DrawingCaptionLanguage.English));
        var reversed=Assert.Single(DxfReader.Read(again).Entities.OfType<Arc>());Assert.Equal(0,reversed.StartAngle,12);Assert.Equal(Math.PI/2,reversed.EndAngle,12);
        // A spline beyond what DXF takes is refused, not approximated.
        var steep=FlatPatternCurve.Spline(12,[..Enumerable.Repeat(0.0,13),..Enumerable.Repeat(1.0,13)],[..Enumerable.Range(0,13).Select(i=>P(40+i*20/12.0,10+(i%2)))],[..Enumerable.Repeat(1.0,13)]);
        var tooSteep=blank with{Loops=[..blank.Loops.Take(2),blank.Loops[2] with{Curves=[FlatPatternCurve.Line(P(40,10),P(60,10)),steep]}]};
        var refused=Assert.Throws<CadValidationException>(()=>SheetMetalFlatDxf.Create(tooSteep,DrawingCaptionLanguage.English));
        Assert.Equal("IO.FlatDxfSplineDegree",Assert.IsType<CadMessage>(refused.Data[CadMessage.DataKey]).Key);
    }
}
