using System.Reflection;
using AvalonDock.Core;
using AvalonDock.Mvvm;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Settings;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Toolboxes;
using CommunityToolkit.Mvvm.Input;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests;

public sealed partial class MainWindowAttachmentFailureTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ExitCancellationUsesOneListAndKeepsEveryDocument(int count)
    {
        await using var f=new Fixture();
        for(int i=0;i<count;i++)await New(f.Main);
        var documents=f.Main.Documents.ToArray();
        Assert.False(await f.Main.CloseAllAsync());
        Assert.Equal(1,f.BatchCalls);
        Assert.Equal(count,f.LastBatch!.Count);Assert.All(f.LastBatch,d=>Assert.Null(d.FilePath));
        Assert.Equal(documents,f.Main.Documents.ToArray());
        Assert.All(documents,d=>{Assert.True(d.Session.IsDirty);Assert.False(d.IsClosingRequested);Assert.False(d.IsDetached);});
        Assert.False(f.Main.IsShuttingDown);
    }

    /// <summary>Ribbon buttons only re-query CanExecute when the command raises CanExecuteChanged, so every
    /// document-bound command must be refreshed when a document becomes active.</summary>
    [Fact]
    public async Task ExtendedModelingCommandsRefreshWhenADocumentOpens()
    {
        await using var f=new Fixture();
        System.Windows.Input.ICommand[] commands=[f.Main.SurfaceEditCommand,f.Main.SheetMetalCommand,f.Main.WeldmentCommand,f.Main.ConfigurationsCommand,f.Main.ExplodedViewsCommand,f.Main.MechanismCommand,f.Main.StaticStudyCommand,f.Main.CamCommand,f.Main.StandardPartsCommand];
        var raised=new HashSet<object>();
        foreach(var command in commands)command.CanExecuteChanged+=(sender,_)=>raised.Add(sender!);
        await New(f.Main);
        Assert.All(commands,command=>{Assert.Contains(command,raised);Assert.True(command.CanExecute("Trim"));});
    }

    [Fact]
    public async Task BatchSaveCanDistinguishSameNamedDocumentsAndSkipsCleanDocuments()
    {
        await using var f=new Fixture();
        await New(f.Main);var saved=f.Main.ActiveDocument!;
        var existing=f.PathFor("existing.cadoryx");await saved.Session.SaveAsync(new CadDocumentStorage(),existing);
        await New(f.Main);var first=f.Main.ActiveDocument!;
        await New(f.Main);var second=f.Main.ActiveDocument!;
        foreach(var doc in new[]{first,second})await doc.Session.ExecuteAsync(new Cadoryx.Commands.EditDocumentCommand("rename",d=>d with{Name="Same name"}));
        f.BatchReply=_=>Task.FromResult<IReadOnlyList<SaveDecision>?>([SaveDecision.Discard,SaveDecision.Save]);
        var path=f.PathFor("selected.cadoryx");f.SavePath=_=>path;
        Assert.True(await f.Main.CloseAllAsync());
        Assert.Equal(1,f.BatchCalls);Assert.Equal(1,f.SavePathCalls);
        Assert.Equal(new[]{"Same name","Same name"},f.LastBatch!.Select(d=>d.Name));
        Assert.Null(first.Session.FilePath);Assert.Equal(path,second.Session.FilePath);
        Assert.True(File.Exists(path));Assert.Empty(f.Main.Documents);Assert.Empty(f.Workspace.Documents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledOrFailedSaveDoesNotCloseDiscardedOrPreviouslySavedDocuments(bool fail)
    {
        await using var f=new Fixture();
        for(int i=0;i<3;i++)await New(f.Main);
        var documents=f.Main.Documents.ToArray();
        f.BatchReply=_=>Task.FromResult<IReadOnlyList<SaveDecision>?>([SaveDecision.Save,SaveDecision.Discard,SaveDecision.Save]);
        var good=f.PathFor("first.cadoryx");var blocker=f.PathFor("blocker");File.WriteAllText(blocker,"not a directory");
        f.SavePath=_=>f.SavePathCalls==1?good:fail?Path.Combine(blocker,"fail.cadoryx"):null;
        Assert.False(await f.Main.CloseAllAsync());
        Assert.Equal(1,f.BatchCalls);Assert.Equal(2,f.SavePathCalls);Assert.Equal(documents,f.Main.Documents.ToArray());
        Assert.True(File.Exists(good));Assert.False(documents[0].Session.IsDirty);
        Assert.True(documents[1].Session.IsDirty);Assert.True(documents[2].Session.IsDirty);
        Assert.All(documents,d=>{Assert.False(d.IsDetached);Assert.False(d.IsClosingRequested);});
        Assert.False(f.Main.IsShuttingDown);
    }

    [Fact]
    public async Task BatchDiscardClosesAllWithoutSavePickers()
    {
        await using var f=new Fixture();await New(f.Main);await New(f.Main);
        f.BatchReply=rows=>Task.FromResult<IReadOnlyList<SaveDecision>?>(rows.Select(_=>SaveDecision.Discard).ToArray());
        Assert.True(await f.Main.CloseAllAsync());
        Assert.Equal(1,f.BatchCalls);Assert.Equal(0,f.SavePathCalls);
        Assert.Empty(f.Main.Documents);Assert.Empty(f.Workspace.Documents);
    }

    /// <summary>
    /// 2026-12-06: with nothing unsaved the window closes without a question. Before, "Are you sure you want to exit?" was
    /// asked then, although nothing could be lost; any other dialog here fails the test (the fixture refuses unknown dialogs).
    /// </summary>
    [Fact]
    public async Task ACleanWorkspaceClosesWithoutAQuestion()
    {
        await using var f=new Fixture();await New(f.Main);
        await f.Main.ActiveDocument!.Session.SaveAsync(new CadDocumentStorage(),f.PathFor("clean.cadoryx"));
        Assert.True(await f.Main.CloseAllAsync(askAboutUnkeptWork:true));
        Assert.Equal(0,f.BatchCalls);Assert.Equal(0,f.ConfirmCalls);Assert.Empty(f.Main.Documents);
    }

    /// <summary>
    /// A result not kept yet (here a sketch being drawn in the view) is in no document, so the list of unsaved documents does not
    /// name it. The window's own close asks about it; a "no" keeps everything open (review of 2026-12-06: since the window stopped
    /// asking "Are you sure you want to exit?" such work was dropped without a word). Without it nothing is asked.
    /// </summary>
    [Fact]
    public async Task TheWindowsCloseAsksAboutAResultNotKeptYet()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        await doc.Session.SaveAsync(new CadDocumentStorage(),f.PathFor("clean.cadoryx"));
        doc.StartViewportSketch();Assert.True(doc.IsViewportSketching);
        f.ConfirmReply=false;
        Assert.False(await f.Main.CloseAllAsync(askAboutUnkeptWork:true));
        Assert.Equal(1,f.ConfirmCalls);Assert.Equal(Cadoryx.Lang.Strings.Strings.ExitDropsUnkeptWork,f.ConfirmMessage);Assert.Single(f.Main.Documents);Assert.True(doc.IsViewportSketching);
        f.ConfirmReply=true;
        Assert.True(await f.Main.CloseAllAsync(askAboutUnkeptWork:true));Assert.Equal(2,f.ConfirmCalls);Assert.Empty(f.Main.Documents);
        // The document itself was saved: no list of unsaved documents. (With nothing in progress the question is not asked:
        // ACleanWorkspaceClosesWithoutAQuestion.)
        Assert.Equal(0,f.BatchCalls);
    }

    [Fact]
    public async Task ConcurrentExitCannotOpenAnotherList()
    {
        await using var f=new Fixture();await New(f.Main);
        var reply=new TaskCompletionSource<IReadOnlyList<SaveDecision>?>();f.BatchReply=_=>reply.Task;
        var first=f.Main.CloseAllAsync();
        Assert.True(f.Main.IsShuttingDown);Assert.False(await f.Main.CloseAllAsync());
        Assert.Equal(1,f.BatchCalls);reply.SetResult(null);Assert.False(await first);
        Assert.False(f.Main.IsShuttingDown);Assert.Single(f.Main.Documents);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InvalidBatchResponseCancelsWithoutClosing(int mode)
    {
        await using var f=new Fixture();await New(f.Main);await New(f.Main);
        f.BatchReply=_=>Task.FromResult<IReadOnlyList<SaveDecision>?>(mode switch
            {0=>[SaveDecision.Discard],1=>[SaveDecision.Discard,SaveDecision.Cancel],_=>[SaveDecision.Discard,(SaveDecision)99]});
        Assert.False(await f.Main.CloseAllAsync());Assert.Equal(2,f.Main.Documents.Count);
        Assert.Equal(0,f.SavePathCalls);Assert.False(f.Main.IsShuttingDown);
    }

    [Theory]
    [InlineData("new", "open")]
    [InlineData("new", "activate")]
    [InlineData("native", "open")]
    [InlineData("native", "activate")]
    [InlineData("exchange", "open")]
    [InlineData("exchange", "activate")]
    [InlineData("new", "collection")]
    [InlineData("native", "collection")]
    [InlineData("exchange", "collection")]
    public async Task FailedProductionAttachmentPreservesOriginalActiveDocumentAndReleasesCandidate(string entry, string failure)
    {
        await using var f = new Fixture();
        await New(f.Main); var first = f.Main.ActiveDocument!;
        await New(f.Main); var last = f.Main.ActiveDocument!;
        Assert.NotSame(first, last); f.Main.ActiveDocument = first;
        var original = first.Session.Snapshot; var history = first.Session.HistoryUsage;
        var sessions = f.Workspace.Documents.ToArray();
        f.FailNext = failure;
        if (entry == "new") await New(f.Main);
        else await f.Main.OpenPathAsync(await f.Input(entry));

        Assert.Equal("Test dock " + failure + " failure", f.Main.StatusText);
        Assert.Contains(f.Log.Entries, e => e.Level == CadMessageLevel.Error && e.Text == f.Main.StatusText);
        Assert.Equal(new[] { first, last }, f.Main.Documents.ToArray());
        Assert.Equal(sessions, f.Workspace.Documents.ToArray());
        Assert.Same(first, f.Main.ActiveDocument); Assert.True(first.IsActive); Assert.False(last.IsActive);
        Assert.Same(original, first.Session.Snapshot); Assert.Equal(history, first.Session.HistoryUsage);
        Assert.False(first.IsDetached); Assert.False(last.IsDetached);
        Assert.False(first.Session.IsClosing); Assert.False(last.Session.IsClosing);
        Assert.False(f.Main.IsBusy); Assert.False(f.Main.IsOpening); Assert.Equal(0, f.Assets.Count);
        Assert.Equal(0, f.Kernel.Calls); Assert.Equal(1, f.ClosedCandidates);
        Assert.Equal(entry == "exchange" ? 1 : 0, f.ImportCalls);

        // A failed attempt must also release command/busy state for a later successful attachment.
        await New(f.Main);
        Assert.Equal(3, f.Main.Documents.Count); Assert.Equal(3, f.Workspace.Documents.Count);
        Assert.NotSame(first, f.Main.ActiveDocument); Assert.NotSame(last, f.Main.ActiveDocument);
        Assert.Same(original, first.Session.Snapshot); Assert.Equal(history, first.Session.HistoryUsage);
        Assert.Equal(0, f.Kernel.Calls); Assert.Equal(0, f.Assets.Count);
    }

    [Theory]
    [InlineData("new", "open")]
    [InlineData("new", "activate")]
    [InlineData("start_tool", "open")]
    [InlineData("start_tool", "activate")]
    [InlineData("sketch", "open")]
    [InlineData("sketch", "activate")]
    public async Task ImplicitNewFailureFromEmptyWorkspaceIsReportedWithoutStartingAConstructor(string entry, string failure)
    {
        await using var f = new Fixture(); f.FailNext = failure;
        if (entry == "new") await New(f.Main);
        else
        {
            IRelayCommand command = entry == "start_tool" ? f.Main.StartToolCommand : f.Main.NewSketchCommand;
            var parameter = entry == "start_tool" ? "Box" : null;
            if (command is IAsyncRelayCommand asyncCommand) await asyncCommand.ExecuteAsync(parameter);
            else command.Execute(parameter);
        }
        Assert.Equal("Test dock " + failure + " failure", f.Main.StatusText);
        Assert.Empty(f.Main.Documents); Assert.Empty(f.Workspace.Documents); Assert.Null(f.Main.ActiveDocument);
        Assert.False(f.Main.IsBusy); Assert.False(f.Main.IsOpening); Assert.Equal(0, f.Kernel.Calls);
        Assert.Equal(0, f.Assets.Count); Assert.Equal(1, f.ClosedCandidates);
        await New(f.Main); Assert.Single(f.Main.Documents); Assert.Single(f.Workspace.Documents);
        Assert.NotNull(f.Main.ActiveDocument); Assert.False(f.Main.ActiveDocument.IsViewportConstructing);
    }

    private static async Task New(MainWindowViewModel main)
    {
        // Exercise the public generated command in both the old synchronous and repaired async versions.
        if (main.NewCommand is IAsyncRelayCommand command) await command.ExecuteAsync(null);
        else main.NewCommand.Execute(null);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        internal NoGeometryKernel Kernel { get; } = new();
        internal MemoryAssetStore Assets { get; } = new();
        internal CadWorkspace Workspace { get; }
        internal CadMessageLog Log { get; } = new();
        internal MainWindowViewModel Main { get; }
        internal string? FailNext;
        internal int ClosedCandidates, ImportCalls;
        internal int BatchCalls,SavePathCalls,ConfirmCalls;
        internal bool ConfirmReply;
        internal string? ConfirmMessage;
        internal IReadOnlyList<UnsavedDocument>? LastBatch;
        internal Func<IReadOnlyList<UnsavedDocument>,Task<IReadOnlyList<SaveDecision>?>> BatchReply=_=>Task.FromResult<IReadOnlyList<SaveDecision>?>(null);
        internal Func<string,string?> SavePath=_=>null;
        internal Func<string,string?> ViewImagePath=_=>null;
        internal Func<string,string?> ViewPdfPath=_=>null;
        internal Func<string,string?> MarkupSavePath=_=>null;
        internal Func<string?> MarkupOpenPath=()=>null;
        internal Func<string?> TemplatePath=()=>null;
        /// <summary>How often closing one document asked about saving it, and the answer it gets.</summary>
        internal int SaveQuestions;
        internal Func<string,Task<SaveDecision>> SaveReply=_=>Task.FromResult(SaveDecision.Cancel);
        /// <summary>The files an STL's units were asked for, and the answer (null: Cancel).</summary>
        internal List<string> ImportQuestions { get; } = [];
        internal Func<string,Task<CadImportRequest?>> ImportOptionsReply=_=>Task.FromResult<CadImportRequest?>(null);
        internal CadoryxApplicationSettings? SettingsOffered;
        internal Action<CadoryxApplicationSettings>? SettingsApply;
        /// <summary>The page the settings window was asked to open on.</summary>
        internal string? SettingsPage;
        /// <summary>How often the application's settings were written.</summary>
        internal int SettingsSaves;
        internal string PathFor(string name)=>files.PathFor(name);
        internal Task SaveAsync(DocumentSnapshot snapshot,string path)=>storage.SaveAsync(snapshot,Assets,path);
        private object? activeDockable;
        private readonly TestFiles files = new();
        private readonly CadDocumentStorage storage = new();
        private readonly Dictionary<Type, object> anchorables;
        private readonly AiAssistantToolboxViewModel assistant;
        internal Fixture(CadoryxApplicationSettings? settings = null, IParameterEditorHost? parameters = null, IEditorWindows? editors = null, IBodyEditHost? bodyEdit = null)
        {
            Workspace = new(Kernel, Assets, new InlineSessionDispatcher());
            var icons = new Icons(); var commands = new CadCommandLineService();
            assistant = new(Proxy<IAiAssistantSettingsStore>((m, _) => m.Name == "Load" ? new AiAssistantSettings() : null),
                Unused<IAgentRunner>(), Unused<IAiChatClient>(),
                Proxy<ICodexAgentClient>((m, _) => m.Name == "ResetConversationAsync" ? Task.CompletedTask : throw new InvalidOperationException("Unexpected AI call")),
                commands, icons);
            anchorables = new()
            {
                [typeof(ModelTreeToolboxViewModel)] = new ModelTreeToolboxViewModel(icons),
                [typeof(PropertiesToolboxViewModel)] = new PropertiesToolboxViewModel(icons),
                [typeof(ReviewToolboxViewModel)] = new ReviewToolboxViewModel(icons),
                [typeof(BomToolboxViewModel)] = new BomToolboxViewModel(icons),
                [typeof(CommandLineToolboxViewModel)] = new CommandLineToolboxViewModel(commands, icons, Log),
                [typeof(AiAssistantToolboxViewModel)] = assistant,
                [typeof(MessagesToolboxViewModel)] = new MessagesToolboxViewModel(Log, icons),
            };
            var dock = Proxy<IDockLayoutService>((method, args) =>
            {
                if (method.Name == "get_Anchorables")
                {
                    var rows = Array.CreateInstance(method.ReturnType.GetGenericArguments().Single(), anchorables.Count);
                    int index = 0; foreach (var item in anchorables.Values) rows.SetValue(item, index++);
                    return rows;
                }
                if (method.Name == "GetAnchorable") return anchorables[method.GetGenericArguments().Single()];
                if (method.Name == "get_ActiveDockable") return activeDockable;
                if (method.Name == "set_ActiveDockable")
                {
                    if (FailNext == "activate") { FailNext = null; throw new InvalidOperationException("Test dock activate failure"); }
                    activeDockable = args![0]; return null;
                }
                if (method.Name == "OpenDocument")
                {
                    if (FailNext == "open") { FailNext = null; throw new InvalidOperationException("Test dock open failure"); }
                    return null;
                }
                if (method.Name == "CloseDocument") { ClosedCandidates++; return null; }
                throw new InvalidOperationException("Unexpected dock operation: " + method.Name);
            });
            var notifications = Proxy<ICadNotificationService>((method, args) => method.Name switch
            {
                "SetAnchor" => null,
                "RunWithProgressAsync" => ((Func<CancellationToken, Task>)args![0]!)((CancellationToken)args[2]!),
                _ => throw new InvalidOperationException("Unexpected notification operation"),
            });
            var dialogs = Proxy<IDialogService>((method, args) =>
            {
                if(method.Name=="RunWithProgressAsync")return ((Func<CancellationToken,Task>)args![0]!)(default);
                if(method.Name=="ConfirmAsync"){ConfirmCalls++;ConfirmMessage=(string)args![0]!;return Task.FromResult(ConfirmReply);}
                // The settings dialog: the test changes the copy it was given and applies it as the dialog's Apply does.
                if(method.Name=="ShowApplicationSettingsDialog")
                {SettingsOffered=(CadoryxApplicationSettings)args![0]!;SettingsApply=(Action<CadoryxApplicationSettings>)args[1]!;SettingsPage=(string?)args[2];return null;}
                throw new InvalidOperationException("Unexpected dialog operation");
            });
            var fileDialogs=Proxy<ICadFileDialogs>((method,args)=>
            {
                if(method.Name=="ConfirmSaveDocumentsAsync")
                {BatchCalls++;LastBatch=(IReadOnlyList<UnsavedDocument>)args![0]!;return BatchReply(LastBatch);}
                if(method.Name=="SaveDocument"){SavePathCalls++;return SavePath((string)args![0]!);}
                if(method.Name=="SaveViewImage")return ViewImagePath((string)args![0]!);
                if(method.Name=="SaveViewPdf")return ViewPdfPath((string)args![0]!);
                if(method.Name=="SaveMarkup")return MarkupSavePath((string)args![0]!);
                if(method.Name=="OpenMarkup")return MarkupOpenPath();
                if(method.Name=="OpenTemplate")return TemplatePath();
                if(method.Name=="ConfirmSaveAsync"){SaveQuestions++;return SaveReply((string)args![0]!);}
                if(method.Name=="AskImportOptionsAsync"){ImportQuestions.Add((string)args![0]!);return ImportOptionsReply((string)args[0]!);}
                throw new InvalidOperationException("Unexpected file dialog: "+method.Name);
            });
            var importer = Proxy<IExchangeImportService>((method, args) =>
            {
                Assert.Equal("ImportAsync", method.Name); ImportCalls++;
                // A serialized empty author fixture exercises importer dispatch and leases without OCCT.
                return storage.LoadAsync((string)args![0]!, (IAssetStore)args[1]!, (CancellationToken)args[2]!);
            });
            Main = new(dock, null!,
                Proxy<IApplicationCultureService>((_, _) => null), Proxy<IApplicationThemeService>((_, _) => null),
                Proxy<IApplicationSettingsStore>((m, _) => { if (m.Name == "Save") SettingsSaves++; return m.Name == "Load" ? settings ?? new CadoryxApplicationSettings() : null; }),
                dialogs, Workspace, Kernel, Assets, importer, storage, fileDialogs, Log, notifications,
                new DocumentRecoveryService(Unused<IRecoveryStore>()), Unused<IRecoveryStore>(), Unused<IRecoveryDialogService>(),
                Unused<IDocumentResourcesDialogService>(), Unused<ISketchEditorHost>(), null!, Unused<ILocalFeatureHost>(),
                Unused<IHistoryQueryHost>(), Unused<IDocumentSettingsHost>(), Unused<IDocumentDeliveryService>(), Unused<IDeliveryHost>(), parameterEditor: parameters, editorWindows: editors, bodyEdit: bodyEdit);
            Main.Documents.CollectionChanged += (_, change) =>
            {
                if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && FailNext == "collection")
                { FailNext = null; throw new InvalidOperationException("Test dock collection failure"); }
            };
        }
        internal async Task<string> Input(string entry)
        {
            var path = files.PathFor(entry switch { "native" => "loaded.cadoryx", "stl" => "imported.stl", _ => "imported.step" });
            using (var asset = Assets.Stage([19, 23, 29]))
            {
                var snapshot = DocumentSnapshot.Create("Loaded author") with { Extensions = [new("vendor.attachment", 1, asset.Id, "vendor")] };
                await storage.SaveAsync(snapshot, Assets, path);
            }
            Assert.Equal(0, Assets.Count); return path;
        }
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync()
        { leaks.BeginDispose(); ((ModelTreeToolboxViewModel)anchorables[typeof(ModelTreeToolboxViewModel)]).Bind(null); ((PropertiesToolboxViewModel)anchorables[typeof(PropertiesToolboxViewModel)]).Bind(null); ((ReviewToolboxViewModel)anchorables[typeof(ReviewToolboxViewModel)]).Bind(null); ((BomToolboxViewModel)anchorables[typeof(BomToolboxViewModel)]).Bind(null); assistant?.Dispose(); foreach (var document in Main.Documents) document.Detach(); await Workspace.DisposeAsync(); files?.Dispose(); leaks.AssertZero(("Assets.Count",Assets.Count), ("Kernel.Calls",Kernel.Calls)); }
    }
    private static T Unused<T>() where T : class => Proxy<T>((m, _) => throw new InvalidOperationException("Unexpected service call: " + m.Name));
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    { var value = DispatchProxy.Create<T, ServiceProxy>(); ((ServiceProxy)(object)value).Handler = handler; return value; }
    public class ServiceProxy : DispatchProxy
    {
        internal Func<MethodInfo, object?[]?, object?> Handler = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
    }
    private sealed class Icons : IToolboxIconProvider
    { public object ModelTree { get; } = new(); public object Properties { get; } = new(); public object Modeling { get; } = new(); public object Messages { get; } = new(); }
    private sealed class NoGeometryKernel : IGeometryKernel
    {
        internal int Calls;
        public string Version => "No native code in main-window attachment tests";
        public bool Supports(GeometryRecipe recipe) => false;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe, IAssetStore assets, CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException("Unexpected geometry evaluation"); }
        public Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException("Unexpected native import"); }
        public Task ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot, IAssetStore assets, string path, CadExportOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
