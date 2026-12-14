using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Editor windows are modeless since 2026-11-27. While one is open the main window still views (fit, standard views, display modes) but changes
/// nothing: undo, new documents, drawing tools, a second editor, closing or switching the document are refused with a status message and the
/// editor is brought to the front. Closing all documents closes the editor first.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private sealed class OpenEditor:IParameterEditorHost
    {
        public int Shown;public TaskCompletionSource Closed {get;private set;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task ShowAsync(ParameterEditorViewModel editor){Shown++;Closed=new(TaskCreationOptions.RunContinuationsAsynchronously);return Closed.Task;}
    }
    private sealed class Editors(OpenEditor host):IEditorWindows
    {
        public int Focused,CloseCalls;public bool Stay;
        public void Focus()=>Focused++;
        public Task<bool> CloseAsync(){CloseCalls++;if(Stay)return Task.FromResult(false);host.Closed.TrySetResult();return Task.FromResult(true);}
    }

    [Fact]
    public async Task WhileAnEditorIsOpenTheMainWindowViewsButChangesNothing()
    {
        var host=new OpenEditor();var editors=new Editors(host);
        await using var f=new Fixture(parameters:host,editors:editors);
        await New(f.Main);var doc=f.Main.ActiveDocument!;var spacing=doc.Session.Snapshot.Settings.Grid.SpacingMm;await doc.SetGridAsync(spacingMm:spacing+5);
        await New(f.Main);var other=f.Main.ActiveDocument!;f.Main.ActiveDocument=doc;
        var state=doc.Session.Snapshot.StateId;

        var editing=f.Main.EditParametersCommand.ExecuteAsync(null);
        Assert.Equal(1,host.Shown);Assert.True(f.Main.IsEditorOpen);Assert.False(editing.IsCompleted);Assert.False(f.Main.IsBusy);
        Assert.True(doc.IsLockedByEditor);Assert.True(other.IsLockedByEditor);

        // Viewing goes on.
        int fits=0;doc.FitRequested+=(_,_)=>fits++;
        Assert.True(f.Main.FitViewCommand.CanExecute(null));f.Main.FitViewCommand.Execute(null);Assert.Equal(1,fits);
        f.Main.SetViewCommand.Execute("Top");f.Main.SetDisplayCommand.Execute("Wireframe");Assert.Equal(Cadoryx.Rendering.CadDisplayMode.Wireframe,doc.CurrentDisplayMode);
        Assert.Equal(0,editors.Focused);

        // Changes are refused, each with the reason and the editor in front.
        int refused=0;
        async Task Refused(Func<Task> action)
        {
            f.Main.StatusText="";await action();refused++;
            Assert.Equal(Strings.EditorOpenBlocked,f.Main.StatusText);Assert.Equal(refused,editors.Focused);
        }
        await Refused(()=>((IAsyncRelayCommand)f.Main.UndoCommand).ExecuteAsync(null));
        await Refused(()=>((IAsyncRelayCommand)f.Main.NewCommand).ExecuteAsync(null));
        await Refused(()=>((IAsyncRelayCommand)f.Main.StartToolCommand).ExecuteAsync("Box"));
        await Refused(()=>f.Main.EditParametersCommand.ExecuteAsync(null));
        await Refused(()=>{doc.OnClose();return Task.CompletedTask;});
        await Refused(()=>{Assert.False(f.Main.ActivateDocument(other));return Task.CompletedTask;});
        await Refused(()=>{doc.StartTool("Box");return Task.CompletedTask;});
        await Refused(async()=>Assert.False(await doc.DeleteSelectionAsync()));
        Assert.Equal(1,host.Shown);Assert.Equal(2,f.Main.Documents.Count);Assert.Same(doc,f.Main.ActiveDocument);Assert.False(doc.IsViewportConstructing);
        Assert.Equal(state,doc.Session.Snapshot.StateId);Assert.True(doc.Session.CanUndo);

        // Closing everything goes through the editor: when it stays open, so does everything else.
        editors.Stay=true;Assert.False(await f.Main.CloseAllAsync());Assert.Equal(1,editors.CloseCalls);Assert.True(f.Main.IsEditorOpen);Assert.Equal(2,f.Main.Documents.Count);
        editors.Stay=false;
        host.Closed.TrySetResult();await editing;
        Assert.False(f.Main.IsEditorOpen);Assert.False(doc.IsLockedByEditor);
        await ((IAsyncRelayCommand)f.Main.UndoCommand).ExecuteAsync(null);Assert.Equal(spacing,doc.Session.Snapshot.Settings.Grid.SpacingMm);
        Assert.True(f.Main.ActivateDocument(other));Assert.Same(other,f.Main.ActiveDocument);
    }

    [Fact]
    public async Task ClosingAllDocumentsClosesTheOpenEditorFirst()
    {
        var host=new OpenEditor();var editors=new Editors(host);
        await using var f=new Fixture(parameters:host,editors:editors);
        await New(f.Main);var editing=f.Main.EditParametersCommand.ExecuteAsync(null);Assert.True(f.Main.IsEditorOpen);
        f.BatchReply=documents=>Task.FromResult<IReadOnlyList<SaveDecision>?>([..documents.Select(_=>SaveDecision.Discard)]);
        Assert.True(await f.Main.CloseAllAsync());
        // The editor command ends on its own continuation, which the test framework may run a moment after CloseAllAsync returns.
        Assert.Equal(1,editors.CloseCalls);await editing.WaitAsync(TimeSpan.FromSeconds(10));Assert.False(f.Main.IsEditorOpen);Assert.Empty(f.Main.Documents);
    }
}
