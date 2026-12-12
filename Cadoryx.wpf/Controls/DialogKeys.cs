using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Cadoryx.wpf.Controls;

/// <summary>What Enter does in an editor window, as in other CAD dialogs.</summary>
public enum DialogEnterAction { None, Preview, Confirm }

/// <summary>
/// Enter in an editor window keeps what the editor has made: it confirms, or, while confirming still needs a preview,
/// calculates the preview first and confirms when it is there. Esc cancels. The value being typed is committed before either
/// runs. Enter and Esc keep their usual meaning in a multi-line box, an open drop-down, a data grid and on a focused button.
/// A value the user changes is previewed by itself a moment later (<see cref="LivePreview"/>).
/// Mark the buttons with <c>DialogKeys.EnterAction="Confirm"</c> / <c>"Preview"</c>; the button with IsCancel cancels.
/// Since 2026-12-05 (user, of the editors' Calculate preview, Confirm and Cancel buttons: "要去改") these buttons are not shown:
/// they are collapsed in the XAML and only say which commands the keys run; a line of text in their place names the keys.
/// </summary>
public static class DialogKeys
{
    public static readonly DependencyProperty EnterActionProperty=DependencyProperty.RegisterAttached("EnterAction",
        typeof(DialogEnterAction),typeof(DialogKeys),new PropertyMetadata(DialogEnterAction.None,OnEnterActionChanged));
    public static DialogEnterAction GetEnterAction(DependencyObject element)=>(DialogEnterAction)element.GetValue(EnterActionProperty);
    public static void SetEnterAction(DependencyObject element,DialogEnterAction value)=>element.SetValue(EnterActionProperty,value);

    /// <summary>
    /// Marks a button that is pressed, when it can be, before the preview is calculated by Enter: an editor whose
    /// form has to be handed over first ("Apply this row" of the parameters, "Apply plane" of the datums). 2026-12-06: before, a
    /// row that was typed was neither previewed by itself nor by Enter, and the status asked for its button to be clicked first.
    /// </summary>
    public static readonly DependencyProperty BeforePreviewProperty=DependencyProperty.RegisterAttached("BeforePreview",
        typeof(bool),typeof(DialogKeys),new PropertyMetadata(false));
    public static bool GetBeforePreview(DependencyObject element)=>(bool)element.GetValue(BeforePreviewProperty);
    public static void SetBeforePreview(DependencyObject element,bool value)=>element.SetValue(BeforePreviewProperty,value);
    /// <summary>Whether a button marked <see cref="BeforePreviewProperty"/> under <paramref name="root"/> has something to hand over.</summary>
    internal static bool HasPending(DependencyObject root)=>
        Descendants(root).OfType<ButtonBase>().Any(b=>GetBeforePreview(b)&&HostShown(b)&&(b.Command?.CanExecute(b.CommandParameter)??false));
    /// <summary>Presses the buttons marked <see cref="BeforePreviewProperty"/> under <paramref name="root"/> that can run now.</summary>
    internal static void Prepare(DependencyObject root)
    {
        // The command is asked itself: the button, which is not shown, was last told whether it is enabled when the window opened.
        foreach(var button in Descendants(root).OfType<ButtonBase>().Where(b=>GetBeforePreview(b)&&HostShown(b)&&(b.Command?.CanExecute(b.CommandParameter)??b.IsEnabled)).ToArray())Run(button);
    }

    private static readonly DependencyProperty HookedProperty=DependencyProperty.RegisterAttached("Hooked",typeof(bool),typeof(DialogKeys));

