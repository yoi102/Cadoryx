using System.Text.Json;
using Cadoryx.Cli;
using Cadoryx.Commands.Analysis;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Features;
using Cadoryx.IO;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using static Cadoryx.Tests.Analysis.StudyBody;

namespace Cadoryx.Tests.Analysis;

/// <summary>The study window's view model on the real kernel, and the command line.</summary>
public sealed class StaticStudyEditorTests
{
    private static readonly RigidTransform3d At=RigidTransform3d.Identity;
    // The study reloads its faces on the kernel queue, which every test of a full run shares: 12 s was not always enough there (2026-12-01).
    private static async Task Until(Func<bool> done){for(int i=0;i<6000&&!done();i++)await Task.Delay(20);Assert.True(done());}
    private static int Face(StudyBody b,double x,double y,double z,double d)=>b.Plane(x,y,z,d).FullTopologyIndex;

    [Fact]
    public async Task AStudyIsDefinedSolvedShownSavedAndExported()
    {
        await using var b=await Create(new BoxRecipe(60,20,10,At),Steel);using var files=new TestFiles();var path=files.PathFor("result.vtk");
        var document=new CadDocumentViewModel(b.Session,StudyBody.Kernel,new CadMessageLog());await using var study=new StaticStudyViewModel(document,StudyBody.Kernel,_=>path);
        int plots=0;study.PlotChanged+=(_,_)=>plots++;
        await study.InitializeAsync();Assert.Equal(6,study.Faces.Count);Assert.NotNull(study.Plot);Assert.Null(study.Plot!.Values);Assert.Equal(3,study.MeshSize);
        Assert.Contains("No face is fixed.",study.Problems);
        study.AddFixtureCommand.Execute(null);Assert.Empty(study.Fixtures);Assert.NotEqual("",study.Status);
        study.ToggleFace(Face(b,-1,0,0,0));Assert.Single(study.Faces,f=>f.IsSelected);study.AddFixtureCommand.Execute(null);
        Assert.Single(study.Fixtures);Assert.DoesNotContain(study.Faces,f=>f.IsSelected);Assert.Equal("#"+Face(b,-1,0,0,0),study.Fixtures[0].FaceLabel);
        study.ToggleFace(Face(b,1,0,0,60));study.AddLoadCommand.Execute(StudyLoadKind.Force);study.Loads[0].VectorX=2000;study.Loads[0].VectorZ=0;
        study.AddLoadCommand.Execute(StudyLoadKind.Gravity);Assert.Equal("—",study.Loads[1].FaceLabel);
        Assert.Empty(study.Problems);study.MeshSize=5;
        await study.SaveCommand.ExecuteAsync(null);var saved=b.Document.StaticStudies.Values.Single();Assert.Equal(study.Build(),saved);Assert.Equal(saved.Id,study.SelectedStudy!.Id);
        await study.RunCommand.ExecuteAsync(null);
        Assert.True(study.HasResult,study.Status);Assert.StartsWith("Numerical approximation",study.ResultLabel);Assert.Equal(9,study.Values.Count);
        Assert.Equal(study.Result!.Solution.NodalVonMises.Max(),study.Result.MaximumVonMisesMPa);
        var plot=study.Plot!;Assert.NotNull(plot.Values);Assert.Equal(plot.TriangleFaces.Length*3,plot.Triangles.Length);Assert.All(plot.Triangles,i=>Assert.InRange(i,0,plot.Points.Length-1));Assert.Equal(plot.Values!.Max(),plot.Maximum);
        var still=plot.Points;study.Deformation=1000;Assert.NotEqual(still,study.Plot!.Points);study.PlotKind=StaticStudyPlotKind.Displacement;Assert.Equal("mm",study.Plot!.Unit);Assert.Equal(study.Result.MaximumDisplacementMm,study.Plot.Maximum,12);
        Assert.True(plots>5);
        await study.ExportCommand.ExecuteAsync(null);Assert.StartsWith("# vtk",File.ReadAllText(path));
        // A changed value hides the result, the old value brings it back; another window of the session finds it too.
        study.Loads[0].VectorX=1000;Assert.False(study.HasResult);Assert.Null(study.Plot!.Values);study.Loads[0].VectorX=2000;Assert.True(study.HasResult);
        await using(var again=new StaticStudyViewModel(document,StudyBody.Kernel))Assert.True(again.HasResult);
        await study.ConvergeCommand.ExecuteAsync(null);Assert.InRange(study.Convergence.Count,2,3);
    }
    [Fact]
    public async Task AChangedBodyIsReportedAndTheFacesAreChosenAgain()
    {
        await using var b=await Create(new BoxRecipe(60,20,10,At),Steel);var document=new CadDocumentViewModel(b.Session,StudyBody.Kernel,new CadMessageLog());await using var study=new StaticStudyViewModel(document,StudyBody.Kernel);await study.InitializeAsync();
        study.ToggleFace(Face(b,-1,0,0,0));study.AddFixtureCommand.Execute(null);study.ToggleFace(Face(b,1,0,0,60));study.AddLoadCommand.Execute(StudyLoadKind.Pressure);
        await study.SaveCommand.ExecuteAsync(null);await study.RunCommand.ExecuteAsync(null);Assert.True(study.HasResult,study.Status);
        await b.Session.ExecuteAsync(new RecomputeCommand(b.Document.Features.Keys.Single(),new BoxRecipe(50,20,10,At)));
        Assert.False(study.HasResult);Assert.Equal(2,study.Problems.Count);await study.RunCommand.ExecuteAsync(null);Assert.Contains("select it again",study.Status);
        await Until(()=>study.Faces.Count==6&&b.Document.Bodies[b.Body].Geometry.Revision==study.Faces[0].Face.Selection.Revision);await b.Refresh();
        study.SelectedFixture=study.Fixtures[0];study.ToggleFace(Face(b,-1,0,0,0));study.ReselectFixtureCommand.Execute(null);
        study.SelectedLoad=study.Loads[0];study.ToggleFace(Face(b,1,0,0,50));study.ReselectLoadCommand.Execute(null);
        Assert.Empty(study.Problems);await study.RunCommand.ExecuteAsync(null);Assert.True(study.HasResult,study.Status);
        await study.DeleteCommand.ExecuteAsync(null);Assert.Empty(b.Document.StaticStudies);await b.Session.UndoAsync();Assert.Single(b.Document.StaticStudies);
    }
    [Fact]
    public async Task ARunIsCancelledAndRefusalsAreShown()
    {
        await using var b=await Create(new BoxRecipe(100,100,60,At),Steel);var document=new CadDocumentViewModel(b.Session,StudyBody.Kernel,new CadMessageLog());await using var study=new StaticStudyViewModel(document,StudyBody.Kernel);await study.InitializeAsync();
        study.ToggleFace(Face(b,-1,0,0,0));study.AddFixtureCommand.Execute(null);study.AddLoadCommand.Execute(StudyLoadKind.Gravity);study.MeshSize=4;
        var run=study.RunCommand.ExecuteAsync(null);await Until(()=>study.CancelRunCommand.CanExecute(null));await Task.Delay(300);Assert.False(study.CanEdit);
        study.CancelRunCommand.Execute(null);await run;Assert.False(study.HasResult);Assert.True(study.CanEdit);
        study.MeshSize=20;study.Fixtures[0].Y=study.Fixtures[0].Z=false;await study.RunCommand.ExecuteAsync(null);Assert.Contains("free to move",study.Status);
        study.MeshSize=double.NaN;Assert.NotEmpty(study.Problems);study.MeshSize=20;study.Name=" ";Assert.NotEmpty(study.Problems);
    }
    [Fact]
    public async Task TheCommandLineListsAndRunsStudies()
    {
        await using var b=await Create(new BoxRecipe(60,20,10,At),Steel);var s=b.Study(8,[Fix(b.Plane(-1,0,0,0))],Force(b.Plane(1,0,0,60),0,0,-50)) with{Name="Arm"};
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(s.Id,s));using var files=new TestFiles();var path=files.PathFor("arm.cadoryx");await b.Session.SaveAsync(new CadDocumentStorage(),path);
        async Task<(int Code,string Output,string Error)> Cli(params string[] args){var o=new StringWriter();var e=new StringWriter();int c=await CadCommandLine.RunAsync(args,o,e);return(c,o.ToString(),e.ToString());}
        var list=await Cli("study",path,"--memory");Assert.Equal(0,list.Code);using(var json=JsonDocument.Parse(list.Output))Assert.Equal("Arm",json.RootElement.GetProperty("studies")[0].GetProperty("name").GetString());
        var csv=files.PathFor("arm.csv");var run=await Cli("study",path,"--name","arm","--output",csv,"--converge","--memory");Assert.True(run.Code==0,run.Error);
        using(var json=JsonDocument.Parse(run.Output))
        {
            Assert.Equal(50,json.RootElement.GetProperty("reactionForceN")[2].GetDouble(),6);Assert.Contains("Numerical approximation",json.RootElement.GetProperty("label").GetString());
            Assert.True(json.RootElement.GetProperty("convergence").GetProperty("points").GetArrayLength()>=2);
        }
        Assert.Contains("# Numerical approximation",File.ReadAllText(csv));
        Assert.Equal(1,(await Cli("study",path,"--name","arm","--output",csv,"--memory")).Code);Assert.Equal(1,(await Cli("study",path,"--name","other","--memory")).Code);
        Assert.Equal(2,(await Cli("study",path,"--output",files.PathFor("a.txt"))).Code);Assert.Equal(2,(await Cli("study","x.step")).Code);Assert.Equal(2,(await Cli("study",path,"--what")).Code);
    }
}
