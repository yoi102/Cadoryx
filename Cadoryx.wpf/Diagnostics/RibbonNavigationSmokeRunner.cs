using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadoryx.Editor;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;

namespace Cadoryx.wpf.Diagnostics;

internal static class RibbonNavigationSmokeRunner
{
    internal static async Task RunAsync(MainWindow window,MainWindowViewModel workspace,string output,OcctViewportHost[] hosts)
    {
        var doc=workspace.ActiveDocument!;var state=doc.Session.Snapshot.StateId;
        var ribbon=Find<MainRibbonView>(window).Single();var panes=Find<ViewportPane>(window).ToArray();
        var primary=hosts[0].Viewport!;var secondary=hosts[1].Viewport!;
        var saved=primary.CaptureCamera();var savedSecond=secondary.CaptureCamera();var selection=doc.Selection.Items;
        var item=doc.Scene.Items.First();doc.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)]);
        await Idle();
        Require(ribbon.FocusButton.Command==doc.Review.FocusCommand&&ribbon.FitButton.Command==workspace.FitViewCommand,"Ribbon navigation binding");
        var focus=primary.CaptureFocusTarget(SceneEnvelope.Measure([item])!.Value);
        var start=focus with{Scale=focus.Scale*3};primary.RestoreCamera(start);doc.Review.ActivePane=0;
        await IntermediateFrame(panes[0],()=>{ribbon.FocusButton.Command.Execute(null);Same(start,primary.CaptureCamera(),"Focus must not jump before first animation frame");},focus.Scale,start.Scale,"Scale-only focus animation",output);
        await AnimationDone(panes);Same(focus,primary.CaptureCamera(),"Focus final camera");
        var fit=primary.CaptureFitTarget();start=fit with{Scale=fit.Scale*3};primary.RestoreCamera(start);
        await IntermediateFrame(panes[0],()=>{ribbon.FitButton.Command.Execute(null);Same(start,primary.CaptureCamera(),"Fit must not present destination before animation");},fit.Scale,start.Scale,"Fit intermediate frame",output);
        var interrupted=primary.CaptureCamera();ribbon.FocusButton.Command.Execute(null);
        Same(interrupted,primary.CaptureCamera(),"Retarget starts at current frame");await AnimationDone(panes);
        Same(primary.CaptureFocusTarget(SceneEnvelope.Measure([item])!.Value),primary.CaptureCamera(),"Retarget completion");
        primary.RestoreCamera(start);await IntermediateFrame(panes[0],()=>ribbon.FitButton.Command.Execute(null),fit.Scale,start.Scale,"Fit before wheel cancellation",output);
        primary.MouseWheel(120,150,150,0);var navigated=primary.CaptureCamera();await Task.Delay(380);
        Same(navigated,primary.CaptureCamera(),"Wheel cancels animation");

        var menu=panes[0].ReviewMenu;var camera=primary.CaptureCamera();
        int contextRequests=0;
        hosts[0].ContextMenuRequested+=(_,_)=>contextRequests++;
        SendMessage(hosts[0].Handle,0x204,2,Point(100,100));Require(!menu.IsOpen,"No menu on right down");
        SendMessage(hosts[0].Handle,0x200,2,Point(101,101));Same(camera,primary.CaptureCamera(),"Click jitter does not navigate");
        SendMessage(hosts[0].Handle,0x205,0,Point(101,101));await Idle();Require(menu.IsOpen,$"Right up opens menu (requests {contextRequests}, capture {GetCapture()==hosts[0].Handle}, pointer {primary.HasPointerCapture})");
        Require(GetCapture()!=hosts[0].Handle,"Native capture released before menu");
        var isolate=menu.Items.OfType<MenuItem>().Single(item=>item.Command==doc.Review.IsolateCommand);
        var hide=menu.Items.OfType<MenuItem>().Single(item=>item.Command==doc.Review.HideCommand);
        var show=menu.Items.OfType<MenuItem>().Single(item=>item.Command==doc.Review.ShowAllCommand);
        Require(isolate.Command==doc.Review.IsolateCommand&&hide.Command==doc.Review.HideCommand&&show.Command==doc.Review.ShowAllCommand,"Menu commands bind current document");
        Capture(menu,Path.Combine(output,"viewport-context-menu.png"));
        isolate.Command.Execute(null);menu.IsOpen=false;await Idle();Require(primary.VisibleBodyCount==1,"Menu isolation");
        show.Command.Execute(null);hide.Command.Execute(null);await Idle();Require(primary.VisibleBodyCount==doc.Scene.Items.Length-1,"Menu temporary hiding");
        show.Command.Execute(null);await Idle();Require(primary.VisibleBodyCount==doc.Scene.Items.Length,"Menu restore");
        SendMessage(hosts[0].Handle,0x204,2,Point(100,100));
        SendMessage(hosts[0].Handle,0x200,2,Point(140,125));SendMessage(hosts[0].Handle,0x200,2,Point(100,100));
        SendMessage(hosts[0].Handle,0x205,0,Point(100,100));await Idle();Require(!menu.IsOpen,"Drag returning to origin must not open menu");
        SendMessage(hosts[0].Handle,0x204,2,Point(100,100));SetCapture(new WindowInteropHelper(window).Handle);
        SendMessage(hosts[0].Handle,0x205,0,Point(100,100));ReleaseCapture();await Idle();Require(!menu.IsOpen,"Capture loss suppresses late menu");
        SendMessage(hosts[0].Handle,0x204,2,Point(100,100));SendMessage(hosts[0].Handle,0x100,27,0);
        SendMessage(hosts[0].Handle,0x205,0,Point(100,100));await Idle();Require(!menu.IsOpen,"Escape suppresses menu");
        doc.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)]);

        SendMessage(hosts[1].Handle,0x204,2,Point(100,100));SendMessage(hosts[1].Handle,0x205,0,Point(100,100));await Idle();
        Require(panes[1].ReviewMenu.IsOpen&&doc.Review.ActivePane==1,"Secondary right click activates its pane");panes[1].ReviewMenu.IsOpen=false;
        camera=primary.CaptureCamera();var secondFit=secondary.CaptureFitTarget();secondary.RestoreCamera(secondFit with{Scale=secondFit.Scale*3});
        ribbon.FitButton.Command.Execute(null);await AnimationDone(panes);Same(camera,primary.CaptureCamera(),"Ribbon leaves inactive camera unchanged");Same(secondFit,secondary.CaptureCamera(),"Ribbon fits active second pane");
        Capture(ribbon,Path.Combine(output,"ribbon-view.png"));
        for(int tab=0;tab<3;tab++){ribbon.RibbonTabs.SelectedIndex=tab;await Idle();Capture(ribbon,Path.Combine(output,$"ribbon-tab-{tab}.png"));}
        ribbon.ViewTab.IsSelected=true;await Idle();
        doc.Review.ActivePane=0;primary.RestoreCamera(saved);secondary.RestoreCamera(savedSecond);doc.Selection.Replace(selection);
        Require(doc.Session.Snapshot.StateId==state,"Navigation and transient visibility preserve document");
        await File.WriteAllTextAsync(Path.Combine(output,"ribbon-navigation-result.txt"),"PASS: Ribbon routing, scale-only focus and fit intermediate frames, no initial jump, retarget and wheel cancellation, right-up menu, click jitter, drag return, capture loss, Escape, isolate/hide/show, active secondary pane, no document mutation.");
    }
    private static void Between(double value,double a,double b,string message)=>Require(value>Math.Min(a,b)+1e-5&&value<Math.Max(a,b)-1e-5,message);
    private static async Task IntermediateFrame(ViewportPane pane,Action begin,double a,double b,string label,string output)
    {
        var completion=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock=System.Diagnostics.Stopwatch.StartNew();var samples=new List<(double Ms,double Scale)>();
        void Observe(CadCamera camera)
        {
            samples.Add((clock.Elapsed.TotalMilliseconds,camera.Scale));
            if(camera.Scale>Math.Min(a,b)+1e-5&&camera.Scale<Math.Max(a,b)-1e-5)completion.TrySetResult(camera.Scale);
        }
        pane.AnimationFramePresented+=Observe;
        try{begin();Between(await completion.Task.WaitAsync(TimeSpan.FromSeconds(2)),a,b,label);}
        finally
        {
            pane.AnimationFramePresented-=Observe;
            await File.AppendAllTextAsync(Path.Combine(output,"animation-frames.jsonl"),System.Text.Json.JsonSerializer.Serialize(new{label,start=a,end=b,
                frames=samples.Select(s=>new{elapsedMs=s.Ms,scale=s.Scale}).ToArray()})+Environment.NewLine);
        }
    }
    private static void Same(CadCamera a,CadCamera b,string message)=>Require((a.Eye-b.Eye).Length<1e-5&&(a.Target-b.Target).Length<1e-5&&(a.Up-b.Up).Length<1e-5&&Math.Abs(a.Scale-b.Scale)<1e-5,$"{message}: eye delta={(a.Eye-b.Eye).Length}, target delta={(a.Target-b.Target).Length}, scale={a.Scale}/{b.Scale}");
    private static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    // The animation lasts 320 ms of wall time but ends on the next 16 ms frame after that; with two native views redrawing on a real
    // graphics card a frame can come late, so a fixed wait of 360-380 ms sometimes compared a camera still in flight. Wait for the end.
    private static async Task AnimationDone(IReadOnlyList<ViewportPane> panes)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(panes.Any(p=>p.IsCameraAnimationActive)&&clock.ElapsedMilliseconds<3000)await Task.Delay(16);
        Require(!panes.Any(p=>p.IsCameraAnimationActive),"Camera animation did not finish within 3 s");
    }
    private static async Task Idle([System.Runtime.CompilerServices.CallerFilePath] string file="",[System.Runtime.CompilerServices.CallerLineNumber] int line=0){await SmokeIdle.WaitAt(file,line);await Task.Delay(100);}
    private static void Capture(FrameworkElement element,string path)
    {
        var bitmap=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(element);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(path);encoder.Save(stream);
    }
    private static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static nint Point(int x,int y)=>(nint)((y<<16)|(x&65535));
    [DllImport("user32.dll")]private static extern nint SendMessage(nint window,uint message,nuint w,nint l);
    [DllImport("user32.dll")]private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")]private static extern nint GetCapture();
    [DllImport("user32.dll")]private static extern bool ReleaseCapture();
}
