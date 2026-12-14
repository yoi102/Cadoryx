using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface IConfigurationEditorHost {Task ShowAsync(ConfigurationEditorViewModel editor);}

public sealed partial class ConfigurationValueViewModel:ObservableObject
{
    public Guid Parameter {get;init;}
    public string ParameterName {get;init;}="";
    [ObservableProperty] private string expression="";
}

public sealed partial class ConfigurationRowViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    [ObservableProperty] private string name="";
    [ObservableProperty] private bool isActive;
    public ObservableCollection<ConfigurationValueViewModel> Values {get;}=[];
    /// <summary>The suppressed features and instances the row sets; <c>default</c> when it never captured them and leaves them as they are.</summary>
    [ObservableProperty] private ImmutableArray<FeatureId> suppressedFeatures;
    [ObservableProperty] private ImmutableArray<ComponentSlotId> suppressedSlots;
    /// <summary>What activating the row does to the suppression; empty for a row that leaves it as it is.</summary>
    public string SuppressionSummary=>SuppressedFeatures.IsDefault&&SuppressedSlots.IsDefault?"":
        string.Format(CultureInfo.CurrentCulture,Strings.ResourceManager.GetString("ConfigurationSuppressionFormat",Strings.Culture)??"Suppresses {0} feature(s) and {1} component(s); restores the rest.",
            SuppressedFeatures.IsDefault?0:SuppressedFeatures.Length,SuppressedSlots.IsDefault?0:SuppressedSlots.Length);
    public bool HasSuppression=>!SuppressedFeatures.IsDefault||!SuppressedSlots.IsDefault;
    partial void OnSuppressedFeaturesChanged(ImmutableArray<FeatureId> value){OnPropertyChanged(nameof(SuppressionSummary));OnPropertyChanged(nameof(HasSuppression));}
    partial void OnSuppressedSlotsChanged(ImmutableArray<ComponentSlotId> value){OnPropertyChanged(nameof(SuppressionSummary));OnPropertyChanged(nameof(HasSuppression));}
    public ParameterConfiguration Value=>new(Id,Name.Trim(),
        [..Values.Where(v=>!string.IsNullOrWhiteSpace(v.Expression)).Select(v=>new ConfigurationValue(v.Parameter,v.Expression.Trim()))],
        SuppressedFeatures,SuppressedSlots);
}

