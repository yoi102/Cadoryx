using System.Globalization;
using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using static Cadoryx.Tests.Cam.CamRefusalMessageTests;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Errors
{
    /// <summary>
    /// The interface shows refusals in its own language: an editor's status line and the document's message log translate refusals of the
    /// layers below, the interface's own refusals carry "Ui." messages, and the English text stays on the exception for logs and agents.
    /// </summary>
    // The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
    [Collection("Interface language")]
    public sealed class UiErrorTextTests
    {
        private static readonly CultureInfo Chinese=CultureInfo.GetCultureInfo("zh-CN");
        private static (string English,string Chinese,string Key) Shown(Exception error)=>
            (InCulture("en-US",()=>CadMessageText.Of(error)),InCulture("zh-CN",()=>CadMessageText.Of(error)),Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key);

        [Fact]
        public async Task AnEditorStatusLineAndTheDocumentLogShowLowerLayerRefusalsInChinese()
        {
            var kernel=new NoGeometryKernel();var assets=new MemoryAssetStore();
            await using var session=new CadDocumentSession(DocumentSnapshot.Create("Refusals"),assets,kernel,new InlineSessionDispatcher());
            var log=new CadMessageLog();var document=new CadDocumentViewModel(session,kernel,log);
            var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=Chinese;
            try
            {
                await using(var editor=new ParameterEditorViewModel(document,kernel))
                {
                    // The expression is checked by the document model (Db.), the status line is the editor's.
                    editor.NewParameterCommand.Execute(null);editor.Expression=" ";editor.ApplyParameterCommand.Execute(null);
                    Assert.Equal("参数错误：表达式必须为 1–2048 个字符。",editor.Status);
                }
                var refusal=await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new DeleteBodiesCommand([])));
                document.Report(refusal);
                Assert.Equal("请选择要删除的实体。",document.ToolStatus);
                Assert.Equal("Select the bodies to delete.",refusal.Message);
                var entry=Assert.Single(log.Entries,e=>e.Level==CadMessageLevel.Error);
                Assert.Equal("请选择要删除的实体。",entry.Text);
            }
            finally{CultureInfo.CurrentUICulture=previous;document.Detach();}
        }

        [Fact]
        public void ViewportReviewRefusalsCarryUiTexts()
        {
            var picks=Assert.Throws<CadValidationException>(()=>ViewportMeasurement.Evaluate(ViewportMeasurementMode.Distance,[new(Vector3d.Zero)]));
            Assert.Equal(("Measurement needs the complete ordered pick sequence.","测量需要按顺序完成全部拾取。","Ui.MeasurementNeedsAllPicks"),Shown(picks));
            var vertex=Assert.Throws<CadValidationException>(()=>ViewportMeasurement.Evaluate(ViewportMeasurementMode.ThreePointAngle,[new(Vector3d.Zero),new(Vector3d.Zero),new(new(1,0,0))]));
            Assert.Equal("角的顶点必须与两个端点都不同。",Shown(vertex).Chinese);
            var slab=Assert.Throws<CadValidationException>(()=>new SectionView(true,SlabThicknessMm:-1).Validate());
            Assert.Equal(("Invalid section plane or slab thickness.","剖切平面或薄层厚度无效。","Ui.InvalidSectionPlaneOrSlab"),Shown(slab));
            Assert.Equal("断面の平面またはスラブの厚さが無効です。",InCulture("ja-JP",()=>CadMessageText.Of(slab)));
        }

        [Fact]
        public async Task AssistantRefusalsKeepTheirTypeAndEnglishTextAndAreTranslated()
        {
            using var http=new HttpClient();
            var endpoint=await Assert.ThrowsAsync<ArgumentException>(()=>new LmStudioChatClient(http).GetModelsAsync("ftp://models.invalid",default));
            Assert.StartsWith("LM Studio endpoint must be an absolute HTTP or HTTPS URL.",endpoint.Message,StringComparison.Ordinal);
            Assert.Equal(("LM Studio endpoint must be an absolute HTTP or HTTPS URL.","LM Studio 地址必须是绝对的 HTTP 或 HTTPS URL。","Ui.LmStudioEndpointInvalid"),Shown(endpoint));
        }

        [Fact]
        public void NumbersAreArgumentsAndMessageLogTextsFollowTheLanguage()
        {
            var size=new CadMessage("Ui.AttachmentSizeRange","Attachment must be between 1 byte and 8 MB.",8);
            Assert.Equal("附件大小必须在 1 字节到 8 MB 之间。",InCulture("zh-CN",()=>CadMessageText.Of(size)));
            Assert.Equal(size.Text,InCulture("en-US",()=>CadMessageText.Of(size)));
            Assert.Equal("MCP（HTTP）服务未启动：端口 8080 已被占用。请在“应用程序设置 > 常规”中选择其他端口。x",
                InCulture("zh-CN",()=>string.Format(CultureInfo.CurrentCulture,Strings.McpHttpPortBusyFormat,8080,"x")));
            Assert.Equal(("已执行","撤销"),InCulture("zh-CN",()=>(Strings.TerminalExecuted,Strings.Undo)));
        }

        private sealed class NoGeometryKernel : IGeometryKernel
        {
            public string Version=>"No geometry in interface refusal tests";
            public bool Supports(GeometryRecipe recipe)=>false;
            public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Unexpected geometry evaluation.");
            public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
            public Task ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
            public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        }
    }
}

