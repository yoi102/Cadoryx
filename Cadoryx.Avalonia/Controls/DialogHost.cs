using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// A modal dialog over the main window's content, as Material Design's DialogHost is in the WPF interface: the content is dimmed and takes
/// no input while a dialog is open, and the dialog closes with a result. The native 3D views would draw over it (they are windows of their
/// own), so they are hidden while it is open, as the WPF interface does. One dialog at a time; showing another replaces the open one.
/// </summary>
public sealed class DialogHost : Panel
{
    public static readonly StyledProperty<Control?> HostedContentProperty=AvaloniaProperty.Register<DialogHost,Control?>(nameof(HostedContent));
    /// <summary>The window's content under the dialogs.</summary>
    public Control? HostedContent {get=>GetValue(HostedContentProperty);set=>SetValue(HostedContentProperty,value);}
    private readonly ContentControl contentPresenter=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    // Dimmed as Material Design's DialogHost leaves the window once it has faded in (2026-12-08, the WPF interface's pictures: white to
    // #AFAFAF, #323232 to #222222, a black of 31 %); it was half black.
    internal static readonly Color DimColour=Color.FromArgb(0x50,0,0,0);
    private readonly Border dim=new(){Background=new SolidColorBrush(DimColour),IsVisible=false};
    private readonly Border card=new(){CornerRadius=new(6),Padding=new(0),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
        BoxShadow=BoxShadows.Parse("0 4 24 0 #80000000"),MaxWidth=900};
    private readonly ContentControl dialogPresenter=new();
    private Session? session;

    public DialogHost()
    {
        card.Child=dialogPresenter;
        card.Bind(Border.BackgroundProperty,card.GetResourceObservable("SolidBackgroundFillColorBaseBrush"));
        dim.Child=card;
        Children.Add(contentPresenter);Children.Add(dim);
        AddHandler(KeyDownEvent,OnKeyDown,RoutingStrategies.Tunnel);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if(change.Property==HostedContentProperty)contentPresenter.Content=HostedContent;
    }
    /// <summary>The open dialog's content, or null.</summary>
    public object? CurrentContent=>session?.Content;
    public bool IsOpen=>session is not null;
    /// <summary>Whether the native 3D views are hidden while a dialog is open (the main window's host; an editor window has none under it).</summary>
    public bool SuspendsNativeViews {get;set;}=true;
    /// <summary>Raised when a dialog opens and when the last one closes.</summary>
    public event EventHandler? OpenChanged;

    /// <summary>Shows <paramref name="content"/> (a control, or a view model with a registered view) and completes with the result it closes with.</summary>
    public Task<object?> Show(object content)
    {
        session?.Complete(null);
        var opened=new Session(content);session=opened;
        dialogPresenter.Content=content;
        bool wasOpen=dim.IsVisible;
        dim.IsVisible=true;contentPresenter.IsEnabled=false;
        if(!wasOpen){if(SuspendsNativeViews)OcctViewportHost.SuspendAll(true);OpenChanged?.Invoke(this,EventArgs.Empty);}
        Dispatcher.UIThread.Post(()=>{if(ReferenceEquals(session,opened))FocusFirst();},DispatcherPriority.Loaded);
        return opened.Result;
    }
    /// <summary>Closes the open dialog with <paramref name="result"/>.</summary>
    public void Close(object? result=null)
    {
        if(session is not {} closing)return;
        session=null;dialogPresenter.Content=null;
        dim.IsVisible=false;contentPresenter.IsEnabled=true;
        if(SuspendsNativeViews)OcctViewportHost.SuspendAll(false);OpenChanged?.Invoke(this,EventArgs.Empty);
        closing.Complete(result);
    }
    private void FocusFirst()
    {
        if(dialogPresenter.Content is not Control control)return;
        foreach(var element in control.GetSelfAndLogicalDescendants().OfType<InputElement>())
            if(element.Focusable&&element.IsEffectivelyVisible&&element.IsEffectivelyEnabled){element.Focus(NavigationMethod.Tab);return;}
    }
    // Esc closes a dialog that has a Cancel button (IsCancel) by pressing it; Enter presses its default button (IsDefault).
    private void OnKeyDown(object? sender,KeyEventArgs e)
    {
        if(session is null||e.KeyModifiers!=KeyModifiers.None||dialogPresenter.Content is not Control control)return;
        if(e.Key is not (Key.Escape or Key.Enter))return;
        var button=control.GetSelfAndLogicalDescendants().OfType<Button>().FirstOrDefault(b=>b.IsEffectivelyVisible&&b.IsEffectivelyEnabled&&(e.Key==Key.Escape?b.IsCancel:b.IsDefault));
        if(button is null)return;
        // A multi-line text box keeps its Enter.
        if(e.Key==Key.Enter&&TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox {AcceptsReturn:true})return;
        e.Handled=true;
        button.Command?.Execute(button.CommandParameter);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    /// <summary>The dialog host a control of a dialog is in, to close it from the dialog (Material Design's CloseDialogCommand).</summary>
    public static DialogHost? Of(Control control)=>control.FindAncestorOfType<DialogHost>();
    /// <summary>Closes the dialog <paramref name="control"/> is in with <paramref name="result"/>.</summary>
    public static void CloseDialog(Control control,object? result)=>Of(control)?.Close(result);

    private sealed class Session(object content)
    {
        private readonly TaskCompletionSource<object?> result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public object Content {get;}=content;
        public Task<object?> Result=>result.Task;
        public void Complete(object? value)=>result.TrySetResult(value);
    }
}
