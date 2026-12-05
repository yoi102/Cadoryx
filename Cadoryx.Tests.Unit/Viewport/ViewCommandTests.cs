using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// The view commands added 2026-12-04 after ODA Viewer, FreeCAD and Blender (user: "我电脑上有ODA 的软件、可以参考下Viewer的功能",
/// "很多的功能和操作手感也可以参考FreeCad和Blender的"): zoom in and out, zoom to a dragged window, turns by a step, parallel or perspective,
/// the hidden line display, the four axonometric corners and a picture of the view. Here the camera states they move to and what
/// a document asks of its views; the views themselves are in the window tests.
/// </summary>
public sealed class ViewCommandTests
{
    private static readonly CadCamera Parallel=new(new(0,-100,0),new(0,0,0),Vector3d.UnitZ,1.5,80,45,0.1,1000,false,true);
    private static CadCamera Perspective=>Parallel with{Perspective=true};

    [Fact]
    public void ZoomChangesTheScaleOfAParallelViewAndMovesTheEyeOfAPerspectiveOne()
    {
        var closer=CadCameraMoves.Zoom(Parallel,1.25);
        Assert.Equal(64,closer.Scale,9);Assert.Equal(Parallel.Eye,closer.Eye);Assert.Equal(Parallel.Target,closer.Target);
        // In and out by the same step comes back.
        Assert.Equal(80,CadCameraMoves.Zoom(closer,1/1.25).Scale,9);

        var near=CadCameraMoves.Zoom(Perspective,2);
        Assert.Equal(50,(near.Eye-near.Target).Length,9);Assert.Equal(Perspective.Scale,near.Scale);
        // The eye stays on its line of sight.
        Assert.Equal(new Vector3d(0,-1,0),(near.Eye-near.Target).Normalized());

        // The zoom stops at its limits instead of leaving them.
        Assert.Equal(CadCameraMoves.MinimumExtent,CadCameraMoves.Zoom(Parallel,1e20).Scale);
        Assert.Equal(CadCameraMoves.MaximumExtent,CadCameraMoves.Zoom(Parallel,1e-20).Scale);
        foreach(double invalid in new[]{0,-1,double.NaN,double.PositiveInfinity})
            Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.Zoom(Parallel,invalid));
    }

    [Fact]
    public void AFramedWindowComesToTheCentreOfTheViewAndFillsIt()
    {
        // A window around the point 30 mm right and 10 mm up of the centre, a quarter of the view high.
        var framed=CadCameraMoves.Frame(Parallel,new(30,0,10),4);
        Assert.Equal(new Vector3d(30,0,10),framed.Target);Assert.Equal(new Vector3d(30,-100,10),framed.Eye);
        Assert.Equal(20,framed.Scale,9);Assert.Equal(Parallel.Up,framed.Up);

        var perspective=CadCameraMoves.Frame(Perspective,new(30,0,10),4);
        Assert.Equal(new Vector3d(30,0,10),perspective.Target);Assert.Equal(25,(perspective.Eye-perspective.Target).Length,9);
    }

    [Fact]
    public void AStepTurnsTheViewAboutItsTargetAndKeepsItsDistance()
    {
        // From the front, a quarter turn to the right looks from the right-hand side (+X), still upright.
        var right=CadCameraMoves.Orbit(Parallel,90,0);
        Assert.Equal(100,right.Eye.X,9);Assert.Equal(0,right.Eye.Y,9);Assert.Equal(0,right.Eye.Z,9);
        Assert.Equal(0,(right.Up-Vector3d.UnitZ).Length,9);
        // To the left, from the left-hand side.
        Assert.Equal(-100,CadCameraMoves.Orbit(Parallel,-90,0).Eye.X,9);
        // Up by 30°: the eye rises and the view stays square.
        var raised=CadCameraMoves.Orbit(Parallel,0,30);
        Assert.Equal(50,raised.Eye.Z,9);Assert.Equal(-100*Math.Cos(Math.PI/6),raised.Eye.Y,9);
        Assert.Equal(0,raised.Up.Dot(raised.Eye-raised.Target),9);Assert.Equal(1,raised.Up.Length,9);
        Assert.True(raised.Up.Z>0);
        // Twenty-four steps of 15° come round.
        var turned=Parallel;for(int step=0;step<24;step++)turned=CadCameraMoves.Orbit(turned,15,0);
        Assert.Equal(0,(turned.Eye-Parallel.Eye).Length,6);
        Assert.Equal(Parallel.Scale,turned.Scale);Assert.Equal(Parallel.Target,turned.Target);
    }

    [Fact]
    public async Task ADocumentAsksItsViewsForTheViewCommandsWithoutEditingItself()
    {
        var kernel=new NoGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Views"),assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var before=session.Snapshot;var requests=new List<CadViewRequest>();var changed=new List<string?>();
            document.ViewRequested+=(_,request)=>requests.Add(request);
            document.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName);

            document.ZoomView(1.25);document.OrbitView(15,0);
            Assert.Equal(new CadViewRequest[]{new CadViewRequest.Zoom(1.25),new CadViewRequest.Orbit(15,0)},requests);
            Assert.Throws<ArgumentOutOfRangeException>(()=>document.ZoomView(0));

            // The zoom window is armed once and ended once, whoever ends it.
            requests.Clear();Assert.False(document.EndZoomWindow());Assert.Empty(requests);
            document.BeginZoomWindow();Assert.True(document.IsZoomWindowPending);
            Assert.True(document.EndZoomWindow());Assert.False(document.IsZoomWindowPending);Assert.False(document.EndZoomWindow());
            Assert.Equal(new CadViewRequest[]{new CadViewRequest.ZoomWindow(true),new CadViewRequest.ZoomWindow(false)},requests);
            Assert.Equal(2,changed.Count(name=>name==nameof(document.IsZoomWindowPending)));

            // The projection: a view reporting what it shows asks nothing of the views; the command does.
            requests.Clear();changed.Clear();Assert.False(document.IsPerspective);
            document.ReportPerspective(true);Assert.True(document.IsPerspective);Assert.Empty(requests);
            document.ReportPerspective(true);Assert.Single(changed,nameof(document.IsPerspective));
            document.SetPerspective(false);Assert.False(document.IsPerspective);
            Assert.Equal(new CadViewRequest[]{new CadViewRequest.Projection(false)},requests);

            // Without a view nothing takes the picture; a view that does says so.
            Assert.False(document.SaveViewImage(Path.Combine(Path.GetTempPath(),"cadoryx-no-view.png")));Assert.False(document.CopyViewImage());
            document.ViewRequested+=(_,request)=>{if(request is CadViewRequest.SaveImage save)save.Done=true;if(request is CadViewRequest.CopyImage copy)copy.Done=true;};
            Assert.True(document.SaveViewImage(Path.Combine(Path.GetTempPath(),"cadoryx-no-view.png")));Assert.True(document.CopyViewImage());
            Assert.Throws<ArgumentException>(()=>document.SaveViewImage(" "));
            // The same of the view on paper (2026-12-05): no view, nothing written or printed; a view that does says so and names the printer.
            Assert.False(document.SaveViewPdf(Path.Combine(Path.GetTempPath(),"cadoryx-no-view.pdf")));Assert.Equal((false,(string?)null),document.PrintView());
            document.ViewRequested+=(_,request)=>{if(request is CadViewRequest.SavePdf pdf){Assert.Equal(document.Title,pdf.Title);pdf.Done=true;}if(request is CadViewRequest.Print print){Assert.Equal(document.Title,print.Title);print.Printer="Office";print.Done=true;}};
            Assert.True(document.SaveViewPdf(Path.Combine(Path.GetTempPath(),"cadoryx-no-view.pdf")));Assert.Equal((true,"Office"),document.PrintView());
            Assert.Throws<ArgumentException>(()=>document.SaveViewPdf(" "));

            Assert.Same(before,session.Snapshot);Assert.False(session.CanUndo);Assert.Equal(0,assets.Count);
        }
        finally{document.Detach();}
    }

    [Fact]
    public async Task TheCommandLineShowsTheHiddenLineDisplayAndTheFourAxonometricCorners()
    {
        var kernel=new NoGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Commands"),assets,kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var context=new CadCommandContext(document);var commands=new CadCommandLineService();
            var views=new List<CadProjection>();document.ProjectionRequested+=(_,projection)=>views.Add(projection);
            var result=await commands.ExecuteAsync("DISPLAY HIDDENLINE",context);
            Assert.True(result.Success,result.Message);Assert.Equal(CadDisplayMode.HiddenLine,document.CurrentDisplayMode);Assert.Equal("HIDDENLINE",context.DisplayMode);
            Assert.True((await commands.ExecuteAsync("DISPLAY SHADED",context)).Success);
            foreach(var direction in new[]{"ISO","ISOFL","ISOBR","isobl","FRONT"})
                Assert.True((await commands.ExecuteAsync("VIEW "+direction,context)).Success,direction);
            Assert.Equal(new[]{CadProjection.Axonometric,CadProjection.AxonometricFrontLeft,CadProjection.AxonometricBackRight,
                CadProjection.AxonometricBackLeft,CadProjection.Front},views);
            Assert.False((await commands.ExecuteAsync("VIEW ISOXX",context)).Success);Assert.Equal(5,views.Count);
        }
        finally{document.Detach();}
    }

    private sealed class NoGeometryKernel : IGeometryKernel
    {
        public string Version=>"View command tests must not evaluate geometry";
        public bool Supports(GeometryRecipe recipe)=>false;
        public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Unexpected geometry evaluation.");
        public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
}
