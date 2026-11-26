using System.Globalization;
using System.Text.Json;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Cam;
using Cadoryx.Kernel.Occt;
using Xunit;
using Xunit.Abstractions;

namespace Cadoryx.Tests.Cam;

/// <summary>
/// A program of three operations checked in FreeCAD (scripts/freecad/cam_sweep_check.py): FreeCAD's Path module reads our G-code, Part builds the
/// material the tools sweep, and the removed, cut-into and remaining volumes are compared with the finished part. Run by scripts/compare-freecad.ps1.
/// </summary>
public sealed class FreeCadCamComparisonTests(ITestOutputHelper output)
{
    private static readonly OcctGeometryKernel Kernel=new();
    [ExternalFreeCadFact]
    public async Task AProgramRemovesWhatItShouldInFreeCad()
    {
        // The block 60 x 40 x 20 with a pocket 30 x 20 x 8 (floor at Z12), a round island of radius 3 and height 5 in it, and a through hole of 6 mm.
        await using var p=await CamTests.Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
        await p.Cut(new([new(0,0),new(30,0),new(30,20),new(0,20)]),8,15,10,12);
        await p.Add(SketchProfile.FromCircle(new(0,0),3),5,30,20,12);
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(6,6),6,true,0),"Hole"));
        var features=await p.Features();
        var pocket=p.Op(CamOperationKind.Pocket,await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9));
        var contour=p.Op(CamOperationKind.Contour,await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-20)<1e-9)) with{Bottom=new(CamHeightKind.StockBottom,-1),StepDown=5};
        var drill=p.Op(CamOperationKind.Drill,new CamFaceReference(features.Holes.Single().Face)) with{Bottom=new(CamHeightKind.Geometry,-.5),StepDown=0};
        var book=p.Book(pocket,contour,drill);var setup=book.Setups[0];
        var program=await CamService.ProgramAsync(p.Doc,book,setup.Id,Kernel,Kernel,p.Session.Assets);

        string folder=FreeCadTools.Folder("cam");
        string gcode=Path.Combine(folder,"program.nc"),step=Path.Combine(folder,"part.step"),input=Path.Combine(folder,"input.json"),result=Path.Combine(folder,"result.json");
        File.WriteAllText(gcode,program.GCode);await Kernel.ExportAsync(p.Doc,p.Session.Assets,step);
        // The script is copied next to the files it reads, and FreeCAD runs it from there.
        string script=Path.Combine(folder,"cam_sweep_check.py");File.Copy(Path.Combine(Repository(),"scripts","freecad","cam_sweep_check.py"),script,true);
        var b=features.Bounds;var s=setup.Stock;
        double[] stock=[b.Min.X-s.SideX,b.Min.Y-s.SideY,b.Min.Z-s.Bottom,b.Max.X+s.SideX,b.Max.Y+s.SideY,b.Max.Z+s.Top];
        var tools=book.Tools.ToDictionary(t=>t.Number.ToString(CultureInfo.InvariantCulture),t=>new Dictionary<string,object>{["kind"]=t.Kind==CamToolKind.Drill?"drill":"mill",["diameter"]=t.Diameter,["tip"]=t.TipAngleDegrees});
        File.WriteAllText(input,JsonSerializer.Serialize(new Dictionary<string,object>{["gcode"]=gcode,["part"]=step,["stock"]=stock,["tools"]=tools,["output"]=result}));
        FreeCadTools.Run("freecadcmd.exe",[script],folder,TimeSpan.FromMinutes(15),new Dictionary<string,string>{["CADORYX_CAM_INPUT"]=input});
        using var json=JsonDocument.Parse(File.ReadAllText(result));var r=json.RootElement;
        output.WriteLine(File.ReadAllText(result));
        Assert.True(r.GetProperty("status").GetString()=="ok",r.TryGetProperty("error",out var error)?error.GetString():"no status");
        double Number(string name)=>r.GetProperty(name).GetDouble();

        // Lengths: FreeCAD's edges against ours, after the four decimals of the program.
        double cut=program.Results.Sum(x=>x.Path.CutLength);int segments=program.Results.Sum(x=>x.Path.Moves.Count(m=>m.Kind!=CamMoveKind.Rapid));
        output.WriteLine(FormattableString.Invariant($"cut length ours {cut:R} mm, FreeCAD {Number("cutLengthMm"):R} mm; {segments} cutting moves; messages: {string.Join(" | ",program.Results.SelectMany(x=>x.Messages))}"));
        Assert.True(Math.Abs(Number("cutLengthMm")-cut)<=2e-4*segments,"cut length");
        Assert.Equal(0,r.GetProperty("sloped").GetInt32());
        // Nothing of the finished part is removed (the tool touches the walls exactly: only the boolean tolerance is left).
        Assert.True(Number("gougeVolume")<=1e-3,"gouge");
        // What stays: only the four corners the tool radius cannot reach, as our program reports them, over the 8 mm of the pocket.
        // Until 2026-11-26 the stock above the island (Z17 to Z20, 84.823 mm³) stayed as well; the pocket now cuts over the island down to its top.
        double corners=(4-Math.PI)*9*8;
        Assert.Contains(program.Results[0].Messages,m=>m.Contains(((4-Math.PI)*9).ToString("0.###",CultureInfo.InvariantCulture),StringComparison.Ordinal));
        var rest=r.GetProperty("rest").EnumerateArray().Select(x=>(Volume:x.GetProperty("volume").GetDouble(),Bottom:x.GetProperty("min")[2].GetDouble())).ToArray();
        Assert.Equal(corners,rest.Where(x=>x.Bottom<12+1e-6).Sum(x=>x.Volume),3);Assert.True(rest.Where(x=>x.Bottom>=12+1e-6).Sum(x=>x.Volume)<=1e-3,"stock above the island");
        Assert.Equal(corners,Number("restVolume"),3);
        Assert.Equal(Number("targetVolume")-corners,Number("removedVolume"),3);
    }

    private static string Repository()
    {
        for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Cadoryx.slnx")))return d.FullName;
        throw new DirectoryNotFoundException("The repository with Cadoryx.slnx was not found above the test assembly.");
    }
}
