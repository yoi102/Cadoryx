using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Cam;
using Cadoryx.Kernel.Occt;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Cam;

/// <summary>
/// The machining window keeps an operation's tool, says what is missing when an operation has no tool, and a refused value is named with the
/// tool or operation it belongs to, in the language of the window.
/// </summary>
public sealed class CamEditorRefusalTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static async Task Chinese(Func<Task> run)
    {
        var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
        try{await run();}finally{CultureInfo.CurrentUICulture=previous;}
    }
    private static async Task<(CamTests.Part Part,CamEditorViewModel Editor)> Open()
    {
        var p=await CamTests.Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
        var editor=new CamEditorViewModel(new CadDocumentViewModel(p.Session,Kernel,new CadMessageLog()),Kernel);
        editor.AddSetupCommand.Execute(null);await editor.ReadBodyAsync();return(p,editor);
    }

    [Fact]
    public async Task TheWindowSaysOnceWhatIsNotVerified()
    {
        var (p,editor)=await Open();await using var part=p;await using var _=editor;
        Assert.DoesNotContain(Strings.CamNotVerified,editor.Status);
    }

    [Fact]
    public Task AToolThatAnOperationUsesIsNotRemoved()=>Chinese(async ()=>
    {
        var (p,editor)=await Open();await using var part=p;await using var _=editor;
        editor.AddMillCommand.Execute(null);editor.AddContourCommand.Execute(null);var contour=editor.SelectedOperation!;
        editor.SelectedTool=editor.Tools[0];editor.RemoveToolCommand.Execute(null);
        Assert.Single(editor.Tools);Assert.Same(editor.Tools[0],contour.Tool);
        Assert.Contains(contour.Name,editor.Status);Assert.Contains("请先为这些工序选择其他刀具",editor.Status);
        await editor.SaveCommand.ExecuteAsync(null);Assert.Equal(Strings.CamSaved,editor.Status);Assert.Single(p.Doc.Cam.Setups.Single().Operations);
        // A tool that nothing uses goes.
        editor.AddDrillToolCommand.Execute(null);editor.SelectedTool=editor.Tools[1];editor.RemoveToolCommand.Execute(null);Assert.Single(editor.Tools);
    });

    [Fact]
    public Task APocketWithoutAMillSaysWhatIsMissing()=>Chinese(async ()=>
    {
        var (p,editor)=await Open();await using var part=p;await using var _=editor;
        editor.AddDrillToolCommand.Execute(null);editor.AddPocketCommand.Execute(null);var pocket=editor.SelectedOperation!;
        Assert.Null(pocket.Tool);Assert.Contains(Strings.CamEndMill,editor.Status);Assert.Contains(pocket.Name,editor.Status);
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.Contains(string.Format(CultureInfo.CurrentCulture,Strings.CamOperationToolMissingFormat,pocket.Name),editor.Status);
        Assert.DoesNotContain("The operation needs a tool",editor.Status);Assert.True(p.Doc.Cam.IsEmpty);
    });

    [Fact]
    public Task ARefusedValueIsNamedWithItsToolOrOperation()=>Chinese(async ()=>
    {
        var (p,editor)=await Open();await using var part=p;await using var _=editor;
        editor.AddMillCommand.Execute(null);editor.AddContourCommand.Execute(null);var contour=editor.SelectedOperation!;
        contour.RampAngle=60;await editor.SaveCommand.ExecuteAsync(null);
        Assert.Contains(contour.Name+"：斜坡角必须在 0.1° 到 45° 之间。",editor.Status);
        contour.RampAngle=3;var mill=editor.Tools[0];mill.Feed=0;await editor.SaveCommand.ExecuteAsync(null);
        Assert.Contains(mill.Label+"：进给必须大于 0 且不超过 100000 mm/min。",editor.Status);
        mill.Feed=600;editor.SelectedSetup!.RetractHeight=30;await editor.SaveCommand.ExecuteAsync(null);
        Assert.Contains(editor.SelectedSetup.Name+"：退刀高度",editor.Status);Assert.True(p.Doc.Cam.IsEmpty);
        editor.SelectedSetup.RetractHeight=2;await editor.SaveCommand.ExecuteAsync(null);Assert.Equal(Strings.CamSaved,editor.Status);
    });

    [Fact]
    public async Task TheRampAngleBelongsToARampedEntry()
    {
        var (p,editor)=await Open();await using var part=p;await using var _=editor;
        editor.AddMillCommand.Execute(null);editor.AddContourCommand.Execute(null);var contour=editor.SelectedOperation!;
        Assert.True(contour.UsesRamp);contour.Entry=CamEntry.Plunge;Assert.False(contour.UsesRamp);
    }

    [Fact]
    public Task ProblemsOfAnOperationAreInTheWindowLanguage()=>Chinese(async ()=>
    {
        await using var p=await CamTests.Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
        var op=new CamOperation(Guid.NewGuid(),"Contour",CamOperationKind.Contour,Guid.NewGuid(),[],new(CamHeightKind.StockTop),new(CamHeightKind.StockBottom));
        var setup=new CamSetup(Guid.NewGuid(),"Setup",BodyId.New(),RigidTransform3d.Identity,new(1,1,1,0),10,2,[op]);
        Assert.Equal("被加工的实体已不存在。",Assert.Single(CamService.Problems(p.Doc,setup,op)));
    });
}
