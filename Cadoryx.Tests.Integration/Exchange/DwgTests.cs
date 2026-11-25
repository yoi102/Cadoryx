using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using CSMath;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Exchange;

/// <summary>DWG geometry read into a sketch and drawing sheets written as DWG. Both sides are ACadSharp: no other program was involved.</summary>
public sealed class DwgTests
{
    private static MemoryStream File(ACadVersion version,UnitsType unit,params Entity[] entities)
    {
        var document=new CadDocument(version);document.Header.InsUnits=unit;foreach(var e in entities)document.Entities.Add(e);
        var stream=new MemoryStream();DwgWriter.Write(stream,document,new DwgWriterConfiguration{CloseStream=false});return new MemoryStream(stream.ToArray());
    }
    private static Entity[] Every()
    {
        var slot=new LwPolyline{IsClosed=true};slot.Vertices.Add(new LwPolyline.Vertex(new XY(0,0)));slot.Vertices.Add(new LwPolyline.Vertex(new XY(10,0)){Bulge=1});slot.Vertices.Add(new LwPolyline.Vertex(new XY(10,10)));
        var spline=new Spline{Degree=2};spline.ControlPoints.AddRange([new XYZ(0,0,0),new XYZ(1,2,0),new XYZ(3,2,0)]);spline.Knots.AddRange([0,0,0,1,1,1]);spline.Weights.AddRange([1,.5,1]);spline.Flags|=SplineFlags.Rational;
        return[new Line(new XYZ(0,0,0),new XYZ(10,0,0)),new Circle{Center=new XYZ(5,5,0),Radius=2},new Arc{Center=new XYZ(0,0,0),Radius=4,StartAngle=0,EndAngle=Math.PI/2},
            new Ellipse{Center=new XYZ(1,2,0),MajorAxisEndPoint=new XYZ(6,0,0),RadiusRatio=.5,StartParameter=0,EndParameter=Math.PI},new Point{Location=new XYZ(7,8,0)},spline,slot,
            new TextEntity("hi"){InsertPoint=XYZ.Zero,Height=2},new Line(new XYZ(0,0,5),new XYZ(1,1,5))];
    }

    [Theory][InlineData(ACadVersion.AC1015)][InlineData(ACadVersion.AC1018)][InlineData(ACadVersion.AC1024)][InlineData(ACadVersion.AC1027)][InlineData(ACadVersion.AC1032)]
    public void EveryExactEntityIsReadAndTheRestIsCounted(ACadVersion version)
    {
        using var stream=File(version,UnitsType.Millimeters,Every());var content=SketchDwgImport.Read(stream);
        Assert.Equal("mm",content.Unit);Assert.Equal([("LINE (3D)",1),("TEXT",1)],content.Skipped.ToArray());Assert.Equal(9,content.Entities.Length);
        Assert.Equal(new DxfLine(new(0,0),new(10,0)),content.Entities[0]);Assert.Equal(new DxfCircle(new(5,5),2),content.Entities[1]);
        var arc=(DxfArc)content.Entities[2];Assert.Equal(4,arc.Start.X,12);Assert.Equal(4,arc.End.Y,12);Assert.Equal(4/Math.Sqrt(2),arc.Middle.X,12);
        var ellipse=((DxfEllipse)content.Entities[3]).Geometry;Assert.Equal(new(6,0),ellipse.Cosine);Assert.Equal(3,ellipse.Sine.Y,12);Assert.Equal(Math.PI,ellipse.SweepAngle,12);
        Assert.Equal(new DxfPoint(new(7,8)),content.Entities[4]);
        var spline=((DxfSpline)content.Entities[5]).Geometry;Assert.Equal([1,.5,1],spline.Weights.ToArray());Assert.Equal([3,3],spline.Multiplicities.ToArray());
        var bulge=(DxfArc)content.Entities[7];Assert.Equal(new(10,0),bulge.Start);Assert.Equal(15,bulge.Middle.X,12);
    }