    private static void OnEnterActionChanged(DependencyObject d,DependencyPropertyChangedEventArgs e)
    {
        if(d is not ButtonBase button||(DialogEnterAction)e.NewValue==DialogEnterAction.None)return;
        if(button.IsLoaded)Hook(button);else button.Loaded+=(_,_)=>Hook(button);
        if((DialogEnterAction)e.NewValue==DialogEnterAction.Confirm&&button.ReadLocalValue(FrameworkElement.ToolTipProperty)==DependencyProperty.UnsetValue)
        {
            // A Confirm button is disabled until a preview has been calculated; it says so instead of just being grey (2026-12-01).
            ToolTipService.SetShowOnDisabled(button,true);
            void Explain()=>button.ToolTip=button.IsEnabled?null:Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ConfirmNeedsPreview",Cadoryx.Lang.Strings.Strings.Culture);
            button.IsEnabledChanged+=(_,_)=>Explain();Explain();
        }
    }
    private static void Hook(ButtonBase button)
    {
        if(Window.GetWindow(button) is not {} window||(bool)window.GetValue(HookedProperty))return;
        window.SetValue(HookedProperty,true);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&!e.Handled&&Handle(window,Keyboard.FocusedElement as DependencyObject))e.Handled=true;};
        // Esc cancels. A Cancel button that is shown does it itself (IsCancel); one that is not shown is not asked by WPF.
        window.KeyDown+=(_,e)=>{if(e.Key==Key.Escape&&Keyboard.Modifiers==ModifierKeys.None&&!e.Handled&&Cancel(window))e.Handled=true;};
        ShowKeysHint(window);
        ShowQuickActions(window);
        var live=new LivePreview(window,LivePreview.DefaultDelay);
        // Only the user's own input arms the live preview, so a failed preview is not retried in a loop.
        window.PreviewKeyUp+=(_,e)=>{if(e.Key is not (Key.Enter or Key.Escape or Key.Tab))live.Arm();};
        // Clicking a button (Preview, Confirm, Cancel) is a command, not a changed value.
        window.PreviewMouseUp+=(_,e)=>{if(Ancestor<Button>(e.OriginalSource as DependencyObject) is null)live.Arm();};
        window.Closed+=(_,_)=>live.Stop();
        // Only a choice made in the list the user is in: a list the view model reloads or a value set in code is not the user's change,
        // even while the focus is elsewhere in the window (it would start a preview nobody asked for).
        window.AddHandler(Selector.SelectionChangedEvent,new RoutedEventHandler((_,e)=>{if(e.OriginalSource is Selector{IsKeyboardFocusWithin:true} or ComboBox{IsDropDownOpen:true})live.Arm();}),true);
    }

    /// <summary>
    /// Recalculates the preview shortly after the user changes a value, as other CAD dialogs show the result live.
    /// A change arms it; the next view-model change (the value reaching it) starts a short wait, then the preview runs
    /// if confirming needs one. Nothing runs again until the user changes something else.
    /// </summary>
    internal sealed class LivePreview
    {
        internal static readonly TimeSpan DefaultDelay=TimeSpan.FromMilliseconds(500);
        private readonly FrameworkElement root;
        private readonly DispatcherTimer timer;
        private System.ComponentModel.INotifyPropertyChanged? source;
        private bool armed,stopped;
        internal int Runs {get;private set;}

        internal LivePreview(FrameworkElement root,TimeSpan delay)
        {
            this.root=root;
            timer=new DispatcherTimer(DispatcherPriority.Background,root.Dispatcher){Interval=delay};
            timer.Tick+=(_,_)=>Fire();
            root.DataContextChanged+=(_,_)=>Attach();
            ExternalInputArrived+=OnExternalInput;
            Attach();
        }
        private void OnExternalInput()=>Arm();
        internal void Arm(){if(!stopped)armed=true;}
        /// <summary>Detaches from the view model and stops the timer, when the window closes.</summary>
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
            source=root.DataContext as System.ComponentModel.INotifyPropertyChanged;
            if(source is not null)source.PropertyChanged+=OnChanged;
        }
        private void OnChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
        {
            if(!armed)return;
            timer.Stop();timer.Start();
        }
        internal void Fire()
        {
            timer.Stop();
            if(!armed||stopped)return;
            armed=false;
            // A row that is still being typed (the parameters', the datums') is not handed over by a pause, only by Enter: a pause in
            // the middle of a name or a value would apply half of it, move the row and change the box under the cursor. Its
            // preview waits for Enter too.
            if(HasPending(root))return;
            var buttons=Carriers(root);
            if(buttons.Any(b=>GetEnterAction(b)==DialogEnterAction.Confirm&&CanRun(b)))return;
            if(buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&CanRun(b)) is not {} preview)return;
            Run(preview);Runs++;
        }
    }

    /// <summary>
    /// Runs Enter for the buttons under <paramref name="root"/>: Confirm when it can run; else Preview, and Confirm once the
    /// preview is there (one Enter keeps a changed value). False when Enter belongs to the focused control or nothing can run.
    /// </summary>
    internal static bool Handle(DependencyObject root,DependencyObject? focused)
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
        {
            var dispatcher=preview.Dispatcher;
            _=running.ContinueWith(_=>dispatcher.BeginInvoke(DispatcherPriority.Background,Keep),System.Threading.Tasks.TaskScheduler.Default);
        }
        else Keep();
        return true;
    }

    /// <summary>Runs Esc for the Cancel button under <paramref name="root"/> that is not shown; false when there is none to run.</summary>
    internal static bool Cancel(DependencyObject root)
    {
        if(Ancestor<ComboBox>(Keyboard.FocusedElement as DependencyObject) is {IsDropDownOpen:true})return false;
        if(Descendants(root).OfType<Button>().FirstOrDefault(b=>b.IsCancel&&b.Visibility!=Visibility.Visible&&HostShown(b)&&CanRun(b)) is not {} cancel)return false;
        Run(cancel);return true;
    }

    /// <summary>Whether Enter belongs to the control that has the focus.</summary>
    internal static bool KeepsKey(DependencyObject? focused)=>
        focused is ButtonBase||focused is TextBox {AcceptsReturn:true}||Ancestor<ComboBox>(focused) is {IsDropDownOpen:true}||Ancestor<DataGrid>(focused) is not null;

    /// <summary>
    /// Tells the view model the value that is being typed: a text box tells when it is left, and so do some number boxes. The
    /// focus is taken from the field and given back, without needing another control to take it.
    /// </summary>
    internal static void CommitFocused(DependencyObject? focused)
    {
        if(focused is TextBox box)box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if(focused is not IInputElement element)return;
        if(FocusManager.GetFocusScope(focused) is {} scope)FocusManager.SetFocusedElement(scope,null);
        Keyboard.ClearFocus();
        element.Focus();
    }

    // The buttons that say which commands Enter runs. They are found whether they are shown or not (since 2026-12-05 they are
    // collapsed in the editors' XAML), but not inside something that is put away (a page of a tab, a collapsed section).
    private static ButtonBase[] Carriers(DependencyObject root)=>
        [..Descendants(root).OfType<ButtonBase>().Where(b=>GetEnterAction(b)!=DialogEnterAction.None&&HostShown(b))];
    private static bool CanRun(ButtonBase button)=>button.IsEnabled&&(button.Command?.CanExecute(button.CommandParameter)??true);
    private static void Run(ButtonBase button)
    {
        if(button.Command is {} command)command.Execute(button.CommandParameter);
        else button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    private static bool HostShown(UIElement element)=>VisualTreeHelper.GetParent(element) is not UIElement host||Shown(host);

    /// <summary>
    /// In the place of the buttons that are not shown: a line that names the keys. Put before the first of them in their
    /// panel, once the window is loaded.
    /// </summary>
    internal static void ShowKeysHint(DependencyObject root)
    {
        var hidden=Descendants(root).OfType<ButtonBase>().Where(b=>b.Visibility!=Visibility.Visible&&(GetEnterAction(b)!=DialogEnterAction.None||b is Button {IsCancel:true})).ToArray();
        if(hidden.FirstOrDefault() is not {} first||VisualTreeHelper.GetParent(first) is not Panel panel||panel.Children.OfType<TextBlock>().Any(t=>ReferenceEquals(t.Tag,KeysHintTag)))return;
        var hint=new TextBlock
        {
            Text=Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("EditorKeysHint",Cadoryx.Lang.Strings.Strings.Culture)??"Changes are previewed by themselves · Enter keeps · Esc cancels",
            Tag=KeysHintTag,Opacity=0.7,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),TextWrapping=TextWrapping.Wrap,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(hint,"EditorKeysHint");
        panel.Children.Insert(panel.Children.IndexOf(first),hint);
    }
    /// <summary>Raised when a 3D viewport pick feeds an open editor window so LivePreview arms automatically.</summary>
    public static event Action? ExternalInputArrived;
    public static void NotifyExternalInput()=>ExternalInputArrived?.Invoke();
    private static readonly object QuickActionsTag=new();
    /// <summary>Compact mouse-clickable ✓ / ✕ chips beside EditorKeysHint on real editor windows (without altering hidden Enter/Cancel button contracts).</summary>
    private static void ShowQuickActions(Window window)
    {
        var hidden=Descendants(window).OfType<ButtonBase>().Where(b=>b.Visibility!=Visibility.Visible&&(GetEnterAction(b)!=DialogEnterAction.None||b is Button {IsCancel:true})).ToArray();
        if(hidden.FirstOrDefault() is not {} first||VisualTreeHelper.GetParent(first) is not Panel panel||panel.Children.OfType<Button>().Any(b=>ReferenceEquals(b.Tag,QuickActionsTag)))return;
        var ok=new Button
        {
            Content="✓",Tag=QuickActionsTag,MinWidth=30,Padding=new Thickness(8,2,8,2),Margin=new Thickness(8,0,0,0),
            ToolTip=(Cadoryx.Lang.Strings.Strings.Confirm)+" (Enter)",Focusable=false
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(ok,"QuickConfirmAction");
        ok.Click+=(_,_)=>Handle(window,null);
        var cancel=new Button
        {
            Content="✕",Tag=QuickActionsTag,MinWidth=30,Padding=new Thickness(8,2,8,2),Margin=new Thickness(4,0,0,0),
            ToolTip=(Cadoryx.Lang.Strings.Strings.Cancel)+" (Esc)",Focusable=false
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(cancel,"QuickCancelAction");
        cancel.Click+=(_,_)=>Cancel(window);
        panel.Children.Add(ok);panel.Children.Add(cancel);
    }
    internal static readonly object KeysHintTag=new();

    // Visibility rather than IsVisible, which is false until the window is on screen.
    private static bool Shown(UIElement element)
    {
        for(DependencyObject? current=element;current is not null;current=VisualTreeHelper.GetParent(current))
            if(current is UIElement {Visibility:not Visibility.Visible})return false;
        return true;
    }
    private static T? Ancestor<T>(DependencyObject? element) where T:DependencyObject
    {
        for(var current=element;current is not null;current=current is Visual?VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
            if(current is T match)return match;
        return null;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            yield return child;
            foreach(var nested in Descendants(child))yield return nested;
        }
    }
}
