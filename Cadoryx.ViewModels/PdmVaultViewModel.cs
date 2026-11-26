using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Pdm;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface IPdmVaultHost {Task ShowAsync(PdmVaultViewModel vault);}

public sealed record PdmItemRow(VaultItem Item,string State)
{
    public Guid Id=>Item.Id;
    public string Name=>Item.Name;
    public int Latest=>Item.Latest.Number;
    public string Holder=>Item.Lock?.Holder??"";
    public DateTime? Since=>Item.Lock?.SinceUtc.LocalDateTime;
}
public sealed record PdmVersionRow(VaultVersion Version,string State)
{
    public int Number=>Version.Number;
    public DateTime Time=>Version.TimeUtc.LocalDateTime;
    public string Author=>Version.Author;
    public string Comment=>Version.Comment;
    public long Length=>Version.Length;
    /// <summary>The length with its unit (B, KB, MB, GB); the column sorts by <see cref="Length"/>.</summary>
    public string Size=>Bytes(Version.Length);
    public static string Bytes(long length)=>length<1024?string.Create(CultureInfo.CurrentCulture,$"{length} B"):
        length<1024*1024?string.Create(CultureInfo.CurrentCulture,$"{length/1024d:0.#} KB"):
        length<1024L*1024*1024?string.Create(CultureInfo.CurrentCulture,$"{length/(1024d*1024):0.#} MB"):
        string.Create(CultureInfo.CurrentCulture,$"{length/(1024d*1024*1024):0.##} GB");
    public string Sha256=>Version.Sha256;
    public string Writer=>Version.Document?.WriterVersion??"";
}
public sealed record PdmLinkRow(VaultLink Link,string Kind,string Origin,string Target,string Status)
{
    public int Depth=>Link.Depth;
}
public sealed record PdmHistoryRow(DateTime Time,string Author,string Action,int? Version,string Text);
public sealed record PdmChoice<T>(T Value,string Name);