namespace Cadoryx.Tests
{
    // The main window part uses the window fixture of these shell tests, which share the "Interface language" collection.
    public sealed partial class MainWindowAttachmentFailureTests
    {
        [Fact]
        public async Task TheMainWindowShowsRefusalsInChineseWhileAgentsReadTheEnglishMessage()
        {
            var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=Chinese;
            try
            {
                await using var f=new Fixture();
                // A file without manifest is refused by the file layer (IO.); the window's status line and message log show the translation.
                var damaged=f.PathFor("damaged.cadoryx");
                using(var zip=System.IO.Compression.ZipFile.Open(damaged,System.IO.Compression.ZipArchiveMode.Create))using(var notes=new StreamWriter(zip.CreateEntry("notes.txt").Open()))notes.Write("not a document");
                var refusal=await Assert.ThrowsAnyAsync<Exception>(()=>new CadDocumentStorage().LoadAsync(damaged,new MemoryAssetStore()));
                var message=Assert.IsType<CadMessage>(refusal.Data[CadMessage.DataKey]);Assert.StartsWith("IO.",message.Key,StringComparison.Ordinal);
                await f.Main.OpenPathAsync(damaged);
                Assert.Equal(CadMessageText.Of(refusal),f.Main.StatusText);Assert.NotEqual(refusal.Message,f.Main.StatusText);
                Assert.Matches(@"\p{IsCJKUnifiedIdeographs}",f.Main.StatusText);
                Assert.Contains(f.Log.Entries,e=>e.Level==CadMessageLevel.Error&&e.Text==f.Main.StatusText);

                // A read-only document refuses a grid change with a "Ui." message: the command panel shows Chinese, the agent receipt English.
                await f.Main.OpenPathAsync(await f.Input("native"));
                var document=f.Main.ActiveDocument!;Assert.True(document.IsReadOnly);
                f.Main.CommandLine.CommandText="GRID ON";await f.Main.CommandLine.ExecuteCommand.ExecuteAsync(null);
                var line=f.Main.CommandLine.Entries[^1];
                Assert.Equal("Error",line.Kind);Assert.Equal("无法编辑活动文档。",line.Text);
                var snapshot=document.Session.Snapshot;
                var call=new AiToolCall("grid","cad_command",JsonSerializer.Serialize(new{command="GRID ON",documentId=snapshot.Id.ToString(),stateId=snapshot.StateId.ToString()}));
                using var receipt=JsonDocument.Parse(await new CadAgentToolset(new CadCommandLineService(),document).ExecuteAsync(call,default));
                Assert.False(receipt.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal("The active document cannot be edited.",receipt.RootElement.GetProperty("message").GetString());
            }
            finally{CultureInfo.CurrentUICulture=previous;}
        }
    }
}
