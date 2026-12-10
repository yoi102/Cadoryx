using System.Collections.Immutable;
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

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the geometry of the forming tools worked out by hand (a bent strip's skins,
/// its area and moment, a dimple's footprint, an extruded hole's pierced hole), the values each tool takes and refuses, a form on a
/// developed blank (its lines in the view and in the flat DXF) and the refusals in the interface language.
/// </summary>
[Collection("Interface language")]
public sealed class SheetMetalFormShapeTests
{
    private const double T=2,K=.44;
    private static Point2d P(double x,double y)=>new(x,y);
    private static readonly GeometryAssetRef Source=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(Vector3d.Zero,new(1,1,1)),1);
    private static SheetMetalFormRecipe Form(SheetMetalFormTool tool,SheetMetalBendDirection direction=SheetMetalBendDirection.Up)=>tool switch
    {
        SheetMetalFormTool.Dimple=>new(Source,RigidTransform3d.Identity,[P(0,0)],tool,direction,0,20,4,15*Math.PI/180,1,2,0,0,1,K),
        SheetMetalFormTool.ExtrudedHole=>new(Source,RigidTransform3d.Identity,[P(0,0)],tool,direction,0,10,5,0,0,0,0,0,1,K),
        SheetMetalFormTool.Louver=>new(Source,RigidTransform3d.Identity,[P(0,0)],tool,direction,0,0,4,0,0,0,30,12,1,K),
        _=>new(Source,RigidTransform3d.Identity,[P(0,0)],tool,direction,0,0,4,0,0,0,30,10,1,K)
    };
    private static double Gap(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static string Key(Exception error)=>Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key;
    private static string Refused(Action action)=>Key(Assert.Throws<CadValidationException>(action));

    [Fact]
    public void ABentStripKeepsItsThicknessAndItsAreaAndMomentAreExact()
    {
        // An L of a 2 mm strip: along +u for 10, then up 10, its material on the left (inside the turn), inner radius 1. The picked skin
        // is outside the turn, so its arc has radius 1 + T = 3 about (7, 3), from (7, 0) to (10, 3); the other skin's arc radius 1 about
        // the same centre, from (7, 2) to (8, 3).
        var section=SheetMetalForms.Section([P(0,0),P(10,0),P(10,10)],[0,1,0],T,true);
        Assert.Equal(3,section.Reference.Length);Assert.Equal(3,section.Offset.Length);
        static void Near(Point2d expected,Point2d actual)=>Assert.True(Gap(expected,actual)<1e-12,$"{expected} {actual}");
        var arc=section.Reference[1];Assert.True(arc.IsArc&&arc.Ccw);Assert.Equal(3,arc.Radius,12);
        Near(P(7,3),arc.Center!.Value);Near(P(7,0),arc.Start);Near(P(10,3),arc.End);
        var inner=section.Offset[1];Assert.Equal(1,inner.Radius,12);Near(P(7,3),inner.Center!.Value);Near(P(7,2),inner.Start);Near(P(8,3),inner.End);
        Near(P(0,2),section.OffsetStart);Near(P(8,10),section.OffsetEnd);
        // Its area is T times its middle line (7 + π + 7); its moment about u = 0 the bottom leg's 14·3.5, the upright's 14·9 and the
        // quarter ring's 7·2π + (3³ − 1³)/3.
        var (area,moment)=SheetMetalForms.Measure(section.Loop());
        Assert.Equal(T*(14+Math.PI),area,12);
        Assert.Equal(49+126+14*Math.PI+26.0/3,moment,12);
        // Radii that do not fit the legs are refused.
        Assert.Equal("Db.SheetMetalFormRadiiTooLarge",Refused(()=>SheetMetalForms.Section([P(0,0),P(2,0),P(2,10)],[0,1,0],T,true)));
    }

    [Fact]
    public void TheFootprintsAndThePiercedHoleAreWorkedOutByHand()
    {
        // A dimple's mouth corner: the die radius on the inside of the turn going up, plus T going down; 75° of turn.
        double half=Math.Tan(37.5*Math.PI/180);
        Assert.Equal(10+1*half,SheetMetalForms.Shape(Form(SheetMetalFormTool.Dimple),T).HalfX,12);
        Assert.Equal(10+3*half,SheetMetalForms.Shape(Form(SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down),T).HalfX,12);
        // An extruded hole ⌀10, 5 high, R1: the footprint 5 + T + 1 either way; the pierced hole d + 2T + 4R − π(R + KT) − 2h going up,
        // d + 4T + 4R − π(R + KT) − 2h going down.
        var up=SheetMetalForms.Shape(Form(SheetMetalFormTool.ExtrudedHole),T);var down=SheetMetalForms.Shape(Form(SheetMetalFormTool.ExtrudedHole,SheetMetalBendDirection.Down),T);
        Assert.Equal(8,up.HalfX,12);Assert.Equal(8,down.HalfX,12);
        Assert.Equal((8-1.88*Math.PI)/2,up.PierceRadius,12);Assert.Equal((12-1.88*Math.PI)/2,down.PierceRadius,12);
        Assert.Equal(Math.PI*(64-up.PierceRadius*up.PierceRadius),up.FlatArea,9);
        // A louver 30 × 12 and a bridge 30 × 10: rectangles of half sizes 15 × 6 and 15 × 5; the louver's slit along its front side
        // short of its closed ends by T, the bridge's along both sides; the clearance 2T + 30/10.
        var louver=SheetMetalForms.Shape(Form(SheetMetalFormTool.Louver),T);
        Assert.Equal((15.0,6.0,false),(louver.HalfX,louver.HalfY,louver.Round));Assert.Equal((P(-13,-6),P(13,-6)),Assert.Single(louver.Cuts));
        Assert.Equal(7,louver.Clearance,12);Assert.Equal(3,louver.Pieces.Length);
        var bridge=SheetMetalForms.Shape(Form(SheetMetalFormTool.LancedBridge),T);
        Assert.Equal(new[]{(P(-15,-5),P(15,-5)),(P(-15,5),P(15,5))},bridge.Cuts.ToArray());Assert.Equal(7,bridge.Clearance,12);
        // A bridge's strip is longer than the bridge: its section's area, T times its middle line, is more than T times 30.
        var (area,_)=SheetMetalForms.Measure(Assert.Single(bridge.Pieces).Loop);
        Assert.True(Math.Abs(area)>T*30);
        // The outline and centre mark on the blank: a circle and two arms of half the smaller half size (at most 5).
        var outline=Assert.Single(up.Outline());Assert.Equal((FlatPatternCurveKind.Circle,8.0),(outline.Kind,outline.Radius));
        Assert.All(up.Mark(),m=>Assert.Equal(8,Gap(m.Start,m.End),12));
        Assert.Equal(4,louver.Outline().Length);Assert.All(louver.Mark(),m=>Assert.Equal(6,Gap(m.Start,m.End),12));
    }

    [Fact]
    public void ValuesAToolHasNotOrCannotFormAreRefused()
    {
        foreach(var tool in Enum.GetValues<SheetMetalFormTool>())Form(tool).Validate();
        Assert.Equal("Db.SheetMetalFormUnusedValue",Refused(()=>(Form(SheetMetalFormTool.Louver) with{Diameter=5}).Validate()));
        Assert.Equal("Db.SheetMetalFormUnusedValue",Refused(()=>(Form(SheetMetalFormTool.ExtrudedHole) with{DraftAngleRadians=.1}).Validate()));
        Assert.Equal("Db.SheetMetalFormPointCount",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{Points=[]}).Validate()));
        Assert.Equal("Db.SheetMetalFormDuplicatePoint",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{Points=[P(1,1),P(1,1)]}).Validate()));
        Assert.Equal("Db.SheetMetalFormKFactor",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{KFactor=1.5}).Validate()));
        Assert.Equal("Db.SheetMetalFormAngle",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{AngleRadians=7}).Validate()));
        Assert.Equal("Db.SheetMetalFormHeight",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{Height=0}).Validate()));
        Assert.Equal("Db.SheetMetalFormDiameter",Refused(()=>(Form(SheetMetalFormTool.ExtrudedHole) with{Diameter=0}).Validate()));
        Assert.Equal("Db.SheetMetalFormDraft",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{DraftAngleRadians=85*Math.PI/180}).Validate()));
        Assert.Equal("Db.SheetMetalFormSize",Refused(()=>(Form(SheetMetalFormTool.LancedBridge) with{Width=0}).Validate()));
        Assert.Equal("Db.SheetMetalFormValueRange",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{DieRadius=-1}).Validate()));
        Assert.Equal("Db.SheetMetalFormUnknownTool",Refused(()=>(Form(SheetMetalFormTool.Dimple) with{Tool=(SheetMetalFormTool)9}).Validate()));
        // Shapes that cannot be formed.
        FormShape Shape(SheetMetalFormRecipe r)=>SheetMetalForms.Shape(r,T);
        Assert.Equal("Db.SheetMetalFormDimpleNoFloor",Refused(()=>Shape(Form(SheetMetalFormTool.Dimple) with{DraftAngleRadians=70*Math.PI/180})));
        Assert.Equal("Db.SheetMetalFormRadiiTooLarge",Refused(()=>Shape(Form(SheetMetalFormTool.Dimple) with{PunchRadius=9})));
        Assert.Equal("Db.SheetMetalFormCollarTooLow",Refused(()=>Shape(Form(SheetMetalFormTool.ExtrudedHole,SheetMetalBendDirection.Down) with{Height=2})));
        Assert.Equal("Db.SheetMetalFormNoPierce",Refused(()=>Shape(Form(SheetMetalFormTool.ExtrudedHole) with{Height=20})));
        Assert.Equal("Db.SheetMetalFormOpeningTooLow",Refused(()=>Shape(Form(SheetMetalFormTool.Louver) with{Height=T})));
        Assert.Equal("Db.SheetMetalFormLouverTooShort",Refused(()=>Shape(Form(SheetMetalFormTool.Louver) with{Length=4*T})));
        Assert.Equal("Db.SheetMetalFormLouverTooNarrow",Refused(()=>Shape(Form(SheetMetalFormTool.Louver) with{Width=2,Height=10})));
        Assert.Equal("Db.SheetMetalFormBridgeTooShort",Refused(()=>Shape(Form(SheetMetalFormTool.LancedBridge) with{Length=8})));
        // Each refusal reads in the interface language.
        var steep=Assert.Throws<CadValidationException>(()=>Shape(Form(SheetMetalFormTool.Dimple) with{DraftAngleRadians=70*Math.PI/180}));
        Assert.StartsWith("The dimple's side reaches its axis",InCulture("en-US",()=>CadMessageText.Of(steep)));
        Assert.DoesNotContain("The dimple",InCulture("zh-CN",()=>CadMessageText.Of(steep)));
        Assert.DoesNotContain("The dimple",InCulture("ja-JP",()=>CadMessageText.Of(steep)));
    }

    [Fact]
    public void TheToolsValuesAreParametersAndTheTreeNamesTheirSize()
    {
        var dimple=Form(SheetMetalFormTool.Dimple);
        Assert.Equal(new[]{"Diameter","Height","DraftAngle","DieRadius","PunchRadius","BendRadius","KFactor","Angle"},SheetMetalFormParameters.Keys(dimple));
        Assert.Equal(new[]{"Height","Length","Width","BendRadius","KFactor","Angle"},SheetMetalFormParameters.Keys(Form(SheetMetalFormTool.Louver)));
        Assert.Equal(6,SheetMetalFormParameters.Write(dimple,"Height",6).Height);Assert.True(SheetMetalFormParameters.IsAngle("DraftAngle"));
        Assert.Equal("⌀20 × 4",SheetMetalFormParameters.Size(dimple));Assert.Equal("30 × 12 × 4",SheetMetalFormParameters.Size(Form(SheetMetalFormTool.Louver)));
        Assert.Equal(dimple,dimple with{Points=[P(0,0)]});Assert.NotEqual(dimple,dimple with{Points=[P(0,1)]});
    }

    /// <summary>A blank 100 × 60 with a louver at (30, 20) and an extruded hole at (70, 40), as the kernel lays them down.</summary>
    private static SheetMetalFlatPattern Blank()
    {
        var louver=SheetMetalForms.Shape(Form(SheetMetalFormTool.Louver),T);var hole=SheetMetalForms.Shape(Form(SheetMetalFormTool.ExtrudedHole),T);
        FlatPatternCurve Moved(FlatPatternCurve c,double x,double y)=>c.Kind==FlatPatternCurveKind.Circle?FlatPatternCurve.Circle(P(c.Center.X+x,c.Center.Y+y),c.Radius):
            FlatPatternCurve.Line(P(c.Start.X+x,c.Start.Y+y),P(c.End.X+x,c.End.Y+y));
        FlatPatternForm At(FormShape s,double x,double y)=>new(s.Tool,P(x,y),[..s.Outline().Select(c=>Moved(c,x,y))],
            [..s.Cuts.Select(c=>FlatPatternCurve.Line(P(c.From.X+x,c.From.Y+y),P(c.To.X+x,c.To.Y+y)))],[..s.Mark().Select(c=>Moved(c,x,y))]);
        FlatPatternCurve[] outline=[FlatPatternCurve.Line(P(0,0),P(100,0)),FlatPatternCurve.Line(P(100,0),P(100,60)),FlatPatternCurve.Line(P(100,60),P(0,60)),FlatPatternCurve.Line(P(0,60),P(0,0))];
        return new SheetMetalFlatPattern(T,K,[new(true,[..outline]),new(false,[FlatPatternCurve.Circle(P(70,40),hole.PierceRadius)])],[])
            {Forms=[At(louver,30,20),At(hole,70,40)]};
    }

    [Fact]
    public void AFormOnTheBlankIsDrawnAsPhantomLinesAndItsCutsAsOutline()
    {
        var blank=Blank();blank.Validate();
        Assert.Equal("Db.InvalidFlatPatternForm",Refused(()=>(blank with{Forms=[blank.Forms[0] with{Outline=[]}]}).Validate()));
        // Turned a quarter, a form turns with the blank.
        var turned=blank.Oriented(new FlatPatternOrientation(1,false));
        var (low,_)=blank.Extent();var (turnedLow,_)=turned.Extent();
        Assert.Equal(new FlatPatternOrientation(1,false).Apply(blank.Forms[1].Centre),turned.Forms[1].Centre);
        Assert.NotEqual(low,turnedLow);
        // The view: the outline and the pierced hole as visible lines, each form's outline and mark as phantom lines, the slit visible.
        var strokes=SheetMetalFlatViews.Strokes(blank);
        Assert.Equal(4+2+1+2,strokes.Count(s=>s.Kind==DrawingLineKind.FormOutline));
        Assert.Equal(4+1+1,strokes.Count(s=>s.Kind==DrawingLineKind.Sharp));
        Assert.All(strokes,s=>{s.Validate();Assert.False(s.Hidden);});
        // The flat DXF: the cuts on OUTLINE, the footprints and marks on FORMS drawn with PHANTOM.
        using var stream=new MemoryStream(SheetMetalFlatDxf.Create(blank,DrawingCaptionLanguage.English));var document=DxfReader.Read(stream);
        var entities=document.Entities.ToArray();
        Assert.Equal(4+1+1,entities.Count(e=>e.Layer.Name==SheetMetalFlatDxf.OutlineLayer));
        var forms=entities.Where(e=>e.Layer.Name==SheetMetalFlatDxf.FormsLayer).ToArray();
        Assert.Equal(4+2+1+2,forms.Length);Assert.Equal("PHANTOM",document.Layers[SheetMetalFlatDxf.FormsLayer].LineType.Name);
        var footprint=Assert.Single(forms.OfType<Circle>());Assert.Equal((70.0,40.0,8.0),(footprint.Center.X,footprint.Center.Y,footprint.Radius));
        var slit=entities.OfType<Line>().Single(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer&&l.StartPoint.Y==14&&l.EndPoint.Y==14);
        Assert.Equal(26,Math.Abs(slit.EndPoint.X-slit.StartPoint.X),12);
        // A blank without forms has no FORMS layer.
        using var plain=new MemoryStream(SheetMetalFlatDxf.Create(blank with{Forms=[]},DrawingCaptionLanguage.English));
        Assert.DoesNotContain(DxfReader.Read(plain).Layers,l=>l.Name==SheetMetalFlatDxf.FormsLayer);
    }
}
