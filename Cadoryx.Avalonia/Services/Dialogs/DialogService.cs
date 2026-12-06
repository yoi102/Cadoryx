using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Db;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using CommunityToolkit.Mvvm.Input;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>
/// Where dialogs are shown: the main window's <see cref="DialogHost"/> (<see cref="ViewServiceIdentifiers.RootDialogHost"/>), set when the
/// window is made, and an editor window's own host (EditorDialogs), under the identifier the editor's view model carries.
/// </summary>
public static class DialogHosts
{
    private static readonly Dictionary<string,DialogHost> Hosts=[];
    public static DialogHost? Root {get=>Get(ViewServiceIdentifiers.RootDialogHost);set{if(value is null)Hosts.Remove(ViewServiceIdentifiers.RootDialogHost);else Hosts[ViewServiceIdentifiers.RootDialogHost]=value;}}
    public static void Register(string identifier,DialogHost host)=>Hosts[identifier]=host;
    public static void Unregister(string identifier)=>Hosts.Remove(identifier);
    public static DialogHost? Get(string? identifier)=>Hosts.TryGetValue(string.IsNullOrWhiteSpace(identifier)?ViewServiceIdentifiers.RootDialogHost:identifier,out var host)?host:null;
    internal static DialogHost Require(string? identifier=null)=>Get(identifier)??Get(ViewServiceIdentifiers.RootDialogHost)??
        throw new InvalidOperationException("The main window's dialog host is not there yet.");
}

/// <summary>
/// The dialogs the view models ask for (Cadoryx.wpf/Services/Dialogs/DialogService.cs): messages, questions, progress and the application
/// settings, in the main window's dialog host. Every UI step runs on the UI thread, so callers may use it from background tasks.
/// </summary>
public sealed class DialogService(IApplicationSettingsStore settingsStore,ICadMessageLog messageLog) : IDialogService,IApplicationSettingsDialogService
{
    public void Close(string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)=>OnUi(()=>DialogHosts.Get(dialogIdentifier)?.Close());

    public Task ShowOrReplaceMessageDialogAsync(string message,string header="",string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {
        ArgumentNullException.ThrowIfNull(message);
        OnUi(()=>messageLog.Add(message,CadMessageLevel.Error,string.IsNullOrWhiteSpace(header)?"Dialog":header));
        return ShowAsync(()=>new MessageDialog(header,message,MessageDialogButton.OK),dialogIdentifier);
    }
    public async Task<bool> ShowOrReplaceMessageDialogWithCancelAsync(string message,string header="",string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {
        ArgumentNullException.ThrowIfNull(message);
        return await ShowAsync(()=>new MessageDialog(header,message,MessageDialogButton.OKCancel),dialogIdentifier) is string value&&value==bool.TrueString;
    }
    public IDisposable ShowProgressBarDialog(string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost,bool showCancelButton=false,Action? cancel=null,string? message=null)
    {
        ProgressScope? scope=null;
        OnUi(()=>scope=new ProgressScope(showCancelButton,cancel,message,dialogIdentifier));
        return scope!;
    }
    public Task RunWithProgressAsync(Func<CancellationToken,Task> operation,bool canCancel=false,string? message=null,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return OnUiAsync(async ()=>
        {
            using var cancellation=new CancellationTokenSource();
            using var scope=new ProgressScope(canCancel,cancellation.Cancel,message,dialogIdentifier);
            await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
            cancellation.Token.ThrowIfCancellationRequested();
            await operation(canCancel?cancellation.Token:CancellationToken.None);
            return true;
        });
    }
    /// <summary>Shows any dialog content (a control, or a view model with a registered view) and returns what it closed with.</summary>
    public Task<object?> ShowDialogAsync(object content,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)=>ShowAsync(()=>content,dialogIdentifier);
    public async Task<SaveDecision> ConfirmSaveChangesAsync(string message,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {
        ArgumentNullException.ThrowIfNull(message);
        return await ShowAsync(()=>new ConfirmationDialog(Strings.Close,message,Strings.Save,Strings.DontSave),dialogIdentifier) switch
        {
            ConfirmationDialogResult.Accept=>SaveDecision.Save,
            ConfirmationDialogResult.Discard=>SaveDecision.Discard,
            _=>SaveDecision.Cancel
        };
    }
    public async Task<bool> ConfirmAsync(string message,string acceptLabel,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {
        ArgumentNullException.ThrowIfNull(message);
        return await ShowAsync(()=>new ConfirmationDialog(acceptLabel,message,acceptLabel),dialogIdentifier) as string==ConfirmationDialogResult.Accept;
    }
    public void ShowApplicationSettingsDialog(CadoryxApplicationSettings settings,Action<CadoryxApplicationSettings> applySettings,string? page=null)
    {
        ArgumentNullException.ThrowIfNull(settings);ArgumentNullException.ThrowIfNull(applySettings);
        OnUi(()=>
        {
            var editor=new ApplicationSettingsViewModel(settings,settingsStore,applySettings);
            editor.ShowPage(page);
            _=ShowDialogAsync(editor);
        });
    }
    public void Show(CadoryxApplicationSettings settings,Action<CadoryxApplicationSettings> applySettings)=>ShowApplicationSettingsDialog(settings,applySettings);

    private static Task<object?> ShowAsync(Func<object> content,string? identifier)=>OnUiAsync(()=>DialogHosts.Require(identifier).Show(content()));
    private static void OnUi(Action action){if(Dispatcher.UIThread.CheckAccess())action();else Dispatcher.UIThread.Invoke(action);}
    private static Task<T> OnUiAsync<T>(Func<Task<T>> action)=>Dispatcher.UIThread.CheckAccess()?action():Dispatcher.UIThread.InvokeAsync(action);

    private sealed class ProgressScope : IDisposable
    {
        private readonly ProgressDialog dialog;
        private bool disposed;
        private readonly DialogHost host;
        public ProgressScope(bool showCancelButton,Action? cancel,string? message,string? identifier)
        {
            if(showCancelButton&&cancel is null)throw new ArgumentException("A visible cancel button requires a cancellation callback.",nameof(cancel));
            host=DialogHosts.Require(identifier);
            if(host.IsOpen)throw new CadMessage("Ui.DialogAlreadyOpen","A dialog is already open.").On(new InvalidOperationException("A dialog is already open."));
            dialog=new ProgressDialog{ShowCancelButton=showCancelButton,Message=message??Strings.ProgressWorking};
            bool requested=false;RelayCommand? command=null;
            command=new RelayCommand(()=>
            {
                if(requested||disposed)return;
                requested=true;command!.NotifyCanExecuteChanged();
                dialog.Message=Strings.ProgressCancelling;cancel!();
            },()=>showCancelButton&&!requested&&!disposed);
            dialog.CancelCommand=command;
            _=host.Show(dialog);
        }
        public void Dispose()=>OnUi(()=>
        {
            if(disposed)return;disposed=true;
            if(ReferenceEquals(host.CurrentContent,dialog))host.Close();
        });
    }
}
