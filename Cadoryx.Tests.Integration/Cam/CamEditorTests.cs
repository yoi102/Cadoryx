using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Cam;
using Cadoryx.IO;
using Cadoryx.Kernel.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Cam;

/// <summary>The machining window's view model and the command line export on real bodies.</summary>
public sealed class CamEditorTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static async Task<CamTests.Part> Pocketed()
    {
        var p=await CamTests.Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
        await p.Cut(new([new(0,0),new(30,0),new(30,20),new(0,20)]),8,15,10,12);
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(6,6),6,true,0),"Hole"));
        return p;
    }

    [Fact]
    public async Task SetupsToolsAndOperationsAreEditedGeneratedAndExported()
    {
        await using var p=await Pocketed();using var files=new TestFiles();var target=files.PathFor("program.nc");
        var document=new CadDocumentViewModel(p.Session,Kernel,new CadMessageLog());
        string? offered=null;
        await using(var editor=new CamEditorViewModel(document,Kernel,name=>{offered=name;return target;}))
        {
            Assert.False(editor.HasSetup);editor.AddSetupCommand.Execute(null);Assert.True(editor.HasSetup);
            editor.AddMillCommand.Execute(null);editor.AddDrillToolCommand.Execute(null);
            Assert.Equal([1,2],editor.Tools.Select(t=>t.Number));editor.Tools[0].FluteLength=30;
            await editor.ReadBodyAsync();
            Assert.Equal(3,editor.Geometries.Count);Assert.Contains("Z 20",editor.Geometries[0].Label);
            await editor.PlaceOriginCommand.ExecuteAsync("Corner");
            Assert.Equal((-2,-2,21),(editor.SelectedSetup!.OriginX,editor.SelectedSetup.OriginY,editor.SelectedSetup.OriginZ));
            Assert.Contains("Z -1",editor.Geometries[0].Label);
            editor.AddPocketCommand.Execute(null);var pocket=editor.SelectedOperation!;Assert.Contains("Z -9",pocket.Geometry!.Label);
            editor.AddContourCommand.Execute(null);editor.AddDrillingCommand.Execute(null);
            Assert.Single(editor.Holes);editor.SelectMatchingHolesCommand.Execute(null);Assert.True(editor.Holes[0].IsSelected);Assert.Single(editor.SelectedOperation!.Holes);
            editor.SelectedOperation.Bottom.Offset=-1;
            await editor.GenerateAllCommand.ExecuteAsync(null);
            Assert.All(editor.SelectedSetup.Operations,o=>Assert.Equal(Strings.CamCurrent,o.StateLabel));Assert.Equal(3,p.Doc.Cam.Setups.Single().Operations.Count(o=>o.Generated is not null));
            // One step back in the document undoes the edit and its records together; the window follows.
            await p.Session.UndoAsync();Assert.True(p.Doc.Cam.IsEmpty);Assert.False(editor.HasSetup);
            await p.Session.RedoAsync();Assert.Equal(3,editor.SelectedSetup!.Operations.Count);Assert.All(editor.SelectedSetup.Operations,o=>Assert.Equal(Strings.CamCurrent,o.StateLabel));
            await editor.ReadBodyAsync();
            // The references still point at listed faces and holes.
            Assert.All(editor.SelectedSetup.Operations.Where(o=>o.IsMilling),o=>Assert.Contains(o.Geometry!,editor.Geometries));
            editor.SelectedOperation=editor.SelectedSetup.Operations[0];await editor.GenerateCommand.ExecuteAsync(null);
            Assert.StartsWith("M",editor.CutData);Assert.NotEqual("",editor.PlungeData);Assert.NotEqual("",editor.BoundaryData);Assert.NotEqual("",editor.StockData);
            await editor.ExportCommand.ExecuteAsync(null);Assert.Contains(target,editor.Status);
            // The file is offered under the document's own name (2026-12-06: before, the name stored in the document, which a saved file does not change).
            Assert.Equal(document.DisplayName+" "+editor.SelectedSetup.Name,offered);
            var read=CamGCodeReader.Read(await File.ReadAllTextAsync(target));Assert.Equal([1,2],read.ToolChanges);
            // Coordinates are those of the setup: the stock corner is the origin.
            Assert.InRange(read.Motions.Min(m=>m.To.X),-2,0);Assert.Equal(-9,read.Motions.Take(read.Starts[1]).Min(m=>m.To.Z),9);
            // A refused operation says why, loses its record and leaves the others.
            editor.SelectedOperation=editor.SelectedSetup.Operations[1];editor.SelectedOperation.Side=CamSide.Inside;await editor.GenerateCommand.ExecuteAsync(null);
            Assert.Contains(editor.Messages,m=>m.Text.Contains("finished part"));Assert.Equal(Strings.CamNotGenerated,editor.SelectedSetup.Operations[1].StateLabel);Assert.Equal(Strings.CamCurrent,editor.SelectedSetup.Operations[0].StateLabel);
            await editor.ExportCommand.ExecuteAsync(null);Assert.Contains(editor.Messages,m=>m.Text.Contains("finished part"));
            // Invalid input is reported and not stored.
            var before=p.Doc;editor.Tools[0].Diameter=-1;await editor.SaveCommand.ExecuteAsync(null);Assert.Same(before,p.Doc);Assert.NotEmpty(editor.Messages);
        }
    }

    /// <summary>
    /// The control (post-processor) and the program number are values of the setup (2026-12-14): the export writes for them, they are stored
    /// with the setup and the next window shows them again; back at the generic control and number 1 the setup is as before.
    /// </summary>
    [Fact]
    public async Task TheControlAndTheProgramNumberAreKeptWithTheSetup()
    {
        await using var p=await Pocketed();using var files=new TestFiles();var target=files.PathFor("program.nc");
        var document=new CadDocumentViewModel(p.Session,Kernel,new CadMessageLog());
        await using(var editor=new CamEditorViewModel(document,Kernel,_=>target))
        {
            editor.AddSetupCommand.Execute(null);editor.AddDrillToolCommand.Execute(null);await editor.ReadBodyAsync();
            editor.AddDrillingCommand.Execute(null);editor.SelectMatchingHolesCommand.Execute(null);
            editor.SelectedOperation!.Bottom.Offset=-1;editor.SelectedOperation.StepDown=4;
            var setup=editor.SelectedSetup!;Assert.Equal(CamPostProcessor.GenericIso,setup.PostProcessor);Assert.False(setup.UsesProgramNumber);
            Assert.Equal(editor.PostProcessors.Select(c=>c.Value),Enum.GetValues<CamPostProcessor>());
            Assert.Equal(Strings.CamPostGenericIso,editor.PostProcessors[0].Label);
            setup.PostProcessor=CamPostProcessor.Fanuc;Assert.True(setup.UsesProgramNumber);setup.ProgramNumber=42;
            Assert.True(editor.HasUnsavedChanges);
            await editor.ExportCommand.ExecuteAsync(null);Assert.Contains(target,editor.Status);
            var text=await File.ReadAllTextAsync(target);Assert.StartsWith("%\r\nO0042\r\n",text);Assert.Contains("G99 G83",text);
            var read=CamGCodeReader.Read(text);Assert.Equal(42,read.ProgramNumber);Assert.Equal([true],read.ToolChangesFromHome);
            Assert.Equal((CamPostProcessor.Fanuc,(int?)42),(p.Doc.Cam.Setups[0].PostProcessor,p.Doc.Cam.Setups[0].ProgramNumber));
            Assert.False(editor.HasUnsavedChanges);
        }
        await using(var again=new CamEditorViewModel(document,Kernel))
        {
            var setup=again.SelectedSetup!;Assert.Equal((CamPostProcessor.Fanuc,42),(setup.PostProcessor,setup.ProgramNumber));Assert.False(again.HasUnsavedChanges);
            // The generic control has no program number: none is stored, and the setup is as it was before it had a control.
            setup.PostProcessor=CamPostProcessor.GenericIso;await again.SaveCommand.ExecuteAsync(null);
            Assert.Equal((CamPostProcessor.GenericIso,(int?)null),(p.Doc.Cam.Setups[0].PostProcessor,p.Doc.Cam.Setups[0].ProgramNumber));
            Assert.False(p.Doc.Cam.Setups[0].HasProgramOptions);
            // A number out of range is refused with its own message and not stored (saving read the setups again: the row is a new one).
            setup=again.SelectedSetup!;Assert.Equal(CamPostProcessor.GenericIso,setup.PostProcessor);
            setup.PostProcessor=CamPostProcessor.Haas;setup.ProgramNumber=10_000;var before=p.Doc;await again.SaveCommand.ExecuteAsync(null);Assert.Same(before,p.Doc);
            Assert.Contains(again.Messages,m=>m.Text.Contains(Strings.CamProgramNumberRange,StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AChangedBodyIsShownAsStaleAndFollowed()
    {
        await using var p=await CamTests.Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
        var document=new CadDocumentViewModel(p.Session,Kernel,new CadMessageLog());
        await using var editor=new CamEditorViewModel(document,Kernel);
        editor.AddSetupCommand.Execute(null);editor.AddMillCommand.Execute(null);editor.Tools[0].FluteLength=30;await editor.ReadBodyAsync();
        editor.AddContourCommand.Execute(null);await editor.GenerateCommand.ExecuteAsync(null);Assert.Equal(Strings.CamCurrent,editor.SelectedOperation!.StateLabel);
        Assert.NotNull(p.Doc.Cam.Setups[0].Operations[0].Faces[0].Origin);
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),6,true,0),"Hole"));
        await editor.ReadBodyAsync();
        Assert.Equal(Strings.CamStale,editor.SelectedOperation!.StateLabel);Assert.Equal(Strings.CamStaleReference,editor.SelectedOperation.Geometry!.Label);Assert.Equal(Strings.CamStaleReference,editor.SelectedSetup!.Body!.Label);
        await editor.GenerateCommand.ExecuteAsync(null);Assert.Contains(editor.Messages,m=>m.Text.Contains("replaced by a later feature"));
        await editor.UpdateReferencesCommand.ExecuteAsync(null);Assert.Empty(editor.Messages);Assert.Equal(p.Body.Id,p.Doc.Cam.Setups[0].Body);
        Assert.Contains(editor.SelectedOperation!.Geometry!,editor.Geometries);Assert.NotEqual(Strings.CamStaleReference,editor.SelectedOperation.Geometry!.Label);
        await editor.GenerateCommand.ExecuteAsync(null);Assert.Equal(Strings.CamCurrent,editor.SelectedOperation.StateLabel);
        // Edited tool data makes it stale as soon as the states are evaluated again.
        editor.Tools[0].Diameter=8;await editor.SaveCommand.ExecuteAsync(null);Assert.Equal(Strings.CamStale,editor.SelectedOperation.StateLabel);
    }

    [Fact]
    public async Task TheCommandLineWritesAVerifiedProgram()
    {
        await using var p=await Pocketed();using var files=new TestFiles();string path=files.PathFor("part.cadoryx"),target=files.PathFor("part.nc");
        var floor=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9);var book=p.Book(p.Op(CamOperationKind.Pocket,floor));
        await p.Session.ExecuteAsync(new SetCamCommand(book));await p.Session.SaveAsync(new CadDocumentStorage(),path);
        async Task<(int Code,string Out,string Error)> Run(params string[] args)
        {using var o=new StringWriter();using var e=new StringWriter();return(await Cadoryx.Cli.CadCommandLine.RunAsync(args,o,e),o.ToString(),e.ToString());}
        var done=await Run("cam-gcode",path,"--output",target,"--memory");Assert.True(done.Code==0,done.Error);Assert.Contains("Not checked: machine limits",done.Out);
        Assert.Equal([1],CamGCodeReader.Read(await File.ReadAllTextAsync(target)).ToolChanges);
        Assert.Equal((await CamService.ProgramAsync(p.Doc,book,book.Setups[0].Id,Kernel,Kernel,p.Session.Assets)).GCode,await File.ReadAllTextAsync(target));
        Assert.Equal(1,(await Run("cam-gcode",path,"--output",target,"--memory")).Code);Assert.Equal(0,(await Run("cam-gcode",path,"--output",target,"--memory","--overwrite","--setup","Setup 1")).Code);
        Assert.Equal(1,(await Run("cam-gcode",path,"--output",files.PathFor("b.nc"),"--memory","--setup","No")).Code);
        Assert.Equal(2,(await Run("cam-gcode",path)).Code);Assert.Equal(2,(await Run("cam-gcode",path,"--output",files.PathFor("b.txt"))).Code);Assert.Equal(2,(await Run("cam-gcode",path,"--output",target,"--all")).Code);
    }
}
