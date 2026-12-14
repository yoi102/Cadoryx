using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Audit of 2026-12-14. An STL file carries no units: every way of opening one asks for them (before, only File > Open did, and recent
/// files, a dropped file and the command line imported it at scale 1). Closing asks about saving before it stops what is in progress,
/// so Cancel keeps a sketch being drawn in the view or a tool (before, they were stopped first and Cancel lost them).
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Theory]
    [InlineData("recent")]
    [InlineData("drop")]
    [InlineData("path")]
    public async Task EveryWayOfOpeningAnStlAsksForItsUnits(string entry)
    {
        await using var f = new Fixture();
        var path = await f.Input("stl");
        Task Open() => entry switch
        {
            "recent" => f.Main.OpenRecentCommand.ExecuteAsync(new RecentFile(path)),
            "drop" => f.Main.OpenDroppedAsync([path]),
            _ => f.Main.OpenPathAsync(path),
        };

        // Cancel in the question opens nothing.
        await Open();
        Assert.Equal(new[] { path }, f.ImportQuestions);
        Assert.Equal(0, f.ImportCalls); Assert.Empty(f.Main.Documents);

        f.ImportOptionsReply = _ => Task.FromResult<CadImportRequest?>(new CadImportRequest(10, true));
        await Open();
        Assert.Equal(new[] { path, path }, f.ImportQuestions);
        Assert.Equal(1, f.ImportCalls); Assert.Single(f.Main.Documents);
    }

    [Fact]
    public async Task OtherFilesOpenWithoutTheUnitsQuestion()
    {
        await using var f = new Fixture();
        await f.Main.OpenDroppedAsync([await f.Input("exchange"), await f.Input("native")]);
        Assert.Empty(f.ImportQuestions);
        Assert.Equal(2, f.Main.Documents.Count);
    }

    [Fact]
    public async Task CancelWhenClosingADocumentKeepsWhatIsInProgress()
    {
        await using var f = new Fixture(); await New(f.Main); var doc = f.Main.ActiveDocument!;
        await doc.Session.ExecuteAsync(new EditDocumentCommand("Rename", d => d with { Name = "Changed" }));
        Assert.True(doc.Session.IsDirty);

        // A sketch being drawn in the view: still there while the question is open, and after Cancel.
        doc.StartViewportSketch(); Assert.True(doc.IsViewportSketching);
        var answer = new TaskCompletionSource<SaveDecision>(); f.SaveReply = _ => answer.Task;
        doc.OnClose();
        Assert.Equal(1, f.SaveQuestions);
        Assert.True(doc.IsViewportSketching);
        answer.SetResult(SaveDecision.Cancel);
        Assert.Single(f.Main.Documents); Assert.True(doc.IsViewportSketching); Assert.False(doc.IsClosingRequested);

        // A tool of the Properties panel (Axis) as well: the question no longer ends it.
        doc.CancelViewportSketch();
        doc.DatumTool.Start(DatumConstructionTarget.Axis); Assert.True(doc.IsDatumToolActive);
        answer = new TaskCompletionSource<SaveDecision>();
        doc.OnClose();
        Assert.Equal(2, f.SaveQuestions);
        Assert.True(doc.IsDatumToolActive);
        answer.SetResult(SaveDecision.Cancel);
        Assert.Single(f.Main.Documents); Assert.True(doc.IsDatumToolActive);

        // Closing on: the tool is stopped and the document closes.
        f.SaveReply = _ => Task.FromResult(SaveDecision.Discard);
        doc.OnClose();
        Assert.Empty(f.Main.Documents); Assert.False(doc.IsDatumToolActive); Assert.True(doc.IsDetached);
    }

    [Fact]
    public async Task CancelInTheExitListKeepsTheSketchBeingDrawn()
    {
        await using var f = new Fixture(); await New(f.Main); var doc = f.Main.ActiveDocument!;
        await doc.Session.ExecuteAsync(new EditDocumentCommand("Rename", d => d with { Name = "Changed" }));
        doc.StartViewportSketch();
        bool sketchingDuringTheList = false;
        f.BatchReply = _ => { sketchingDuringTheList = doc.IsViewportSketching; return Task.FromResult<IReadOnlyList<SaveDecision>?>(null); };
        Assert.False(await f.Main.CloseAllAsync());
        Assert.Equal(1, f.BatchCalls);
        Assert.True(sketchingDuringTheList);
        Assert.Single(f.Main.Documents); Assert.True(doc.IsViewportSketching);

        // "Don't save" closes everything and the sketch goes with it.
        f.BatchReply = _ => Task.FromResult<IReadOnlyList<SaveDecision>?>([SaveDecision.Discard]);
        Assert.True(await f.Main.CloseAllAsync());
        Assert.Empty(f.Main.Documents);
    }
}
