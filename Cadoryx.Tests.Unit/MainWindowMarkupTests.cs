using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, third batch (ODA Viewer's markups): the main window's markup commands. A tool starts on the active document's sheet
/// and says what to do, the marks are removed, saved to a file of their own and loaded back, and none of it edits the document.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private static readonly CadCamera MarkupView=new(new(0,-100,0),new(0,0,0),Vector3d.UnitZ,1.5,80,45,0.1,1000,false,true);

    [Fact]
    public async Task TheMarkupCommandsStartToolsRemoveSaveAndLoadTheMarks()
    {
        await using var f=new Fixture();
        Assert.False(f.Main.MarkupToolCommand.CanExecute("Rectangle"));Assert.False(f.Main.MarkupSaveCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;var markup=doc.Markup;var state=doc.Session.Snapshot.StateId;

        // No view is open in this test: the tool cannot start, and the status line says why.
        f.Main.MarkupToolCommand.Execute("Rectangle");Assert.Null(markup.Tool);Assert.Equal(Strings.MarkupNoView,f.Main.StatusText);
        // A view gives the sheet its camera.
        markup.ToolRequested+=(_,kind)=>markup.Begin(kind,MarkupView);
        foreach(var (tool,hint) in new[]{("Rectangle",Strings.MarkupRectangleHint),("Circle",Strings.MarkupCircleHint),("Cloud",Strings.MarkupCloudHint),
            ("Freehand",Strings.MarkupFreehandHint),("Text",Strings.MarkupTextHint)})
        {
            f.Main.MarkupToolCommand.Execute(tool);
            Assert.Equal(Enum.Parse<ViewMarkupKind>(tool),markup.Tool);Assert.Equal(hint,f.Main.StatusText);
        }
        // The tool that is on, again, ends it; a word that is no tool does nothing.
        f.Main.MarkupToolCommand.Execute("Text");Assert.Null(markup.Tool);Assert.Equal(Strings.Ready,f.Main.StatusText);
        f.Main.MarkupToolCommand.Execute("Hexagon");Assert.Null(markup.Tool);

        // Nothing to remove, save or show yet.
        f.Main.MarkupUndoCommand.Execute(null);Assert.Equal(Strings.MarkupEmpty,f.Main.StatusText);
        await f.Main.MarkupSaveCommand.ExecuteAsync(null);Assert.Equal(Strings.MarkupNothingToSave,f.Main.StatusText);

        f.Main.MarkupToolCommand.Execute("Rectangle");
        markup.Add(new(ViewMarkupKind.Rectangle,[new(0,0),new(10,5)]));markup.Add(new(ViewMarkupKind.Circle,[new(1,1),new(4,5)]));markup.AddText(new(2,2),"核对孔距");
        int shown=0;markup.SheetViewRequested+=(_,_)=>shown++;
        f.Main.MarkupSheetViewCommand.Execute(null);Assert.Equal(1,shown);

        // Saved where the user chooses; cancelling the dialog writes nothing.
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-marks-"+Guid.NewGuid().ToString("N")+".cadmarkup");
        try
        {
            f.Main.StatusText="";await f.Main.MarkupSaveCommand.ExecuteAsync(null);Assert.Equal("",f.Main.StatusText);Assert.False(File.Exists(path));
            string? offered=null;f.MarkupSavePath=name=>{offered=name;return path;};
            await f.Main.MarkupSaveCommand.ExecuteAsync(null);
            Assert.Equal(doc.Title,offered);Assert.Equal(string.Format(Strings.MarkupSavedFormat,path),f.Main.StatusText);Assert.Equal(markup.Save(),File.ReadAllText(path));

            f.Main.MarkupUndoCommand.Execute(null);Assert.Equal(2,markup.Count);
            f.Main.MarkupClearCommand.Execute(null);Assert.Equal(0,markup.Count);Assert.Null(markup.Sheet);Assert.Null(markup.Tool);Assert.Equal(Strings.MarkupCleared,f.Main.StatusText);
            f.Main.MarkupClearCommand.Execute(null);Assert.Equal(Strings.MarkupEmpty,f.Main.StatusText);
            f.Main.MarkupSheetViewCommand.Execute(null);Assert.Equal(Strings.MarkupEmpty,f.Main.StatusText);Assert.Equal(1,shown);

            // Loaded back: the three marks, and the views are asked to show their view. Cancelling the dialog loads nothing.
            f.Main.StatusText="";await f.Main.MarkupLoadCommand.ExecuteAsync(null);Assert.Equal(0,markup.Count);Assert.Equal("",f.Main.StatusText);
            f.MarkupOpenPath=()=>path;await f.Main.MarkupLoadCommand.ExecuteAsync(null);
            Assert.Equal(3,markup.Count);Assert.Equal("核对孔距",markup.Sheet!.Shapes[2].Text);Assert.Equal(MarkupView,markup.Sheet.Camera);Assert.Equal(2,shown);
            Assert.Equal(string.Format(Strings.MarkupLoadedFormat,3),f.Main.StatusText);

            // A file that is not one of marks is refused in words, and the marks shown stay.
            File.WriteAllText(path,"{\"format\":\"something else\"}");
            await f.Main.MarkupLoadCommand.ExecuteAsync(null);Assert.Equal(Strings.MarkupNotAFile,f.Main.StatusText);Assert.Equal(3,markup.Count);
        }
        finally{File.Delete(path);}
        // The marks are the session's: the document is as it was and has nothing to undo.
        Assert.Equal(state,doc.Session.Snapshot.StateId);Assert.False(doc.Session.CanUndo);
        // Another document has its own marks.
        await New(f.Main);Assert.Equal(0,f.Main.ActiveDocument!.Markup.Count);Assert.Equal(3,markup.Count);
    }
}
