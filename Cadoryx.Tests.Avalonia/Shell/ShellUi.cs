using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>What the tests of the ribbon and the status bar share: finding controls, clicking them as the mouse does, the WPF sources.</summary>
internal static class ShellUi
{
    /// <summary>The controls under <paramref name="root"/> in the logical tree, with the items of the context menus of the controls.</summary>
    public static IEnumerable<ILogical> Tree(ILogical root)
    {
        yield return root;
        if(root is Control {ContextMenu:{} menu})foreach(var item in menu.Items.OfType<ILogical>())foreach(var inner in Tree(item))yield return inner;
        foreach(var child in root.LogicalChildren)foreach(var inner in Tree(child))yield return inner;
    }
    public static T ById<T>(ILogical root,string id) where T:Control=>
        Assert.Single(Tree(root).OfType<T>().Distinct(),c=>AutomationProperties.GetAutomationId(c)==id);
    public static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();window.UpdateLayout();Dispatcher.UIThread.RunJobs();
    }
    /// <summary>A left click in the middle of <paramref name="control"/>, as the mouse gives it.</summary>
    public static void Click(Window window,Control control)
    {
        Settle(window);
        Assert.True(control.IsEffectivelyVisible,AutomationProperties.GetAutomationId(control)+" is not shown");
        var center=control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),window)??throw new InvalidOperationException("Not in the window.");
        window.MouseDown(center,MouseButton.Left,RawInputModifiers.None);
        window.MouseUp(center,MouseButton.Left,RawInputModifiers.None);
        Settle(window);
    }
    /// <summary>The repository's folder, from where this file was compiled (the build output is elsewhere).</summary>
    public static string Repository([CallerFilePath] string path="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!,"..",".."));
    public static string WpfView(string name)=>Path.Combine(Repository(),"Cadoryx.wpf","Views",name);
    /// <summary>The object at a binding path ("ActiveDocument.Review.FocusCommand") of <paramref name="source"/>; null when a step is null.</summary>
    public static object? Resolve(object source,string path)
    {
        object? value=source;
        foreach(var step in path.Split('.'))
        {
            if(value is null)return null;
            var property=value.GetType().GetProperty(step)??throw new InvalidOperationException($"{value.GetType().Name} has no {step} ({path}).");
            value=property.GetValue(value);
        }
        return value;
    }
}
