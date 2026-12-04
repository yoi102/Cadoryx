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

    /// <summary>A new document's views start in the projection of the application settings, and the ribbon's switch shows it.</summary>
    [Theory][InlineData(CadoryxProjection.Isometric,false)][InlineData(CadoryxProjection.Orthographic,false)][InlineData(CadoryxProjection.Perspective,true)]
    public async Task ANewDocumentStartsInTheDefaultProjection(CadoryxProjection projection,bool perspective)
    {
        var settings=new CadoryxApplicationSettings();settings.Viewport.Projection=projection;
        await using var f=new Fixture(settings);await New(f.Main);
        Assert.Equal(perspective,f.Main.ActiveDocument!.IsPerspective);
    }
}