/// <summary>
/// Part family table: each row is a configuration that sets document parameters. Save stores the table; Activate stores it and
/// recomputes the model with the selected row; Export writes one document per configuration without changing this one.
/// </summary>
public partial class ConfigurationEditorViewModel:ObservableObject,IUnsavedChangesEditor
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly IDocumentStorage storage;
    private readonly Func<string,string?>? chooseFolder;
    private readonly IDialogService? dialogs;
    private readonly IReadOnlyList<CadParameter> parameters;
    /// <summary>The rows as they were read from or stored in the document.</summary>
    private ParameterConfiguration[] saved;
    public ObservableCollection<ConfigurationRowViewModel> Rows {get;}=[];
    [ObservableProperty] private ConfigurationRowViewModel? selectedRow;
    [ObservableProperty] private string status="";
    [ObservableProperty] private bool isWorking;
    public event EventHandler? CloseRequested;
    /// <summary>The family BOM written by the last export.</summary>
    public string? BomPath {get;private set;}
    public bool HasParameters=>parameters.Count>0;
    public bool CanEdit=>!IsWorking&&HasParameters;
    public bool CanUseRow=>CanEdit&&SelectedRow is not null;

    public ConfigurationEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,IDocumentStorage storage,Func<string,string?>? chooseFolder=null,IDialogService? dialogs=null)
    {
        this.document=document;this.kernel=kernel;this.storage=storage;this.chooseFolder=chooseFolder;this.dialogs=dialogs;
        var snapshot=document.Session.Snapshot;parameters=snapshot.Parameters.Parameters;
        foreach(var configuration in snapshot.Configurations.Configurations)Rows.Add(Row(configuration,snapshot.Configurations.Active==configuration.Id));
        SelectedRow=Rows.FirstOrDefault(r=>r.IsActive)??Rows.FirstOrDefault();
        Status=HasParameters?L("ConfigurationHint","Each row is a configuration; empty values keep the parameter's current expression."):
            L("ConfigurationNeedsParameters","Add document parameters first; configurations set their values.");
        saved=Edited();
    }
    public string DialogIdentifier {get;set;}=ViewServiceIdentifiers.RootDialogHost;
    private ParameterConfiguration[] Edited()=>[..Rows.Select(r=>r.Value)];
    /// <summary>Whether the table differs from the one the document holds: rows, names or values.</summary>
    public bool HasUnsavedChanges
    {
        get
        {
            var now=Edited();
            return now.Length!=saved.Length||now.Zip(saved).Any(p=>!p.First.SameAs(p.Second));
        }
    }
    public bool NeedsCloseQuestion=>dialogs is not null&&HasUnsavedChanges;
    public Task<bool> ConfirmCloseAsync()=>!NeedsCloseQuestion?Task.FromResult(true):EditorQuestions.ConfirmCloseAsync(dialogs,DialogIdentifier,L("Configurations","Configurations"),async()=>
    {
        if(!CanEdit)return false;
        await SaveAsync();return !HasUnsavedChanges;
    });
    private ConfigurationRowViewModel Row(ParameterConfiguration configuration,bool active)
    {
        var row=new ConfigurationRowViewModel{Id=configuration.Id,Name=configuration.Name,IsActive=active,
            SuppressedFeatures=configuration.SuppressedFeatures,SuppressedSlots=configuration.SuppressedSlots};
        var values=configuration.Values.ToDictionary(v=>v.Parameter,v=>v.Expression);
        foreach(var parameter in parameters)row.Values.Add(new(){Parameter=parameter.Id,ParameterName=parameter.Name,Expression=values.GetValueOrDefault(parameter.Id,"")});
        return row;
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(SelectedRow) or nameof(IsWorking))
        {
            OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanUseRow));
            foreach(var c in new IRelayCommand[]{AddCommand,RemoveCommand,CaptureSuppressionCommand,SaveCommand,ActivateCommand,ExportCommand})c.NotifyCanExecuteChanged();
        }
    }
    public ConfigurationBook BuildBook()
    {
        var active=document.Session.Snapshot.Configurations.Active;
        var book=new ConfigurationBook([..Rows.Select(r=>r.Value)],Rows.Any(r=>r.Id==active)?active:null);
        book.Validate(document.Session.Snapshot.Parameters);return book;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private void Add()
    {
        int n=Rows.Count+1;string name;
        do name=string.Format(CultureInfo.CurrentCulture,L("ConfigurationDefaultName","Configuration {0}"),n++);while(Rows.Any(r=>r.Name==name));
        // The new row is the model as it is now: its values and its suppression (suppressed features and instances; hidden ones are only hidden).
        var snapshot=document.Session.Snapshot;
        var (suppressedFeatures,suppressedSlots)=ConfigurationBook.CaptureSuppression(snapshot);
        var captured=ConfigurationBook.Capture(snapshot.Parameters,name) with{SuppressedFeatures=suppressedFeatures,SuppressedSlots=suppressedSlots};
        var row=Row(captured,false);Rows.Add(row);SelectedRow=row;
    }
    [RelayCommand(CanExecute=nameof(CanUseRow))] private void CaptureSuppression()
    {
        if(SelectedRow is not {} row)return;
        var (features,slots)=ConfigurationBook.CaptureSuppression(document.Session.Snapshot);
        row.SuppressedFeatures=features;row.SuppressedSlots=slots;
        Status=string.Format(CultureInfo.CurrentCulture,L("ConfigurationSuppressionCapturedFormat","{0}: suppresses {1} feature(s) and {2} component(s) and restores the rest when activated."),
            row.Name,features.Length,slots.Length);
    }
    [RelayCommand(CanExecute=nameof(CanUseRow))] private void Remove()
    {
        if(SelectedRow is not {} row)return;int index=Rows.IndexOf(row);Rows.Remove(row);
        SelectedRow=Rows.Count==0?null:Rows[Math.Min(index,Rows.Count-1)];
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task SaveAsync()
    {
        IsWorking=true;
        try{var edited=Edited();await document.Session.ExecuteAsync(new SetConfigurationsCommand(BuildBook()));saved=edited;Status=L("ConfigurationSaved","Configuration table saved.");}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand(CanExecute=nameof(CanUseRow))] private async Task ActivateAsync()
    {
        if(SelectedRow is not {} row)return;IsWorking=true;
        try
        {
            var book=BuildBook();var edited=Edited();
            if(book!=document.Session.Snapshot.Configurations)await document.Session.ExecuteAsync(new SetConfigurationsCommand(book));
            saved=edited;
            await document.Session.ExecuteAsync(new ActivateConfigurationCommand(row.Id));
            foreach(var r in Rows)r.IsActive=r.Id==row.Id;
            Status=string.Format(CultureInfo.CurrentCulture,L("ConfigurationActivated","{0} is active."),row.Name);
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    /// <summary>Writes one document per configuration (named after it) into <paramref name="folder"/>, plus the family table and
    /// per-configuration BOM as <c>family-bom.csv</c>; the open document is unchanged.</summary>
    public async Task<IReadOnlyList<string>> ExportFamilyAsync(string folder,CancellationToken token=default)
    {
        var book=BuildBook();var session=document.Session;var baseline=session.Snapshot with{Configurations=book};
        var written=new List<string>();var recomputed=new List<DocumentSnapshot>();
        Directory.CreateDirectory(folder);
        foreach(var configuration in book.Configurations)
        {
            token.ThrowIfCancellationRequested();
            using var edit=await UpdateAssociatedSections.PrepareCommandAsync(new ActivateConfigurationCommand(configuration.Id),
                new(baseline,session.Generation,session.Assets,kernel,session.DeferDrawingUpdates,session.AutoRematchTopology),token);
            var snapshot=edit.Snapshot with{Name=baseline.Name+" - "+configuration.Name};
            snapshot.Validate();
            if(snapshot.Features.Values.Any(f=>f.IsStale))throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,
                L("ConfigurationStale","Configuration {0} leaves features that cannot be recomputed."),configuration.Name));
            var path=Path.Combine(folder,string.Concat(configuration.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))+".cadoryx");
            if(File.Exists(path))File.Delete(path);
            await storage.SaveAsync(snapshot,session.Assets,path,token);written.Add(path);recomputed.Add(snapshot);
        }
        BomPath=Path.Combine(folder,"family-bom.csv");
        await File.WriteAllTextAsync(BomPath,ConfigurationBom.Create(book,recomputed,token).ToCsv(),new System.Text.UTF8Encoding(true),token);
        return written;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task ExportAsync()
    {
        if(document.Session.Snapshot is not {} snapshot)return;IsWorking=true;
        try
        {
            // The user picks the folder; without a picker (tests, automation) the family goes next to the documents folder.
            var fallback=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Cadoryx",document.DisplayName+" family");
            var folder=chooseFolder is null?fallback:chooseFolder(L("ConfigurationExportFolder","Choose the folder for the family documents"));
            if(folder is null){Status=L("ConfigurationExportCancelled","Export cancelled.");return;}
            var files=await ExportFamilyAsync(folder);
            Status=string.Format(CultureInfo.CurrentCulture,L("ConfigurationExported","{0} family documents written to {1}."),files.Count,folder);
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
}
