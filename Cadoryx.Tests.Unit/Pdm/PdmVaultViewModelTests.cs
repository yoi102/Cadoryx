using Cadoryx.Db;
using Cadoryx.Pdm;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Xunit;

namespace Cadoryx.Tests.Pdm;

public sealed class PdmVaultViewModelTests
{
    private sealed class Dialogs:ICadFileDialogs
    {
        public string? Folder,Open,Save;
        public string? OpenDocument()=>null;
        public string? SaveDocument(string name)=>null;
        public Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden=false)=>Task.FromResult<CadExportRequest?>(null);
        public Task<SaveDecision> ConfirmSaveAsync(string name)=>Task.FromResult(SaveDecision.Cancel);
        public Task<IReadOnlyList<SaveDecision>?> ConfirmSaveDocumentsAsync(IReadOnlyList<UnsavedDocument> documents)=>Task.FromResult<IReadOnlyList<SaveDecision>?>(null);
        public string? ChooseFolder(string title,string? initial=null)=>Folder;
        public string? OpenAnyFile(string title)=>Open;
        public string? SaveAnyFile(string title,string name)=>Save;
    }

    [Fact] public async Task TheWindowRunsTheWholeWorkflow()
    {
        using var f=new VaultFixture();var dialogs=new Dialogs{Folder=f.Root};
        var vm=new PdmVaultViewModel(f.Documents,dialogs,author:"Ada");
        Assert.False(vm.AddFileCommand.CanExecute(null));
        await vm.CreateVaultCommand.ExecuteAsync(null);Assert.True(vm.IsOpen,vm.Status);Assert.Equal(f.Root,vm.VaultPath);
        dialogs.Open=f.Text("a.txt","one");vm.Comment="first";await vm.AddFileCommand.ExecuteAsync(null);
        Assert.Equal(("a.txt",1),(vm.SelectedItem!.Name,vm.SelectedVersion!.Number));Assert.Equal("first",vm.SelectedVersion.Comment);Assert.Equal("",vm.Comment);

        dialogs.Save=f.PathFor("work.txt");Assert.False(vm.CheckInCommand.CanExecute(null));
        await vm.CheckOutCommand.ExecuteAsync(null);Assert.Equal("Ada",Assert.Single(vm.Locks).Holder);Assert.Equal(dialogs.Save,vm.WorkingPath);
        Assert.False(vm.CheckOutCommand.CanExecute(null));Assert.True(vm.CheckInCommand.CanExecute(null));
        // The author field decides who one is; another name cannot check in.
        vm.Author="Bob";Assert.False(vm.CheckInCommand.CanExecute(null));vm.Author="Ada";
        await vm.CheckInCommand.ExecuteAsync(null);Assert.Contains("did not change",vm.Status);Assert.Single(vm.Versions);
        File.WriteAllText(vm.WorkingPath,"two");await vm.CheckInCommand.ExecuteAsync(null);
        Assert.Equal(2,vm.SelectedVersion!.Number);Assert.Empty(vm.Locks);Assert.Equal(3,vm.History.Count);

        vm.SelectedVersion=vm.Versions.Single(v=>v.Number==1);
        await vm.GetToAsync(f.PathFor("work.txt"));Assert.Equal("two",File.ReadAllText(f.PathFor("work.txt")));
        vm.AllowOverwrite=true;await vm.GetToAsync(f.PathFor("work.txt"));Assert.Equal("one",File.ReadAllText(f.PathFor("work.txt")));

        vm.SelectedVersion=vm.Versions.Single(v=>v.Number==2);
        await vm.ReleaseCommand.ExecuteAsync(null);Assert.Equal(VaultVersionState.Released,vm.SelectedVersion!.Version.State);Assert.False(vm.ReleaseCommand.CanExecute(null));Assert.True(vm.MakeObsoleteCommand.CanExecute(null));
        await vm.VerifyCommand.ExecuteAsync(null);Assert.Empty(vm.Problems);
    }

    [Fact] public async Task RelationsAreDeclaredAndShownBothWays()
    {
        using var f=new VaultFixture();await f.CreateAsync();var vm=new PdmVaultViewModel(f.Documents,new Dialogs(),author:"Ada");
        await vm.OpenAsync(f.Root);await vm.AddAsync(f.Text("part.txt","p"));await vm.AddAsync(f.Text("drawing.txt","d"));
        vm.RelationItem=vm.Items.Single(i=>i.Name=="part.txt");vm.RelationKind=VaultRelationKind.DrawingOf;
        Assert.Equal(1,vm.RelationVersion!.Number);Assert.True(vm.AddRelationCommand.CanExecute(null));
        await vm.AddRelationCommand.ExecuteAsync(null);
        Assert.Contains("part.txt",Assert.Single(vm.ContainsLinks).Target);
        vm.SelectedItem=vm.Items.Single(i=>i.Name=="part.txt");Assert.Contains("drawing.txt",Assert.Single(vm.WhereUsedLinks).Target);
        vm.SelectedItem=vm.Items.Single(i=>i.Name=="drawing.txt");Assert.False(vm.RemoveRelationCommand.CanExecute(null));
        vm.SelectedLink=vm.ContainsLinks.Single();await vm.RemoveRelationCommand.ExecuteAsync(null);Assert.Empty(vm.ContainsLinks);
    }

    /// <summary>Before 2026-11-27 a click on Release or Make obsolete changed the state at once, and the store has no way back.</summary>
    [Fact] public async Task ReleaseAndObsolescenceAreConfirmedFirst()
    {
        using var f=new VaultFixture();await f.CreateAsync();var dialogs=new TestDialogService();
        var vm=new PdmVaultViewModel(f.Documents,author:"Ada",dialogs:dialogs){DialogIdentifier="Vault window"};
        await vm.OpenAsync(f.Root);await vm.AddAsync(f.Text("a.txt","1"));int records=vm.History.Count;
        await vm.ReleaseCommand.ExecuteAsync(null);
        var asked=Assert.Single(dialogs.Questions);Assert.Contains("a.txt",asked.Message);Assert.Contains("1",asked.Message);Assert.Equal("Vault window",asked.Host);Assert.False(string.IsNullOrEmpty(asked.Accept));
        Assert.Equal(VaultVersionState.InWork,vm.SelectedVersion!.Version.State);Assert.Equal(records,vm.History.Count);

        dialogs.ConfirmReply=_=>Task.FromResult(true);
        await vm.ReleaseCommand.ExecuteAsync(null);Assert.Equal(2,dialogs.Questions.Count);Assert.Equal(VaultVersionState.Released,vm.SelectedVersion!.Version.State);

        dialogs.ConfirmReply=_=>Task.FromResult(false);
        await vm.MakeObsoleteCommand.ExecuteAsync(null);Assert.Equal(3,dialogs.Questions.Count);Assert.NotEqual(dialogs.Questions[1].Message,dialogs.Questions[2].Message);
        Assert.Equal(VaultVersionState.Released,vm.SelectedVersion!.Version.State);
        dialogs.ConfirmReply=_=>Task.FromResult(true);
        await vm.MakeObsoleteCommand.ExecuteAsync(null);Assert.Equal(VaultVersionState.Obsolete,vm.SelectedVersion!.Version.State);
    }

    [Fact] public async Task EndingAnothersCheckOutNeedsAReason()
    {
        using var f=new VaultFixture();var store=await f.CreateAsync();var id=(await store.AddAsync(f.Text("a.txt","1"),"Ada")).Item.Id;await store.CheckOutAsync(id,"Ada");
        var vm=new PdmVaultViewModel(f.Documents,author:"Bob");await vm.OpenAsync(f.Root);vm.SelectedLock=vm.Locks.Single();Assert.Equal(id,vm.SelectedItem!.Id);
        Assert.False(vm.ReleaseLockCommand.CanExecute(null));vm.Comment="on holiday";Assert.True(vm.ReleaseLockCommand.CanExecute(null));
        await vm.ReleaseLockCommand.ExecuteAsync(null);Assert.Empty(vm.Locks);Assert.Equal("Bob",vm.History[0].Author);
    }

    [Fact] public async Task AnUnsavedOpenDocumentIsNotCheckedIn()
    {
        using var f=new VaultFixture();await f.CreateAsync();bool unsaved=true;var vm=new PdmVaultViewModel(f.Documents,hasUnsavedChanges:_=>unsaved,author:"Ada");
        await vm.OpenAsync(f.Root);var (path,_)=await f.DocumentAsync("d.cadoryx");
        await vm.AddAsync(path);Assert.Empty(vm.Items);unsaved=false;await vm.AddAsync(path);Assert.Single(vm.Items);
        vm.WorkingPath=path;bool closed=false;vm.CloseRequested+=(_,_)=>closed=true;vm.OpenWorkingFileCommand.Execute(null);
        Assert.True(closed);Assert.Equal(path,vm.TakeFileToOpen());Assert.Null(vm.TakeFileToOpen());
    }

    [Fact] public async Task DamageIsShownAndAnAuthorIsSuggested()
    {
        using var f=new VaultFixture();var store=await f.CreateAsync();await store.AddAsync(f.Text("a.txt","1"),"Ada");await store.AddAsync(f.Text("b.txt","2"),"Ada");
        VaultFixture.Flip(f.Record(2));
        var vm=new PdmVaultViewModel(f.Documents);Assert.Equal(Environment.UserName,vm.Author);
        await vm.OpenAsync(f.Root);Assert.Single(vm.Items);Assert.Contains("VAULT.RECORD",Assert.Single(vm.Problems));
        await vm.AddAsync(f.Text("c.txt","3"));Assert.Contains("damaged",vm.Status);Assert.Single(vm.Items);
        await vm.OpenAsync(f.PathFor("nothing"));Assert.Contains("no Cadoryx vault",vm.Status);Assert.Equal(f.Root,vm.VaultPath);
    }
}
