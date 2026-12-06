using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>What the dialog tests do with the headless windows: let them settle, wait for a state, find controls, click and press.</summary>
internal static class Ui
{
    /// <summary>Runs the dispatcher's work and lays out every window shown.</summary>
    public static void Settle(params TopLevel[] windows)
    {
        for(int i=0;i<3;i++)
        {
            Dispatcher.UIThread.RunJobs();
            foreach(var window in windows)window.UpdateLayout();
        }
        // The pointer and drag input is hit tested on what was last rendered: render what was laid out.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
    }
    /// <summary>Waits (letting the dispatcher run) until <paramref name="condition"/> holds; fails with <paramref name="state"/> after the timeout.</summary>
    public static async Task Until(Func<bool> condition,Func<string>? state=null,int timeoutMs=20000)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(true)
        {
            Dispatcher.UIThread.RunJobs();
            if(condition())return;
            if(watch.ElapsedMilliseconds>timeoutMs)Assert.Fail("Timed out"+(state is null?".":": "+state()));
            await Task.Delay(20);
        }
    }
    public static IEnumerable<T> All<T>(Visual root) where T:Visual=>root.GetSelfAndVisualDescendants().OfType<T>().Distinct();
    public static IEnumerable<T> Logical<T>(ILogical root)=>root.GetSelfAndLogicalDescendants().OfType<T>();
    public static T ById<T>(ILogical root,string id) where T:Control=>Logical<T>(root).Single(c=>AutomationProperties.GetAutomationId(c)==id);
    public static T Named<T>(Control scope,string name) where T:Control=>scope.FindControl<T>(name)??throw new Xunit.Sdk.XunitException($"No {typeof(T).Name} named {name}.");

    /// <summary>Clicks the middle of <paramref name="control"/> with the mouse, as the user does (hit testing, enabled state and all).</summary>
    public static void Click(Control control)
    {
        var top=TopLevel.GetTopLevel(control)??throw new Xunit.Sdk.XunitException("The control is not in a window.");
        Settle(top);
        control.BringIntoView();Settle(top);
        var point=control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),top)??throw new Xunit.Sdk.XunitException("The control has no place.");
        top.MouseMove(point,RawInputModifiers.None);
        top.MouseDown(point,MouseButton.Left,RawInputModifiers.None);
        top.MouseUp(point,MouseButton.Left,RawInputModifiers.None);
        Settle(top);
    }
    /// <summary>Presses a button as an accessibility client does (its click and command), wherever it is scrolled.</summary>
    public static void Press(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled,$"{button.Name??AutomationProperties.GetAutomationId(button)} is not enabled.");
        var peer=ControlAutomationPeer.CreatePeerForElement(button);
        var invoke=peer.GetProvider<IInvokeProvider>()??throw new Xunit.Sdk.XunitException("The button cannot be invoked.");
        invoke.Invoke();
        Dispatcher.UIThread.RunJobs();
    }
    /// <summary>Presses a key with the focus on <paramref name="control"/>.</summary>
    public static void Key(Control control,Key key,RawInputModifiers modifiers=RawInputModifiers.None)
    {
        var top=TopLevel.GetTopLevel(control)!;
        control.Focus();Dispatcher.UIThread.RunJobs();
        top.KeyPress(key,modifiers,PhysicalKey.None,null);
        Dispatcher.UIThread.RunJobs();
        // A key that closed its window (Esc) is released into nothing.
        if(TopLevel.GetTopLevel(control) is not null&&top.IsVisible)top.KeyRelease(key,modifiers,PhysicalKey.None,null);
        Dispatcher.UIThread.RunJobs();
    }
    /// <summary>Makes the main window large enough for the dialogs to show whole.</summary>
    public static void Enlarge(Window window){window.Width=1600;window.Height=1100;Settle(window);}
}
