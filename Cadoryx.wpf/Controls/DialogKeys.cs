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
/// Enter in an editor window confirms it, or, while confirming still needs a preview, calculates the preview first
/// (so Enter, Enter previews and confirms). The value being typed is committed before either runs. Enter keeps its
/// usual meaning in a multi-line box, an open drop-down, a data grid and on a focused button.
/// Mark the buttons with <c>DialogKeys.EnterAction="Confirm"</c> / <c>"Preview"</c>.
/// </summary>
public static class DialogKeys
{
    public static readonly DependencyProperty EnterActionProperty=DependencyProperty.RegisterAttached("EnterAction",
        typeof(DialogEnterAction),typeof(DialogKeys),new PropertyMetadata(DialogEnterAction.None,OnEnterActionChanged));
    public static DialogEnterAction GetEnterAction(DependencyObject element)=>(DialogEnterAction)element.GetValue(EnterActionProperty);
    public static void SetEnterAction(DependencyObject element,DialogEnterAction value)=>element.SetValue(EnterActionProperty,value);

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
            Attach();
        }
        internal void Arm(){if(!stopped)armed=true;}
        /// <summary>Detaches from the view model and stops the timer, when the window closes.</summary>
        internal void Stop()
        {
            stopped=true;armed=false;timer.Stop();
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
            var buttons=Descendants(root).OfType<ButtonBase>().Where(b=>Shown(b)).ToArray();
            if(buttons.Any(b=>GetEnterAction(b)==DialogEnterAction.Confirm&&b.IsEnabled))return;
            if(buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&b.IsEnabled) is not {} preview)return;
            if(UIElementAutomationPeer.CreatePeerForElement(preview)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
            {invoke.Invoke();Runs++;}
        }
    }

    /// <summary>Runs Enter for the buttons under <paramref name="root"/>; false when Enter belongs to the focused control or nothing can run.</summary>
    internal static bool Handle(DependencyObject root,DependencyObject? focused)
    {
        if(focused is ButtonBase||focused is TextBox {AcceptsReturn:true}||Ancestor<ComboBox>(focused) is {IsDropDownOpen:true}||
           Ancestor<DataGrid>(focused) is not null)
            return false;
        var buttons=Descendants(root).OfType<ButtonBase>().Where(b=>GetEnterAction(b)!=DialogEnterAction.None&&Shown(b)).ToArray();
        if(buttons.Length==0)return false;
        // Move focus off the field so its text reaches the view model (bindings and numeric boxes commit on lost focus).
        if(focused is IInputElement element&&Descendants(root).OfType<ButtonBase>().FirstOrDefault(b=>b.IsEnabled&&b.Focusable&&Shown(b)) is {} sink)
        {
            sink.Focus();
            element.Focus();
        }
        var target=buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Confirm&&b.IsEnabled)??
                   buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&b.IsEnabled);
        if(target is null)return false;
        if(UIElementAutomationPeer.CreatePeerForElement(target)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)invoke.Invoke();
        return true;
    }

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
