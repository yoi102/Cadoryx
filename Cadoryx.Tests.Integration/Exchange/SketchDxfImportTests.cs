using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Exchange;

/// <summary>DXF geometry read into a sketch, and drawing dimensions written as DXF dimension entities.</summary>
public sealed class SketchDxfImportTests
{
    private static string Dxf(string entities,int? unit=4)=>(unit is {} u?$"0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n{u}\n0\nENDSEC\n":"")+
        "0\nSECTION\n2\nBLOCKS\n0\nLINE\n10\n1\n20\n1\n11\n2\n21\n2\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"+entities.Replace(" ","\n").Replace("\r","")+"\n0\nENDSEC\n0\nEOF\n";
    private static SketchDraft Draft()=>new(CadSketch.Create(DefinitionId.New(),"S",RigidTransform3d.Identity));

    [Fact]
    public void EveryExactEntityIsReadAndTheRestIsCounted()
    {
        var content=SketchDxfImport.Read(Dxf("0 LINE 10 0 20 0 11 10 21 0 0 CIRCLE 10 5 20 5 40 2 0 ARC 10 0 20 0 40 4 50 0 51 90 "+
            "0 ELLIPSE 10 1 20 2 11 6 21 0 40 0.5 41 0 42 6.283185307179586 0 POINT 10 7 20 8 "+
            "0 SPLINE 70 8 71 3 72 8 73 4 40 0 40 0 40 0 40 0 40 1 40 1 40 1 40 1 10 0 20 0 10 1 20 2 10 3 20 2 10 4 20 0 "+
            "0 LWPOLYLINE 90 3 70 1 10 0 20 0 10 10 20 0 42 1 10 10 20 10 0 TEXT 1 hi 0 LINE 10 0 20 0 30 5 11 1 21 1 31 5 0 INSERT 2 B 0 INSERT 2 B"));
        Assert.Equal("mm",content.Unit);Assert.Equal([("INSERT",2),("LINE (3D)",1),("TEXT",1)],content.Skipped.ToArray());
        Assert.Equal(new DxfLine(new(0,0),new(10,0)),content.Entities[0]);Assert.Equal(new DxfCircle(new(5,5),2),content.Entities[1]);
        var arc=(DxfArc)content.Entities[2];Assert.Equal(4,arc.Start.X,12);Assert.Equal(4,arc.End.Y,12);Assert.Equal(4/Math.Sqrt(2),arc.Middle.X,12);
        var ellipse=((DxfEllipse)content.Entities[3]).Geometry;Assert.Equal(new(6,0),ellipse.Cosine);Assert.Equal(3,ellipse.Sine.Y,12);
        Assert.Equal(new DxfPoint(new(7,8)),content.Entities[4]);var spline=((DxfSpline)content.Entities[5]).Geometry;Assert.Equal([0d,1],spline.Knots.ToArray());Assert.Equal([4,4],spline.Multiplicities.ToArray());
        // The bulge of 1 is a half circle on the right of its chord when positive bulges go counterclockwise.
        var bulge=(DxfArc)content.Entities[7];Assert.Equal(new(10,0),bulge.Start);Assert.Equal(new(10,10),bulge.End);Assert.Equal(15,bulge.Middle.X,12);Assert.Equal(5,bulge.Middle.Y,12);
        Assert.Equal(9,content.Entities.Length);
    }

    [Theory][InlineData(1,25.4)][InlineData(4,1)][InlineData(6,1000)][InlineData(null,1)]
    public void UnitsAreConverted(int? code,double factor)
    {
        var content=SketchDxfImport.Read(Dxf("0 CIRCLE 10 1 20 2 40 3",code));var circle=(DxfCircle)content.Entities.Single();
        Assert.Equal(3*factor,circle.Radius,9);Assert.Equal(2*factor,circle.Center.Y,9);if(code is null)Assert.Contains("not stated",content.Unit);
    }

