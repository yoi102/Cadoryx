using AvalonDock.DependencyInjection;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Application;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Services.Notifications;
using Cadoryx.Ava.Services.Toolboxes;
using Cadoryx.Ava.Views;
using Cadoryx.CommandLine;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Cadoryx.ViewModels.Toolboxes;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Services;

/// <summary>
/// The services of the Avalonia interface: the same composition as the WPF interface's App.ConfigureServices (Cadoryx.wpf/App.xaml.cs) —
/// the same view models, kernel, storage, recovery, agents and panels — with the platform services of Avalonia. The editors' hosts come
/// from the groups of views (<see cref="ServiceRegistry"/>), each registered by the group that ports their windows.
/// </summary>
public static class AppComposition
{
    /// <summary>The executable the kernel's and the reader's isolated workers run: this one.</summary>
    public static string WorkerExecutable=>Path.Combine(AppContext.BaseDirectory,"Cadoryx.Avalonia.exe");

    public static void ConfigureServices(IServiceCollection services,string? recoveryRoot=null)
    {
        services.AddSingleton<MainWindow>();
        services.AddViewModels();

        services.AddSingleton<IApplicationCultureService,ApplicationCultureService>()
            .AddSingleton<IApplicationThemeService,ApplicationThemeService>();
        services.AddSingleton<IApplicationSettingsStore,JsonApplicationSettingsStore>();
        services.AddSingleton<ICadMessageLog,CadMessageLog>();
        services.AddSingleton<CadNotificationService>();
        services.AddSingleton<ICadNotificationService>(p=>p.GetRequiredService<CadNotificationService>());
        services.AddSingleton<Kernel.Abstractions.Assets.IAssetStore>(_=>
            Environment.GetEnvironmentVariable("CADORYX_ASSET_STORE")=="memory"
                ?new Kernel.Abstractions.Assets.MemoryAssetStore()
                :new Kernel.Abstractions.Assets.DiskAssetStore(Path.Combine(UserData.Local,"AssetCache")));
        services.AddSingleton<Kernel.Abstractions.IGeometryKernel>(_=>new Kernel.Occt.OcctGeometryKernel(
            new Kernel.Occt.Workers.IsolatedMetricThreadExecutor(WorkerExecutable),
            new Kernel.Occt.Workers.IsolatedDrawingExecutor(WorkerExecutable),
            Kernel.Abstractions.GuidedDocumentEvidencePolicy.PreferCurrentOccurrences));
        services.AddSingleton<Kernel.Abstractions.IDocumentStorage>(p=>new global::Cadoryx.IO.CadDocumentStorage(deferGeometryAssets:true,
            datumResolver:(Kernel.Abstractions.IDatumGeometryResolver)p.GetRequiredService<Kernel.Abstractions.IGeometryKernel>()));
        services.AddSingleton<Kernel.Abstractions.IExchangeImportService>(p=>new Kernel.Occt.Workers.IsolatedExchangeImporter(
            p.GetRequiredService<Kernel.Abstractions.IDocumentStorage>(),WorkerExecutable));
        services.AddSingleton<Sketching.ISketchConstraintSolver>(p=>new Sketching.ManagedSketchConstraintSolver(
            (Kernel.Abstractions.IExactSketchExpressionRegions)p.GetRequiredService<Kernel.Abstractions.IGeometryKernel>()));
        services.AddSingleton<Editor.ISessionDispatcher,AvaloniaSessionDispatcher>();
        services.AddSingleton<Kernel.Abstractions.IRecoveryStore>(provider=>
            new global::Cadoryx.IO.CadRecoveryStore(recoveryRoot??Path.Combine(UserData.Local,"Recovery"),provider.GetRequiredService<Kernel.Abstractions.IDocumentStorage>()));
        services.AddSingleton<Editor.DocumentRecoveryService>();
        services.AddSingleton<RecoveryHost>();
        services.AddSingleton<Editor.CadWorkspace>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(p=>p.GetRequiredService<DialogService>());
        services.AddSingleton<IApplicationSettingsDialogService>(p=>p.GetRequiredService<DialogService>());
        services.AddSingleton<ICadFileDialogs,CadFileDialogs>();
        services.AddSingleton<IEditorWindows,EditorWindowService>();
        services.AddSingleton<Kernel.Abstractions.IDocumentDeliveryService,global::Cadoryx.IO.DocumentDeliveryService>();
        services.AddSingleton<Kernel.Abstractions.IDocumentFileService,global::Cadoryx.IO.DocumentFileService>();
        services.AddSingleton<Kernel.Abstractions.Drawings.ISheetMetalFlatDxfWriter,global::Cadoryx.Dwg.SheetMetalFlatDxfWriter>();
        services.AddSingleton<Editor.Sketches.ISketchDwgReader,global::Cadoryx.Dwg.SketchDwgReader>();
        services.AddSingleton<ICadCommandLineService,CadCommandLineService>();
        services.AddSingleton(_=>new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect=false,
            PooledConnectionLifetime=TimeSpan.FromMinutes(10)
        }){Timeout=TimeSpan.FromMinutes(10)});
        services.AddSingleton<IAiChatClient,LmStudioChatClient>();
        services.AddSingleton<IAgentRunner,AgentRunner>();
        services.AddSingleton<ICodexAgentClient,CodexAppServerClient>();
        services.AddSingleton<IAiAssistantSettingsStore>(_=>new JsonAiAssistantSettingsStore(Path.Combine(UserData.Local,"ai-assistant-settings.json")));
        services.AddSingleton<IToolboxIconProvider,ToolboxIconProvider>();
        services.AddSingleton<ToolboxLayoutStore>();

        // The hosts the main view model needs, until the group of views that opens their windows registers its own.
        services.AddDockLayoutService(configure:dock=>
        {
            dock.ConfigureToggleDock(options=>
            {
                options.ButtonSize=28;
                options.DefaultDockWidth=280;
                // The command panel shows about five lines and its input (2026-12-01).
                options.DefaultDockHeight=160;
                options.LayoutPriority="SidesFullHeight";
            });
            // The order of the side buttons; one panel per zone shows at a time: left, the model tree above the properties; right, the
            // review, the bill of materials and the AI assistant in turn; bottom, the command panel or the messages.
            dock.AddToolbox<ModelTreeToolboxViewModel>();
            dock.AddToolbox<PropertiesToolboxViewModel>();
            dock.AddToolbox<ReviewToolboxViewModel>();
            dock.AddToolbox<BomToolboxViewModel>();
            dock.AddToolbox<AiAssistantToolboxViewModel>();
            dock.AddToolbox<CommandLineToolboxViewModel>();
            dock.AddToolbox<MessagesToolboxViewModel>();
        });

        ServiceRegistry.Apply(services);
    }
}
