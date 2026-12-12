using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Cadoryx.Ava.Controls;

/// <summary>What Enter does in an editor window, as in other CAD dialogs.</summary>
public enum DialogEnterAction {None,Preview,Confirm}

/// <summary>
/// Enter in an editor window keeps what the editor has made: it confirms, or, while confirming still needs a preview, calculates the
/// preview first and confirms when it is there. Esc cancels. The value being typed is committed before either runs. Enter and Esc keep
/// their usual meaning in a multi-line box, an open drop-down, a data grid and on a focused button. A value the user changes is previewed
/// by itself a moment later (<see cref="LivePreview"/>). Mark the buttons with <c>c:DialogKeys.EnterAction="Confirm"</c> / <c>"Preview"</c>;
/// the button with IsCancel cancels. As in the WPF interface (Cadoryx.wpf/Controls/DialogKeys.cs, since 2026-12-05) these buttons are
/// not shown: they only say which commands the keys run, and a line of text in their place names the keys.
/// </summary>
public static class DialogKeys
{
    public static readonly AttachedProperty<DialogEnterAction> EnterActionProperty=
        AvaloniaProperty.RegisterAttached<Button,DialogEnterAction>("EnterAction",typeof(DialogKeys));
    public static DialogEnterAction GetEnterAction(Control element)=>element.GetValue(EnterActionProperty);
    public static void SetEnterAction(Control element,DialogEnterAction value)=>element.SetValue(EnterActionProperty,value);
    /// <summary>
    /// Marks a button that is pressed, when it can be, before the preview is calculated by Enter: an editor whose form has to be handed over
    /// first ("Apply this row" of the parameters, "Apply plane" of the datums).
    /// </summary>
    public static readonly AttachedProperty<bool> BeforePreviewProperty=
        AvaloniaProperty.RegisterAttached<Button,bool>("BeforePreview",typeof(DialogKeys));
    public static bool GetBeforePreview(Control element)=>element.GetValue(BeforePreviewProperty);
    public static void SetBeforePreview(Control element,bool value)=>element.SetValue(BeforePreviewProperty,value);
    private static readonly AttachedProperty<bool> HookedProperty=AvaloniaProperty.RegisterAttached<Window,bool>("Hooked",typeof(DialogKeys));