    [Fact]
    public async Task AnImportedOutlineBecomesAnExactSolid()
    {
        // A slot: two lines and two half circles, given as a polyline in inches.
        var draft=Draft();var content=SketchDxfImport.Read(Dxf("0 LWPOLYLINE 90 4 70 1 10 0 20 0 10 2 20 0 42 1 10 2 20 1 10 0 20 1 42 1",1));
        Assert.Equal(4,SketchDxfImport.Apply(draft,content));Assert.Equal(2,draft.Value.Lines.Length);Assert.Equal(2,draft.Value.Arcs.Length);
        // Shared corners: four ends and two arc middles.
        Assert.Equal(6,draft.Value.Points.Length);draft.Undo();Assert.Empty(draft.Value.Lines);draft.Redo();
        var kernel=new OcctGeometryKernel();await using var session=new CadDocumentSession(DocumentSnapshot.Create("Dxf"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var profile=SketchProfileExtractor(draft.Value);
        await session.ExecuteAsync(new AddBodyCommand(new ExtrudeRecipe(profile,10,RigidTransform3d.Identity),"Slot"));
        double r=12.7;Assert.Equal((2*25.4*2*r+Math.PI*r*r)*10,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
    }
    private static SketchProfile SketchProfileExtractor(CadSketch sketch)=>SketchProfileBuilder.Mixed(sketch,[sketch.Lines[0].Id,sketch.Arcs[0].Id,sketch.Lines[1].Id,sketch.Arcs[1].Id]);

    [Fact]
    public void BrokenOrForeignFilesAreRefused()
    {
        foreach(var text in new[]{"AutoCAD Binary DXF\r\n","0\nSECTION\n2\nHEADER\n0\nENDSEC\n","x\ny\n",Dxf("0 CIRCLE 10 1 20 2 40 -3"),Dxf("0 LINE 10 a 20 0"),Dxf("0 LINE 10 0 20 0 11 1 21 1",20)})
            Assert.Throws<CadValidationException>(()=>SketchDxfImport.Read(text));
        var nothing=SketchDxfImport.Read(Dxf("0 TEXT 1 hi"));var draft=Draft();Assert.Throws<CadValidationException>(()=>SketchDxfImport.Apply(draft,nothing));
        // A circle drawn as a full arc, and a closed old-style polyline.
        Assert.IsType<DxfCircle>(SketchDxfImport.Read(Dxf("0 ARC 10 0 20 0 40 2 50 0 51 360")).Entities.Single());
        var old=SketchDxfImport.Read(Dxf("0 POLYLINE 66 1 70 1 0 VERTEX 10 0 20 0 0 VERTEX 10 4 20 0 0 VERTEX 10 4 20 3 0 SEQEND 0 LINE 10 9 20 9 11 8 21 8"));
        Assert.Equal(4,old.Entities.Length);
    }

    [Fact]
    public async Task DrawingDimensionsAreDxfDimensionEntities()
    {
        var kernel=new OcctGeometryKernel();await using var session=new CadDocumentSession(DocumentSnapshot.Create("Dxf"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,20,30,RigidTransform3d.Identity),"Box"));
        var sheet=DrawingSheetTemplate.Create("A");var view=Guid.NewGuid();await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,view,"Front",DrawingViewKind.Front,new(130,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,view));
        int count=session.Snapshot.DrawingSheets[sheet.Id].Dimensions.Length;Assert.True(count>=2);
        var dxf=TechnicalDrawingDxf.Create(session.Snapshot);var lines=dxf.Split("\r\n");
        int Count(string type)=>lines.Zip(lines.Skip(1)).Count(p=>p.First=="0"&&p.Second==type);
        Assert.Equal(count,Count("DIMENSION"));Assert.Equal(count,Count("BLOCK"));Assert.Equal(count,Count("ENDBLK"));
        var layout=DrawingPageLayout.Create(session.Snapshot.DrawingSheets[sheet.Id],1,1);Assert.Equal(layout.Lines.Length,Count("LINE"));
        // Every block is defined before it is used, and the text is spelled out.
        Assert.True(dxf.IndexOf("BLOCKS",StringComparison.Ordinal)<dxf.IndexOf("ENTITIES",StringComparison.Ordinal));Assert.Contains("60 mm",dxf);
        // The sheet reads back as plain lines on paper.
        var content=SketchDxfImport.Read(dxf.Replace("\r\n","\n"));Assert.Equal(layout.Lines.Count(l=>l.Dimension is null&&double.Hypot(l.A.X-l.B.X,l.A.Y-l.B.Y)>1e-6),content.Entities.Length);
    }
}
