using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Settings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// What a new document starts with, and saving on a timer (2026-12-09, G6 of docs/CAD_WORKFLOW_COMPARISON.md). SOLIDWORKS asks for a
/// template when a document is made; here New uses the unit and decimal places chosen on the start page or in the settings, and New from
/// template copies a saved document (its settings, parameters, parts and features) into a new untitled one. The 30-second timer only kept
/// recovery snapshots; with an interval set, documents that have a file are also saved to it.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The units a new document may start with, as the document settings offer them.</summary>
    public IReadOnlyList<DocumentUnitOption> NewDocumentUnitOptions=>DocumentUnitOption.All;

    /// <summary>The unit New gives a document; saved when changed.</summary>
    public DocumentUnitOption NewDocumentUnit
    {
        get=>NewDocumentUnitOptions.FirstOrDefault(o=>(int)o.Unit==_applicationSettings.General.NewDocumentUnit)??NewDocumentUnitOptions[0];
        set
        {
            if(value is null||(int)value.Unit==_applicationSettings.General.NewDocumentUnit)return;
            _applicationSettings.General.NewDocumentUnit=(int)value.Unit;
            _applicationSettingsStore.Save(_applicationSettings);
            OnPropertyChanged();
        }
    }

    /// <summary>The settings of a document New makes: the chosen unit and decimal places, the rest as a new document has them.</summary>
    public DocumentSettings NewDocumentSettings()=>
        new((LengthUnit)_applicationSettings.General.NewDocumentUnit,_applicationSettings.General.NewDocumentDecimalPlaces);

    private string NextUntitledName()=>string.Format(Strings.UntitledDocumentFormat,Documents.Count+1);

    /// <summary>Asks for a saved document and makes a new untitled document from it.</summary>
    [RelayCommand(CanExecute=nameof(CanStartOperation))]
    private async Task NewFromTemplateAsync()
    {
        if(IsShuttingDown||RefuseWhileEditing())return;
        var path=files.OpenTemplate();if(path is null)return;
        await NewFromTemplatePathAsync(path);
    }

    /// <summary>A new untitled document that starts as a copy of the document saved at <paramref name="path"/>; the file is only read.</summary>
    public async Task NewFromTemplatePathAsync(string path)=>await RunAsync(async()=>
    {
        await _dialogService.RunWithProgressAsync(async token=>
        {
            using var loaded=await Task.Run(()=>storage.LoadAsync(path,assets,token),token);
            token.ThrowIfCancellationRequested();
            await AttachOwnedAsync(workspace.CreateFrom(loaded.Snapshot,NextUntitledName()));
            foreach(var diagnostic in loaded.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Information,diagnostic.Code);
            StatusText=string.Format(Strings.NewFromTemplateDoneFormat,Path.GetFileName(path));
        },canCancel:true,message:string.Format(Strings.ProgressOpeningFormat,Path.GetFileName(path)));
    });

    /// <summary>Minutes between automatic saves; 0 when the user saves.</summary>
    public int AutoSaveMinutes=>_applicationSettings.General.AutoSaveMinutes;

    /// <summary>
    /// Saves every open document that has a file and unsaved changes (the recovery host's timer calls it once the interval has passed).
    /// Nothing is saved while an editor window is open, a file is opened or another operation runs, or while the program closes; the next
    /// check tries again. A document without a file is left to Save As: recovery keeps its work. Returns how many were saved, or null when
    /// it could not run now.
    /// </summary>
    public async Task<int?> AutoSaveAsync()
    {
        if(IsShuttingDown||IsBusy||IsEditorOpen||IsOpening||closingDocuments.Count>0)return null;
        int saved=0;
        IsBusy=true;
        try
        {
            foreach(var doc in Documents.ToArray())
            {
                if(doc.Session.FilePath is not {} path||!doc.Session.IsDirty||doc.IsClosingRequested||doc.Session.IsClosing||doc.Session.IsBusy)continue;
                try
                {
                    await doc.Session.SaveAsync(storage,path);saved++;
                    try{await recovery.CheckpointAsync(doc.Session);}catch(Exception ex){ReportRecoveryFailure(ex);}
                }
                catch(Exception ex)when(ex is not OperationCanceledException)
                {
                    log.Add(string.Format(Strings.AutoSaveFailedFormat,doc.DisplayName,CadMessageText.Of(ex)),CadMessageLevel.Warning,"AutoSave.Failed");
                }
            }
        }
        finally{IsBusy=false;}
        if(saved>0)
        {
            StatusText=string.Format(Strings.AutoSavedFormat,saved,DateTime.Now);
            log.Add(StatusText,CadMessageLevel.Information,"AutoSave.Completed");
        }
        return saved;
    }
}