/// <summary>A folder vault: its items, versions, check-outs, states and relations. Every operation is one call of
/// <see cref="VaultStore"/>, which holds the rules; a refused one changes nothing and its reason is shown.</summary>
public partial class PdmVaultViewModel:ObservableObject
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private static string F(string key,string fallback,params object[] values)=>string.Format(CultureInfo.CurrentCulture,L(key,fallback),values);
    private readonly IDocumentIdentityReader identities;
    private readonly ICadFileDialogs? files;
    private readonly Func<string,bool>? hasUnsavedChanges;
    private readonly Dictionary<Guid,string> workingPaths=[];
    private VaultStore? store;
    private VaultSnapshot? snapshot;
    private bool refreshing;

    private readonly IDialogService? dialogs;
    /// <summary>The dialog host of the vault window; the questions before a release or an obsolescence are asked there.</summary>
    public string DialogIdentifier {get;set;}=ViewServiceIdentifiers.RootDialogHost;
    public PdmVaultViewModel(IDocumentIdentityReader identities,ICadFileDialogs? files=null,Func<string,bool>? hasUnsavedChanges=null,string? author=null,IDialogService? dialogs=null)
    {
        this.identities=identities;this.files=files;this.hasUnsavedChanges=hasUnsavedChanges;this.author=author??Environment.UserName;this.dialogs=dialogs;
        status=L("VaultHint","Open a vault folder, or create one in an empty folder.");
    }
    public ObservableCollection<PdmItemRow> Items {get;}=[];
    public ObservableCollection<PdmItemRow> Locks {get;}=[];
    public ObservableCollection<PdmVersionRow> Versions {get;}=[];
    public ObservableCollection<PdmHistoryRow> History {get;}=[];
    public ObservableCollection<PdmLinkRow> ContainsLinks {get;}=[];
    public ObservableCollection<PdmLinkRow> WhereUsedLinks {get;}=[];
    public ObservableCollection<PdmVersionRow> RelationVersions {get;}=[];
    public ObservableCollection<string> Problems {get;}=[];
    public IReadOnlyList<PdmChoice<VaultRelationKind>> RelationKinds {get;}=Enum.GetValues<VaultRelationKind>().Select(k=>new PdmChoice<VaultRelationKind>(k,KindName(k))).ToArray();
    [ObservableProperty] private string vaultPath="";
    /// <summary>Written into every record; the system user name is only the first suggestion.</summary>
    [ObservableProperty] private string author;
    /// <summary>The comment of the next change, or the reason for ending another person's check-out.</summary>
    [ObservableProperty] private string comment="";
    [ObservableProperty] private string workingPath="";
    [ObservableProperty] private bool allowOverwrite;
    [ObservableProperty] private bool recursive;
    [ObservableProperty] private PdmItemRow? selectedItem;
    [ObservableProperty] private PdmItemRow? selectedLock;
    [ObservableProperty] private PdmVersionRow? selectedVersion;
    [ObservableProperty] private PdmLinkRow? selectedLink;
    [ObservableProperty] private VaultRelationKind relationKind;
    [ObservableProperty] private PdmItemRow? relationItem;
    [ObservableProperty] private PdmVersionRow? relationVersion;
    [ObservableProperty] private string status;
    [ObservableProperty] private bool isWorking;
    public event EventHandler? CloseRequested;
    public bool IsOpen=>store is not null;
    public bool CanStart=>!IsWorking;
    public bool CanUse=>!IsWorking&&IsOpen;
    public bool CanUseItem=>CanUse&&SelectedItem is not null;
    public bool CanUseVersion=>CanUseItem&&SelectedVersion is not null;
    public bool CanCheckOut=>CanUseItem&&SelectedItem!.Item.Lock is null;
    public bool CanEndCheckOut=>CanUseItem&&SelectedItem!.Item.Lock is {} held&&held.Holder.Equals(Author.Trim(),StringComparison.OrdinalIgnoreCase);
    public bool CanReleaseLock=>CanUseItem&&SelectedItem!.Item.Lock is not null&&!string.IsNullOrWhiteSpace(Comment);
    public bool CanRelease=>CanUseVersion&&SelectedVersion!.Version.State==VaultVersionState.InWork;
    public bool CanMakeObsolete=>CanUseVersion&&SelectedVersion!.Version.State!=VaultVersionState.Obsolete;
    public bool CanAddRelation=>CanRelease&&RelationItem is not null&&RelationVersion is not null;
    public bool CanRemoveRelation=>CanRelease&&SelectedLink is {Link:{Origin:VaultLinkOrigin.Declared,Depth:1,To:not null}};
    public bool CanOpenWorkingFile=>CanStart&&MainWindowViewModel.CanOpenExtension(WorkingPath);
    private string? fileToOpen;
    /// <summary>The file the user asked to open; the main window opens it after the vault window has closed.</summary>
    public string? TakeFileToOpen(){var path=fileToOpen;fileToOpen=null;return path;}

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(IsWorking) or nameof(SelectedItem) or nameof(SelectedVersion) or nameof(SelectedLink) or nameof(Author) or nameof(Comment)
            or nameof(RelationItem) or nameof(RelationVersion) or nameof(WorkingPath) or nameof(VaultPath))
        {
            foreach(var name in new[]{nameof(IsOpen),nameof(CanStart),nameof(CanUse),nameof(CanUseItem),nameof(CanUseVersion)})base.OnPropertyChanged(new PropertyChangedEventArgs(name));
            foreach(var command in new IRelayCommand[]{OpenVaultCommand,CreateVaultCommand,RefreshCommand,VerifyCommand,AddFileCommand,CheckOutCommand,CheckInCommand,CancelCheckOutCommand,
                ReleaseLockCommand,GetVersionCommand,ReleaseCommand,MakeObsoleteCommand,AddRelationCommand,RemoveRelationCommand,BrowseWorkingFileCommand,OpenWorkingFileCommand})command.NotifyCanExecuteChanged();
        }
    }
    partial void OnSelectedItemChanged(PdmItemRow? value)
    {
        if(refreshing)return;
        WorkingPath=value is not null?workingPaths.GetValueOrDefault(value.Id,""):"";
        ShowVersions(null);
    }
    partial void OnSelectedLockChanged(PdmItemRow? value){if(!refreshing&&value is not null)SelectedItem=value;}
    partial void OnSelectedVersionChanged(PdmVersionRow? value){if(!refreshing)ShowLinks();}
    partial void OnRecursiveChanged(bool value)=>ShowLinks();
    partial void OnRelationItemChanged(PdmItemRow? value)
    {
        RelationVersions.Clear();if(value is null||snapshot is null)return;
        foreach(var version in value.Item.Versions.Reverse())RelationVersions.Add(Row(version));
        RelationVersion=RelationVersions.FirstOrDefault();
    }
    private static string StateName(VaultVersionState state)=>state switch
    {
        VaultVersionState.InWork=>L("VaultStateInWork","In work"),VaultVersionState.Released=>L("VaultStateReleased","Released"),_=>L("VaultStateObsolete","Obsolete")
    };
    private static string KindName(VaultRelationKind kind)=>kind switch
    {
        VaultRelationKind.Uses=>L("VaultKindUses","Uses"),VaultRelationKind.DrawingOf=>L("VaultKindDrawingOf","Drawing of"),_=>L("VaultKindExportedFrom","Exported from")
    };
    private static PdmVersionRow Row(VaultVersion version,int? superseded=null)=>new(version,StateName(version.State)+(superseded is {} n?" · "+F("VaultSupersededFormat","superseded by {0}",n):""));

    private async Task RunAsync(Func<Task<string>> action)
    {
        if(IsWorking)return;IsWorking=true;
        try{Status=await action();}
        catch(Exception e){Status=CadMessageText.Of(e);}
        finally{IsWorking=false;}
    }
    private VaultStore Store=>store??throw new CadMessage("Ui.NoVaultOpen","No vault is open.").On(new InvalidOperationException("No vault is open."));
    private async Task ReloadAsync(Guid? select=null,int? version=null)
    {
        snapshot=await Store.ReadAsync();Show(select??SelectedItem?.Id,version??(select is null?SelectedVersion?.Number:null));
    }
    private void Show(Guid? select,int? version)
    {
        var relation=RelationItem?.Id;refreshing=true;
        try
        {
            Items.Clear();Locks.Clear();Problems.Clear();
            foreach(var item in snapshot?.ItemsByName??[])
            {
                var row=new PdmItemRow(item,StateName(item.Latest.State));Items.Add(row);if(item.Lock is not null)Locks.Add(row);
            }
            foreach(var issue in snapshot?.Damage??[])Problems.Add($"{issue.Code}: {issue.Message}");
            SelectedItem=Items.FirstOrDefault(i=>i.Id==select);RelationItem=Items.FirstOrDefault(i=>i.Id==relation);
        }
        finally{refreshing=false;}
        WorkingPath=SelectedItem is {} selected?workingPaths.GetValueOrDefault(selected.Id,""):"";
        ShowVersions(version);
    }
    private void ShowVersions(int? select)
    {
        refreshing=true;
        try
        {
            Versions.Clear();History.Clear();
            if(SelectedItem is {} row&&snapshot is not null)
            {
                foreach(var version in row.Item.Versions.Reverse())Versions.Add(Row(version,row.Item.SupersededBy(version.Number)));
                foreach(var entry in snapshot.HistoryOf(row.Id).Reverse())History.Add(new(entry.TimeUtc.LocalDateTime,entry.Author,ActionName(entry.Action),entry.Version,entry.Text));
            }
            SelectedVersion=Versions.FirstOrDefault(v=>v.Number==select)??Versions.FirstOrDefault();
        }
        finally{refreshing=false;}
        ShowLinks();
    }
    private static string ActionName(string action)=>action switch
    {
        "item-added"=>L("VaultActionItemAdded","Item added"),"version-added"=>L("VaultActionVersionAdded","Checked in"),"checked-out"=>L("VaultActionCheckedOut","Checked out"),
        "check-out-cancelled"=>L("VaultActionCancelled","Check-out cancelled"),"lock-released"=>L("VaultActionLockReleased","Check-out ended by another person"),
        "state-changed"=>L("VaultActionState","State changed"),"relation-added"=>L("VaultActionRelationAdded","Relation declared"),"relation-removed"=>L("VaultActionRelationRemoved","Relation removed"),_=>action
    };
    private void ShowLinks()
    {
        ContainsLinks.Clear();WhereUsedLinks.Clear();SelectedLink=null;
        if(SelectedItem is not {} item||SelectedVersion is not {} version||snapshot is not {} vault)return;
        try
        {
            foreach(var link in VaultRelations.Contains(vault,item.Id,version.Number,Recursive))ContainsLinks.Add(LinkRow(link,link.To));
            foreach(var link in VaultRelations.WhereUsed(vault,item.Id,version.Number,Recursive))WhereUsedLinks.Add(LinkRow(link,link.From));
        }
        catch(CadValidationException e){Status=CadMessageText.Of(e);}

        PdmLinkRow LinkRow(VaultLink link,VaultVersionRef? at)=>new(link,KindName(link.Kind),
            link.Origin==VaultLinkOrigin.Document?L("VaultOriginDocument","In the document"):L("VaultOriginDeclared","Declared"),
            at is {} r?F("VaultVersionFormat","{0}, version {1}",vault.Item(r.ItemId).Name,r.Version):link.SourceName??"",link.Status switch
            {
                VaultLinkStatus.Resolved=>L("VaultLinkResolved","Exact"),VaultLinkStatus.SeveralMatches=>L("VaultLinkSeveral","Same bytes in several versions"),
                _=>L("VaultLinkMissing","Exact bytes not in the vault")
            });
    }
    private string Done(string text,IEnumerable<string>? notes=null)
    {
        Comment="";AllowOverwrite=false;var list=notes?.ToArray()??[];return list.Length==0?text:text+Environment.NewLine+string.Join(Environment.NewLine,list);
    }

    public Task OpenAsync(string path)=>RunAsync(async()=>{await UseAsync(await VaultStore.OpenAsync(path,identities));return Opened();});
    public Task CreateAsync(string path)=>RunAsync(async()=>{await UseAsync(await VaultStore.CreateAsync(path,Author,identities));return Opened();});
    private async Task UseAsync(VaultStore value)
    {
        var read=await value.ReadAsync();
        store=value;snapshot=read;workingPaths.Clear();RelationItem=null;VaultPath=value.Root;OnPropertyChanged(nameof(VaultPath));Show(null,null);
    }
    private string Opened()=>snapshot!.Damage.IsEmpty?F("VaultOpenedFormat","{0} items, {1} records.",snapshot.Items.Count,snapshot.RecordCount):
        L("VaultDamagedHint","The vault is damaged; what was recorded before the damage can be read, nothing can be changed.");

    [RelayCommand(CanExecute=nameof(CanStart))] private async Task OpenVaultAsync()
    {if(files?.ChooseFolder(L("VaultOpen","Open vault"),VaultPath.Length>0?VaultPath:null) is {} path)await OpenAsync(path);}
    [RelayCommand(CanExecute=nameof(CanStart))] private async Task CreateVaultAsync()
    {if(files?.ChooseFolder(L("VaultCreate","Create vault"),null) is {} path)await CreateAsync(path);}
    [RelayCommand(CanExecute=nameof(CanUse))] private Task RefreshAsync()=>RunAsync(async()=>{await ReloadAsync();return Opened();});
    [RelayCommand(CanExecute=nameof(CanUse))] private Task VerifyAsync()=>RunAsync(async()=>
    {
        var result=await Store.VerifyAsync();Problems.Clear();
        foreach(var issue in result.Issues)Problems.Add($"{issue.Severity} · {issue.Code}: {issue.Message}"+(issue.Path is {} path?$" ({path})":""));
        return result.IsSound?F("VaultSoundFormat","Verified {0} versions, {1} records and {2} bytes; no damage found.",result.Versions,result.Records,result.VerifiedBytes):
            F("VaultUnsoundFormat","Damage found: {0}.",result.Issues.Count(i=>i.Severity==VaultIssueSeverity.Error));
    });
    [RelayCommand(CanExecute=nameof(CanUse))] private async Task AddFileAsync()
    {if(files?.OpenAnyFile(L("VaultAdd","Add file")) is {} path)await AddAsync(path);}
    public Task AddAsync(string path)=>RunAsync(async()=>
    {
        RequireSaved(path);
        var receipt=await Store.AddAsync(path,Author,Comment);await ReloadAsync(receipt.Item.Id,1);
        return Done(F("VaultAddedFormat","Added {0}.",receipt.Item.Name),receipt.Notes);
    });
    [RelayCommand(CanExecute=nameof(CanCheckOut))] private async Task CheckOutAsync()
    {
        if(SelectedItem is not {} item)return;
        var path=WorkingPath.Length>0?WorkingPath:files?.SaveAnyFile(L("VaultCheckOut","Check out"),item.Name);
        if(path is not null)await CheckOutToAsync(path);
    }
    public Task CheckOutToAsync(string path)=>RunAsync(async()=>
    {
        if(SelectedItem is not {} item)return Status;
        RequireSaved(path);
        var receipt=await Store.CheckOutAsync(item.Id,Author,path,AllowOverwrite);workingPaths[item.Id]=receipt.File!.Path;await ReloadAsync(item.Id);
        return Done(F("VaultCheckedOutFormat","Checked out version {0} to {1}.",receipt.Item.Latest.Number,receipt.File.Path));
    });
    [RelayCommand(CanExecute=nameof(CanEndCheckOut))] private async Task CheckInAsync()
    {
        var path=WorkingPath.Length>0?WorkingPath:files?.OpenAnyFile(L("VaultCheckIn","Check in"));
        if(path is not null)await CheckInFromAsync(path);
    }
    public Task CheckInFromAsync(string path)=>RunAsync(async()=>
    {
        if(SelectedItem is not {} item)return Status;
        RequireSaved(path);
        var receipt=await Store.CheckInAsync(item.Id,path,Author,Comment);workingPaths[item.Id]=path;await ReloadAsync(item.Id,receipt.Version.Number);
        return Done(F("VaultCheckedInFormat","Checked in version {0} of {1}.",receipt.Version.Number,receipt.Item.Name),receipt.Notes);
    });
    // The vault reads the file on disk, not the open document.
    private void RequireSaved(string path)
    {
        if(hasUnsavedChanges?.Invoke(path)==true)throw new CadValidationException(L("VaultUnsaved","The document is open with unsaved changes; save it first."));
    }
    [RelayCommand(CanExecute=nameof(CanEndCheckOut))] private Task CancelCheckOutAsync()=>RunAsync(async()=>
    {
        var item=await Store.CancelCheckOutAsync(SelectedItem!.Id,Author);await ReloadAsync(item.Id);
        return Done(F("VaultCancelledFormat","The check-out of {0} was cancelled; the working file was left as it is.",item.Name));
    });
    [RelayCommand(CanExecute=nameof(CanReleaseLock))] private Task ReleaseLockAsync()=>RunAsync(async()=>
    {
        var item=await Store.ReleaseLockAsync(SelectedItem!.Id,SelectedItem.Holder,Author,Comment);await ReloadAsync(item.Id);
        return Done(F("VaultLockReleasedFormat","The check-out of {0} was ended and recorded.",item.Name));
    });
    [RelayCommand(CanExecute=nameof(CanUseVersion))] private async Task GetVersionAsync()
    {if(files?.SaveAnyFile(L("VaultGet","Get version"),SelectedItem!.Name) is {} path)await GetToAsync(path);}
    public Task GetToAsync(string path)=>RunAsync(async()=>
    {
        if(SelectedItem is not {} item||SelectedVersion is not {} version)return Status;
        RequireSaved(path);
        var receipt=await Store.GetAsync(item.Id,version.Number,path,AllowOverwrite);AllowOverwrite=false;
        return receipt.AlreadyThere?F("VaultGetSameFormat","{0} already holds exactly this version.",receipt.Path):F("VaultGotFormat","Wrote version {0} to {1}.",version.Number,receipt.Path);
    });
    [RelayCommand(CanExecute=nameof(CanRelease))] private Task ReleaseAsync()=>SetStateAsync(VaultVersionState.Released);
    [RelayCommand(CanExecute=nameof(CanMakeObsolete))] private Task MakeObsoleteAsync()=>SetStateAsync(VaultVersionState.Obsolete);
    /// <summary>Release and obsolescence are one way: the store has no step back, so the user confirms first.</summary>
    private async Task SetStateAsync(VaultVersionState state)
    {
        if(IsWorking||SelectedItem is not {} item||SelectedVersion is not {} version)return;
        var message=string.Format(CultureInfo.CurrentCulture,state==VaultVersionState.Released?Strings.VaultReleaseConfirmFormat:Strings.VaultObsoleteConfirmFormat,version.Number,item.Name);
        if(!await EditorQuestions.ConfirmAsync(dialogs,DialogIdentifier,message,state==VaultVersionState.Released?L("VaultRelease","Release"):L("VaultMakeObsolete","Make obsolete")))return;
        // The selection may have moved while the question was open; the state goes to the version that was asked about.
        if(SelectedItem?.Id!=item.Id||SelectedVersion?.Number!=version.Number)return;
        await ChangeStateAsync(state);
    }
    private Task ChangeStateAsync(VaultVersionState state)=>RunAsync(async()=>
    {
        var receipt=await Store.SetStateAsync(SelectedItem!.Id,SelectedVersion!.Number,state,Author,Comment);await ReloadAsync(receipt.Item.Id,receipt.Version.Number);
        return Done(F("VaultStateFormat","Version {0} of {1}: {2}.",receipt.Version.Number,receipt.Item.Name,StateName(state)),receipt.Notes);
    });
    [RelayCommand(CanExecute=nameof(CanAddRelation))] private Task AddRelationAsync()=>RunAsync(async()=>
    {
        var from=new VaultVersionRef(SelectedItem!.Id,SelectedVersion!.Number);
        await Store.AddRelationAsync(from,RelationKind,new(RelationItem!.Id,RelationVersion!.Number),Author);await ReloadAsync(from.ItemId,from.Version);
        return L("VaultRelationAdded","Relation declared.");
    });
    [RelayCommand(CanExecute=nameof(CanRemoveRelation))] private Task RemoveRelationAsync()=>RunAsync(async()=>
    {
        var link=SelectedLink!.Link;await Store.RemoveRelationAsync(link.From,link.Kind,link.To!.Value,Author);await ReloadAsync(link.From.ItemId,link.From.Version);
        return L("VaultRelationRemoved","Relation removed.");
    });
    [RelayCommand(CanExecute=nameof(CanUseItem))] private void BrowseWorkingFile()
    {
        if(files?.OpenAnyFile(L("VaultWorkingFile","Working file")) is not {} path||SelectedItem is not {} item)return;
        WorkingPath=workingPaths[item.Id]=path;
    }
    [RelayCommand(CanExecute=nameof(CanOpenWorkingFile))] private void OpenWorkingFile()
    {
        if(!File.Exists(WorkingPath)){Status=F("VaultFileMissingFormat","{0} does not exist.",WorkingPath);return;}
        fileToOpen=WorkingPath;Close();
    }
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
}
