using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Cadoryx.Agent.Codex;
using Cadoryx.Ava.Services;
using Cadoryx.Ava.Services.Application;
using Cadoryx.Ava.Services.Notifications;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava;

/// <summary>The application (Cadoryx.wpf/App.xaml.cs): the services, the saved language, the main window, recovery and the MCP pipe.</summary>
public partial class App : Application
{
    private ServiceProvider? services;
    internal IServiceProvider? Services=>services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);Themes.NumberBoxes.Register();Controls.ListValues.Register();Controls.NumberBoxExpressions.Register();
        Themes.UiFonts.Apply(System.Globalization.CultureInfo.CurrentUICulture);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args=desktop.Args??[];
            if(args is ["--self-check",var output,..])desktop.MainWindow=Diagnostics.SelfCheck.Start(desktop,output,args.Length>2?args[2]:null);
            else Start(desktop,args);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop,string[] args)
    {
        var culture=System.Globalization.CultureInfo.CurrentCulture;
        Thread.CurrentThread.CurrentCulture=culture;Thread.CurrentThread.CurrentUICulture=culture;
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection);
        services=collection.BuildServiceProvider();
        Ioc.Default.ConfigureServices(services);
        ApplySavedCulture(services);
        var mainWindow=services.GetRequiredService<MainWindow>();
        var main=(MainWindowViewModel)mainWindow.DataContext!;
        main.VaultHost=services.GetService<Cadoryx.ViewModels.IPdmVaultHost>();
        // A parameter's name typed in a number box is the value it has now in the active document (Cadoryx.wpf/App.xaml.cs).
        NumberExpression.Parameters=name=>main.ActiveDocument is {} document?NumberExpression.Lookup(document.Session.Snapshot,name):null;
        // A diagnostic run (its first argument is an option) works on the empty document the window used to open with.
        mainWindow.OpensWithDocument=args.Length>0&&args[0].StartsWith("--",StringComparison.Ordinal);
        desktop.MainWindow=mainWindow;
        desktop.ShutdownMode=Avalonia.Controls.ShutdownMode.OnMainWindowClose;
        desktop.Exit+=(_,_)=>OnExit(main);
        mainWindow.Show();
        services.GetRequiredService<RecoveryHost>().Start(main);
        bool diagnosticRun=args.Length>0&&args[0].StartsWith("--",StringComparison.Ordinal);
        if(!diagnosticRun)
        {
            // Diagnostic runs leave it off, so they never take the pipe from a Cadoryx the user has open.
            main.StartMcpService();
            main.Recent.Load(Path.Combine(UserData.Roaming,"recent-files.json"));
            _=main.CheckForRecoveryAsync();
        }
        if(args.Length==1&&!diagnosticRun&&File.Exists(args[0]))_=main.OpenPathAsync(args[0]);
    }
    /// <summary>
    /// Switches to the saved interface language before any window, panel or message is made; done later, the parts made first would keep
    /// the startup language.
    /// </summary>
    public static void ApplySavedCulture(IServiceProvider provider)
    {
        var settings=provider.GetRequiredService<IApplicationSettingsStore>().Load();
        provider.GetRequiredService<IApplicationCultureService>().ChangeCulture(settings.General.CultureLcid);
    }
    internal async Task StopRecoveryAsync()
    {
        if(services is null)return;
        await services.GetRequiredService<RecoveryHost>().StopAsync();
        await services.GetRequiredService<CadNotificationService>().StopAsync();
    }
    private void OnExit(MainWindowViewModel main)
    {
        if(services is null)return;
        // Close the MCP pipe first on a background task so agents get a clean disconnect without UI-thread re-entry stalls.
        Task.Run(()=>main.StopMcpServiceAsync()).Wait(TimeSpan.FromSeconds(2));
        main.AiAssistant.Dispose();
        (services.GetService<ICodexAgentClient>() as IDisposable)?.Dispose();
        services.GetService<HttpClient>()?.Dispose();
        services.GetRequiredService<CadNotificationService>().Dispose();
        services.GetRequiredService<RecoveryHost>().Dispose();
        services.GetRequiredService<Cadoryx.Kernel.Abstractions.IRecoveryStore>().Dispose();
        (services.GetRequiredService<Cadoryx.Kernel.Abstractions.Assets.IAssetStore>() as IDisposable)?.Dispose();
    }
}