    [Theory][InlineData(UnitsType.Inches,25.4)][InlineData(UnitsType.Meters,1000)][InlineData(UnitsType.Unitless,1)]
    public void UnitsAreConverted(UnitsType unit,double factor)
    {
        using var stream=File(ACadVersion.AC1032,unit,new Circle{Center=new XYZ(1,2,0),Radius=3});var circle=(DxfCircle)SketchDwgImport.Read(stream).Entities.Single();
        Assert.Equal(3*factor,circle.Radius,9);Assert.Equal(2*factor,circle.Center.Y,9);
        using var miles=File(ACadVersion.AC1032,UnitsType.Miles,new Circle{Radius=1});Assert.Throws<CadValidationException>(()=>SketchDwgImport.Read(miles));
    }

    [Fact]
    public async Task AnImportedOutlineIsAnExactProfile()
    {
        using var stream=File(ACadVersion.AC1032,UnitsType.Millimeters,Every()[6]);var (initial,part)=TestDocuments.SinglePart();
        var draft=new SketchDraft(CadSketch.Create(part,"S",RigidTransform3d.Identity));Assert.Equal(3,SketchDxfImport.Apply(draft,SketchDwgImport.Read(stream)));
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());await session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        var sketch=session.Snapshot.Sketches[draft.Value.Id];var loop=SketchMixedLoops.Find(sketch).Single();
        var recipe=(ExtrudeRecipe)new SketchProfileReference(sketch.Id,sketch.Revision,[]){MixedBoundaryIds=loop}.Resolve(session.Snapshot,part,new ExtrudeRecipe(new([]),1,sketch.Plane));
        // A triangle of 50 mm² and a half disc of radius 5.
        using var result=await new OcctGeometryKernel().EvaluateAsync(recipe,new MemoryAssetStore());Assert.Equal(50+12.5*Math.PI,result.Geometry.VolumeMm3,9);
    }

    [Fact]
    public void DamagedAndForeignFilesAreRefused()
    {
        using var whole=File(ACadVersion.AC1032,UnitsType.Millimeters,Every());var bytes=whole.ToArray();
        Assert.Throws<CadValidationException>(()=>SketchDwgImport.Read(new MemoryStream([])));
        Assert.Throws<CadValidationException>(()=>SketchDwgImport.Read(new MemoryStream("0\nSECTION\n2\nENTITIES"u8.ToArray())));
        Assert.Throws<CadValidationException>(()=>SketchDwgImport.Read(new MemoryStream(bytes[..(bytes.Length/2)])));
    }

    [Fact]
    public async Task DrawingSheetsAreWrittenAndReadBack()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Export box"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        foreach(var name in new[]{"A","图纸 Ω"})
        {
            var sheet=DrawingSheetTemplate.Create(name);await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",DrawingViewKind.Top,new(100,75),1));
        }
        using var files=new TestFiles();var path=files.PathFor("sheets.dwg");TechnicalDrawingDwg.Write(session.Snapshot,path);
        using var stream=System.IO.File.OpenRead(path);var document=DwgReader.Read(stream);
        var layouts=session.Snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).Select((s,i)=>DrawingPageLayout.Create(s,i+1,2)).ToArray();
        Assert.Equal(ACadVersion.AC1032,document.Header.Version);Assert.Equal(UnitsType.Millimeters,document.Header.InsUnits);
        Assert.Equal(layouts.Sum(l=>l.Lines.Length),document.Entities.OfType<Line>().Count());Assert.Equal(layouts.Sum(l=>l.Labels.Count(t=>!string.IsNullOrWhiteSpace(t.Text))),document.Entities.OfType<TextEntity>().Count());
        Assert.Contains(document.Entities.OfType<TextEntity>(),t=>t.Value.Contains("图纸 Ω"));Assert.Equal(2,document.Layers.First(l=>l.Name=="HIDDEN").LineType.Segments.Count());
        // The second sheet starts 20 mm to the right of the first.
        Assert.True(document.Entities.OfType<Line>().Max(l=>l.EndPoint.X)>layouts[0].WidthMm+20);
        Assert.Throws<CadValidationException>(()=>TechnicalDrawingDwg.Write(DocumentSnapshot.Create("No sheets"),files.PathFor("none.dwg")));Assert.False(System.IO.File.Exists(files.PathFor("none.dwg")));
    }
}
