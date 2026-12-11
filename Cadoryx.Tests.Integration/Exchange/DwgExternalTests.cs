using System.Globalization;
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Exchange;

/// <summary>
/// The two halves of a check with another DWG program (docs/DWG.md): drawing sheets written into the folder named in CADORYX_DWG_OUT for that program to open,
/// and files that program wrote, in the folder named in CADORYX_DWG_IN, read as a sketch. Skipped when the folder is not named.
/// </summary>
public sealed class DwgExternalTests
{
    [ExternalDwgFact("CADORYX_DWG_OUT")]
    public async Task SheetsAreWrittenForAnotherProgram()
    {
        string folder=Environment.GetEnvironmentVariable("CADORYX_DWG_OUT")!;
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("External check"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,20,30,RigidTransform3d.Identity),"Box"));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(8,30,RigidTransform3d.Translate(60,10,0)),"Pin"));
        foreach(var name in new[]{"A","图纸 Ω"})
        {
            var sheet=DrawingSheetTemplate.Create(name);await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
            await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",DrawingViewKind.Top,new(100,75),1));
            await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(100,180),1));
        }
        string path=Path.Combine(folder,"cadoryx-sheets.dwg");TechnicalDrawingDwg.Write(session.Snapshot,path);
        using var stream=File.OpenRead(path);var document=DwgReader.Read(stream);
        var expected=new
        {
            version=document.Header.Version.ToString(),lines=document.Entities.OfType<Line>().Count(),texts=document.Entities.OfType<TextEntity>().Count(),
            entities=document.Entities.Count(),layers=document.Layers.Select(l=>l.Name).Order(StringComparer.Ordinal).ToArray(),
            labels=document.Entities.OfType<TextEntity>().Select(t=>t.Value).Order(StringComparer.Ordinal).ToArray()
        };
        File.WriteAllText(Path.Combine(folder,"cadoryx-sheets.expected.json"),JsonSerializer.Serialize(expected,new JsonSerializerOptions{WriteIndented=true}));
        Assert.True(expected.lines>0);
    }

    /// <summary>The script in docs/DWG.md draws exactly these entities and saves them in several DWG versions.</summary>
    [ExternalDwgFact("CADORYX_DWG_IN")]
    public void EntitiesDrawnByAnotherProgramAreReadExactly()
    {
        string folder=Environment.GetEnvironmentVariable("CADORYX_DWG_IN")!;
        var files=Directory.GetFiles(folder,"external-*.dwg").Order(StringComparer.Ordinal).ToArray();Assert.NotEmpty(files);var units=new List<string>();
        foreach(var file in files)
        {
            var content=SketchDwgImport.Read(file);
            // R14 has no unit variable (INSUNITS came with 2000): the millimetre default is shown as not stated.
            if(content.Unit!=(file.EndsWith("-r14.dwg",StringComparison.Ordinal)?"mm (not stated)":"mm"))units.Add($"{Path.GetFileName(file)}: {content.Unit}");
            var lines=content.Entities.OfType<DxfLine>().ToArray();var circles=content.Entities.OfType<DxfCircle>().ToArray();
            var arcs=content.Entities.OfType<DxfArc>().ToArray();var ellipses=content.Entities.OfType<DxfEllipse>().ToArray();
            // The line and the three straight sides of the polyline; the bulged side and the arc.
            Assert.Equal(4,lines.Length);Assert.Single(circles);Assert.Equal(2,arcs.Length);Assert.Single(ellipses);
            Assert.Contains(lines,l=>Near(l.A,0,0)&&Near(l.B,100,0)||Near(l.A,100,0)&&Near(l.B,0,0));
            Assert.Equal(50,circles[0].Center.X,9);Assert.Equal(50,circles[0].Center.Y,9);Assert.Equal(20,circles[0].Radius,9);
            Assert.Contains(arcs,a=>Near(a.Start,30,0)&&Near(a.Middle,30*Math.Cos(Math.PI/4),30*Math.Sin(Math.PI/4))&&Near(a.End,0,30));
            // Polyline 0,200 → 40,200 (bulge 1: a half circle to 40,240) → 0,240 → back.
            Assert.Contains(arcs,a=>Near(a.Start,40,200)&&Near(a.Middle,60,220)&&Near(a.End,40,240));
            var e=ellipses[0].Geometry;Assert.True(Near(e.Center,200,0)&&Near(e.Cosine,50,0)&&Near(e.Sine,0,25));
            Assert.Single(content.Entities.OfType<DxfPoint>(),p=>Near(p.Position,7,8));
            Assert.Single(content.Entities.OfType<DxfSpline>());
            Assert.Contains(content.Skipped,s=>s.Type=="TEXT"&&s.Count==1);
        }
        Assert.True(units.Count==0,string.Join("; ",units));
    }

    /// <summary>Our own sheets after another DWG program opened and resaved them; skipped explicitly unless cadoryx-sheets-resaved.dwg is provided.</summary>
    [ExternalDwgFileFact("CADORYX_DWG_IN","cadoryx-sheets-resaved.dwg")]
    public void ResavedSheetsFromAnotherProgramPreserveEntities()
    {
        string folder=Environment.GetEnvironmentVariable("CADORYX_DWG_IN")!;
        string resaved=Path.Combine(folder,"cadoryx-sheets-resaved.dwg"),expectedPath=Path.Combine(folder,"cadoryx-sheets.expected.json");
        using var json=JsonDocument.Parse(File.ReadAllText(expectedPath));var sheets=SketchDwgImport.Read(resaved);
        int Skipped(string type)=>sheets.Skipped.Where(s=>s.Type==type).Sum(s=>s.Count);
        Assert.Equal(json.RootElement.GetProperty("lines").GetInt32(),sheets.Entities.OfType<DxfLine>().Count()+Skipped("LINE (no length)"));
        Assert.Equal(json.RootElement.GetProperty("texts").GetInt32(),Skipped("TEXT"));
        Assert.Equal(json.RootElement.GetProperty("lines").GetInt32()+json.RootElement.GetProperty("texts").GetInt32(),sheets.Entities.Length+sheets.Skipped.Sum(s=>s.Count));
    }
    private static bool Near(Cadoryx.Db.Features.Point2d p,double x,double y)=>Math.Abs(p.X-x)<=1e-9&&Math.Abs(p.Y-y)<=1e-9;
}

public class ExternalDwgFactAttribute:FactAttribute
{
    public ExternalDwgFactAttribute(string variable)
    {
        if(Environment.GetEnvironmentVariable(variable) is not {Length:>0} folder||!Directory.Exists(folder))
            Skip=string.Create(CultureInfo.InvariantCulture,$"{variable} names no folder.");
    }
}

public sealed class ExternalDwgFileFactAttribute:ExternalDwgFactAttribute
{
    public ExternalDwgFileFactAttribute(string variable,string fileName):base(variable)
    {
        if(Skip is not null)return;
        string folder=Environment.GetEnvironmentVariable(variable)!;
        if(!File.Exists(Path.Combine(folder,fileName)))
            Skip=string.Create(CultureInfo.InvariantCulture,$"{fileName} is not present in {variable}.");
    }
}
