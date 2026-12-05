using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The main window's view commands of 2026-12-04 (zoom in and out, zoom window, parallel or perspective, the four axonometric
/// corners, the hidden line display, a picture of the view): what each asks of the active document, and what the status line says.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task TheViewCommandsAskTheActiveDocumentsViews()
    {
        await using var f=new Fixture();
        // Without a document there is nothing to view.
        Assert.False(f.Main.ZoomViewCommand.CanExecute("In"));Assert.False(f.Main.ZoomWindowCommand.CanExecute(null));
        Assert.False(f.Main.TogglePerspectiveCommand.CanExecute(null));Assert.False(f.Main.SaveViewImageCommand.CanExecute(null));
        Assert.False(f.Main.CopyViewImageCommand.CanExecute(null));

        await New(f.Main);var doc=f.Main.ActiveDocument!;
        var requests=new List<CadViewRequest>();doc.ViewRequested+=(_,request)=>requests.Add(request);
        var views=new List<CadProjection>();doc.ProjectionRequested+=(_,projection)=>views.Add(projection);

        Assert.True(f.Main.ZoomViewCommand.CanExecute("In"));
        f.Main.ZoomViewCommand.Execute("In");f.Main.ZoomViewCommand.Execute("Out");
        Assert.Equal(new CadViewRequest[]{new CadViewRequest.Zoom(MainWindowViewModel.ViewZoomStep),new CadViewRequest.Zoom(1/MainWindowViewModel.ViewZoomStep)},requests);

        // The zoom window says what to do; the command again, like Esc, cancels it.
        requests.Clear();f.Main.ZoomWindowCommand.Execute(null);
        Assert.True(doc.IsZoomWindowPending);Assert.Equal(Strings.ZoomWindowHint,f.Main.StatusText);
        f.Main.ZoomWindowCommand.Execute(null);
        Assert.False(doc.IsZoomWindowPending);Assert.Equal(Strings.ZoomWindowCanceled,f.Main.StatusText);
        Assert.Equal(new CadViewRequest[]{new CadViewRequest.ZoomWindow(true),new CadViewRequest.ZoomWindow(false)},requests);

        requests.Clear();Assert.False(doc.IsPerspective);
        f.Main.TogglePerspectiveCommand.Execute(null);Assert.True(doc.IsPerspective);
        f.Main.TogglePerspectiveCommand.Execute(null);Assert.False(doc.IsPerspective);
        Assert.Equal(new CadViewRequest[]{new CadViewRequest.Projection(true),new CadViewRequest.Projection(false)},requests);

        foreach(var name in new[]{"Axonometric","AxonometricFrontLeft","AxonometricBackRight","AxonometricBackLeft"})f.Main.SetViewCommand.Execute(name);
        Assert.Equal(new[]{CadProjection.Axonometric,CadProjection.AxonometricFrontLeft,CadProjection.AxonometricBackRight,CadProjection.AxonometricBackLeft},views);

        f.Main.SetDisplayCommand.Execute("HiddenLine");Assert.Equal(CadDisplayMode.HiddenLine,doc.CurrentDisplayMode);
    }

    [Fact]
    public async Task APictureOfTheViewIsSavedWhereTheUserChoosesOrCopied()
    {
        await using var f=new Fixture();await New(f.Main);var doc=f.Main.ActiveDocument!;
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-view-"+Guid.NewGuid().ToString("N")+".png");
        var saved=new List<string>();int copies=0;bool view=false;
        doc.ViewRequested+=(_,request)=>
        {
            if(!view)return;
            if(request is CadViewRequest.SaveImage save){saved.Add(save.Path);save.Done=true;}
            if(request is CadViewRequest.CopyImage copy){copies++;copy.Done=true;}
        };

        // Cancelling the file dialog asks nothing of the view.
        f.Main.StatusText="";f.Main.SaveViewImageCommand.Execute(null);Assert.Empty(saved);Assert.Equal("",f.Main.StatusText);
        // A document whose view is not open says so instead of pretending.
        f.ViewImagePath=_=>path;
        f.Main.SaveViewImageCommand.Execute(null);Assert.Equal(Strings.ViewImageUnavailable,f.Main.StatusText);
        f.Main.CopyViewImageCommand.Execute(null);Assert.Equal(Strings.ViewImageUnavailable,f.Main.StatusText);

        view=true;string? offered=null;f.ViewImagePath=name=>{offered=name;return path;};
        f.Main.SaveViewImageCommand.Execute(null);
        Assert.Equal(new[]{path},saved);Assert.Equal(doc.Title,offered);Assert.Equal(string.Format(Strings.ViewImageSavedFormat,path),f.Main.StatusText);
        f.Main.CopyViewImageCommand.Execute(null);Assert.Equal(1,copies);Assert.Equal(Strings.ViewImageCopied,f.Main.StatusText);
    }

    /// <summary>2026-12-05 (FreeCAD's "Export PDF" and "Print"): the view goes to a PDF the user chooses, or to a printer.</summary>
    [Fact]
    public async Task TheViewIsSavedAsPdfWhereTheUserChoosesOrPrinted()
    {
        await using var f=new Fixture();
        // Without a document neither can be asked for.
        Assert.False(f.Main.ExportViewPdfCommand.CanExecute(null));Assert.False(f.Main.PrintViewCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        Assert.True(f.Main.ExportViewPdfCommand.CanExecute(null));Assert.True(f.Main.PrintViewCommand.CanExecute(null));
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-view-"+Guid.NewGuid().ToString("N")+".pdf");
        var saved=new List<(string Path,string Title)>();var printed=new List<string>();bool view=false;string? printer="Office";Exception? failure=null;
        doc.ViewRequested+=(_,request)=>
        {
            if(!view)return;
            if(request is CadViewRequest.SavePdf pdf){saved.Add((pdf.Path,pdf.Title));pdf.Error=failure;pdf.Done=true;}
            if(request is CadViewRequest.Print print){printed.Add(print.Title);print.Printer=printer;print.Error=failure;print.Done=true;}
        };

        // Cancelling the file dialog asks nothing of the view.
        f.Main.StatusText="";f.Main.ExportViewPdfCommand.Execute(null);Assert.Empty(saved);Assert.Equal("",f.Main.StatusText);
        // A document whose view is not open says so instead of pretending.
        string? offered=null;f.ViewPdfPath=name=>{offered=name;return path;};
        f.Main.ExportViewPdfCommand.Execute(null);Assert.Equal(Strings.ViewImageUnavailable,f.Main.StatusText);
        f.Main.StatusText="";f.Main.PrintViewCommand.Execute(null);Assert.Equal(Strings.ViewImageUnavailable,f.Main.StatusText);

        // The view writes the file under the document's name, and the status says where.
        view=true;
        f.Main.ExportViewPdfCommand.Execute(null);
        Assert.Equal(new[]{(path,doc.Title)},saved);Assert.Equal(doc.Title,offered);Assert.Equal(string.Format(Strings.ViewPdfSavedFormat,path),f.Main.StatusText);
        // Printed: the status names the printer. Given up in the printer dialog: it says so, and nothing is recorded as done.
        f.Main.PrintViewCommand.Execute(null);
        Assert.Equal(new[]{doc.Title},printed);Assert.Equal(string.Format(Strings.ViewPrintedFormat,"Office"),f.Main.StatusText);
        printer=null;f.Main.PrintViewCommand.Execute(null);
        Assert.Equal(2,printed.Count);Assert.Equal(Strings.ViewPrintCanceled,f.Main.StatusText);

        // A file that cannot be written, a printer that fails: reported as an error, not as a file saved or a page printed.
        failure=new IOException("The file is in use.");printer="Office";
        f.Main.StatusText="";f.Main.ExportViewPdfCommand.Execute(null);
        Assert.NotEqual(string.Format(Strings.ViewPdfSavedFormat,path),f.Main.StatusText);Assert.Contains(f.Log.Entries,e=>e.Text.Contains("The file is in use.",StringComparison.Ordinal));
        f.Main.StatusText="";f.Main.PrintViewCommand.Execute(null);
        Assert.NotEqual(string.Format(Strings.ViewPrintedFormat,"Office"),f.Main.StatusText);
        Assert.Throws<IOException>(()=>doc.SaveViewPdf(path));Assert.Throws<IOException>(()=>doc.PrintView());
    }

    /// <summary>2026-12-05 (Blender's lasso and circle select): the outline the next selection is drawn with is the document's state; the views are asked to arm it.</summary>
    [Fact]
    public async Task TheLassoAndTheCircleAreArmedOneAtATimeAndEndedByTheSameCommandATheZoomWindowOrATool()
    {
        await using var f=new Fixture();
        Assert.False(f.Main.SelectWithShapeCommand.CanExecute("Lasso"));
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        Assert.True(f.Main.SelectWithShapeCommand.CanExecute("Lasso"));Assert.Equal(CadSelectionShape.None,doc.SelectionShape);
        var asked=new List<CadSelectionShape>();var changed=new List<string>();
        doc.ViewRequested+=(_,request)=>{if(request is CadViewRequest.SelectShape shape)asked.Add(shape.Shape);};
        doc.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);
        string Left(IEnumerable<InputHint> hints)=>hints.First().Action;

        // The lasso: armed in the views, told in the status bar, and the first hint says what the left drag does now.
        f.Main.SelectWithShapeCommand.Execute("Lasso");
        Assert.Equal(CadSelectionShape.Lasso,doc.SelectionShape);Assert.Equal(new[]{CadSelectionShape.Lasso},asked);
        Assert.Equal(Strings.LassoSelectStatus,f.Main.StatusText);Assert.Contains(nameof(doc.SelectionShape),changed);
        Assert.Equal(Strings.HintLassoSelect,Left(f.Main.InputHints));Assert.Contains(f.Main.InputHints,h=>h.Keys=="Esc"&&h.Action==Strings.HintCancel);
        // The circle takes its place; its hints name Ctrl and the wheel, and the wheel alone no longer zooms.
        f.Main.SelectWithShapeCommand.Execute("Circle");
        Assert.Equal(CadSelectionShape.Circle,doc.SelectionShape);Assert.Equal(CadSelectionShape.Circle,asked[^1]);Assert.Equal(Strings.CircleSelectStatus,f.Main.StatusText);
        Assert.Equal(Strings.HintCircleSelect,Left(f.Main.InputHints));
        Assert.Contains(f.Main.InputHints,h=>h.Keys==Strings.HintWheel&&h.Action==Strings.HintCircleSize);
        Assert.Contains(f.Main.InputHints,h=>h.Keys=="Ctrl+"+Strings.HintWheel&&h.Action==Strings.HintZoom);
        Assert.DoesNotContain(f.Main.InputHints,h=>h.Keys==Strings.HintWheel&&h.Action==Strings.HintZoom);
        // The same command again ends it.
        f.Main.SelectWithShapeCommand.Execute("Circle");
        Assert.Equal(CadSelectionShape.None,doc.SelectionShape);Assert.Equal(CadSelectionShape.None,asked[^1]);Assert.Equal(Strings.ShapeSelectEnded,f.Main.StatusText);
        Assert.Equal(Strings.HintSelect,Left(f.Main.InputHints));
        Assert.False(doc.EndSelectionShape());
        // A name that is no outline does nothing.
        int requests=asked.Count;f.Main.SelectWithShapeCommand.Execute("None");f.Main.SelectWithShapeCommand.Execute("Square");
        Assert.Equal(requests,asked.Count);Assert.Equal(CadSelectionShape.None,doc.SelectionShape);

        // The zoom window and an outline do not go together: each ends the other.
        f.Main.SelectWithShapeCommand.Execute("Lasso");f.Main.ZoomWindowCommand.Execute(null);
        Assert.True(doc.IsZoomWindowPending);Assert.Equal(CadSelectionShape.None,doc.SelectionShape);
        f.Main.SelectWithShapeCommand.Execute("Circle");
        Assert.False(doc.IsZoomWindowPending);Assert.Equal(CadSelectionShape.Circle,doc.SelectionShape);

        // A tool that draws in the view has the left button: the outline ends, and none is armed while it draws.
        await f.Main.StartToolCommand.ExecuteAsync("Box");
        Assert.True(doc.IsViewportConstructing);Assert.Equal(CadSelectionShape.None,doc.SelectionShape);Assert.Equal(CadSelectionShape.None,asked[^1]);
        requests=asked.Count;f.Main.SelectWithShapeCommand.Execute("Lasso");
        Assert.Equal(CadSelectionShape.None,doc.SelectionShape);Assert.Equal(requests,asked.Count);Assert.Equal(Strings.ShapeSelectUnavailable,f.Main.StatusText);
        doc.CancelCommand.Execute(null);
        f.Main.SelectWithShapeCommand.Execute("Lasso");Assert.Equal(CadSelectionShape.Lasso,doc.SelectionShape);

        // Each document has its own: a second document starts without one.
        await New(f.Main);Assert.Equal(CadSelectionShape.None,f.Main.ActiveDocument!.SelectionShape);Assert.Equal(CadSelectionShape.Lasso,doc.SelectionShape);
    }

    /// <summary>A new document's views start in the projection of the application settings, and the ribbon's switch shows it.</summary>
    [Theory][InlineData(CadoryxProjection.Isometric,false)][InlineData(CadoryxProjection.Orthographic,false)][InlineData(CadoryxProjection.Perspective,true)]
    public async Task ANewDocumentStartsInTheDefaultProjection(CadoryxProjection projection,bool perspective)
    {
        var settings=new CadoryxApplicationSettings();settings.Viewport.Projection=projection;
        await using var f=new Fixture(settings);await New(f.Main);
        Assert.Equal(perspective,f.Main.ActiveDocument!.IsPerspective);
    }
}