    static DialogKeys()
    {
        EnterActionProperty.Changed.AddClassHandler<Button>((button,e)=>
        {
            if(e.NewValue is not DialogEnterAction action||action==DialogEnterAction.None)return;
            if(button.IsAttachedToVisualTree())Hook(button);else button.AttachedToVisualTree+=(_,_)=>Hook(button);
            if(action==DialogEnterAction.Confirm&&!button.IsSet(ToolTip.TipProperty))
            {
                // A Confirm button is disabled until a preview has been calculated; it says so instead of just being grey (2026-12-01).
                ToolTip.SetShowOnDisabled(button,true);
                void Explain()=>ToolTip.SetTip(button,button.IsEffectivelyEnabled?null:Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ConfirmNeedsPreview",Cadoryx.Lang.Strings.Strings.Culture));
                button.PropertyChanged+=(_,p)=>{if(p.Property==InputElement.IsEffectivelyEnabledProperty)Explain();};Explain();
            }
        });
    }

    /// <summary>Whether a button marked <see cref="BeforePreviewProperty"/> under <paramref name="root"/> has something to hand over.</summary>
    internal static bool HasPending(Control root)=>Buttons(root).Any(b=>GetBeforePreview(b)&&HostShown(b)&&(b.Command?.CanExecute(b.CommandParameter)??false));
    /// <summary>Presses the buttons marked <see cref="BeforePreviewProperty"/> under <paramref name="root"/> that can run now.</summary>
    internal static void Prepare(Control root)
    {
        foreach(var button in Buttons(root).Where(b=>GetBeforePreview(b)&&HostShown(b)&&(b.Command?.CanExecute(b.CommandParameter)??b.IsEnabled)).ToArray())Run(button);
    }

    private static void Hook(Button button)
    {
        if(TopLevel.GetTopLevel(button) is not Window window||window.GetValue(HookedProperty))return;
        window.SetValue(HookedProperty,true);
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>
        {
            if(e.Key==Key.Enter&&e.KeyModifiers==KeyModifiers.None&&!e.Handled&&Handle(window,Focused(window)))e.Handled=true;
        },RoutingStrategies.Tunnel);
        // Esc cancels. A Cancel button that is shown does it itself (IsCancel); one that is not shown is run here.
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>
        {
            if(e.Key==Key.Escape&&e.KeyModifiers==KeyModifiers.None&&!e.Handled&&Cancel(window))e.Handled=true;
        },RoutingStrategies.Bubble);
        Dispatcher.UIThread.Post(()=>{ShowKeysHint(window);ShowQuickActions(window);},DispatcherPriority.Loaded);
        var live=new LivePreview(window,LivePreview.DefaultDelay);
        // Only the user's own input arms the live preview, so a failed preview is not retried in a loop.
        window.AddHandler(InputElement.KeyUpEvent,(_,e)=>{if(e.Key is not (Key.Enter or Key.Escape or Key.Tab))live.Arm();},RoutingStrategies.Tunnel);
        // Clicking a button (Preview, Confirm, Cancel) is a command, not a changed value.
        window.AddHandler(InputElement.PointerReleasedEvent,(_,e)=>{if((e.Source as Visual)?.FindAncestorOfType<Button>(true) is null)live.Arm();},RoutingStrategies.Tunnel,true);
        window.Closed+=(_,_)=>live.Stop();
        // Only a choice made in the list the user is in: a list the view model reloads or a value set in code is not the user's change.
        window.AddHandler(SelectingItemsControl.SelectionChangedEvent,(_,e)=>
        {
            if(e.Source is SelectingItemsControl {IsKeyboardFocusWithin:true} or ComboBox {IsDropDownOpen:true})live.Arm();
        },RoutingStrategies.Bubble,true);
    }
    private static Control? Focused(Window window)=>window.FocusManager?.GetFocusedElement() as Control;

    /// <summary>
    /// Recalculates the preview shortly after the user changes a value, as other CAD dialogs show the result live. A change arms it; the
    /// next view-model change (the value reaching it) starts a short wait, then the preview runs if confirming needs one.
    /// </summary>
    internal sealed class LivePreview
    {
        internal static readonly TimeSpan DefaultDelay=TimeSpan.FromMilliseconds(500);
        private readonly Control root;
        private readonly DispatcherTimer timer;
        private INotifyPropertyChanged? source;
        private bool armed,stopped;
        internal int Runs {get;private set;}
        internal LivePreview(Control root,TimeSpan delay)
        {
            this.root=root;
            timer=new DispatcherTimer(DispatcherPriority.Background){Interval=delay};
            timer.Tick+=(_,_)=>Fire();
            root.DataContextChanged+=(_,_)=>Attach();
            ExternalInputArrived+=OnExternalInput;
            Attach();
        }
        private void OnExternalInput()=>Arm();
        internal void Arm(){if(!stopped)armed=true;}
        internal void Stop()
        {
            stopped=true;armed=false;timer.Stop();
            ExternalInputArrived-=OnExternalInput;
            if(source is not null)source.PropertyChanged-=OnChanged;
            source=null;
        }
        private void Attach()
        {
            if(source is not null)source.PropertyChanged-=OnChanged;
            if(stopped){source=null;return;}
            source=root.DataContext as INotifyPropertyChanged;
            if(source is not null)source.PropertyChanged+=OnChanged;
        }
        private void OnChanged(object? sender,PropertyChangedEventArgs e){if(!armed)return;timer.Stop();timer.Start();}
        internal void Fire()
        {
            timer.Stop();
            if(!armed||stopped)return;
            armed=false;
            // A row that is still being typed is handed over only by Enter: a pause in the middle of a name or a value would apply half of it.
            if(HasPending(root))return;
            var buttons=Carriers(root);
            if(buttons.Any(b=>GetEnterAction(b)==DialogEnterAction.Confirm&&CanRun(b)))return;
            if(buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&CanRun(b)) is not {} preview)return;
            Run(preview);Runs++;
        }
    }

    /// <summary>
    /// Runs Enter for the buttons under <paramref name="root"/>: Confirm when it can run; else Preview, and Confirm once the preview is there
    /// (one Enter keeps a changed value). False when Enter belongs to the focused control or nothing can run.
    /// </summary>
    internal static bool Handle(Control root,Control? focused)
    {
        if(KeepsKey(focused))return false;
        var buttons=Carriers(root);
        if(buttons.Length==0)return false;
        CommitFocused(focused);
        Prepare(root);
        var confirm=buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Confirm);
        if(confirm is not null&&CanRun(confirm)){Run(confirm);return true;}
        if(buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&CanRun(b)) is not {} preview)return false;
        Run(preview);
        if(confirm is null)return true;
        void Keep(){if(CanRun(confirm))Run(confirm);}
        // A preview that is calculated in the background is kept when it has come.
        if(preview.Command is CommunityToolkit.Mvvm.Input.IAsyncRelayCommand {ExecutionTask:{IsCompleted:false} running})
            _=running.ContinueWith(_=>Dispatcher.UIThread.Post(Keep,DispatcherPriority.Background),TaskScheduler.Default);
        else Keep();
        return true;
    }

    /// <summary>Runs Esc for the Cancel button under <paramref name="root"/> that is not shown; false when there is none to run.</summary>
    internal static bool Cancel(Control root)
    {
        var focused=TopLevel.GetTopLevel(root)?.FocusManager?.GetFocusedElement() as Control;
        if(focused?.FindLogicalAncestorOfType<ComboBox>(true) is {IsDropDownOpen:true})return false;
        if(Buttons(root).FirstOrDefault(b=>b.IsCancel&&!b.IsVisible&&HostShown(b)&&CanRun(b)) is not {} cancel)return false;
        Run(cancel);return true;
    }

    /// <summary>Whether Enter belongs to the control that has the focus.</summary>
    internal static bool KeepsKey(Control? focused)=>
        focused is Button||focused is TextBox {AcceptsReturn:true}||focused?.FindLogicalAncestorOfType<ComboBox>(true) is {IsDropDownOpen:true}||
        focused?.FindLogicalAncestorOfType<DataGrid>(true) is not null;

    /// <summary>
    /// Tells the view model the value that is being typed. Avalonia's text boxes update their source as they change unless the binding says
    /// LostFocus; the focus is taken from the field and given back so such a binding updates too.
    /// </summary>
    internal static void CommitFocused(Control? focused)
    {
        if(focused is null||TopLevel.GetTopLevel(focused) is not {} top)return;
        top.Focus();
        focused.Focus();
    }

    // The buttons that say which commands Enter runs, shown or not, but not inside something that is put away (a tab page, a collapsed section).
    private static Button[] Carriers(Control root)=>[..Buttons(root).Where(b=>GetEnterAction(b)!=DialogEnterAction.None&&HostShown(b))];
    private static IEnumerable<Button> Buttons(Control root)=>root.GetLogicalDescendants().OfType<Button>();
    private static bool CanRun(Button button)=>button.IsEnabled&&(button.Command?.CanExecute(button.CommandParameter)??true);
    private static void Run(Button button)
    {
        if(button.Command is {} command)command.Execute(button.CommandParameter);
        else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static bool HostShown(Control element)=>element.GetLogicalParent() is not Control host||Shown(host);
    private static bool Shown(Control element)
    {
        for(ILogical? current=element;current is not null;current=current.LogicalParent)
        {
            if(current is Control {IsVisible:false})return false;
            if(current is Expander {IsExpanded:false} expander&&!ReferenceEquals(current,element))return false;
            if(current is TabItem {IsSelected:false})return false;
        }
        return true;
    }

    /// <summary>In the place of the buttons that are not shown: a line that names the keys, put before the first of them in their panel.</summary>
    internal static void ShowKeysHint(Control root)
    {
        var hidden=Buttons(root).Where(b=>!b.IsVisible&&(GetEnterAction(b)!=DialogEnterAction.None||b.IsCancel)).ToArray();
        if(hidden.FirstOrDefault() is not {} first||first.GetLogicalParent() is not Panel panel||panel.Children.OfType<TextBlock>().Any(t=>ReferenceEquals(t.Tag,KeysHintTag)))return;
        var hint=new TextBlock
        {
            Text=Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("EditorKeysHint",Cadoryx.Lang.Strings.Strings.Culture)??"Changes are previewed by themselves · Enter keeps · Esc cancels",
            Tag=KeysHintTag,Opacity=0.7,VerticalAlignment=VerticalAlignment.Center,Margin=new(8,0,0,0),TextWrapping=Avalonia.Media.TextWrapping.Wrap,
        };
        AutomationProperties.SetAutomationId(hint,"EditorKeysHint");
        panel.Children.Insert(panel.Children.IndexOf(first),hint);
    }
    /// <summary>Raised when a 3D viewport pick feeds an open editor window so LivePreview arms automatically.</summary>
    public static event Action? ExternalInputArrived;
    public static void NotifyExternalInput()=>ExternalInputArrived?.Invoke();
    private static readonly object QuickActionsTag=new();
    /// <summary>Compact mouse-clickable ✓ / ✕ chips beside EditorKeysHint on real editor windows (without altering hidden Enter/Cancel button contracts).</summary>
    private static void ShowQuickActions(Window window)
    {
        var hidden=Buttons(window).Where(b=>!b.IsVisible&&(GetEnterAction(b)!=DialogEnterAction.None||b.IsCancel)).ToArray();
        if(hidden.FirstOrDefault() is not {} first||first.GetLogicalParent() is not Panel panel||panel.Children.OfType<Button>().Any(b=>ReferenceEquals(b.Tag,QuickActionsTag)))return;
        var ok=new Button
        {
            Content="✓",Tag=QuickActionsTag,MinWidth=30,Padding=new Thickness(8,2),Margin=new Thickness(8,0,0,0),Focusable=false
        };
        ToolTip.SetTip(ok,Cadoryx.Lang.Strings.Strings.Confirm+" (Enter)");
        AutomationProperties.SetAutomationId(ok,"QuickConfirmAction");
        ok.Click+=(_,_)=>Handle(window,null);
        var cancel=new Button
        {
            Content="✕",Tag=QuickActionsTag,MinWidth=30,Padding=new Thickness(8,2),Margin=new Thickness(4,0,0,0),Focusable=false
        };
        ToolTip.SetTip(cancel,Cadoryx.Lang.Strings.Strings.Cancel+" (Esc)");
        AutomationProperties.SetAutomationId(cancel,"QuickCancelAction");
        cancel.Click+=(_,_)=>Cancel(window);
        panel.Children.Add(ok);panel.Children.Add(cancel);
    }
    internal static readonly object KeysHintTag=new();
}
