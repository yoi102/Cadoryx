using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// The main window shell (2026-11-27): the viewport carries out the saved viewport and interaction settings, Enter keeps a calculated preview,
/// the measure button opens its menu, the selection level waits while drawing, the messages scroll, and a language change reaches the panels.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static double Angle(CadCamera a,CadCamera b)
    {
        var u=(a.Target-a.Eye).Normalized();var v=(b.Target-b.Eye).Normalized();
        return Math.Acos(Math.Clamp(u.Dot(v),-1,1));
    }

    [ViewportFact]
    public Task TheViewerTakesTheOrbitZoomAxesAndProjectionSettings()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Navigation"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();await HiddenDesktop.Settle(50);
            var start=viewport.CaptureCamera();var (w,h)=Size(host);int x=w/2,y=h/2;
            CadCamera Orbit(int dx,int dy)
            {
                viewport.RestoreCamera(start);
                viewport.PointerPressed(2,x,y,0);viewport.PointerMoved(x+dx,y+dy,4,0);viewport.PointerReleased(2,x+dx,y+dy,0);
                return viewport.CaptureCamera();
            }
            double normal=Angle(start,Orbit(40,0));
            viewport.SetNavigation(2,false,false);double faster=Angle(start,Orbit(40,0));
            Assert.True(normal>0.01&&faster>normal*1.6,$"Orbit sensitivity 2 turned {faster} rad against {normal} rad.");
            viewport.SetNavigation(1,false,false);var down=Orbit(0,40);
            viewport.SetNavigation(1,true,false);var inverted=Orbit(0,40);
            Assert.True((down.Eye-start.Eye).Dot(inverted.Eye-start.Eye)<0,"Inverting the vertical orbit did not turn the other way.");
            double Wheel(){viewport.RestoreCamera(start);viewport.MouseWheel(120,x,y,0);return viewport.CaptureCamera().Scale;}
            viewport.SetNavigation(1,false,false);double zoomed=Wheel();
            viewport.SetNavigation(1,false,true);double zoomedInverted=Wheel();
            Assert.True(zoomed<start.Scale&&zoomedInverted>start.Scale,$"Wheel: {start.Scale} -> {zoomed}, inverted -> {zoomedInverted}.");
            Assert.True(viewport.TrihedronVisible);viewport.SetTrihedronVisible(false);Assert.False(viewport.TrihedronVisible);
            viewport.SetPerspective(true);Assert.True(viewport.CaptureCamera().Perspective);viewport.FitAll();viewport.Redraw();
            viewport.SetPerspective(false);Assert.False(viewport.CaptureCamera().Perspective);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// Runs <paramref name="steps"/> in the real main window on temporary user data, with <paramref name="configure"/> applied to the saved settings
    /// and <paramref name="replace"/> to the application's services (a test's own file dialogs, say).
    /// </summary>
    private Task InMainWindow(Action<CadoryxApplicationSettings> configure,Func<MainWindow,MainWindowViewModel,IServiceProvider,Task> steps,
        Action<ServiceCollection>? replace=null)
    {
        var root=Directory.CreateTempSubdirectory("cadoryx-user-").FullName;
        Environment.SetEnvironmentVariable("CADORYX_USER_DATA",root);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE","memory");
        return desktop.Run(async ()=>
        {
            try
            {
                Assert.True(SoftwareOpenGl.Load());var services=new ServiceCollection();App.ConfigureServices(services);replace?.Invoke(services);await using var provider=services.BuildServiceProvider();
                var culture=provider.GetRequiredService<IApplicationCultureService>();
                var store=provider.GetRequiredService<IApplicationSettingsStore>();var saved=store.Load();
                // The tests work on the empty document the window opens with when the start page is off; a test of the start page turns it on.
                saved.General.ShowStartPage=false;configure(saved);store.Save(saved);bool startPage=saved.General.ShowStartPage;
                App.ApplySavedCulture(provider);
                Exception? thrown=null;void Unhandled(object s,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){thrown??=e.Exception;e.Handled=true;}
                Application.Current.DispatcherUnhandledException+=Unhandled;
                var window=provider.GetRequiredService<MainWindow>();var main=(MainWindowViewModel)window.DataContext;
                try
                {
                    Application.Current.MainWindow=window;window.ShowActivated=false;window.Width=1400;window.Height=900;window.Show();if(!startPage)await Until(()=>main.ActiveDocument is not null);await HiddenDesktop.Settle(200);
                    await steps(window,main,provider);
                    foreach(var d in main.Documents.ToArray())await d.Session.SaveAsync(provider.GetRequiredService<Cadoryx.Kernel.Abstractions.IDocumentStorage>(),Path.Combine(root,Guid.NewGuid().ToString("N")+".cadoryx"));
                    Assert.True(await main.CloseAllAsync());
                }
                finally{window.CloseAfterSmoke();await HiddenDesktop.Settle(100);Application.Current.DispatcherUnhandledException-=Unhandled;culture.ChangeCulture(1033);}
                Assert.Null(thrown);
            }
            finally
            {
                Environment.SetEnvironmentVariable("CADORYX_USER_DATA",null);Environment.SetEnvironmentVariable("CADORYX_ASSET_STORE",null);
                try{Directory.Delete(root,true);}catch(IOException){}
            }
        });
    }

    /// <summary>Before 2026-11-27 these nine settings were saved and shown but nothing read them.</summary>
    [ViewportFact]
    public Task TheMainWindowViewportCarriesOutTheSavedViewportAndInteractionSettings()=>InMainWindow(settings=>
    {
        settings.Viewport.ShowAxes=false;settings.Viewport.Projection=CadoryxProjection.Perspective;
        settings.Interaction.SelectionMode=CadoryxSelectionMode.Multiple;settings.Interaction.EnablePreselection=false;
        settings.Interaction.InvertOrbitVerticalAxis=true;settings.Interaction.InvertZoom=true;settings.Interaction.OrbitSensitivity=2;
    },async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;
        Assert.False(viewport.TrihedronVisible,"axes");
        Assert.True(viewport.CaptureCamera().Perspective);
        Assert.Equal((2d,true,true),viewport.Navigation);
        Assert.False(main.ActiveDocument!.Review.HighlightWhileHover);Assert.False(viewport.HighlightWhileHover);
        // 2026-12-04: a settings file that still says "Multiple" no longer makes a plain click add; only Ctrl/Shift do.
        var document=main.ActiveDocument;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new Cadoryx.Db.Features.BoxRecipe(40,30,20,RigidTransform3d.Translate(80,0,0)),"Other"));
        await Until(()=>viewport.VisibleBodyCount==2);viewport.SetProjection(CadProjection.Top);viewport.FitAll();await HiddenDesktop.Settle(50);
        var a=viewport.WorldToScreen(new Vector3d(20,15,20));var b=viewport.WorldToScreen(new Vector3d(100,15,20));
        await Click(host,a.X,a.Y);await Until(()=>document.Selection.Items.Length==1,()=>"The first click selected nothing.");
        var first=document.Selection.Items[0];
        await Click(host,b.X,b.Y);await Until(()=>document.Selection.Items.Length==1&&document.Selection.Items[0]!=first,
            ()=>$"A plain second click must replace the selection; it holds {document.Selection.Items.Length}.");
    });

    [ViewportFact]
    public Task TheShellKeepsPreviewsOpensTheMeasureMenuAndSpeaksTheInterfaceLanguage()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);
        int Count(string text)=>Tree(window).OfType<TextBlock>().Count(t=>t.IsVisible&&t.Text==text);
        // The dock header names the panel; the panel itself does not say it again.
        Assert.Equal(1,Count("属性"));Assert.Equal(0,Count("建模参数"));Assert.True(Count("消息")<=1);

        // The measure button has no command; it was disabled for good by the ribbon button style.
        Tree(window).OfType<TabItem>().Single(t=>t.Name=="InspectTab").IsSelected=true;await HiddenDesktop.Settle(100);
        var measure=Tree(window).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ViewMeasureButton");
        Assert.True(measure.IsEnabled);((IInvokeProvider)new ButtonAutomationPeer(measure).GetPattern(PatternInterface.Invoke)!).Invoke();await HiddenDesktop.Settle(50);
        Assert.True(measure.ContextMenu!.IsOpen);measure.ContextMenu.IsOpen=false;

        // While a box is drawn the status bar does not offer the face and edge levels, which would clear the selection.
        var levels=(FrameworkElement)Tree(window).OfType<StackPanel>().Single(p=>p.Name=="SelectionLevelInputs");
        Assert.True(levels.IsEnabled);document.StartTool("Box");await HiddenDesktop.Settle(50);Assert.False(levels.IsEnabled);

        // Enter in the viewport keeps a calculated preview instead of starting the tool again.
        Assert.Equal("长方体",document.ObjectName);Assert.Contains("mm",document.SizeXLabel);
        await document.PreviewCommand.ExecuteAsync(null);Assert.True(document.HasPreview,document.ToolStatus);
        SendMessageW(host.Handle,0x100,0x0D,1);
        await Until(()=>document.Session.Snapshot.Bodies.Count==1,()=>document.ToolStatus);
        Assert.False(document.HasPreview);await HiddenDesktop.Settle(50);Assert.True(levels.IsEnabled);
        var part=document.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single();Assert.Equal("零件 1",part.Name);
        Assert.Equal("长方体",document.Session.Snapshot.Bodies.Values.Single().Name);

        // The messages scroll and follow the newest one. They share the bottom panel with the commands and are closed at first.
        main.Messages.IsOpen=true;await HiddenDesktop.Settle(200);
        var log=provider.GetRequiredService<ICadMessageLog>();for(int i=0;i<80;i++)log.Add("消息 "+i+" "+new string('长',60),CadMessageLevel.Warning,"Test");
        var scroll=Tree(window).OfType<ScrollViewer>().Single(s=>s.Name=="MessagesScroll");
        await Until(()=>scroll.ScrollableHeight>0&&scroll.VerticalOffset>=scroll.ScrollableHeight-1,()=>$"{scroll.VerticalOffset}/{scroll.ScrollableHeight}");
        Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.IsVisible&&t.Text=="警告");

        // A language change reaches the values of a tool at work (in the Properties panel), the AI panel and the document that is not active.
        main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2);var other=main.ActiveDocument!;main.ActiveDocument=document;document.IsActive=true;await HiddenDesktop.Settle(100);
        document.StartTool("Box");await HiddenDesktop.Settle(100);
        main.ChangeCultureCommand.Execute("1041");await HiddenDesktop.Settle(100);
        var japanese=CultureInfo.GetCultureInfo("ja-JP");string Ja(string key)=>Strings.ResourceManager.GetString(key,japanese)!;
        Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.IsVisible&&t.Text==Ja("PrimitiveWidth"));
        Assert.Equal(Ja("Box"),other.ObjectName);Assert.Equal(Ja("AiAssistant"),main.AiAssistant.Title);Assert.Equal(Ja("Properties"),main.Properties.Title);
    });

    [Fact]
    public void TheBodyEditDialogRefusesSizesThatMakeNoFeature()
    {
        // The interface language set by the windows (I18N) is the resources culture of the process; set it as the application does.
        var ui=Strings.Culture;Strings.Culture=CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            Assert.Equal("缩放比例必须大于 0。",BodyEditDialog.Invalid(new ScaleBodyRequest(0,default)));
            Assert.Equal("厚度必须大于 0。",BodyEditDialog.Invalid(new ThickenBodyRequest(-1)));
            Assert.Equal("厚度必须大于 0。",BodyEditDialog.Invalid(new ThinWallBodyRequest(0)));
            Assert.Equal("厚度必须大于 0。",BodyEditDialog.Invalid(new RibBodyRequest(default,0,false)));
            Assert.Equal("数量至少为 2。",BodyEditDialog.Invalid(new CurvePatternBodyRequest(default,1,true,false)));
            Assert.Null(BodyEditDialog.Invalid(new ScaleBodyRequest(0.5,default)));Assert.Null(BodyEditDialog.Invalid(new CurvePatternBodyRequest(default,2,true,false)));
            Assert.Equal("警告",Cadoryx.wpf.Converters.MessageLevelConverter.Instance.Convert(CadMessageLevel.Warning,typeof(string),null,CultureInfo.CurrentCulture));
        }
        finally{Strings.Culture=ui;}
    }

    /// <summary>
    /// The ribbon's body edits (2026-12-08; before, only the 3D view's menu "Edit body ▸" had them) ask for one selected body: with none
    /// the status bar says so and no dialog opens. The dialog is the application's.
    /// </summary>
    [ViewportFact]
    public Task TheRibbonBodyEditsAskForOneSelectedBody()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        Assert.IsType<BodyEditHost>(provider.GetRequiredService<IBodyEditHost>());
        var document=main.ActiveDocument!;Assert.Empty(document.Selection.Items);int owned=window.OwnedWindows.Count;
        foreach(var kind in MainWindowViewModel.BodyEditKinds)
        {
            Assert.True(main.BodyEditCommand.CanExecute(kind),kind);
            main.StatusText="";await main.BodyEditCommand.ExecuteAsync(kind);
            Assert.Equal(Strings.BodyEditNeedsOneBody,main.StatusText);
        }
        // The docking manager keeps an overlay window of its own.
        Assert.Equal(owned,window.OwnedWindows.Count);
    });
}
