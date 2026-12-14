using System.Windows.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// The real main window and view model (<see cref="MainWindowTests.Open"/>) with a new document whose bodies are made by the document's
/// own commands, as the WPF window tests make them; an editor is opened by the main view model's command, through its registered host.
/// </summary>
internal sealed class EditorHarness : IAsyncDisposable
{
    private readonly TestUserData data;
    public ServiceProvider Services {get;}
    public MainWindow Window {get;}
    public MainWindowViewModel Main {get;}
    public CadDocumentViewModel Document {get;}
    private EditorHarness(TestUserData data,ServiceProvider services,MainWindow window,MainWindowViewModel main,CadDocumentViewModel document)
    {this.data=data;Services=services;Window=window;Main=main;Document=document;}

    public static readonly GeometryRecipe Block=new BoxRecipe(40,30,20,RigidTransform3d.Identity);

    public static async Task<EditorHarness> StartAsync(params (GeometryRecipe Recipe,string Name)[] bodies)
    {
        var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        main.NewCommand.Execute(null);
        await Until(()=>main.ActiveDocument is not null,()=>main.StatusText);
        var document=main.ActiveDocument!;
        foreach(var (recipe,name) in bodies)await document.Session.ExecuteAsync(new AddBodyCommand(recipe,name));
        Dispatcher.UIThread.RunJobs();
        return new(data,services,window,main,document);
    }

    /// <summary>Runs a command of the main view model and waits for the editor window it opens.</summary>
    public async Task<T> OpenAsync<T>(ICommand command,object? parameter=null) where T:Window
    {
        Assert.True(command.CanExecute(parameter),"The main window's command cannot run: "+Main.StatusText);
        command.Execute(parameter);
        await Until(()=>EditorWindows.Current is T {IsVisible:true,IsLoaded:true},()=>"No editor window: "+Main.StatusText+" / "+EditorWindows.Current?.GetType().Name);
        Assert.True(Main.IsEditorOpen);
        return (T)EditorWindows.Current!;
    }

    /// <summary>Waits until <paramref name="done"/>, letting the UI thread and the kernel's background work go on.</summary>
    public static async Task Until(Func<bool> done,Func<string>? state=null,int seconds=60)
    {
        var end=DateTime.UtcNow.AddSeconds(seconds);
        while(!done()&&DateTime.UtcNow<end){Dispatcher.UIThread.RunJobs();await Task.Delay(20);}
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(),"Not there in time: "+state?.Invoke());
    }
    public static async Task Settle(int milliseconds=100)
    {
        var end=DateTime.UtcNow.AddMilliseconds(milliseconds);
        while(DateTime.UtcNow<end){Dispatcher.UIThread.RunJobs();await Task.Delay(10);}
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A key as the keyboard gives it to the window (Avalonia's headless input).</summary>
    public static void Press(Window window,PhysicalKey key)
    {
        bool closed=false;void OnClosed(object? sender,EventArgs e)=>closed=true;
        window.Closed+=OnClosed;
        try
        {
            window.KeyPressQwerty(key,RawInputModifiers.None);
            // A key that closed the window (Esc) has no window left to come up in.
            if(!closed)window.KeyReleaseQwerty(key,RawInputModifiers.None);
        }
        finally{window.Closed-=OnClosed;}
        Dispatcher.UIThread.RunJobs();
    }
    /// <summary>A click on a button as the user's click runs it: its command, else its Click handlers.</summary>
    public static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled,(button.Name??button.Content?.ToString())+" is not enabled");
        if(button.Command is {} command)command.Execute(button.CommandParameter);
        else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    public static T Find<T>(Window window,string name) where T:Control=>window.FindControl<T>(name)??throw new Xunit.Sdk.XunitException("No control "+name);
    public static IEnumerable<Control> Controls(Control root)=>root.GetLogicalDescendants().OfType<Control>();
    public static Task Closed(Window window)
    {
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>closed.TrySetResult();
        return closed.Task;
    }
    public static async Task WaitClosed(Task closed,Func<string>? state=null)=>await Until(()=>closed.IsCompleted,state);

    /// <summary>
    /// The three buttons Enter and Esc run are in the window and not shown; in their place the line that names the keys (as the WPF
    /// interface since 2026-12-05).
    /// </summary>
    public static void AssertKeysInsteadOfButtons(Window window)
    {
        foreach(var name in new[]{"PreviewButton","ConfirmButton","CancelButton"})Assert.False(Find<Button>(window,name).IsVisible,name+" is shown.");
        Assert.Equal(DialogEnterAction.Preview,DialogKeys.GetEnterAction(Find<Button>(window,"PreviewButton")));
        Assert.Equal(DialogEnterAction.Confirm,DialogKeys.GetEnterAction(Find<Button>(window,"ConfirmButton")));
        Assert.True(Find<Button>(window,"CancelButton").IsCancel);
        // Nor small ✓ / ✕ stand-ins for them (removed at the user's request on 2026-12-05).
        Assert.DoesNotContain(Controls(window).OfType<Button>(),b=>b.Content as string is "✓" or "✕");
        var hint=Assert.Single(Controls(window).OfType<TextBlock>(),t=>AutomationProperties.GetAutomationId(t)=="EditorKeysHint");
        Assert.True(hint.IsEffectivelyVisible);Assert.Equal(Cadoryx.Lang.Strings.Strings.EditorKeysHint,hint.Text);
        Assert.Same(Find<Button>(window,"ConfirmButton").GetLogicalParent(),hint.GetLogicalParent());
    }

    /// <summary>The question about unsaved changes, open in the editor window's own dialog host.</summary>
    public static ConfirmationDialog Question(IUnsavedChangesEditor editor)
    {
        var host=DialogHosts.Get(editor.DialogIdentifier);
        Assert.NotNull(host);Assert.StartsWith("Editor.",editor.DialogIdentifier);
        Assert.True(host!.IsOpen,"No question is open.");
        return Assert.IsType<ConfirmationDialog>(host.CurrentContent);
    }
    public static void Answer(ConfirmationDialog question,string button)
    {
        var target=button=="Cancel"?question.GetLogicalDescendants().OfType<Button>().Single(b=>b.IsCancel):question.FindControl<Button>(button)!;
        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // An editor that is still open is closed first: the main window does not close over an open editor.
            if(EditorWindows.Current is {} open)
            {
                var closed=Closed(open);var closing=EditorWindows.CloseAsync();
                for(int i=0;i<100&&!closed.IsCompleted;i++)
                {
                    foreach(var host in Controls(open).OfType<DialogHost>().Where(h=>h.CurrentContent is ConfirmationDialog))
                        Answer((ConfirmationDialog)host.CurrentContent!,"DiscardButton");
                    await Settle(50);
                }
                _=closing;
            }
            await Until(()=>!Main.IsEditorOpen,()=>"The editor did not close.");
        }
        finally
        {
            Window.CloseAfterSmoke();
            await Services.DisposeAsync();
            data.Dispose();
        }
    }
}
