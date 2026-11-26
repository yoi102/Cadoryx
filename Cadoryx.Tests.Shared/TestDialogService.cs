using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.Tests;

/// <summary>A dialog service whose questions a test answers: every question is recorded with the dialog host it was asked in.</summary>
public sealed class TestDialogService:IDialogService
{
    public sealed record Question(string Message,string? Accept,string Host);
    public List<Question> Questions {get;}=[];
    /// <summary>The answer to "save the changes?"; a test can hold it open by returning a task it completes later.</summary>
    public Func<string,Task<SaveDecision>> SaveReply {get;set;}=_=>Task.FromResult(SaveDecision.Cancel);
    /// <summary>The answer to a question before a step that cannot be undone.</summary>
    public Func<string,Task<bool>> ConfirmReply {get;set;}=_=>Task.FromResult(false);
    public Task<SaveDecision> ConfirmSaveChangesAsync(string message,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {Questions.Add(new(message,null,dialogIdentifier));return SaveReply(message);}
    public Task<bool> ConfirmAsync(string message,string acceptLabel,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {Questions.Add(new(message,acceptLabel,dialogIdentifier));return ConfirmReply(message);}
    public void Close(string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost){}
    public Task ShowOrReplaceMessageDialogAsync(string message,string header="",string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {Questions.Add(new(message,null,dialogIdentifier));return Task.CompletedTask;}
    public Task<bool> ShowOrReplaceMessageDialogWithCancelAsync(string message,string header="",string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)
    {Questions.Add(new(message,null,dialogIdentifier));return ConfirmReply(message);}
    public IDisposable ShowProgressBarDialog(string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost,bool showCancelButton=false,Action? cancel=null,string? message=null)=>new Nothing();
    public Task RunWithProgressAsync(Func<CancellationToken,Task> operation,bool canCancel=false,string? message=null,string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)=>operation(CancellationToken.None);
    public Task<bool> ShowExitConfirmation(string dialogIdentifier=ViewServiceIdentifiers.RootDialogHost)=>Task.FromResult(true);
    public void ShowApplicationSettingsDialog(CadoryxApplicationSettings settings,Action<CadoryxApplicationSettings> applySettings)=>throw new NotSupportedException();
    private sealed class Nothing:IDisposable{public void Dispose(){}}
}
