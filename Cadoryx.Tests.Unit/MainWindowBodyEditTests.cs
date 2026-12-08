using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The ribbon's body edits (2026-12-08; before, only the 3D view's menu "Edit body ▸" had them) work on the one selected body: with none
/// the status bar says to select one and the dialog is not asked for; a kind the ribbon does not have does nothing.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private sealed class BodyEdits:IBodyEditHost
    {
        public List<(BodyId Body,string Kind)> Asked {get;}=[];
        public Task EditAsync(CadDocumentViewModel document,BodyId body,string kind){Asked.Add((body,kind));return Task.CompletedTask;}
    }

    [Fact]
    public async Task TheBodyEditsAskForOneSelectedBody()
    {
        var host=new BodyEdits();await using var f=new Fixture(bodyEdit:host);
        Assert.False(f.Main.BodyEditCommand.CanExecute("Move"));
        await New(f.Main);
        Assert.Equal(["Move","Scale","Split","Thicken","CurvePattern","Rib"],MainWindowViewModel.BodyEditKinds);
        foreach(var kind in MainWindowViewModel.BodyEditKinds)
        {
            Assert.True(f.Main.BodyEditCommand.CanExecute(kind));
            f.Main.StatusText="";await f.Main.BodyEditCommand.ExecuteAsync(kind);
            Assert.Equal(Strings.BodyEditNeedsOneBody,f.Main.StatusText);
        }
        f.Main.StatusText="";await f.Main.BodyEditCommand.ExecuteAsync("Draft");Assert.Equal("",f.Main.StatusText);
        Assert.Empty(host.Asked);
    }
}
