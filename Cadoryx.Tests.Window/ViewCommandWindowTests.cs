using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04 (user: "我电脑上有ODA 的软件、可以参考下Viewer的功能", "很多的功能和操作手感也可以参考FreeCad和Blender的", then "按顺序全部做"), first
/// batch: the hidden line display, zoom to a dragged window, zoom steps, turns by a step, the four axonometric corners, the projection
/// switch, a picture of the view and the view keys, in the real viewport. The mouse and the keys are window messages to the viewport.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static (int R,int G,int B) Rgb(int pixel)=>((pixel>>16)&0xFF,(pixel>>8)&0xFF,pixel&0xFF);
    private static bool Near(int pixel,uint rgb,int tolerance=24)=>Count([pixel],rgb,tolerance)==1;
    /// <summary>The pixels of a square around a point of the picture.</summary>
    private static IEnumerable<int> Around((int Width,int Height,int[] Pixels) picture,(int X,int Y) at,int reach)
    {
        for(int y=Math.Max(0,at.Y-reach);y<=Math.Min(picture.Height-1,at.Y+reach);y++)
            for(int x=Math.Max(0,at.X-reach);x<=Math.Min(picture.Width-1,at.X+reach);x++)yield return picture.Pixels[y*picture.Width+x];
    }

    [ViewportFact]
    public Task TheHiddenLineDisplayShowsOnlyTheEdgesInFrontAndGoesBackToShaded()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Hidden line"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            const uint Dark=0x102030,Light=0xF0F0F0;
            viewport.SetBackgroundGradient(0xFF000000|Dark,0xFF000000|Dark);viewport.SetViewCubeVisible(false);viewport.SetTrihedronVisible(false);
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(80);
            var shaded=Picture(host);
            // In the axonometric view the block's corner (0, 30, 0) is behind it: the edge that rises from it is hidden; the one
            // that rises from (40, 0, 0) is in front.
            var hidden=viewport.WorldToScreen(new(0,30,10));var front=viewport.WorldToScreen(new(40,0,10));var face=viewport.WorldToScreen(new(20,15,20));
            Assert.False(Near(shaded.Pixels[face.Y*shaded.Width+face.X],Dark),"The shaded top face has the background's colour.");

            viewport.SetDisplayMode(CadDisplayMode.HiddenLine);await HiddenDesktop.Settle(80);var lines=Picture(host);
            // A one pixel line is drawn over two pixel rows where it runs between them: half the line's colour counts as the line.
            static bool Bright(int p){var (r,g,b)=Rgb(p);return r>100&&g>100&&b>100;}
            // The faces take the background's colour and hide the edge behind them; the edges in front are light lines.
            Assert.True(Near(lines.Pixels[face.Y*lines.Width+face.X],Dark),$"The top face is {Rgb(lines.Pixels[face.Y*lines.Width+face.X])}.");
            Assert.Contains(Around(lines,front,3),Bright);
            Assert.DoesNotContain(Around(lines,hidden,3),Bright);
            int bright=lines.Pixels.Count(Bright);
            Assert.True(bright>300&&bright<lines.Pixels.Length/20,$"{bright} light pixels of {lines.Pixels.Length}.");
            // Nothing but the background and the lines: the body's own colour is gone.
            Assert.True(lines.Pixels.Count(p=>Near(p,Dark))>lines.Pixels.Length*9/10);

            // A selected body's lines are orange.
            var item=Assert.Single(scene.Items);viewport.Highlight([(item.Path,item.BodyId)]);await HiddenDesktop.Settle(80);
            static bool Orange(int p){var (r,g,b)=Rgb(p);return r>150&&g is >40 and <170&&b<90&&r-b>80;}
            var selected=Picture(host);Assert.True(selected.Pixels.Count(Orange)>300,$"{selected.Pixels.Count(Orange)} orange pixels.");
            Assert.True(selected.Pixels.Count(Bright)<50);
            viewport.Highlight([]);await HiddenDesktop.Settle(80);
            Assert.True(Picture(host).Pixels.Count(Bright)>300);

            // On a light background the faces are light and the lines dark.
            viewport.SetBackgroundGradient(0xFF000000|Light,0xFF000000|Light);await HiddenDesktop.Settle(80);var paper=Picture(host);
            static bool Black(int p){var (r,g,b)=Rgb(p);return r<170&&g<170&&b<170;}
            Assert.True(Near(paper.Pixels[face.Y*paper.Width+face.X],Light),$"On a light background the top face is {Rgb(paper.Pixels[face.Y*paper.Width+face.X])}.");
            Assert.Contains(Around(paper,front,3),Black);Assert.DoesNotContain(Around(paper,hidden,3),Black);

            // X-ray from the hidden line display, then shaded again: the picture is the one before.
            viewport.SetBackgroundGradient(0xFF000000|Dark,0xFF000000|Dark);
            viewport.SetDisplayMode(CadDisplayMode.XRay);await HiddenDesktop.Settle(50);
            viewport.SetDisplayMode(CadDisplayMode.HiddenLine);await HiddenDesktop.Settle(50);
            viewport.SetDisplayMode(CadDisplayMode.Shaded);await HiddenDesktop.Settle(80);
            int changed=Different(shaded.Pixels,Picture(host).Pixels);
            Assert.True(changed<shaded.Pixels.Length/500,$"{changed} pixels differ from the first shaded picture.");
            // A body shown while the display is on takes it too.
            viewport.SetDisplayMode(CadDisplayMode.HiddenLine);viewport.SetScene(scene with{Items=[]});viewport.SetScene(scene);await HiddenDesktop.Settle(80);
            var again=Picture(host);Assert.True(Near(again.Pixels[face.Y*again.Width+face.X],Dark));Assert.True(again.Pixels.Count(Bright)>300);
            if(Environment.GetEnvironmentVariable("CADORYX_VIEW_SCREENSHOTS") is {Length:>0} folder)
                viewport.SaveScreenshot(Path.Combine(folder,"hidden-line.png"));
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    [ViewportFact]
    public Task AZoomWindowFramesWhatWasDraggedAndTheStepsZoomTurnAndLookFromTheCorners()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Zoom window"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=800,Height=600,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            var (w,h)=Size(host);var before=viewport.CaptureCamera();
            int selections=0;viewport.SelectionChanged+=(_,_)=>selections++;
            var targets=new List<CadCamera>();viewport.ZoomWindowCompleted+=(_,target)=>targets.Add(target);

            // Armed, a click is not a window: nothing zooms, nothing is selected, it stays armed.
            viewport.BeginZoomWindow();Assert.True(viewport.IsZoomWindowPending);
            await Click(host,w/2,h/2);Assert.Empty(targets);Assert.Equal(0,selections);Assert.True(viewport.IsZoomWindowPending);

            // A window a quarter of the view wide and high, below and to the right of the centre.
            (int X,int Y) from=(w/2,h/2),to=(w/2+w/4,h/2+h/4);
            SendMessageW(host.Handle,0x201,1,At(from.X,from.Y));await HiddenDesktop.Settle(20);
            SendMessageW(host.Handle,0x200,1,At((from.X+to.X)/2,(from.Y+to.Y)/2));await HiddenDesktop.Settle(20);
            Assert.True(viewport.HasSelectionRectangle,"The dragged window is not drawn.");
            SendMessageW(host.Handle,0x200,1,At(to.X,to.Y));await HiddenDesktop.Settle(20);
            SendMessageW(host.Handle,0x202,0,At(to.X,to.Y));await HiddenDesktop.Settle(50);
            Assert.False(viewport.HasSelectionRectangle);Assert.False(viewport.IsZoomWindowPending);Assert.Equal(0,selections);
            var target=Assert.Single(targets);
            // The view did not move by itself (the pane animates to the target); the target is four times closer about the window's middle.
            Assert.Equal(before,viewport.CaptureCamera());
            Assert.Equal(before.Scale/4,target.Scale,6);
            viewport.RestoreCamera(target);viewport.Redraw();await HiddenDesktop.Settle(50);
            // What was in the middle of the window is now in the middle of the view.
            viewport.RestoreCamera(before);var middle=(X:(from.X+to.X)/2,Y:(from.Y+to.Y)/2);
            var probe=before.Target+(target.Target-before.Target);var seen=viewport.WorldToScreen(probe);
            Assert.True(Math.Abs(seen.X-middle.X)<=2&&Math.Abs(seen.Y-middle.Y)<=2,$"The window's middle {middle} is the target seen at {seen}.");
            viewport.RestoreCamera(target);var centred=viewport.WorldToScreen(probe);
            Assert.True(Math.Abs(centred.X-w/2)<=2&&Math.Abs(centred.Y-h/2)<=2,$"After the zoom the window's middle is at {centred} of {w}×{h}.");
            viewport.RestoreCamera(before);viewport.Redraw();await HiddenDesktop.Settle(30);

            // Ended without a drag, the next drag selects as it always did.
            viewport.BeginZoomWindow();Assert.True(viewport.CancelZoomWindow());Assert.False(viewport.CancelZoomWindow());
            await Drag(host,(4,4),(w-4,h-4));Assert.Single(targets);Assert.Equal(1,selections);

            // The steps: closer by a quarter, and a turn of 15° that keeps the distance.
            Assert.Equal(before.Scale/1.25,viewport.CaptureZoomTarget(1.25).Scale,9);
            var turned=viewport.CaptureOrbitTarget(15,0);
            Assert.Equal((before.Eye-before.Target).Length,(turned.Eye-turned.Target).Length,6);
            double angle=Math.Acos(Math.Clamp((turned.Eye-turned.Target).Normalized().Dot((before.Eye-before.Target).Normalized()),-1,1))*180/Math.PI;
            Assert.InRange(angle,5,15.01);

            // The four upper corners: from the front (−Y) or the back, from the right (+X) or the left, always from above.
            foreach(var (corner,x,y) in new[]{(CadProjection.Axonometric,1,-1),(CadProjection.AxonometricFrontLeft,-1,-1),
                (CadProjection.AxonometricBackRight,1,1),(CadProjection.AxonometricBackLeft,-1,1)})
            {
                var eye=viewport.CaptureProjectionTarget(corner);var back=(eye.Eye-eye.Target).Normalized();
                Assert.True(Math.Sign(back.X)==x&&Math.Sign(back.Y)==y&&back.Z>0.3,$"{corner} looks from {back}.");
                viewport.SetProjection(corner);var shown=viewport.CaptureCamera();
                Assert.True(((shown.Eye-shown.Target).Normalized()-back).Length<1e-6,$"{corner} is set to another direction than its target.");
            }

            // The projection switch keeps the camera where it is.
            viewport.SetProjection(CadProjection.Axonometric);viewport.FitAll();var parallel=viewport.CaptureCamera();Assert.False(parallel.Perspective);
            viewport.SetPerspective(true);var perspective=viewport.CaptureCamera();Assert.True(perspective.Perspective);
            Assert.True((perspective.Target-parallel.Target).Length<1e-6);
            viewport.SetPerspective(false);Assert.False(viewport.CaptureCamera().Perspective);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>The view tab's new buttons and the view keys in the main window, each to the end of the camera's move.</summary>
    [ViewportFact]
    public Task TheViewTabAndTheViewKeysZoomTurnSwitchTheProjectionAndTakeAPicture()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        var pane=Tree(window).OfType<ViewportPane>().First();
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        document.FitView();await Still();
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var click=typeof(ButtonBase).GetMethod("OnClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        ButtonBase Control(string id)=>Tree(ribbon).OfType<ButtonBase>().Single(b=>AutomationProperties.GetAutomationId(b)==id);
        async Task Press(string id){var control=Control(id);Assert.True(control.IsEnabled,id);click.Invoke(control,null);await Still();}
        async Task Key(int key){SendMessageW(host.Handle,0x100,key,0);SendMessageW(host.Handle,0x101,key,0);await Still();}
        Vector3d Back(){var c=viewport.CaptureCamera();return (c.Eye-c.Target).Normalized();}

        // Zoom in and out by the command and by the keypad's plus and minus (2026-12-06: the ribbon has no buttons for it any more).
        double scale=viewport.CaptureCamera().Scale;
        Assert.DoesNotContain(Tree(ribbon).OfType<ButtonBase>(),b=>AutomationProperties.GetAutomationId(b) is "ZoomInButton" or "ZoomOutButton");
        main.ZoomViewCommand.Execute("In");await Still();Assert.Equal(scale/MainWindowViewModel.ViewZoomStep,viewport.CaptureCamera().Scale,6);
        main.ZoomViewCommand.Execute("Out");await Still();Assert.Equal(scale,viewport.CaptureCamera().Scale,6);
        await Key(0x6B);Assert.Equal(scale/MainWindowViewModel.ViewZoomStep,viewport.CaptureCamera().Scale,6);
        await Key(0x6D);Assert.Equal(scale,viewport.CaptureCamera().Scale,6);
        // Two steps asked for while the view still moves zoom two steps.
        main.ZoomViewCommand.Execute("In");main.ZoomViewCommand.Execute("In");await Still();
        Assert.Equal(scale/MainWindowViewModel.ViewZoomStep/MainWindowViewModel.ViewZoomStep,viewport.CaptureCamera().Scale,6);
        document.FitView();await Still();

        // The projection switch and the keypad's 5; the switch shows what the view shows.
        var projection=(CheckBox)Control("PerspectiveToggle");Assert.False(projection.IsChecked);Assert.False(viewport.CaptureCamera().Perspective);
        await Press("PerspectiveToggle");Assert.True(document.IsPerspective);Assert.True(viewport.CaptureCamera().Perspective);Assert.True(projection.IsChecked);
        await Key(0x65);Assert.False(document.IsPerspective);Assert.False(viewport.CaptureCamera().Perspective);Assert.False(projection.IsChecked);

        // The display modes: the hidden line toggle, and 1 to 4 on the main row.
        await Press("DisplayHiddenLine");Assert.Equal(CadDisplayMode.HiddenLine,document.CurrentDisplayMode);Assert.True(((CheckBox)Control("DisplayHiddenLine")).IsChecked);
        foreach(var (key,mode) in new[]{(0x32,CadDisplayMode.Wireframe),(0x34,CadDisplayMode.XRay),(0x33,CadDisplayMode.HiddenLine),(0x31,CadDisplayMode.Shaded)})
        {await Key(key);Assert.Equal(mode,document.CurrentDisplayMode);}

        // The keypad's views: 1 front, 3 right, 7 top, 0 axonometric; 6 and 8 turn by a step.
        await Key(0x61);Assert.True((Back()-new Vector3d(0,-1,0)).Length<1e-6,$"Keypad 1 looks from {Back()}.");
        await Key(0x66);var right=Back();Assert.Equal(Math.Sin(ViewportPane.OrbitStepDegrees*Math.PI/180),right.X,6);Assert.Equal(0,right.Z,6);
        await Key(0x64);Assert.True((Back()-new Vector3d(0,-1,0)).Length<1e-6);
        await Key(0x68);Assert.Equal(Math.Sin(ViewportPane.OrbitStepDegrees*Math.PI/180),Back().Z,6);
        await Key(0x62);Assert.Equal(0,Back().Z,6);
        await Key(0x63);Assert.True((Back()-new Vector3d(1,0,0)).Length<1e-6,$"Keypad 3 looks from {Back()}.");
        await Key(0x67);Assert.True((Back()-new Vector3d(0,0,1)).Length<1e-6,$"Keypad 7 looks from {Back()}.");
        // With Ctrl the opposite sides (a key message cannot carry Ctrl, so the pane is given the key as the viewport reports it).
        foreach(var (key,from) in new[]{(0x61,new Vector3d(0,1,0)),(0x63,new Vector3d(-1,0,0)),(0x67,new Vector3d(0,0,-1))})
        {Assert.True(pane.RunViewKey(new(key,2)));await Still();Assert.True((Back()-from).Length<1e-6,$"Ctrl+keypad {key-0x60} looks from {Back()}.");}
        // Shift or Alt with a view key is not a view key.
        Assert.False(pane.RunViewKey(new(0x61,1)));Assert.False(pane.RunViewKey(new(0x65,4)));Assert.False(pane.RunViewKey(new(0x41,0)));
        await Key(0x60);var corner=Back();Assert.True(corner.X>0.3&&corner.Y< -0.3&&corner.Z>0.3,$"Keypad 0 looks from {corner}.");
        // Home fits all after a zoom.
        await Key(0x24);double fitted=viewport.CaptureCamera().Scale;
        await Key(0x6B);Assert.Equal(fitted/MainWindowViewModel.ViewZoomStep,viewport.CaptureCamera().Scale,6);
        await Key(0x24);Assert.Equal(fitted,viewport.CaptureCamera().Scale,6);

        // The zoom window: the button arms it and says how; a drag in the view zooms; the selection is not touched.
        document.SelectAllBodies();await HiddenDesktop.Settle(80);Assert.Single(document.Selection.Items);
        await Press("ZoomWindowButton");
        Assert.True(document.IsZoomWindowPending);Assert.True(viewport.IsZoomWindowPending);Assert.Equal(Strings.ZoomWindowHint,main.StatusText);
        var (w,h)=Size(host);double wide=viewport.CaptureCamera().Scale;
        await Drag(host,(w/2-w/8,h/2-h/8),(w/2+w/8,h/2+h/8));await Still();
        Assert.False(document.IsZoomWindowPending);Assert.False(viewport.IsZoomWindowPending);
        // A window a quarter of the view wide and high: four times closer.
        Assert.InRange(wide/viewport.CaptureCamera().Scale,3.9,4.1);Assert.Single(document.Selection.Items);
        // Esc with the zoom window armed ends only that; the next Esc clears the selection as before.
        await Press("ZoomWindowButton");Assert.True(viewport.IsZoomWindowPending);
        await Key(27);Assert.False(document.IsZoomWindowPending);Assert.False(viewport.IsZoomWindowPending);
        Assert.Equal(Strings.ZoomWindowCanceled,main.StatusText);Assert.Single(document.Selection.Items);
        await Key(27);Assert.Empty(document.Selection.Items);
        // The button again cancels too.
        await Press("ZoomWindowButton");await Press("ZoomWindowButton");Assert.False(viewport.IsZoomWindowPending);

        // A picture of the view: the file has the view's size and shows the model without the view cube; the cube is back afterwards.
        document.FitView();await Still();
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-view-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            Assert.True(document.SaveViewImage(path));
            using(var stream=File.OpenRead(path))
            {
                var image=System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Assert.Equal((w,h),(image.PixelWidth,image.PixelHeight));
            }
        }
        finally{File.Delete(path);}
        Assert.Contains(Enumerable.Range(0,19).SelectMany(i=>Enumerable.Range(0,19).Select(j=>(X:w-190+i*10,Y:j*10))),p=>viewport.HitViewCubeControl(p.X,p.Y) is not null);
        // Copied: the same picture goes to the clipboard (here to the test, which leaves the user's clipboard alone).
        var clipboard=ViewportPane.SetClipboardImage;System.Windows.Media.Imaging.BitmapSource? copied=null;
        ViewportPane.SetClipboardImage=image=>copied=image;
        try{Assert.True(document.CopyViewImage());}
        finally{ViewportPane.SetClipboardImage=clipboard;}
        Assert.NotNull(copied);Assert.Equal((w,h),(copied!.PixelWidth,copied.PixelHeight));

        // On paper (2026-12-05, FreeCAD's "Export PDF" and "Print"): the view as it is drawn but on white, as the page is.
        string folder=Directory.CreateTempSubdirectory("cadoryx-paper-").FullName;
        var printing=ViewportPane.PrintPicture;
        try
        {
            // How the view looks before: its own background at the top left corner, which is not white.
            (byte R,byte G,byte B) Corner(System.Windows.Media.Imaging.BitmapSource image)
            {
                var pixel=new byte[4];new System.Windows.Media.Imaging.FormatConvertedBitmap(image,System.Windows.Media.PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(2,2,1,1),pixel,4,0);
                return(pixel[2],pixel[1],pixel[0]);
            }
            System.Windows.Media.Imaging.BitmapSource Load(string file)
            {
                using var stream=File.OpenRead(file);
                return System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            }
            string plain=Path.Combine(folder,"before.png");Assert.True(document.SaveViewImage(plain));
            var own=Corner(Load(plain));Assert.NotEqual(((byte)255,(byte)255,(byte)255),own);

            // The PDF: one A4 page lying as the view does, with the picture in the view's size.
            string pdfPath=Path.Combine(folder,"view.pdf");
            Assert.True(document.SaveViewPdf(pdfPath));
            using(var pdf=PdfSharp.Pdf.IO.PdfReader.Open(pdfPath,PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
            {
                var page=Assert.Single(pdf.Pages.Cast<PdfSharp.Pdf.PdfPage>());
                Assert.Equal(w>h?(297d,210d):(210d,297d),(Math.Round(page.Width.Millimeter),Math.Round(page.Height.Millimeter)));
                Assert.Equal(document.Title,pdf.Info.Title);
            }
            string content=System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdfPath));
            Assert.Matches($@"/Width\s+{w}\b",content);Assert.Matches($@"/Height\s+{h}\b",content);
            // The picture taken for it is not left in the temporary folder's place of the PDF.
            Assert.Equal(new[]{"before.png","view.pdf"},Directory.GetFiles(folder).Select(Path.GetFileName).Order());

            // Printing: the picture handed to the printer is the view's size, on white, without the view cube; the job has the document's name.
            System.Windows.Media.Imaging.BitmapSource? sent=null;string? job=null;Window? owner=null;
            ViewportPane.PrintPicture=(window,image,title)=>{owner=window;sent=image;job=title;return "Test printer";};
            Assert.Equal((true,"Test printer"),document.PrintView());
            Assert.NotNull(sent);Assert.Equal((w,h),(sent!.PixelWidth,sent.PixelHeight));Assert.Equal(document.Title,job);Assert.Same(Window.GetWindow(pane),owner);
            Assert.Equal(((byte)255,(byte)255,(byte)255),Corner(sent));
            // Given up in the printer dialog: nothing printed, and it is said so.
            ViewportPane.PrintPicture=(_,_,_)=>null;
            main.PrintViewCommand.Execute(null);Assert.Equal(Strings.ViewPrintCanceled,main.StatusText);
            // A printer that fails is the printer's failure: reported, and the view goes on.
            ViewportPane.PrintPicture=(_,_,_)=>throw new InvalidOperationException("The printer is offline.");
            Assert.Throws<InvalidOperationException>(()=>document.PrintView());
            // A PDF that cannot be written (the path is a folder): thrown to the one who asked, the view goes on.
            Assert.ThrowsAny<Exception>(()=>document.SaveViewPdf(folder));
            Assert.NotNull(host.Viewport);

            // Afterwards the view has its own background again, and the view cube.
            await Still();
            string after=Path.Combine(folder,"after.png");Assert.True(document.SaveViewImage(after));
            Assert.Equal(own,Corner(Load(after)));
            Assert.Contains(Enumerable.Range(0,19).SelectMany(i=>Enumerable.Range(0,19).Select(j=>(X:w-190+i*10,Y:j*10))),p=>viewport.HitViewCubeControl(p.X,p.Y) is not null);

            // The page that goes to the printer: the picture as large as the printable area lets it be, in the middle, on white.
            var paper=new Size(1122.5,793.7);var printable=new Rect(20,20,1082.5,753.7);
            var printed=Cadoryx.wpf.Controls.ViewPrintDocument.Create(sent,paper,printable);
            var fixedPage=Assert.Single(printed.Pages).GetPageRoot(false);
            Assert.Equal((paper.Width,paper.Height),(fixedPage.Width,fixedPage.Height));Assert.Same(System.Windows.Media.Brushes.White,fixedPage.Background);
            var shown=Assert.IsType<System.Windows.Controls.Image>(Assert.Single(fixedPage.Children));
            Assert.Same(sent,shown.Source);
            double left=System.Windows.Documents.FixedPage.GetLeft(shown),top=System.Windows.Documents.FixedPage.GetTop(shown);
            Assert.Equal((double)w/h,shown.Width/shown.Height,6);
            Assert.True(left>=printable.Left-1e-6&&top>=printable.Top-1e-6&&left+shown.Width<=printable.Right+1e-6&&top+shown.Height<=printable.Bottom+1e-6);
            Assert.True(Math.Abs(shown.Width-printable.Width)<1e-6||Math.Abs(shown.Height-printable.Height)<1e-6);
            Assert.Equal(printable.Left+printable.Width/2,left+shown.Width/2,6);Assert.Equal(printable.Top+printable.Height/2,top+shown.Height/2,6);
            // A printer that does not say where it prints: a margin is kept.
            var unknown=Assert.IsType<System.Windows.Controls.Image>(Assert.Single(Assert.Single(Cadoryx.wpf.Controls.ViewPrintDocument.Create(sent,paper,Rect.Empty).Pages).GetPageRoot(false).Children));
            Assert.True(System.Windows.Documents.FixedPage.GetLeft(unknown)>=37&&System.Windows.Documents.FixedPage.GetTop(unknown)>=37);
        }
        finally{ViewportPane.PrintPicture=printing;try{Directory.Delete(folder,true);}catch(IOException){}}
    });
}
