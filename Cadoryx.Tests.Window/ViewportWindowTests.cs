using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// The windows that hold the native 3D viewport, and the main window, drawn with software OpenGL. The mouse is window messages sent to the viewport's own
/// window: the user's mouse and keyboard are not involved.
/// </summary>
public sealed partial class EditorWindowTests
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")] private static extern nint SendMessageCore(nint window,uint message,nint w,nint l);
    /// <summary>A message to a window of the tests, sent while no key is down (<see cref="HiddenDesktop.ReleaseKeys"/>).</summary>
    private static nint SendMessageW(nint window,uint message,nint w,nint l){HiddenDesktop.ReleaseKeys();return SendMessageCore(window,message,w,l);}
    private static nint At(int x,int y)=>(y<<16)|(x&0xFFFF);
    private static async Task Move(OcctViewportHost host,int x,int y,int buttons=0){SendMessageW(host.Handle,0x200,buttons,At(x,y));await HiddenDesktop.Settle(20);}
    private static async Task Click(OcctViewportHost host,int x,int y)
    {
        await Move(host,x,y);SendMessageW(host.Handle,0x201,1,At(x,y));SendMessageW(host.Handle,0x202,0,At(x,y));await HiddenDesktop.Settle(50);
    }
    private static (int Width,int Height) Size(OcctViewportHost host)
    {var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(host);return((int)(host.ActualWidth*dpi.DpiScaleX),(int)(host.ActualHeight*dpi.DpiScaleY));}
    /// <summary>The colours of the picture of a viewport, row by row.</summary>
    private static (int Width,int Height,int[] Pixels) Picture(OcctViewportHost host)
    {
        var path=Path.Combine(Path.GetTempPath(),"cadoryx-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            host.Viewport!.SaveScreenshot(path);using var stream=File.OpenRead(path);
            var image=new FormatConvertedBitmap(BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad),System.Windows.Media.PixelFormats.Bgra32,null,0);
            var pixels=new int[image.PixelWidth*image.PixelHeight];image.CopyPixels(pixels,image.PixelWidth*4,0);return(image.PixelWidth,image.PixelHeight,pixels);
        }
        finally{File.Delete(path);}
    }
    private static int Different(int[] a,int[] b)=>a.Zip(b).Count(p=>p.First!=p.Second);
    private static async Task<OcctViewportHost> Ready(Window window,OcctViewportHost? host=null)
    {
        for(int i=0;i<200&&(host??=Tree(window).OfType<OcctViewportHost>().FirstOrDefault())?.Viewport is null;i++)await Task.Delay(25);
        Assert.NotNull(host?.Viewport);await HiddenDesktop.Settle(50);return host!;
    }

    /// <summary>
    /// A key the user holds on their own desktop does not reach the tests (2026-12-16). With one down in the key state of their thread every click
    /// was a Shift+click or a Ctrl+click and Enter and Esc were not the editors'.
    /// </summary>
    [Fact]
    public Task AKeyHeldByTheUserIsLetGoBeforeTheTestsInput()=>desktop.Run(async ()=>
    {
        foreach(var (held,keys) in new[]{(ModifierKeys.Shift,new[]{0x10,0xA0}),(ModifierKeys.Control,[0x11,0xA2]),(ModifierKeys.Alt,[0x12,0xA4])})
        {
            HiddenDesktop.ReleaseKeys();HiddenDesktop.HoldKeys(keys);Assert.Equal(held,Keyboard.Modifiers);
            await HiddenDesktop.Settle();Assert.Equal(ModifierKeys.None,Keyboard.Modifiers);
            HiddenDesktop.HoldKeys(keys);SendMessageW(0,0,0,0);Assert.Equal(ModifierKeys.None,Keyboard.Modifiers);
        }
    });

    [ViewportFact]
    public Task TheViewportDrawsPicksTurnsZoomsAndResizes()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Viewport"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;var empty=Picture(host);
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);Assert.Equal(1,viewport.VisibleBodyCount);
            var shown=Picture(host);Assert.Equal((empty.Width,empty.Height),(shown.Width,shown.Height));
            // The body fills a good part of the picture, and its middle.
            Assert.True(Different(empty.Pixels,shown.Pixels)>shown.Pixels.Length/10);int middle=shown.Height/2*shown.Width+shown.Width/2;Assert.NotEqual(empty.Pixels[middle],shown.Pixels[middle]);
            IReadOnlyList<SceneItem> picked=[];viewport.SelectionChanged+=(_,items)=>picked=items;var (w,h)=Size(host);
            await Click(host,w/2,h/2);Assert.Single(picked);await Click(host,4,h/2);Assert.Empty(picked);
            // The wheel zooms, dragging with the middle button moves the picture.
            SendMessageW(host.Handle,0x20A,120<<16,At(w/2,h/2));await HiddenDesktop.Settle(50);var zoomed=Picture(host);Assert.True(Different(shown.Pixels,zoomed.Pixels)>200);
            SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));await Move(host,w/2+60,h/2+30,0x10);SendMessageW(host.Handle,0x208,0,At(w/2+60,h/2+30));await HiddenDesktop.Settle(50);
            Assert.True(Different(zoomed.Pixels,Picture(host).Pixels)>200);
            foreach(var mode in Enum.GetValues<CadDisplayMode>())viewport.SetDisplayMode(mode);foreach(var view in Enum.GetValues<CadProjection>())viewport.SetProjection(view);
            window.Width=800;window.Height=600;await HiddenDesktop.Settle(100);var larger=Picture(host);Assert.True(larger.Width>shown.Width&&larger.Height>shown.Height);
            viewport.SetScene(scene with{Items=[]});await HiddenDesktop.Settle(50);Assert.Equal(0,viewport.VisibleBodyCount);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);Assert.Null(host.Viewport);
    });

    /// <summary>
    /// The move/rotate gizmo turns with the part while its ring is dragged, and a gizmo made for a turned part starts on
    /// the part&apos;s own axes (before 2026-11-26 it always stayed on the world axes).
    /// </summary>
    [ViewportFact]
    public Task TheMoveGizmoTurnsWithARotationAndStartsOnATurnedPartsAxes()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Gizmo"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.Redraw();
            static Vector3d V(Cadoryx.Rendering.Occt.ViewerXyz v)=>new(v.X,v.Y,v.Z);
            var start=viewport.OccurrenceGizmoState!.Position;
            Assert.True((V(start.XDirection)-new Vector3d(1,0,0)).Length<1e-12&&(V(start.Direction)-new Vector3d(0,0,1)).Length<1e-12);

            // Find the knob of the ring that turns about Z, press it and drag it a quarter of the way round the center.
            var center=viewport.WorldToScreen(V(start.Origin));
            var ring=new Cadoryx.Rendering.Occt.TransformGizmoPart(Cadoryx.Rendering.Occt.ViewerManipulatorMode.Rotation,2);
            (int X,int Y)? knob=null;
            for(int dy=-100;dy<=100&&knob is null;dy+=2)for(int dx=-100;dx<=100;dx+=2)
                if(viewport.HitTransformGizmo(center.X+dx,center.Y+dy)==ring){knob=(center.X+dx,center.Y+dy);break;}
            Assert.NotNull(knob);
            viewport.PointerPressed(0,knob.Value.X,knob.Value.Y,0);
            int ax=knob.Value.X-center.X,ay=knob.Value.Y-center.Y;
            var to=(X:center.X-ay,Y:center.Y+ax);
            viewport.PointerMoved(to.X,to.Y,1,0);
            var turning=viewport.OccurrenceGizmoState!.Position;
            Assert.True((V(turning.XDirection)-new Vector3d(1,0,0)).Length>0.5,"The gizmo did not turn while its ring was dragged.");
            Assert.True(Math.Abs(V(turning.Direction).Dot(new Vector3d(0,0,1))-1)<1e-9,"Turning about Z must keep the Z axis.");
            double[]? finished=null;viewport.OccurrenceGizmoFinished+=(_,r)=>finished=r.WorldMatrix;
            viewport.PointerReleased(0,to.X,to.Y,0);
            Assert.NotNull(finished);
            var (turn,_)=Cadoryx.Rendering.Occt.OccurrenceGizmoMath.Decompose(finished!);
            Assert.True((V(turning.XDirection)-turn.Rotation.Rotate(new(1,0,0))).Length<1e-9);

            // Committed as the app does, a gizmo made for the turned part starts on the turned axes.
            var occurrence=Assert.Single(session.Snapshot.EnumerateOccurrences());
            await session.ExecuteAsync(DocumentEdits.MoveOccurrence(occurrence.Path,turn*occurrence.WorldTransform));
            scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);
            item=Assert.Single(scene.Items);
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.Redraw();
            var rebuilt=viewport.OccurrenceGizmoState!.Position;
            Assert.True((V(rebuilt.XDirection)-V(turning.XDirection)).Length<1e-9,"The new gizmo did not take the part orientation.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    [ViewportFact]
    public Task AFaceIsPickedInTheShellWindowAndTheShellIsConfirmed()
    {
        SoftwareOpenGl.Load();
        return Show(async ()=>{var d=await Document((Block,"Block"));return(new FaceFeatureEditorWindow(new(d,Kernel,FaceFeatureKind.Shell)),d);},async (window,document)=>
        {
            var editor=((FaceFeatureEditorWindow)window).Editor;var host=await Ready(window,((FaceFeatureEditorWindow)window).Host);
            editor.SelectedSource=editor.Sources.Single();await HiddenDesktop.Settle(50);host.Viewport!.SetProjection(CadProjection.Top);host.Viewport.FitAll();await HiddenDesktop.Settle(50);
            var (w,h)=Size(host);await Click(host,w/2,h/2);await Until(()=>editor.ClosingFaces.Count==1,()=>editor.Status);
            editor.Thickness=2;await Press(Find<Button>(window,"PreviewButton"));await Until(()=>editor.CanConfirm,()=>editor.Status);
            await Press(Find<Button>(window,"ConfirmButton"));await Until(()=>!window.IsLoaded);
            // Open at the top (the face seen from above): walls of 2 mm and a floor.
            var shell=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is ShellRecipe);Assert.Equal(40*30*20-36*26*18,shell.Result.VolumeMm3,6);
        });
    }
    /// <summary>A wrong icon name compiles and only fails when the window opens.</summary>
    [Fact]
    public void EveryIconNamedInTheXamlExists()
    {
        var root=Path.Combine(Path.GetDirectoryName(SourceFile())!,"..","Cadoryx.wpf");var icons=new System.Text.RegularExpressions.Regex("PackIcon[^>]*?\\bKind=\"(\\w+)\"");
        var wrong=Directory.GetFiles(root,"*.xaml",SearchOption.AllDirectories).Where(f=>!f.Contains("\\obj\\")&&!f.Contains("\\bin\\")).SelectMany(f=>icons.Matches(File.ReadAllText(f)).Select(m=>(File:Path.GetFileName(f),Kind:m.Groups[1].Value)))
            .Where(x=>!Enum.TryParse<MaterialDesignThemes.Wpf.PackIconKind>(x.Kind,out _)).ToArray();
        Assert.Empty(wrong);
    }
    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path="")=>path;

    /// <summary>The large assembly named in CADORYX_LARGE_STEP, shown and turned. Software drawing: the times say nothing about a graphics card.</summary>
    [LargeModelViewportFact]
    public Task ALargeAssemblyIsShownAndTurned()=>desktop.Run(async ()=>
    {
        string source=Environment.GetEnvironmentVariable("CADORYX_LARGE_STEP")!;
        SoftwareOpenGl.Load();var assets=new MemoryAssetStore();var times=new List<string>();var clock=Stopwatch.StartNew();
        void Time(string what){times.Add(FormattableString.Invariant($"{what} {clock.Elapsed.TotalSeconds:0.00} s"));clock.Restart();}
        using var loaded=await Task.Run(()=>Kernel.ImportAsync(source,assets));Time("import");
        var host=new OcctViewportHost(assets);var window=new Window{Width=1280,Height=800,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var scene=CadScene.FromDocument(loaded.Snapshot);clock.Restart();host.Viewport!.SetScene(scene);Time("scene of "+scene.Items.Length);host.Viewport.FitAll();Time("fit");
            foreach(var view in new[]{CadProjection.Front,CadProjection.Top,CadProjection.Axonometric}){host.Viewport.SetProjection(view);host.Viewport.Redraw();Time(view.ToString());}
            var (w,h)=Size(host);await Move(host,w/2,h/2);Time("hover");Assert.Equal(scene.Items.Length,host.Viewport.VisibleBodyCount);
            if(Environment.GetEnvironmentVariable("CADORYX_LARGE_REPORT") is {Length:>0} report)await File.WriteAllLinesAsync(report,times);
        }
        finally{host.Dispose();window.Close();}
    });
    [ViewportFact]
    public Task LocalFeatures(){SoftwareOpenGl.Load();return Show(async ()=>{var d=await Document((Block,"Block"));return(new LocalFeatureWindow(new(d.Session,Kernel)),d);},async (window,_)=>await Ready(window));}
    [ViewportFact]
    public Task Datums(){SoftwareOpenGl.Load();return Show(async ()=>{var d=await Document((Block,"Block"));return(new DatumEditorWindow(new(d,Kernel)),d);},async (window,_)=>await Ready(window));}
    [ViewportFact]
    public Task Contours(){SoftwareOpenGl.Load();return Show(async ()=>{var d=await Document((Block,"Block"));return(new ContourLocalEditorWindow(new(d,Kernel,LocalFeatureOperation.Fillet)),d);},async (window,_)=>await Ready(window));}

    [ViewportFact]
    public async Task TheMainWindowOpensShowsABodySelectsItAndClosesWithoutTouchingTheUsersFiles()
    {
        var root=Directory.CreateTempSubdirectory("cadoryx-user-").FullName;
        static string[] Own()=>new[]{Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData}.Select(f=>Path.Combine(Environment.GetFolderPath(f),"Cadoryx")).Where(Directory.Exists)
            .SelectMany(d=>Directory.GetFiles(d).Concat(Directory.Exists(Path.Combine(d,"Recovery"))?Directory.GetFiles(Path.Combine(d,"Recovery"),"*",SearchOption.AllDirectories):[]))
            .Select(f=>f+"|"+File.GetLastWriteTimeUtc(f).Ticks+"|"+new FileInfo(f).Length).Order().ToArray();
        var before=Own();Environment.SetEnvironmentVariable("CADORYX_USER_DATA",root);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE","memory");
        try
        {
            await desktop.Run(async ()=>
            {
                Assert.True(SoftwareOpenGl.Load());var services=new ServiceCollection();App.ConfigureServices(services);await using var provider=services.BuildServiceProvider();
                Exception? thrown=null;void Unhandled(object s,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){thrown??=e.Exception;e.Handled=true;}
                Application.Current.DispatcherUnhandledException+=Unhandled;
                var window=provider.GetRequiredService<MainWindow>();window.OpensWithDocument=true;var main=(MainWindowViewModel)window.DataContext;
                try
                {
                    Application.Current.MainWindow=window;window.ShowActivated=false;window.Width=1400;window.Height=900;window.Show();await Until(()=>main.ActiveDocument is not null);
                    var document=main.ActiveDocument!;await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
                    var host=await Ready(window);await Until(()=>host.Viewport!.VisibleBodyCount==1);host.Viewport!.FitAll();await HiddenDesktop.Settle(50);
                    var (w,h)=Size(host);await Click(host,w/2,h/2);await Until(()=>document.Selection.Items.Length==1,()=>"Nothing was selected.");
                    Assert.NotEmpty(main.ModelTree.Items);
                    // Clicking and teardown must not make the review menu: made during shutdown it threw and ended the process.
                    Assert.All(Tree(window).OfType<ViewportPane>(),p=>Assert.False(p.ReviewMenuCreated));
                    await document.Session.UndoAsync();await Until(()=>host.Viewport.VisibleBodyCount==0);await document.Session.RedoAsync();await Until(()=>host.Viewport.VisibleBodyCount==1);
                    // A second document gets a viewport of its own; switching back shows the first again.
                    main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2&&main.ActiveDocument!=document);await HiddenDesktop.Settle(100);
                    main.ActiveDocument=document;document.IsActive=true;await Until(()=>Tree(window).OfType<OcctViewportHost>().Any(x=>x.IsVisible&&x.Viewport?.VisibleBodyCount==1));
                    var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(window);
                    var pixels=new int[bitmap.PixelWidth*bitmap.PixelHeight];bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);Assert.True(pixels.Distinct().Count()>100);
                    // Saved, so that closing asks nothing.
                    foreach(var (d,i) in main.Documents.Select((d,i)=>(d,i)).ToArray())await d.Session.SaveAsync(provider.GetRequiredService<Cadoryx.Kernel.Abstractions.IDocumentStorage>(),Path.Combine(root,$"block{i}.cadoryx"));
                    Assert.True(await main.CloseAllAsync());
                }
                finally{window.CloseAfterSmoke();await HiddenDesktop.Settle(100);Application.Current.DispatcherUnhandledException-=Unhandled;}
                Assert.Null(thrown);Assert.Equal(0,OcctViewportHost.LiveCount);Assert.All(Tree(window).OfType<ViewportPane>(),p=>Assert.False(p.ReviewMenuCreated));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("CADORYX_USER_DATA",null);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE",null);
            try{Directory.Delete(root,true);}catch(IOException){}
        }
        Assert.Equal(before,Own());
    }

    /// <summary>
    /// The saved language is applied before the main window is made, so the whole window is in that language. Before
    /// 2026-11-26 the window was built in the system language and switched afterwards: panel titles and messages stayed
    /// in one language while the ribbon and the parameter panel showed the other.
    /// </summary>
    [ViewportFact]
    public async Task TheMainWindowIsInTheSavedLanguageOnlyEvenWhenWindowsUsesAnother()
    {
        var root=Directory.CreateTempSubdirectory("cadoryx-user-").FullName;
        Environment.SetEnvironmentVariable("CADORYX_USER_DATA",root);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE","memory");
        try
        {
            await desktop.Run(async ()=>
            {
                Assert.True(SoftwareOpenGl.Load());var services=new ServiceCollection();App.ConfigureServices(services);await using var provider=services.BuildServiceProvider();
                var culture=provider.GetRequiredService<IApplicationCultureService>();
                culture.ChangeCulture(1033); // Windows in English, as on the machine where this was found.
                var store=provider.GetRequiredService<IApplicationSettingsStore>();var saved=store.Load();saved.General.CultureLcid=2052;store.Save(saved);
                App.ApplySavedCulture(provider);
                var window=provider.GetRequiredService<MainWindow>();window.OpensWithDocument=true;var main=(MainWindowViewModel)window.DataContext;
                try
                {
                    window.ShowActivated=false;window.Width=1400;window.Height=900;window.Show();await Until(()=>main.ActiveDocument is not null);await HiddenDesktop.Settle(200);
                    var texts=Tree(window).OfType<TextBlock>().Where(t=>t.IsVisible).Select(t=>t.Text).Where(t=>t.Length>0).ToHashSet();
                    texts.UnionWith(Tree(window).OfType<ContentControl>().Where(c=>c.IsVisible).Select(c=>c.Content as string).OfType<string>());
                    foreach(var english in new[]{"Home","Modeling parameters","Draw in viewport","Creation target","Session history","Messages"})
                        Assert.DoesNotContain(english,texts);
                    Assert.Contains("属性",texts);Assert.Contains("主页",texts);
                    // The revolve angle and the profile belong to the profile tools only; a box has neither.
                    // By name: the angle sits in a field row whose template is applied only once the row is shown (2026-12-02).
                    var angle=(FrameworkElement)Tree(window).OfType<Cadoryx.wpf.Views.Toolboxes.ModelingToolboxView>().First().FindName("RevolveAngleInput");
                    main.ActiveDocument!.StartTool("Box");await HiddenDesktop.Settle(50);Assert.False(angle.IsVisible);
                    main.ActiveDocument.StartTool("Revolve");await HiddenDesktop.Settle(50);Assert.True(angle.IsVisible);
                    main.ActiveDocument.CancelViewportConstruction();
                }
                finally{window.CloseAfterSmoke();await HiddenDesktop.Settle(100);culture.ChangeCulture(1033);}
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("CADORYX_USER_DATA",null);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE",null);
            try{Directory.Delete(root,true);}catch(IOException){}
        }
    }
}
