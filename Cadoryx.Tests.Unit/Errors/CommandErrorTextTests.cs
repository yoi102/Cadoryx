using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;

namespace Cadoryx.Tests.Errors;

/// <summary>
/// Refusals of document commands, sketch editing and the command line keep their English text and carry a "Commands." message,
/// so the window shows them in its own language; refusals of other exception types keep their type.
/// </summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class CommandErrorTextTests
{
    private static (string English,string Chinese,string Key) Shown(Exception error)=>
        (InCulture("en-US",()=>CadMessageText.Of(error)),InCulture("zh-CN",()=>CadMessageText.Of(error)),Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key);
    private static (string English,string Chinese,string Key) Shown(CadCommandResult result)
    {
        var refusal=Assert.IsType<CadMessage>(result.Refusal);
        Assert.False(result.Success);Assert.Equal(refusal.Text,result.Message);
        return (InCulture("en-US",()=>CadMessageText.Of(refusal)),InCulture("zh-CN",()=>CadMessageText.Of(refusal)),refusal.Key);
    }
    private static DocumentCommandContext Context()=>new(DocumentSnapshot.Create("Refusals"),0,new MemoryAssetStore(),null!);

    [Fact]
    public async Task DocumentCommandsRefuseInChinese()
    {
        var nothing=await Assert.ThrowsAsync<CadValidationException>(()=>new DeleteBodiesCommand([]).PrepareAsync(Context(),default));
        Assert.Equal("Select the bodies to delete.",nothing.Message);
        Assert.Equal(("Select the bodies to delete.","请选择要删除的实体。","Commands.SelectBodiesDelete"),Shown(nothing));
        var gone=await Assert.ThrowsAsync<CadValidationException>(()=>new SetFeatureBranchCommand(Guid.NewGuid(),null).PrepareAsync(Context(),default));
        Assert.Equal(("Feature branch no longer exists.","特征分支已不存在。","Commands.FeatureBranchLongerExists"),Shown(gone));
    }

    [Fact]
    public void SketchEditingRefusesInChinese()
    {
        var draft=new SketchDraft(CadSketch.Create(DefinitionId.New(),"Shapes",RigidTransform3d.Identity));
        var sides=Assert.Throws<CadValidationException>(()=>draft.AddPolygon(new(0,0),new(10,0),2));
        Assert.Equal(("A polygon has 3 to 64 sides.","多边形的边数为 3 到 64。","Commands.Polygon364Sides"),Shown(sides));
        var corner=Assert.Throws<CadValidationException>(()=>draft.AddPolygon(new(0,0),new(0,0),6));
        Assert.Equal("Pick a corner away from the centre.",corner.Message);
        Assert.Equal("请选取一个远离中心的角点。",Shown(corner).Chinese);
    }

    [Fact]
    public void NumbersAndNamesAreArgumentsOfTheTranslatedText()
    {
        var line=Assert.Throws<CadValidationException>(()=>SketchDxfImport.Read("abc\n0\n"));
        Assert.Equal(("Line 1 of the DXF file is not a group code.","DXF 文件的第 1 行不是组码。","Commands.LineDXFFileGroup"),Shown(line));
        Assert.Equal(1,Assert.Single(Assert.IsType<CadMessage>(line.Data[CadMessage.DataKey]).Arguments));
        var binary=Assert.Throws<CadValidationException>(()=>SketchDxfImport.Read("AutoCAD Binary DXF\r\n"));
        Assert.Equal("请将 DXF 文件另存为 ASCII 格式；不读取二进制 DXF。",Shown(binary).Chinese);
    }

    [Fact]
    public void JoinedRefusalsTranslateEachPart()
    {
        var joined=CommandMessages.Join([new CadMessage("Commands.NothingToUndo","Nothing to undo."),
            new CadMessage("Commands.QuotedNameReason","\"Boss\": Layer is locked.","Boss",new CadMessage("Commands.LayerLocked","Layer is locked."))],"\n");
        Assert.Equal("Nothing to undo.\n\"Boss\": Layer is locked.",joined.Text);
        Assert.Equal(joined.Text,InCulture("en-US",()=>CadMessageText.Of(joined)));
        Assert.Equal("没有可撤销的操作。\n“Boss”：图层已锁定。",InCulture("zh-CN",()=>CadMessageText.Of(joined)));
        var reason=CommandMessages.Reason(CadMessage.Failure("Commands.LayerLocked","Layer is locked."));
        Assert.Equal("Commands.LayerLocked",Assert.IsType<CadMessage>(reason).Key);
        Assert.Equal("plain",CommandMessages.Reason(new InvalidOperationException("plain")));
    }

    [Fact]
    public void RefusalsOfOtherTypesKeepTheirTypeAndAreTranslated()
    {
        var stale=new StaleDocumentException();
        Assert.IsAssignableFrom<InvalidOperationException>(stale);
        Assert.Equal(("The document changed while this operation was being prepared.","准备此操作期间文档已更改。","Commands.DocumentChangedWhilePreparing"),Shown(stale));
        var quote=Assert.Throws<FormatException>(()=>CadCommandLineService.Tokenize("BOX \"open"));
        Assert.Equal(("Missing closing quote.","缺少右引号。","Commands.MissingClosingQuote"),Shown(quote));
    }

    [Fact]
    public async Task CommandLineRefusalsKeepTheirEnglishMessageAndCarryATranslation()
    {
        var service=new CadCommandLineService();
        Assert.Equal(("Usage: HELP [command]","用法：HELP [command]","Commands.Usage"),Shown(await service.ExecuteAsync("HELP a b",null)));
        Assert.Equal(("Unknown command: FROB. Type HELP.","未知命令：FROB。请输入 HELP。","Commands.UnknownCommandTypeHelp"),Shown(await service.ExecuteAsync("FROB",null)));
        Assert.Equal(("No active document.","没有活动文档。","Commands.NoActiveDocument"),Shown(await service.ExecuteAsync("BOX a 1 2 3",null)));
        Assert.Equal(("Missing closing quote.","缺少右引号。","Commands.MissingClosingQuote"),Shown(await service.ExecuteAsync("BOX \"a",null)));
        var success=await service.ExecuteAsync("HELP",null);
        Assert.True(success.Success);Assert.Null(success.Refusal);
    }
}
