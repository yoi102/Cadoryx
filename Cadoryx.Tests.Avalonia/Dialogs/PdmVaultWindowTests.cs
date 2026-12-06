using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.IO;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>The version vault's window (Cadoryx.wpf/Views/PdmVaultWindow; WPF test: EditorWindowTests.TheVaultIsFilledCheckedOutAndChecked).</summary>
[Collection(DialogsCollection.Name)]
public sealed class PdmVaultWindowTests
{
    [AvaloniaFact]
    public async Task FileVersionVaultOpensItsWindowWithADialogHostOfItsOwnAndEscClosesIt()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                // The application gives the main view model the vault's host at start (App.axaml.cs).
                main.VaultHost=services.GetService<IPdmVaultHost>();
                Assert.IsType<PdmVaultHost>(main.VaultHost);
                var shown=main.OpenVaultCommand.ExecuteAsync(null);
                await Ui.Until(()=>EditorWindows.Current is PdmVaultWindow);
                var vault=(PdmVaultWindow)EditorWindows.Current!;Ui.Settle(vault);
                var model=Assert.IsType<PdmVaultViewModel>(vault.DataContext);
                // The questions before a release or an obsolescence are asked in the vault window, above it.
                var host=DialogHosts.Get(model.DialogIdentifier);
                Assert.NotNull(host);Assert.NotSame(DialogHosts.Root,host);Assert.Same(vault,TopLevel.GetTopLevel(host));
                Assert.Equal(model.Status,vault.VaultStatusText.Text);
                Assert.False(vault.AddVaultFileButton.IsEffectivelyEnabled);Assert.True(vault.CreateVaultButton.IsEffectivelyEnabled);
                Assert.Equal(model.RelationKinds.Count,vault.VaultRelationKindBox.ItemCount);
                // Esc runs the Close button.
                Assert.True(vault.CloseVaultButton.IsCancel);
                Ui.Key(vault.VaultAuthorBox,Key.Escape);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.Null(EditorWindows.Current);Assert.False(vault.IsVisible);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task TheVaultIsFilledCheckedOutAndChecked()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var model=new PdmVaultViewModel(new CadDocumentStorage(),author:"Ada");
                var path=Path.Combine(data.Folder,"a.txt");File.WriteAllText(path,"one");
                var shown=services.GetRequiredService<IPdmVaultHost>().ShowAsync(model);
                var vault=Assert.IsType<PdmVaultWindow>(EditorWindows.Current);Ui.Settle(vault);
                Assert.False(vault.AddVaultFileButton.IsEffectivelyEnabled);
                await model.CreateAsync(Path.Combine(data.Folder,"vault"));await model.AddAsync(path);Ui.Settle(vault);
                Assert.Equal(model.VaultPath,vault.VaultPathText.Text);
                var items=vault.VaultItemGrid;Assert.Single(items.ItemsSource!.Cast<object>());Assert.Equal("a.txt",((PdmItemRow)items.SelectedItem!).Name);
                Assert.True(vault.CheckOutButton.IsEffectivelyEnabled);Assert.False(vault.CheckInButton.IsEffectivelyEnabled);
                model.WorkingPath=path;Ui.Settle(vault);
                Assert.Equal(path,vault.VaultWorkingPathBox.Text);
                Ui.Click(vault.CheckOutButton);await Ui.Until(()=>!model.IsWorking&&model.Locks.Count==1,()=>model.Status);
                File.WriteAllText(path,"two");Ui.Settle(vault);
                Ui.Click(vault.CheckInButton);await Ui.Until(()=>!model.IsWorking&&model.Versions.Count==2,()=>model.Status);
                Ui.Settle(vault);
                Assert.Equal(2,vault.VaultVersionGrid.ItemsSource!.Cast<object>().Count());
                // The versions sort by their size in bytes, not by its text.
                var size=vault.VaultVersionGrid.Columns.Single(c=>Equals(c.Header,Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("VaultSize",Cadoryx.Lang.Strings.Strings.Culture)));
                Assert.Same(VaultColumns.VersionLength,size.CustomSortComparer);
                Ui.Click(vault.ReleaseVersionButton);await Ui.Until(()=>!model.IsWorking&&!model.CanRelease,()=>model.Status);
                Ui.Click(vault.VerifyVaultButton);await Ui.Until(()=>!model.IsWorking);Assert.Empty(model.Problems);
                foreach(var tab in Ui.All<TabControl>(vault).ToArray())for(int i=0;i<tab.ItemCount;i++){tab.SelectedIndex=i;Ui.Settle(vault);}
                Ui.Click(vault.CloseVaultButton);
                await Ui.Until(()=>shown.IsCompleted);
                Assert.False(vault.IsVisible);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
