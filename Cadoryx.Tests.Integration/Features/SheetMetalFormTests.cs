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
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): forming tools on sheet metal. Every tool, up and down, is formed exactly
/// (planes, cylinders, cones and tori only; the body's volume is the plate's less each footprint and plus each form's section volume,
/// worked out by hand for a dimple), refuses instances too close to the outline, a bend, a hole or each other and values that cannot be
/// formed, follows its face when the model changes and goes stale when the face is gone; flat patterns keep the blank whole with each
/// form's outline, centre, pierced hole and slits at the places worked out by hand, also with a form after a form, and the flat DXF, the
/// drawing and the file carry them; the tool picks its face and places in the main view and opens again from the tree.
/// </summary>
public sealed class SheetMetalFormTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    private const double T=2,K=.44;
    /// <summary>The plate's top face: z = T, facing up.</summary>
    private static readonly RigidTransform3d Top=new(new(0,0,T),Quaterniond.Identity);
    /// <summary>A source for recipes only measured, never evaluated.</summary>
    private static readonly GeometryAssetRef Unused=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(Vector3d.Zero,new(1,1,1)),1);
    /// <summary>A 100 × 60 plate, 2 mm thick, from z = 0 to 2, inner bend radius 1 and K-factor 0.44, with the flanges given.</summary>
    private static SheetMetalRecipe Plate(params SheetMetalFlange[] flanges)=>new(Rectangle,T,1,K,[..flanges],RigidTransform3d.Identity);
    private static double Allowance=>Math.PI/2*(1+K*T);

    internal static SheetMetalFormRecipe Form(GeometryAssetRef source,SheetMetalFormTool tool,SheetMetalBendDirection direction,params Point2d[] points)=>tool switch
    {
        // ⌀20 at the mouth, 4 deep, 15° sides, die radius 1, punch radius 2.
        SheetMetalFormTool.Dimple=>new(source,Top,[..points],tool,direction,0,20,4,15*Math.PI/180,1,2,0,0,1,K),
        // A ⌀10 bore with a collar 5 high, bent with R1.
        SheetMetalFormTool.ExtrudedHole=>new(source,Top,[..points],tool,direction,0,10,5,0,0,0,0,0,1,K),
        // 30 long, 12 wide, opening 4 high.
        SheetMetalFormTool.Louver=>new(source,Top,[..points],tool,direction,0,0,4,0,0,0,30,12,1,K),
        // 30 long, 10 wide, raised 4.
        _=>new(source,Top,[..points],tool,direction,0,0,4,0,0,0,30,10,1,K)
    };

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}internal Guid Sheet {get;private set;}internal Guid View {get;}=Guid.NewGuid();
        internal Fixture(){Session=new(DocumentSnapshot.Create("Forms"),Assets,Kernel,new InlineSessionDispatcher());}
        internal async Task Init(SheetMetalRecipe plate){await Session.ExecuteAsync(new AddBodyCommand(plate,"Plate"));}
        internal Cadoryx.Db.CadBody Body=>Session.Snapshot.Bodies.Values.Single();
        internal async Task Place(Func<GeometryAssetRef,SheetMetalFormRecipe> form,string name="Form")=>
            await Session.ExecuteAsync(new AddSheetMetalFormCommand(Body.Id,form(Body.Geometry),name));
        internal FeatureDefinition Feature(string name)=>Session.Snapshot.Features.Values.Single(f=>f.Name==name);
        internal async Task AddFlatView()
        {
            var sheet=DrawingSheetTemplate.Create("Flat");Sheet=sheet.Id;
            await Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await Session.ExecuteAsync(SheetMetalFlatViewCommands.AddView(Sheet,View,"Flat",new(140,100),.5,null,null));
        }
        internal TechnicalDrawingSheet Page=>Session.Snapshot.DrawingSheets[Sheet];
        internal TechnicalDrawingView Flat=>Page.Views.Single(v=>v.Id==View);
        internal SheetMetalFlatPattern Blank=>Flat.FlatPattern!;
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }

    private static double Gap(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static string Key(Exception error)=>Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key;
    /// <summary>The area inside a loop of lines and arcs (shoelace over its ends plus each arc's segment).</summary>
    private static double Area(FlatPatternLoop loop)
    {
        if(loop.Curves is [{Kind:FlatPatternCurveKind.Circle} circle])return Math.PI*circle.Radius*circle.Radius;
        double area=0;
        foreach(var c in loop.Curves)
        {
            area+=(c.Start.X*c.End.Y-c.End.X*c.Start.Y)/2;
            if(c.Kind==FlatPatternCurveKind.Arc)area+=c.Radius*c.Radius*(c.Sweep-Math.Sin(c.Sweep))/2;
        }
        return Math.Abs(area);
    }
    /// <summary>Whether a line joins the two points, either way round.</summary>
    private static bool SameLine(FlatPatternCurve line,Point2d a,Point2d b)=>line.Kind==FlatPatternCurveKind.Line&&
        (Gap(line.Start,a)<1e-6&&Gap(line.End,b)<1e-6||Gap(line.Start,b)<1e-6&&Gap(line.End,a)<1e-6);

    /// <summary>The faces of the body whose surface is not a plane, cylinder, cone, sphere or torus, with where they are.</summary>
    private static string[] InexactFaces(GeometryAssetRef geometry,IAssetStore assets)
    {
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);
        var faces=shape.GetFaces();
        try
        {
            return [..faces.Select(f=>(Type:f.GetFaceSurfaceSnapshot().SurfaceType,Box:f.GetBoundingBox()))
                .Where(f=>f.Type is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or
                    global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere))
                .Select(f=>$"{f.Type} {f.Box.Minimum}..{f.Box.Maximum}")];
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    public static TheoryData<SheetMetalFormTool,SheetMetalBendDirection> Tools()
    {
        var data=new TheoryData<SheetMetalFormTool,SheetMetalBendDirection>();
        foreach(var tool in Enum.GetValues<SheetMetalFormTool>())foreach(var direction in new[]{SheetMetalBendDirection.Up,SheetMetalBendDirection.Down})data.Add(tool,direction);
        return data;
    }

    [Theory]
    [MemberData(nameof(Tools))]
    public async Task EachToolIsFormedExactlyWithTheSheetThickness(SheetMetalFormTool tool,SheetMetalBendDirection direction)
    {
        await using var fixture=new Fixture();await fixture.Init(Plate());
        // The plate's own sides are surfaces of linear extrusion of its outline's lines (this OCCT build does not make them planes);
        // the forms add none.
        var plate=InexactFaces(fixture.Body.Geometry,fixture.Assets);
        Assert.Equal(4,plate.Length);Assert.All(plate,f=>Assert.StartsWith("GeomAbs_SurfaceOfExtrusion",f));
        await fixture.Place(g=>Form(g,tool,direction,new(30,30),new(70,30)));
        var body=fixture.Body;var feature=fixture.Session.Snapshot.Features[body.Producer!.Value];var recipe=(SheetMetalFormRecipe)feature.Recipe;
        Assert.Equal(BodyKind.Solid,body.Geometry.Kind);
        var shape=SheetMetalForms.Shape(recipe,T);
        // Each footprint goes through the plate and its formed material comes in.
        Assert.Equal(100*60*T-2*shape.FootprintArea*T+2*shape.Volume,body.Geometry.VolumeMm3,3);
        var inexact=InexactFaces(body.Geometry,fixture.Assets);Assert.True(inexact.Order().SequenceEqual(plate.Order()),string.Join("; ",inexact));
        var bounds=body.Geometry.Bounds;bool up=direction==SheetMetalBendDirection.Up;
        switch(tool)
        {
            // A dimple's floor is 4 from the picked face on the picked skin; going down its other skin is T further.
            case SheetMetalFormTool.Dimple:if(up)Assert.Equal(T+4,bounds.Max.Z,4);else Assert.Equal(-4,bounds.Min.Z,4);break;
            // The collar's end is 5 from the picked face.
            case SheetMetalFormTool.ExtrudedHole:if(up)Assert.Equal(T+5,bounds.Max.Z,4);else Assert.Equal(T-5,bounds.Min.Z,4);break;
            // The bridge's picked skin is 4 from the face.
            case SheetMetalFormTool.LancedBridge:if(up)Assert.Equal(T+4,bounds.Max.Z,4);else Assert.Equal(-4,bounds.Min.Z,4);break;
        }
        // Its values are parameters of the document.
        Assert.Contains(ParameterTargets.All(fixture.Session.Snapshot),t=>t.Kind==ParameterTargetKind.Feature&&t.Owner==feature.Id.Value&&t.Property=="Height");
    }

    [Fact]
    public void ADimpleHasTheVolumeItsSectionGivesByHand()
    {
        // A straight-sided cup pressed 4 deep with sharp tool corners (draft 0, die and punch radii 0) into a 2 mm sheet at ⌀20: the bore
        // is the picked skin, so the sheet bends round the die with its outer skin at radius T about (r + T, −T) and round the punch with
        // its outer skin at radius T about (r, −h). The footprint is the disc r + T. By Pappus (a quarter disc of radius T has its centroid
        // 4T/(3π) from its corner): the mouth corner, the wall ring r..r+T from −h to −T, the floor disc r, T thick, and the floor corner.
        double r=10,h=4;
        var recipe=new SheetMetalFormRecipe(Unused,Top,[new(50,30)],SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,0,2*r,h,0,0,0,0,0,1,K);
        var shape=SheetMetalForms.Shape(recipe,T);
        double ring(double a,double b,double height)=>Math.PI*(b*b-a*a)*height;
        double corner(double centre,double sign)=>Math.PI*T*T/4*2*Math.PI*(centre+sign*4*T/(3*Math.PI));
        double expected=corner(r+T,-1)+ring(r,r+T,h-T)+Math.PI*r*r*T+corner(r,1);
        // That is 288π + 44π² mm³.
        Assert.Equal(288*Math.PI+44*Math.PI*Math.PI,expected,9);
        Assert.Equal(expected,shape.Volume,9);
        Assert.Equal(r+T,shape.HalfX,12);
    }

    [Fact]
    public async Task InstancesTooCloseToTheOutlineABendAHoleOrEachOtherAreRefusedWithTheReason()
    {
        // A flange on the near side (y = 0) and a ⌀10 cut-out at (80, 45). The dimple's footprint has radius 10 + (1 + 2)·tan 37.5°
        // ≈ 12.30 going down; it keeps 2T + 24.6/10 ≈ 6.46 from everything.
        await using var fixture=new Fixture();
        await fixture.Init(Plate(new SheetMetalFlange(0,20)) with{RoundCutouts=[new(new(80,45),5)]});
        var down=SheetMetalForms.Shape(Form(Unused,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,new Point2d(50,30)),T);
        Assert.Equal(10+3*Math.Tan(37.5*Math.PI/180),down.HalfX,9);Assert.Equal(4+2*down.HalfX/10,down.Clearance,12);
        async Task<string> Refused(params Point2d[] points)=>Key(await Assert.ThrowsAsync<CadValidationException>(()=>
            fixture.Place(g=>Form(g,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,points))));
        // 15 from the left side: 2.7 from the outline.
        Assert.Equal("Kernel.SheetMetalFormNearOutline",await Refused(new Point2d(15,30)));
        // 16 from the flange's bend, which begins at y = 0: 3.7 from it.
        Assert.Equal("Kernel.SheetMetalFormNearBend",await Refused(new Point2d(50,16)));
        // 18 from the cut-out's centre: 0.7 from its edge.
        Assert.Equal("Kernel.SheetMetalFormNearHole",await Refused(new Point2d(80,27)));
        // Two dimples 26 apart: 1.4 between their footprints.
        Assert.Equal("Kernel.SheetMetalFormNearInstance",await Refused(new(25,35),new(51,35)));
        // A place off the face.
        Assert.Equal("Kernel.SheetMetalFormFaceMissing",await Refused(new Point2d(150,30)));
        // Values that cannot be formed: a side so steep it meets the axis, a collar too high for any hole to be pierced.
        var steep=await Assert.ThrowsAsync<CadValidationException>(()=>fixture.Place(g=>Form(g,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,new Point2d(40,35)) with{DraftAngleRadians=70*Math.PI/180}));
        Assert.Equal("Db.SheetMetalFormDimpleNoFloor",Key(steep));
        var tall=await Assert.ThrowsAsync<CadValidationException>(()=>fixture.Place(g=>Form(g,SheetMetalFormTool.ExtrudedHole,SheetMetalBendDirection.Up,new Point2d(40,35)) with{Height=20}));
        Assert.Equal("Db.SheetMetalFormNoPierce",Key(tall));
        // Nothing was added; a place that keeps its distance is formed.
        Assert.Single(fixture.Session.Snapshot.Features);
        await fixture.Place(g=>Form(g,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,new Point2d(30,35)));
        Assert.Equal(2,fixture.Session.Snapshot.Features.Count);
    }

    [Fact]
    public async Task TheBlankOfAnExtrudedHoleHasItsPiercedHoleFromTheKFactorAndItsOutline()
    {
        await using var fixture=new Fixture();await fixture.Init(Plate(new SheetMetalFlange(0,20)));
        // The plate without the form, laid down by the same walk.
        SheetMetalFlatPattern plain;
        using(var shape=OcctGeometryBridge.ReadShape(fixture.Body.Geometry,fixture.Assets))plain=OcctGeometryKernel.DevelopShape(shape,K,0,default);
        await fixture.Place(g=>Form(g,SheetMetalFormTool.ExtrudedHole,SheetMetalBendDirection.Up,new Point2d(50,35)),"Collar");
        await fixture.AddFlatView();
        var blank=fixture.Blank;Assert.Null(fixture.Flat.StaleReason);
        // The pierced hole: the flat ring from it to the footprint's edge (r = 5 + T + 1 = 8) becomes the bend (π/2·(R + K·T)) and the
        // collar's straight wall above it (h − R = 4): D = 16 − 2·(π/2·1.88 + 4) = 8 − 1.88π ≈ 2.094.
        double pierce=SheetMetalForms.PierceDiameter(10,5,T,1,K,false);
        Assert.Equal(8-1.88*Math.PI,pierce,12);
        // The blank stays whole: the plate and the flange laid out as without the form, the same size and the same bend line, seen
        // from the other skin. The plain plate is laid down from its largest face in the body's order, the outer skin (z = 0), so it is
        // seen from below and its flange's bend is DOWN. The formed plate is laid down from the face the form was placed on, the top
        // skin (z = T): its blank is the plain one mirrored in y and the bend is UP. (Until the sketched bends were merged, 2026-12-10,
        // a bend strip laid down from the top skin faced −z, the blank did not unify, and the walk fell back to the outer skin.)
        var (low,high)=blank.Extent();var (plainLow,plainHigh)=plain.Extent();
        Assert.True(Gap(low,new(plainLow.X,-plainHigh.Y))<1e-6&&Gap(high,new(plainHigh.X,-plainLow.Y))<1e-6,$"{low}..{high} vs {plainLow}..{plainHigh}");
        Assert.Equal(100,high.X-low.X,6);Assert.Equal(60+20+Allowance,high.Y-low.Y,6);
        var bend=Assert.Single(blank.Bends);var plainBend=Assert.Single(plain.Bends);
        Assert.Equal(SheetMetalBendDirection.Down,plainBend.Direction);Assert.Equal(SheetMetalBendDirection.Up,bend.Direction);
        Assert.Equal(-plainBend.Start.Y,bend.Start.Y,6);Assert.Equal(-plainBend.End.Y,bend.End.Y,6);
        // The flange's bend is BA/2 beyond the plate's side y = 0, and a point (x, y) of the plate is at (low.X + x, high.Y − 60 + y).
        Point2d At(double x,double y)=>new(low.X+x,high.Y-60+y);
        Assert.Equal(At(0,-Allowance/2).Y,bend.Start.Y,6);Assert.Equal(At(0,-Allowance/2).Y,bend.End.Y,6);
        var hole=Assert.Single(blank.Loops,l=>!l.Outer).Curves.Single();
        Assert.Equal(FlatPatternCurveKind.Circle,hole.Kind);Assert.Equal(pierce/2,hole.Radius,6);Assert.True(Gap(hole.Center,At(50,35))<1e-6,$"{hole.Center}");
        // The form: its footprint's circle (radius 8) and its centre mark (arms 4) at the place, no cuts.
        var form=Assert.Single(blank.Forms);
        Assert.Equal(SheetMetalFormTool.ExtrudedHole,form.Tool);Assert.True(Gap(form.Centre,At(50,35))<1e-6);
        var outline=Assert.Single(form.Outline);Assert.Equal(FlatPatternCurveKind.Circle,outline.Kind);Assert.Equal(8,outline.Radius,9);
        Assert.True(Gap(outline.Center,At(50,35))<1e-6);
        Assert.Empty(form.Cuts);Assert.Equal(2,form.Mark.Length);Assert.All(form.Mark,m=>Assert.Equal(8,Gap(m.Start,m.End),9));
        // The view draws them as phantom lines, the page as narrow phantom lines.
        Assert.Equal(3,fixture.Flat.Strokes.Count(s=>s.Kind==DrawingLineKind.FormOutline&&!s.Hidden));
        var page=DrawingPageLayout.Create(fixture.Page,1,1);
        Assert.Contains(page.Lines,l=>l.Phantom&&!l.Hidden);
        // The kernel gives the same blank.
        var developed=await fixture.Kernel.DevelopFlatPatternAsync(fixture.Session.Snapshot,fixture.Body.Id,fixture.Assets);
        Assert.Equal(pierce/2,Assert.Single(developed.Loops,l=>!l.Outer).Curves.Single().Radius,6);Assert.Single(developed.Forms);
    }

    [Fact]
    public async Task LouversAndBridgesAreCutInTheBlankAndAFormAfterAFormIsLaidDownToo()
    {
        await using var fixture=new Fixture();await fixture.Init(Plate());
        // A louver turned 90° about the face's normal: its length along y.
        await fixture.Place(g=>Form(g,SheetMetalFormTool.Louver,SheetMetalBendDirection.Up,new Point2d(25,28)) with{AngleRadians=Math.PI/2},"Louver");
        // A second forming tool after the first: a bridge, cut along both of its sides.
        await fixture.Place(g=>Form(g,SheetMetalFormTool.LancedBridge,SheetMetalBendDirection.Down,new Point2d(70,32)),"Bridge");
        await fixture.AddFlatView();
        var blank=fixture.Blank;Assert.Null(fixture.Flat.StaleReason);
        // Nothing is pierced: the blank is the plate.
        var outer=Assert.Single(blank.Loops);Assert.Equal(100*60,Area(outer),6);Assert.Empty(blank.Bends);
        Assert.Equal(2,blank.Forms.Length);
        var louver=blank.Forms[0];var bridge=blank.Forms[1];
        Assert.Equal((SheetMetalFormTool.Louver,SheetMetalFormTool.LancedBridge),(louver.Tool,bridge.Tool));
        // The blank lies where the walk lays it, the plate's corner (0, 0) at its lowest point o.
        var (o,high)=blank.Extent();Assert.Equal(100,high.X-o.X,6);Assert.Equal(60,high.Y-o.Y,6);
        Point2d At(double x,double y)=>new(o.X+x,o.Y+y);
        // The louver: a point (x, y) of its own frame is at (25 − y, 28 + x); its slit from (−L/2 + T, −W/2) to (L/2 − T, −W/2) is
        // x = 31 from y = 15 to 41, its footprint 19..31 × 13..43.
        var slit=Assert.Single(louver.Cuts);Assert.True(SameLine(slit,At(31,15),At(31,41)),$"{slit.Start} {slit.End} low {o}");
        Assert.Equal(4,louver.Outline.Length);
        Assert.Contains(louver.Outline,c=>SameLine(c,At(19,13),At(31,13)));Assert.Contains(louver.Outline,c=>SameLine(c,At(31,43),At(19,43)));
        Assert.True(Gap(louver.Centre,At(25,28))<1e-6);
        // The bridge: both sides cut, y = 27 and 37 from x = 55 to 85.
        Assert.Equal(2,bridge.Cuts.Length);
        Assert.Contains(bridge.Cuts,c=>SameLine(c,At(55,27),At(85,27)));Assert.Contains(bridge.Cuts,c=>SameLine(c,At(55,37),At(85,37)));
        Assert.True(Gap(bridge.Centre,At(70,32))<1e-6);
        // The cuts are drawn as visible lines, the outlines and marks as phantom lines.
        Assert.Equal(4+2+4+2,fixture.Flat.Strokes.Count(s=>s.Kind==DrawingLineKind.FormOutline));
        Assert.Equal(4+1+2,fixture.Flat.Strokes.Count(s=>s.Kind==DrawingLineKind.Sharp));

        // The flat DXF from the kernel's blank: the cuts on OUTLINE, the footprints and marks on FORMS, read back 1:1.
        using var files=new TestFiles();string path=files.PathFor("forms.dxf");
        var developed=await fixture.Kernel.DevelopFlatPatternAsync(fixture.Session.Snapshot,fixture.Body.Id,fixture.Assets);
        Assert.Equal(2,developed.Forms.Length);
        SheetMetalFlatDxf.Write(developed,DrawingCaptionLanguage.English,path);
        ACadSharp.CadDocument document;using(var stream=File.OpenRead(path))document=DxfReader.Read(stream);var entities=document.Entities.ToArray();
        var outline=entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer).ToArray();
        Assert.Equal(4+1+2,outline.Length);
        double left=outline.Min(l=>Math.Min(l.StartPoint.X,l.EndPoint.X));
        Assert.Contains(outline,l=>Math.Abs(l.StartPoint.X-left-31)<1e-6&&Math.Abs(l.EndPoint.X-left-31)<1e-6&&Math.Abs(Math.Abs(l.EndPoint.Y-l.StartPoint.Y)-26)<1e-6);
        var forms=entities.Where(e=>e.Layer.Name==SheetMetalFlatDxf.FormsLayer).ToArray();
        Assert.Equal(4+2+4+2,forms.Length);Assert.All(forms,e=>Assert.IsType<Line>(e));
        Assert.Equal("PHANTOM",forms[0].Layer.LineType.Name);
    }

    /// <summary>
    /// A form that is no longer where it was placed (here the body as it was before the form, and the form said to be somewhere else) is
    /// not laid down on a blank that would be wrong: the development is refused with the form's name.
    /// </summary>
    [Fact]
    public async Task ABlankIsRefusedWithTheFormsNameWhenTheFormIsNoLongerWhereItWasPlaced()
    {
        await using var fixture=new Fixture();await fixture.Init(Plate());
        var plain=fixture.Body.Geometry;
        await fixture.Place(g=>Form(g,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Up,new Point2d(30,30)),"Dimple A");
        var snapshot=fixture.Session.Snapshot;var body=fixture.Body;var feature=fixture.Feature("Dimple A");
        async Task<string> Refusal(DocumentSnapshot changed)
        {
            var error=await Record.ExceptionAsync(()=>fixture.Kernel.DevelopFlatPatternAsync(changed,body.Id,fixture.Assets));
            Assert.Equal("Kernel.FlatPatternFormMoved",Key(Assert.IsType<CadValidationException>(error)));
            return error!.Message;
        }
        // The body without its dimple.
        Assert.Contains("Dimple A",await Refusal(snapshot with{Bodies=snapshot.Bodies.SetItem(body.Id,body with{Geometry=plain})}));
        // The dimple said to be 30 mm further along.
        var moved=(SheetMetalFormRecipe)feature.Recipe with{Points=[new(60,30)]};
        Assert.Contains("Dimple A",await Refusal(snapshot with{Features=snapshot.Features.SetItem(feature.Id,feature with{Recipe=moved})}));
        // As it is, the blank is made.
        Assert.Single((await fixture.Kernel.DevelopFlatPatternAsync(snapshot,body.Id,fixture.Assets)).Forms);
    }

    [Fact]
    public async Task AFormFollowsItsFaceAndIsStaleWhenTheFaceIsGone()
    {
        await using var fixture=new Fixture();await fixture.Init(Plate());
        await fixture.Place(g=>Form(g,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Up,new Point2d(30,30)),"Dimple");
        var plate=fixture.Feature("Plate");var form=fixture.Feature("Dimple");
        var shape=SheetMetalForms.Shape((SheetMetalFormRecipe)form.Recipe,T);double dimple=shape.Volume-shape.FootprintArea*T;
        // A longer plate: the face is still at z = 2 and holds the place, so the dimple is made on it again.
        var longer=Plate() with{Profile=[new(0,0),new(140,0),new(140,60),new(0,60)]};
        await fixture.Session.ExecuteAsync(new RecomputeCommand(plate.Id,longer));
        Assert.False(fixture.Feature("Dimple").IsStale);
        Assert.Equal(140*60*T+dimple,fixture.Body.Geometry.VolumeMm3,3);
        // A thicker plate has its top face at z = 3: the dimple's face is gone, and the tree says why.
        await fixture.Session.ExecuteAsync(new RecomputeCommand(plate.Id,longer with{Thickness=3}));
        var stale=fixture.Feature("Dimple");Assert.True(stale.IsStale);
        var (kind,text)=ModelTreeFeatureProblem.Of(fixture.Session.Snapshot,stale);
        Assert.Equal(FeatureProblemKind.Error,kind);Assert.Equal(Cadoryx.Lang.Strings.Strings.FeatureProblemSheetMetalForm,text);
        // Back to 2 mm, the dimple is there again.
        await fixture.Session.ExecuteAsync(new RecomputeCommand(plate.Id,longer));
        Assert.False(fixture.Feature("Dimple").IsStale);Assert.Equal(140*60*T+dimple,fixture.Body.Geometry.VolumeMm3,3);
        // Suppressed and restored, it is made again.
        await fixture.Session.ExecuteAsync(new SetFeatureSuppressionCommand(stale.Id,true));Assert.True(fixture.Feature("Dimple").IsSuppressed);
        await fixture.Session.ExecuteAsync(new SetFeatureSuppressionCommand(stale.Id,false));
        Assert.False(fixture.Feature("Dimple").IsStale);Assert.Equal(140*60*T+dimple,fixture.Body.Geometry.VolumeMm3,3);
    }

    [Fact]
    public async Task FormsAndTheirFlatViewAreSavedWithTheirCapabilityAndReadBack()
    {
        await using var fixture=new Fixture();await fixture.Init(Plate());using var files=new TestFiles();var storage=new CadDocumentStorage();
        string plain=files.PathFor("plain.cadoryx");await fixture.Session.SaveAsync(storage,plain);
        Assert.DoesNotContain(SheetMetalFormCapability.Name,CadoryxArchive.Manifest(plain).RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadoryxArchive.Manifest(plain).ApplicationVersion);
        await fixture.Place(g=>Form(g,SheetMetalFormTool.Louver,SheetMetalBendDirection.Down,new(30,30),new(70,30)) with{AngleRadians=.25},"Louvers");
        await fixture.AddFlatView();
        string path=files.PathFor("forms.cadoryx");await fixture.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalFormCapability.Name,manifest.RequiredCapabilities);Assert.Contains(SheetMetalFlatViewCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,manifest.ApplicationVersion);Assert.Equal("0.7.28",manifest.ApplicationVersion);
        using var loaded=await storage.LoadAsync(path,fixture.Assets);loaded.Snapshot.Validate();
        var saved=(SheetMetalFormRecipe)fixture.Feature("Louvers").Recipe;
        var read=(SheetMetalFormRecipe)loaded.Snapshot.Features.Values.Single(f=>f.Name=="Louvers").Recipe;
        Assert.Equal(saved with{Source=read.Source},read);Assert.Equal(saved.Points.ToArray(),read.Points.ToArray());
        var before=fixture.Blank.Forms;var after=loaded.Snapshot.DrawingSheets[fixture.Sheet].Views.Single().FlatPattern!.Forms;
        Assert.Equal(before.Length,after.Length);
        foreach(var (a,b) in before.Zip(after))
        {
            Assert.Equal((a.Tool,a.Centre),(b.Tool,b.Centre));
            foreach(var (x,y) in a.Outline.Concat(a.Cuts).Concat(a.Mark).Zip(b.Outline.Concat(b.Cuts).Concat(b.Mark)))
                Assert.Equal((x.Kind,x.Start,x.End,x.Center,x.Radius),(y.Kind,y.Start,y.End,y.Center,y.Radius));
        }
        // Without the declaration the file is refused, not read without its forms.
        string undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=[..m.RequiredCapabilities.Where(c=>c!=SheetMetalFormCapability.Name)]});
        await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(undeclared,fixture.Assets));
    }

    /// <summary>The tool in the document: the face and places picked in the main view, a click on a form takes it away, Enter keeps
    /// them, the tree opens them again, Esc gives a new one up.</summary>
    [Fact]
    public async Task TheToolPicksItsFaceAndPlacesInTheMainViewAndOpensAgainFromTheTree()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        var (initial,part)=TestDocuments.SinglePart();
        var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            document.SelectedTargetPart=part;
            await session.ExecuteAsync(new AddBodyCommand(Plate() with{BendRadius=1.5,KFactor=.4},"Plate",part));
            var body=session.Snapshot.Bodies.Values.Single();
            ModelPick TopAt(double x,double y)
            {
                var current=session.Snapshot.Bodies.Values.Single();
                using var shape=OcctGeometryBridge.ReadShape(current.Geometry,assets);using var map=TopologySnapshot.Create(shape);
                var row=map.Topology.First(t=>
                {
                    if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
                    using var face=map.CopySubshape(t.Selection);var box=face.GetBoundingBox();
                    return Math.Abs(box.Minimum.Z-T)<1e-6&&Math.Abs(box.Maximum.Z-T)<1e-6&&box.Maximum.X-box.Minimum.X>50;
                });
                var path=session.Snapshot.EnumerateOccurrences().First(o=>o.DefinitionId==part).Path;
                return new(path,current.Id,row.Selection.Index,map.Fingerprint,new(x,y,T),new(x,y,T));
            }
            async Task Click(ModelPick pick,int points)
            {
                await Until(()=>document.IsModelPickPending);
                document.ReceiveModelPick(pick);
                await Until(()=>document.SheetMetalFormPoints.Count==points&&document.IsModelPickPending&&!document.IsWorking);
            }
            document.StartTool(CadDocumentViewModel.SheetMetalFormKind);
            Assert.Equal(CadModelingMode.Tool,document.ModelingMode);Assert.True(document.IsSheetMetalFormTool);Assert.False(document.UsesBodyPlacement);
            Assert.True(document.IsModelPickPending);Assert.False(document.HasSheetMetalFormFace);
            Assert.True(document.UsesSheetMetalFormDraft);Assert.False(document.UsesSheetMetalFormLength);
            await Click(TopAt(30,30),1);
            // The face gives the sheet's thickness, and the sheet its bend radius and K-factor.
            Assert.True(document.HasSheetMetalFormFace);Assert.Equal((1.5,.4),(document.SheetMetalFormBendRadius,document.SheetMetalFormKFactor));
            Assert.Contains("Plate",document.SheetMetalFormPlacementText);
            await Click(TopAt(70,30),2);
            // A click on the first dimple's footprint takes it away; another click puts it back.
            await Click(TopAt(33,32),1);Assert.True(Gap(new(70,30),document.SheetMetalFormPoints.Single())<1e-9);
            await Click(TopAt(30,30),2);
            Assert.True(document.HasPreview,document.ToolStatus);
            await document.ApplyToolCommand.ExecuteAsync(null);
            Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(document.IsModelPickPending);
            var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalFormRecipe);
            var recipe=(SheetMetalFormRecipe)feature.Recipe;
            Assert.Equal(SheetMetalFormTool.Dimple,recipe.Tool);Assert.Equal(2,recipe.Points.Length);
            Assert.True(Gap(new(70,30),recipe.Points[0])<1e-9&&Gap(new(30,30),recipe.Points[1])<1e-9);
            Assert.Equal((1.5,.4),(recipe.BendRadius,recipe.KFactor));Assert.Equal(T,recipe.Plane.Translation.Z,9);
            Assert.NotEqual(body.Geometry.Revision,session.Snapshot.Bodies.Values.Single().Geometry.Revision);
            // Opened from the tree: its values and places, and the picking goes on. A depth its bends do not fit is told in the status;
            // a deeper one is kept by Enter.
            document.EditFeature(feature.Id);
            Assert.True(document.IsSheetMetalFormTool);Assert.Equal(2,document.SheetMetalFormPoints.Count);Assert.Equal(4,document.SheetMetalFormHeight);
            await Until(()=>document.IsModelPickPending);
            document.SheetMetalFormHeight=3;await document.PreviewChangedValuesAsync();
            Assert.False(document.HasPreview);
            Assert.Equal(CadMessageText.Of(CadMessage.Failure("Db.SheetMetalFormRadiiTooLarge","The bend radii of the form do not fit its size; use smaller radii or a larger form.")),document.ToolStatus);
            document.SheetMetalFormHeight=5;await document.PreviewChangedValuesAsync();
            Assert.True(document.HasPreview,document.ToolStatus);
            await document.ApplyToolCommand.ExecuteAsync(null);
            Assert.Equal(5,((SheetMetalFormRecipe)session.Snapshot.Features[feature.Id].Recipe).Height);Assert.False(document.IsModelPickPending);
            Assert.Single(session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalFormRecipe);
            // Esc gives a new tool up without a feature.
            document.StartTool(CadDocumentViewModel.SheetMetalFormKind);await Until(()=>document.IsModelPickPending);
            document.CancelModelPick();document.CancelModeling();
            Assert.False(document.IsModelPickPending);Assert.Single(session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalFormRecipe);
        }
        finally{document.Detach();await session.DisposeAsync();}
    }
    private static async Task Until(Func<bool> condition)
    {
        for(int i=0;i<2000&&!condition();i++)await Task.Delay(10);
        Assert.True(condition());
    }
}
