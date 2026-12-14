using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.EditorsA;

/// <summary>
/// The editor tests run one at a time and apart from the other tests: they share the one open editor (<see cref="EditorWindows.Current"/>),
/// and the user data folder of a test is an environment variable of the process. On the headless platform every test runs on the one
/// dispatcher, so tests of collections that run side by side would interleave at each await.
/// </summary>
[CollectionDefinition(Name,DisableParallelization=true)]
public sealed class EditorsACollection{public const string Name="Editors A";}

/// <summary>
/// The real main window and view model of the application (<see cref="MainWindowTests.Open"/>) with one new document, for the editors of
/// this group: they are opened through the main view model's commands and the hosts the application registers, as the user opens them.
/// </summary>
internal sealed class EditorHarness : IAsyncDisposable
{
    private readonly TestUserData data;
    public ServiceProvider Services {get;}
    public MainWindow Window {get;}
    public MainWindowViewModel Main {get;}
    public CadDocumentViewModel Document {get;}
    /// <summary>The command that opened the editor; it completes when the editor has closed.</summary>
    public Task? Running {get;private set;}
    internal static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);
    private EditorHarness(TestUserData data,ServiceProvider services,MainWindow window,MainWindowViewModel main)
    {
        this.data=data;Services=services;Window=window;Main=main;
        main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();
        Document=main.ActiveDocument??throw new InvalidOperationException("No document after New.");
    }
    public static async Task<EditorHarness> StartAsync(params (GeometryRecipe Recipe,string Name)[] bodies)
    {
        var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        var harness=new EditorHarness(data,services,window,main);
        foreach(var (recipe,name) in bodies)await harness.Document.Session.ExecuteAsync(new AddBodyCommand(recipe,name));
        await Settle();
        return harness;
    }
    /// <summary>Runs <paramref name="open"/> (a command of the main view model) and returns the editor window it shows.</summary>
    public async Task<T> OpenAsync<T>(Func<Task> open) where T:Window
    {
        Assert.Null(EditorWindows.Current);
        Running=open();
        await Until(()=>EditorWindows.Current is T {IsVisible:true}||Running.IsCompleted,()=>"Status: "+Main.StatusText);
        var window=Assert.IsType<T>(EditorWindows.Current);
        await Settle();
        return window;
    }
    /// <summary>Waits until the editor's window has gone and the command that opened it has completed.</summary>
    public async Task ClosedAsync(Window window)
    {
        await Until(()=>!window.IsVisible&&EditorWindows.Current is null,()=>"The editor did not close.");
        if(Running is {} running)await Until(()=>running.IsCompleted,()=>"The command that opened the editor did not complete.");
        Assert.False(Main.IsEditorOpen);
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if(EditorWindows.Current is {} open){open.Close();await Until(()=>EditorWindows.Current is null,()=>"The editor did not close at the end.");}
            if(Running is {} running)await Until(()=>running.IsCompleted);
        }
        finally
        {
            Window.CloseAfterSmoke();
            await Services.DisposeAsync();
            data.Dispose();
        }
    }

    /// <summary>Lets the dispatcher run what is queued (layout, bindings, continuations).</summary>
    public static async Task Settle(int rounds=3)
    {
        for(int i=0;i<rounds;i++){Dispatcher.UIThread.RunJobs();await Task.Delay(5);}
        Dispatcher.UIThread.RunJobs();
    }
    public static async Task Until(Func<bool> done,Func<string>? state=null,int milliseconds=60000)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(!done()&&watch.ElapsedMilliseconds<milliseconds){Dispatcher.UIThread.RunJobs();await Task.Delay(10);}
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(),"Not there in time. "+state?.Invoke());
    }
    /// <summary>A key pressed and released on <paramref name="window"/>, as the keyboard does it (to the focused control, or the window).</summary>
    public static async Task Press(Window window,Key key,RawInputModifiers modifiers=RawInputModifiers.None)
    {
        var physical=key switch{Key.Enter=>PhysicalKey.Enter,Key.Escape=>PhysicalKey.Escape,Key.Delete=>PhysicalKey.Delete,Key.Z=>PhysicalKey.Z,Key.Y=>PhysicalKey.Y,
            Key.Tab=>PhysicalKey.Tab,Key.Back=>PhysicalKey.Backspace,_=>PhysicalKey.None};
        window.KeyPress(key,modifiers,physical,null);
        // The key may have closed the window (Enter kept the editor, Esc cancelled it): then there is nothing to release it on.
        if(window.PlatformImpl is not null)window.KeyRelease(key,modifiers,physical,null);
        await Settle();
    }
    /// <summary>A click of the left button at <paramref name="at"/> in <paramref name="control"/>'s coordinates.</summary>
    public static async Task Click(Control control,Point at,RawInputModifiers modifiers=RawInputModifiers.None)
    {
        var window=TopLevel.GetTopLevel(control)??throw new InvalidOperationException("The control is not in a window.");
        var point=control.TranslatePoint(at,window)??throw new InvalidOperationException("The point is not in the window.");
        window.MouseMove(point,modifiers);window.MouseDown(point,MouseButton.Left,modifiers);window.MouseUp(point,MouseButton.Left,modifiers);
        await Settle();
    }
    public static T Named<T>(Control root,string name) where T:Control=>
        root.GetLogicalDescendants().OfType<T>().FirstOrDefault(c=>c.Name==name)??throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");
    /// <summary>The buttons DialogKeys runs (Preview, Confirm, Cancel): in the window, not shown.</summary>
    public static void AssertKeysButtonsHidden(Window window)
    {
        var keyed=window.GetLogicalDescendants().OfType<Button>().Where(b=>DialogKeys.GetEnterAction(b)!=DialogEnterAction.None||b.IsCancel).ToArray();
        Assert.Equal(3,keyed.Length);
        Assert.All(keyed,b=>Assert.False(b.IsVisible,(b.Name??"")+" is shown."));
        // Nor small ✓ / ✕ stand-ins for them (removed at the user's request on 2026-12-05).
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(),b=>b.Content as string is "✓" or "✕");
        // In their place, the line that names the keys.
        var hint=Assert.Single(window.GetLogicalDescendants().OfType<TextBlock>(),t=>AutomationProperties.GetAutomationId(t)=="EditorKeysHint");
        Assert.True(hint.IsVisible);
    }
}
