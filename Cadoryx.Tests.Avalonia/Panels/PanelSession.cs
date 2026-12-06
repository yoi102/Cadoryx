using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The real main window with its view model and services (<see cref="MainWindowTests.Open"/>), an empty document made with the New command,
/// and boxes added through the document's commands, so that the side panels show rows. Disposed, the window closes and the user's files go.
/// </summary>
internal sealed class PanelSession : IAsyncDisposable
{
    private readonly TestUserData data;
    public ServiceProvider Services {get;}
    public MainWindow Window {get;}
    public MainWindowViewModel Main {get;}
    /// <summary>The panels that were open when the window had opened, before the session opened the default ones.</summary>
    public string[] InitiallyOpen {get;private set;}=[];
    public CadDocumentViewModel Document=>Main.ActiveDocument??throw new InvalidOperationException("No document is open.");

    private PanelSession(TestUserData data,ServiceProvider services,MainWindow window,MainWindowViewModel main)
    {
        this.data=data;Services=services;Window=window;Main=main;
    }

    /// <summary>Opens the main window; with <paramref name="withDocument"/>, a new document too.</summary>
    public static async Task<PanelSession> OpenAsync(bool withDocument=true)
    {
        var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        var session=new PanelSession(data,services,window,main);
        // The panels the WPF interface opens in its default layout (ToolboxLayoutDefaults): the model tree, the properties and the command
        // panel. The Avalonia main window leaves them as their view models start (closed) until a layout is restored or reset.
        session.InitiallyOpen=[..main.LayoutService.Anchorables.OfType<Cadoryx.ViewModels.Toolboxes.CadToolboxViewModelBase>().Where(t=>t.IsOpen).Select(t=>t.ContentId)];
        main.ModelTree.IsOpen=true;main.Properties.IsOpen=true;main.CommandLine.IsOpen=true;
        if(withDocument)
        {
            main.NewCommand.Execute(null);
            await Until(()=>main.ActiveDocument is not null,"a new document");
        }
        await Settle();
        return session;
    }

    /// <summary>Adds a box (40×30×20 mm, or <paramref name="size"/>) named <paramref name="name"/>, <paramref name="x"/> mm along X.</summary>
    public async Task AddBoxAsync(string name,double x=0,double size=0)
    {
        var recipe=size>0?new BoxRecipe(size,size,size,RigidTransform3d.Translate(x,0,0)):new BoxRecipe(40,30,20,RigidTransform3d.Translate(x,0,0));
        await Document.Session.ExecuteAsync(new AddBodyCommand(recipe,name));
        await Settle();
    }

    /// <summary>The body named <paramref name="name"/> as the selection knows it.</summary>
    public SelectionTarget Target(string name)
    {
        var snapshot=Document.Session.Snapshot;
        var item=Document.Scene.Items.Single(i=>snapshot.Bodies[i.BodyId].Name==name);
        return new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision);
    }
    public CadBody Body(string name)=>Document.Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
    public bool HasBody(string name)=>Document.Session.Snapshot.Bodies.Values.Any(b=>b.Name==name);

    /// <summary>The one control of type <typeparamref name="T"/> in the window's visual tree.</summary>
    public T View<T>() where T:Control=>Window.GetVisualDescendants().OfType<T>().Single();
    /// <summary>The control named <paramref name="name"/> (an x:Name of the view) under <paramref name="root"/>.</summary>
    public static T Named<T>(Visual root,string name) where T:Control=>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c=>c.Name==name)??
        // The content of a closed section is made only when it opens; it is in the logical tree all along.
        (root as Avalonia.LogicalTree.ILogical)?.GetLogicalDescendants().OfType<T>().FirstOrDefault(c=>c.Name==name)??
        throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");

    /// <summary>
    /// Whether <paramref name="control"/> is shown: it and every element above it are visible, and no section above it is closed. (A control
    /// in a part that is not shown may not be in the visual tree at all, where IsEffectivelyVisible says nothing.)
    /// </summary>
    public static bool Shown(Control control)
    {
        for(ILogical? current=control;current is not null;current=current.LogicalParent)
        {
            if(current is Control {IsVisible:false})return false;
            if(current is Expander {IsExpanded:false}&&!ReferenceEquals(current,control))return false;
        }
        return true;
    }

    /// <summary>Lets the dispatcher run what is queued, layout included.</summary>
    public static async Task Settle(int rounds=3)
    {
        for(int i=0;i<rounds;i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits, running the dispatcher, until <paramref name="condition"/> holds; fails with <paramref name="what"/> after about ten seconds.</summary>
    public static Task Until(Func<bool> condition,string what)=>Until(condition,()=>what);
    /// <summary>As <see cref="Until(Func{bool},string)"/>, with what is said on failure made then (the state it found).</summary>
    public static async Task Until(Func<bool> condition,Func<string> what)
    {
        for(int i=0;i<1000;i++)
        {
            Dispatcher.UIThread.RunJobs();
            if(condition())return;
            await Task.Delay(10);
        }
        Assert.Fail("Timed out waiting for "+what()+".");
    }

    /// <summary>The centre of <paramref name="control"/> in the window's coordinates.</summary>
    public Point CentreOf(Visual control)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),Window)??throw new InvalidOperationException("The control is not in the window.");

    /// <summary>A click of the left button (or <paramref name="button"/>) at the centre of <paramref name="control"/>.</summary>
    public async Task ClickAsync(Visual control,RawInputModifiers modifiers=RawInputModifiers.None,MouseButton button=MouseButton.Left)
    {
        var point=CentreOf(control);
        Window.MouseMove(point,modifiers);
        Window.MouseDown(point,button,modifiers);
        Window.MouseUp(point,button,modifiers);
        await Settle();
    }

    /// <summary>Gives <paramref name="control"/> the keyboard and presses <paramref name="key"/>.</summary>
    public async Task PressAsync(InputElement control,Key key,RawInputModifiers modifiers=RawInputModifiers.None)
    {
        if(!control.IsKeyboardFocusWithin)control.Focus();
        await Settle(1);
        Window.KeyPress(key,modifiers,PhysicalKey.None,null);
        Window.KeyRelease(key,modifiers,PhysicalKey.None,null);
        await Settle();
    }

    /// <summary>Types <paramref name="text"/> into the control that has the keyboard.</summary>
    public async Task TypeAsync(string text)
    {
        Window.KeyTextInput(text);
        await Settle();
    }

    public async ValueTask DisposeAsync()
    {
        try{Window.CloseAfterSmoke();await Settle(1);}
        finally
        {
            await Services.DisposeAsync();
            data.Dispose();
        }
    }
}
