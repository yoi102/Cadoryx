using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Cadoryx.Commands;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Editor windows beside the main window (2026-11-27): they are modeless and owned by the main window, docked at its left edge, and the main
/// viewport still turns and zooms while one is open. What would change the document under the editor is refused with a message.
/// </summary>
public sealed partial class EditorWindowTests
{
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);

    [ViewportFact]
    public Task AnEditorIsModelessTheMainViewportStillNavigatesAndTheDocumentDoesNotChange()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);viewport.FitAll();await HiddenDesktop.Settle(50);
        var state=document.Session.Snapshot.StateId;

        // Before 2026-11-27 this call did not return until the editor closed, and the main window could not be used meanwhile.
        var editing=main.EditParametersCommand.ExecuteAsync(null);
        await Until(()=>EditorWindows.Current is {IsLoaded:true});var editor=Assert.IsType<ParameterEditorWindow>(EditorWindows.Current);
        Assert.False(editing.IsCompleted);Assert.True(main.IsEditorOpen);Assert.Same(window,editor.Owner);
        Assert.True(IsWindowEnabled(new WindowInteropHelper(window).Handle),"The main window is disabled as by a modal dialog.");
        Assert.True(document.IsLockedByEditor);Assert.True(main.FitViewCommand.CanExecute(null));

        // Docked beside the viewport: at the left edge of the main window, centred on its height, inside the work area.
        var area=SystemParameters.WorkArea;var source=PresentationSource.FromVisual(window)!;
        var origin=source.CompositionTarget!.TransformFromDevice.Transform(window.PointToScreen(new Point(0,0)));
        Assert.Equal(Math.Clamp(origin.X+EditorWindows.Margin,area.Left,area.Right-editor.Width),editor.Left,1);
        Assert.Equal(Math.Clamp(origin.Y+(window.ActualHeight-editor.Height)/2,area.Top,area.Bottom-editor.Height),editor.Top,1);
        Assert.True(editor.Top>=area.Top-0.5&&editor.Top+editor.Height<=area.Bottom+0.5);

        // The main viewport zooms with the wheel and takes a standard view and a display mode.
        var (w,h)=Size(host);var before=viewport.CaptureCamera();
        SendMessageW(host.Handle,0x20A,120<<16,At(w/2,h/2));await HiddenDesktop.Settle(50);
        Assert.NotEqual(before.Scale,viewport.CaptureCamera().Scale);
        // The standard view animates for 320 ms and eases in, so 50 ms in it had sometimes turned less than 0.1 rad: wait for the turn.
        var turned=viewport.CaptureCamera();main.SetViewCommand.Execute("Top");
        for(int i=0;i<100&&Angle(turned,viewport.CaptureCamera())<=0.1;i++)await HiddenDesktop.Settle(20);
        Assert.True(Angle(turned,viewport.CaptureCamera())>0.1,"The standard view did not turn the camera.");
        main.SetDisplayCommand.Execute(nameof(CadDisplayMode.Wireframe));Assert.Equal(CadDisplayMode.Wireframe,document.CurrentDisplayMode);

        // A command that changes the document is refused, and says why.
        main.StatusText="";await ((IAsyncRelayCommand)main.UndoCommand).ExecuteAsync(null);
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);Assert.Equal(state,document.Session.Snapshot.StateId);Assert.Single(document.Session.Snapshot.Bodies);
        main.StatusText="";await ((IAsyncRelayCommand)main.NewCommand).ExecuteAsync(null);
        Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);Assert.Single(main.Documents);
        await main.EditDatumsCommand.ExecuteAsync(null);Assert.Same(editor,EditorWindows.Current);

        // The Properties panel takes no input meanwhile.
        var modeling=Tree(window).OfType<PropertiesToolboxView>().First(v=>v.IsVisible);
        var press=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseDownEvent};
        main.StatusText="";Tree(modeling).OfType<FrameworkElement>().Last(e=>e.IsVisible).RaiseEvent(press);
        Assert.True(press.Handled);Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);

        // Esc keeps its meaning in the editor: its Cancel button closes it, and the document can change again.
        Escape(editor);await Until(()=>editing.IsCompleted);
        Assert.False(main.IsEditorOpen);Assert.Null(EditorWindows.Current);Assert.False(document.IsLockedByEditor);
        await ((IAsyncRelayCommand)main.UndoCommand).ExecuteAsync(null);Assert.Empty(document.Session.Snapshot.Bodies);
        press=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseDownEvent};
        Tree(modeling).OfType<FrameworkElement>().Last(e=>e.IsVisible).RaiseEvent(press);Assert.False(press.Handled);
    });

    [ViewportFact]
    public Task ClosingTheMainWindowAsksTheOpenEditorFirst()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        var saved=Path.Combine(Path.GetTempPath(),"cadoryx-"+Guid.NewGuid().ToString("N")+".cadoryx");
        try{await main.ActiveDocument!.Session.SaveAsync(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Cadoryx.Kernel.Abstractions.IDocumentStorage>(provider),saved);}
        catch{File.Delete(saved);throw;}
        var editing=main.MechanismCommand.ExecuteAsync(null);
        await Until(()=>EditorWindows.Current is {IsLoaded:true});var editor=Assert.IsType<MechanismEditorWindow>(EditorWindows.Current);
        Assert.True(main.IsEditorOpen);
        // The close of the main window starts with the editor's own close; an unchanged editor closes without a question.
        Assert.True(await main.CloseAllAsync());await Until(()=>editing.IsCompleted);
        await Until(()=>!editor.IsLoaded);Assert.False(main.IsEditorOpen);Assert.Empty(main.Documents);Assert.Null(EditorWindows.Current);
        await ((IAsyncRelayCommand)main.NewCommand).ExecuteAsync(null);Assert.Single(main.Documents);
        File.Delete(saved);
    });
}
