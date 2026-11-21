using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>One entry of the undo list: <paramref name="Count"/> undo (or redo) steps reach it.</summary>
public sealed record HistoryStep(string Name,int Count,bool IsRedo);

public partial class SessionHistoryViewModel : ObservableObject,IDisposable
{
    /// <summary>The undo history as a list, as in other CAD applications: steps that can be redone first (dimmed), then
    /// the steps that can be undone, most recent first. Choosing one undoes or redoes up to and including it.</summary>
    public System.Collections.ObjectModel.ObservableCollection<HistoryStep> Steps {get;}=[];
    private readonly CadDocumentViewModel document;
    [ObservableProperty] private int entryLimit;
    [ObservableProperty] private double assetBudgetMiB;
    public DocumentHistoryUsage Usage {get;private set;}
    public bool IsRolledBack=>document.Session.IsRolledBack;
    public string CursorSummary=>document.Session.FeatureCursor is {} cursor?
        string.Format(Strings.HistoryCursorFormat,document.Session.Snapshot.Definitions[cursor.Part].Name,cursor.Position,
            ((Cadoryx.Db.PartDefinition)document.Session.Snapshot.Definitions[cursor.Part]).Features.Length):"";
    public string Summary=>string.Format(Strings.ResourceManager.GetString("HistoryUsageFormat",Strings.Culture)!,
        Usage.UndoEntries,Usage.RedoEntries,Usage.AdditionalAssetBytes/1048576d);
    public SessionHistoryViewModel(CadDocumentViewModel document)
    {
        this.document=document;Usage=document.Session.HistoryUsage;EntryLimit=Usage.EntryLimit;AssetBudgetMiB=Usage.AssetBudgetBytes/1048576d;
        document.Session.StatusChanged+=OnStatus;
        RefreshSteps();
    }
    private void OnStatus(object? sender,EventArgs e)=>Refresh();
    public void Refresh(){RefreshSteps();Usage=document.Session.HistoryUsage;OnPropertyChanged(nameof(Usage));OnPropertyChanged(nameof(Summary));OnPropertyChanged(nameof(IsRolledBack));OnPropertyChanged(nameof(CursorSummary));}
    private void RefreshSteps()
    {
        var redo=document.Session.RedoNames;var undo=document.Session.UndoNames;
        Steps.Clear();
        for(int i=redo.Count-1;i>=0;i--)Steps.Add(new(redo[i],i+1,true));
        for(int i=0;i<undo.Count;i++)Steps.Add(new(undo[i],i+1,false));
    }
    [RelayCommand] private async Task GoToAsync(HistoryStep? step)
    {
        if(step is null)return;
        try{for(int i=0;i<step.Count;i++)await (step.IsRedo?document.Session.RedoAsync():document.Session.UndoAsync());}
        catch(Exception ex){document.Report(ex);}
    }
    [RelayCommand] private async Task ReturnToEndAsync()
    {
        try{await document.Session.ReturnToHistoryEndAsync();}catch(Exception ex){document.Report(ex);}
    }
    [RelayCommand] private async Task ApplyAsync()
    {
        try
        {
            if(!double.IsFinite(AssetBudgetMiB)||AssetBudgetMiB is < 0 or > 32768)
                throw new ArgumentOutOfRangeException(nameof(AssetBudgetMiB));
            await document.Session.ConfigureHistoryAsync(EntryLimit,checked((long)(AssetBudgetMiB*1048576)));
        }
        catch(Exception ex){document.Report(ex);}
    }
    [RelayCommand] private async Task ClearAsync()
    {
        try{await document.Session.ClearHistoryAsync();}catch(Exception ex){document.Report(ex);}
    }
    public void Dispose()=>document.Session.StatusChanged-=OnStatus;
}
