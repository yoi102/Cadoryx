using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Tests.Ava.Shell;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// The 3D view of a document (ViewportView, ViewportPane) in the real main window, on the headless platform: the native view is not made
/// there, so what is checked is what does not need it — the panes, the split, the right-click menu's rows for what is selected, its body
/// tools, and the keys the view hands over. The native view itself is checked by the published application's self-check.
/// </summary>
public sealed class ViewportPaneTests
{
    internal static async Task Until(Func<bool> condition,int milliseconds=20000)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(!condition())
        {
            if(clock.ElapsedMilliseconds>milliseconds)throw new TimeoutException("The condition did not come true.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
    private static ViewportPane Pane(MainWindow window,CadDocumentViewModel document,bool secondary=false)=>
        window.GetVisualDescendants().OfType<ViewportPane>().Single(p=>p.IsSecondary==secondary&&ReferenceEquals(p.DataContext,document));
    private static async Task<BodyId> AddBox(CadDocumentViewModel document,string name,double x)
    {
        int before=document.Session.Snapshot.Bodies.Count;
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,20,RigidTransform3d.Translate(x,0,0)),name));
        await Until(()=>document.Scene.Items.Length>before);
        return document.Session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id;
    }
    private static SelectionTarget Pick(CadDocumentViewModel document,BodyId body)
    {
        var item=document.Scene.Items.Single(i=>i.BodyId==body);
        return new(item.Path,item.BodyId,item.Geometry.Revision);
    }
    /// <summary>The menu's rows that are shown, top to bottom, by their tags, with "-" for a separator.</summary>
    private static string[] Rows(ViewportPane pane)
    {
        pane.ArrangeReviewMenu(default);
        return [..pane.ReviewMenu.Items.OfType<Control>().Where(entry=>entry.IsVisible).Select(entry=>entry is MenuItem row?(string)row.Tag!:"-")];
    }
    private static MenuItem Row(ViewportPane pane,string tag)=>pane.ReviewMenu.Items.OfType<MenuItem>().Single(row=>Equals(row.Tag,tag));

    private static Task InMainWindow(Func<MainWindow,MainWindowViewModel,CadDocumentViewModel,Task> test)=>
        InMainWindow((window,main,document,_)=>test(window,main,document));
    private static async Task InMainWindow(Func<MainWindow,MainWindowViewModel,CadDocumentViewModel,IServiceProvider,Task> test)
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);
                await Until(()=>main.ActiveDocument is not null);
                await test(window,main,main.ActiveDocument!,services);
            }
            finally{window.CloseAfterSmoke();Dispatcher.UIThread.RunJobs();}
        }
    }

    /// <summary>
    /// The body edits of the advanced tab (2026-12-08, Cadoryx.Tests.Window TheRibbonBodyEditsAskForOneSelectedBody; before, only this
    /// view's menu "Edit body ▸" had them) ask for one selected body: with none the status bar says so and no dialog is asked for; with
    /// one, the application's dialog is asked for over the main window, and Space or Enter can run the same edit again.
    /// </summary>
    [AvaloniaFact]
    public Task TheRibbonBodyEditsAskForOneSelectedBody()=>InMainWindow(async (window,main,document,services)=>
    {
        Assert.IsType<BodyEditHost>(services.GetRequiredService<IBodyEditHost>());
        var asked=new List<string>();
        var asking=BodyEditDialog.Ask;
        try
        {
            BodyEditDialog.Ask=(owner,kind,current,sketches)=>
            {
                Assert.Same(window,owner);asked.Add(kind);Assert.Null(current);
                return Task.FromResult<BodyEditRequest?>(null);
            };
            Assert.Empty(document.Selection.Items);
            foreach(var kind in MainWindowViewModel.BodyEditKinds)
            {
                Assert.True(main.BodyEditCommand.CanExecute(kind),kind);
                main.StatusText="";await main.BodyEditCommand.ExecuteAsync(kind);
                Assert.Equal(Cadoryx.Lang.Strings.Strings.BodyEditNeedsOneBody,main.StatusText);
            }
            Assert.Empty(asked);

            // The six buttons of the group run the command with the menu's kinds; one clicked without a body says so too.
            var ribbon=window.GetVisualDescendants().OfType<MainRibbonView>().Single();
            ribbon.AdvancedTab.IsSelected=true;ShellUi.Settle(window);
            string[] ids=["BodyMoveCopy","BodyScale","BodySplit","BodyThicken","BodyCurvePattern","BodyRib"];
            Assert.Equal(MainWindowViewModel.BodyEditKinds,ids.Select(id=>
            {
                var button=ShellUi.ById<Button>(ribbon,id);Assert.Same(main.BodyEditCommand,button.Command);
                return (string)button.CommandParameter!;
            }));
            main.StatusText="";ShellUi.Click(window,ShellUi.ById<Button>(ribbon,"BodyMoveCopy"));
            await Until(()=>main.StatusText.Length>0);
            Assert.Equal(Cadoryx.Lang.Strings.Strings.BodyEditNeedsOneBody,main.StatusText);Assert.Empty(asked);

            var body=await AddBox(document,"Edited",0);
            document.Selection.Replace([Pick(document,body)]);Dispatcher.UIThread.RunJobs();
            int features=document.Session.Snapshot.Features.Count;
            ShellUi.Click(window,ShellUi.ById<Button>(ribbon,"BodyScale"));
            await Until(()=>asked.Count==1);
            Assert.Equal(["Scale"],asked);Assert.Equal(features,document.Session.Snapshot.Features.Count);
            Assert.True(main.RepeatLastCommandCommand.CanExecute(null));
            main.RepeatLastCommandCommand.Execute(null);
            await Until(()=>asked.Count==2);
            Assert.Equal(["Scale","Scale"],asked);
        }
        finally{BodyEditDialog.Ask=asking;}
    });

    [AvaloniaFact]
    public Task ADocumentIsShownInItsViewportViewWithOnePaneHoldingTheNativeViewsHost()=>InMainWindow((window,main,document)=>
    {
        Assert.Contains(typeof(CadDocumentViewModel),ViewRegistry.ViewModels);
        var view=Assert.Single(window.GetVisualDescendants().OfType<ViewportView>(),v=>ReferenceEquals(v.DataContext,document));
        Assert.True(view.IsVisible);
        var pane=Pane(window,document);
        Assert.True(pane.IsLoaded);
        // The pane made one host in its HostPanel; the headless platform makes no native window in it.
        Assert.Equal(1,pane.HostsBuilt);
        Assert.Same(pane.Host,Assert.Single(pane.HostPanel.Children));
        Assert.Null(pane.Viewport);
        Assert.Null(view.SecondaryPane);
        // The review's controls under the view are there only while a section or a measurement is done in the view.
        var controls=window.GetVisualDescendants().OfType<Control>().Single(c=>Avalonia.Automation.AutomationProperties.GetAutomationId(c)=="ViewportReviewControls");
        Assert.False(controls.IsEffectivelyVisible);
        // The menu is made when it is first needed, from the pane's resources.
        Assert.False(pane.ReviewMenuCreated);
        // 29 rows since 2026-12-12: 22 prior + 7 direct modeling / sheet-metal flatten / mate entries added in Checkpoint E.
        Assert.Equal(29,pane.ReviewMenu.Items.OfType<MenuItem>().Count());
        Assert.True(pane.ReviewMenuCreated);
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public Task ASplitViewHasASecondPaneThatGoesWhenTheSplitEnds()=>InMainWindow(async (window,main,document)=>
    {
        var view=Assert.Single(window.GetVisualDescendants().OfType<ViewportView>(),v=>ReferenceEquals(v.DataContext,document));
        document.Review.SplitView=true;
        await Until(()=>view.SecondaryPane is {IsLoaded:true});
        var second=view.SecondaryPane!;
        Assert.True(second.IsSecondary);Assert.Same(document,second.DataContext);
        Assert.Equal(1,second.HostsBuilt);
        Assert.True(second.Bounds.Width>0);
        document.Review.SplitView=false;
        await Until(()=>view.SecondaryPane is null);
        // The second pane let its host go when it left.
        await Until(()=>second.Host is null);
        // The first pane kept its view all along.
        Assert.Equal(1,Pane(window,document).HostsBuilt);
    });

    [AvaloniaFact]
    public Task TheViewsMenuShowsWhatFitsTheSelectionAndNothingThatCouldDoNothing()=>InMainWindow(async (window,main,document)=>
    {
        var pane=Pane(window,document);
        var first=await AddBox(document,"First",0);
        var second=await AddBox(document,"Second",80);
        // The menu acts on the document's review.
        var screen=pane.HostPanel.PointToScreen(new Point(20,20));
        pane.OpenReviewMenu(new(screen.X,screen.Y));
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.ReviewMenu.IsOpen);Assert.Same(document.Review,pane.ReviewMenu.DataContext);
        pane.ReviewMenu.Close();Dispatcher.UIThread.RunJobs();

        // Nothing selected, nothing hidden: the view and the whole scene.
        document.Selection.Replace([]);Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Fit","AlignView","-","Scene:HideAll"],Rows(pane));

        // One body: its feature, hiding, the keyed move and turn, its tools in one submenu, deleting; then the view.
        document.Selection.Replace([Pick(document,first)]);Dispatcher.UIThread.RunJobs();
        var one=Rows(pane);
        Assert.Equal(["EditFeature","-","Selected:Hide","Selected:Isolate","Selected:SeeThrough","-"],one.Take(6));
        Assert.Contains("BodyEdit",one);Assert.Contains("DuplicateBodies",one);Assert.Contains("DeleteSelection",one);
        Assert.DoesNotContain("Boolean",one);Assert.DoesNotContain("Scene:HideAll",one);Assert.DoesNotContain("Scene:ShowAll",one);
        Assert.Equal(["Fit","AlignView"],one.SkipWhile(row=>row!="Fit").Take(2));
        // The keyed move and turn are offered but cannot start without the gizmo of a native view; the gizmo's size mode needs one too.
        Assert.Contains("KeyedMove",one);Assert.False(Row(pane,"KeyedMove").IsEnabled);
        Assert.DoesNotContain("GizmoScale",one);
        Assert.NotEqual("-",one[0]);Assert.NotEqual("-",one[^1]);
        Assert.DoesNotContain(one.Zip(one.Skip(1)),pair=>pair.First=="-"&&pair.Second=="-");
        var tools=Row(pane,"BodyEdit");
        Assert.Equal(["BodyEdit:Move","BodyEdit:Scale","BodyEdit:Split","BodyEdit:Thicken","BodyEdit:CurvePattern","BodyEdit:Rib"],
            tools.Items.OfType<MenuItem>().Select(row=>(string)row.Tag!));

        // Two bodies: the booleans come, the tools of one body and its feature go.
        document.Selection.Replace([Pick(document,first),Pick(document,second)]);Dispatcher.UIThread.RunJobs();
        var two=Rows(pane);
        Assert.Contains("Boolean",two);Assert.DoesNotContain("BodyEdit",two);Assert.DoesNotContain("EditFeature",two);
        Assert.NotEqual("-",two[0]);

        // Something hidden: "Show all" is offered, and with nothing selected the swap as well. The earlier selection can be gone back to.
        document.Selection.Replace([Pick(document,second)]);Dispatcher.UIThread.RunJobs();
        document.Review.HideCommand.Execute(null);Dispatcher.UIThread.RunJobs();
        document.Selection.Replace([]);Dispatcher.UIThread.RunJobs();
        var hidden=Rows(pane);
        Assert.Contains("Scene:ShowAll",hidden);Assert.Contains("Scene:Invert",hidden);Assert.Contains("Scene:HideAll",hidden);
        Assert.Contains("SelectionBack",hidden);Assert.DoesNotContain("Selected:Hide",hidden);Assert.DoesNotContain("DeleteSelection",hidden);
        Row(pane,"Scene:ShowAll").Command!.Execute(null);Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("Scene:ShowAll",Rows(pane));
    });

    [AvaloniaFact]
    public void TheSeparatorsOfAMenuStandOnlyBetweenShownGroups()
    {
        static MenuItem Row(string name,bool shown=true)=>new(){Header=name,IsVisible=shown};
        static string Shown(ContextMenu menu)=>string.Join(" ",menu.Items.Cast<Control>().Where(entry=>entry.IsVisible).Select(entry=>entry is MenuItem row?(string)row.Header!:"-"));
        var menu=new ContextMenu();
        foreach(var entry in new Control[]{new Separator(),Row("a",false),new Separator(),Row("b"),new Separator(),new Separator(),Row("c",false),new Separator(),Row("d"),Row("e"),new Separator(),Row("f",false),new Separator()})
            menu.Items.Add(entry);
        ViewportPane.TidySeparators(menu);
        Assert.Equal("b - d e",Shown(menu));
        // Rows shown again: their separators come back.
        foreach(var row in menu.Items.OfType<MenuItem>())row.IsVisible=true;
        ViewportPane.TidySeparators(menu);
        Assert.Equal("a - b - c - d e - f",Shown(menu));
        // Nothing shown: no line alone.
        foreach(var row in menu.Items.OfType<MenuItem>())row.IsVisible=false;
        ViewportPane.TidySeparators(menu);
        Assert.Equal("",Shown(menu));
    }

    [AvaloniaFact]
    public Task TheBodyToolsOfTheMenuAskForTheirNumbersAndChangeTheBody()=>InMainWindow(async (window,main,document)=>
    {
        var pane=Pane(window,document);
        var body=await AddBox(document,"Moved",0);
        document.Selection.Replace([Pick(document,body)]);Dispatcher.UIThread.RunJobs();
        var asked=new List<string>();
        var asking=BodyEditDialog.Ask;
        try
        {
            BodyEditDialog.Ask=(owner,kind,current,sketches)=>
            {
                Assert.Same(window,owner);asked.Add(kind);Assert.Null(current);Assert.Empty(sketches);
                return Task.FromResult<BodyEditRequest?>(kind=="Move"?new MoveBodyRequest(RigidTransform3d.Translate(50,0,0),false):null);
            };
            pane.ArrangeReviewMenu(default);
            var tools=pane.ReviewMenu.Items.OfType<MenuItem>().Single(row=>Equals(row.Tag,"BodyEdit"));
            MenuItem Tool(string tag)=>tools.Items.OfType<MenuItem>().Single(row=>Equals(row.Tag,tag));
            // Cancelled: nothing changes.
            int features=document.Session.Snapshot.Features.Count;
            Tool("BodyEdit:Scale").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Scale"],asked);Assert.Equal(features,document.Session.Snapshot.Features.Count);
            // Confirmed: the body is moved by a feature of its own, in the history.
            Tool("BodyEdit:Move").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(()=>document.Session.Snapshot.Features.Values.Any(f=>f.Recipe is TransformRecipe));
            Assert.Equal(["Scale","Move"],asked);
            var moved=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is TransformRecipe);
            Assert.Equal(new Vector3d(50,0,0),((TransformRecipe)moved.Recipe).Transform.Translation);
        }
        finally{BodyEditDialog.Ask=asking;}
    });

    [AvaloniaFact]
    public Task TheKeysTheViewHandsOverHideClearAndRunTheWindowsShortcuts()=>InMainWindow(async (window,main,document)=>
    {
        var pane=Pane(window,document);
        var first=await AddBox(document,"First",0);
        var second=await AddBox(document,"Second",80);
        // Ctrl+A is a shortcut of the window: the view runs the window's own key binding.
        pane.Shortcut(new ViewportShortcut(0x41,2));Dispatcher.UIThread.RunJobs();
        Assert.Equal(2,document.Selection.Items.Length);
        // Esc gives up what is going on and clears the selection.
        pane.Shortcut(new ViewportShortcut(27,0));Dispatcher.UIThread.RunJobs();
        Assert.Empty(document.Selection.Items);
        // H hides the selection; Alt+H shows everything again (Blender's keys).
        document.Selection.Replace([Pick(document,second)]);Dispatcher.UIThread.RunJobs();
        Assert.False(document.Review.ShowAllCommand.CanExecute(null));
        pane.Shortcut(new ViewportShortcut(0x48,0));Dispatcher.UIThread.RunJobs();
        Assert.True(document.Review.ShowAllCommand.CanExecute(null));
        pane.Shortcut(new ViewportShortcut(0x48,4));Dispatcher.UIThread.RunJobs();
        Assert.False(document.Review.ShowAllCommand.CanExecute(null));
        Assert.Contains(first,document.Session.Snapshot.Bodies.Keys);
    });
}
