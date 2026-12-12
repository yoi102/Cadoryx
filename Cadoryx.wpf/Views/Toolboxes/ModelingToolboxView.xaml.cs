using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.wpf.Views.Toolboxes;

/// <summary>
/// The values of the tool at work, in the Properties panel. It has no buttons to calculate the preview, to confirm and to
/// cancel (2026-12-05, user: "不要这些吧、都没用的"): a value changed here is previewed by itself a moment later, Enter keeps
/// the result and Esc gives it up, as they do in the 3D view.
/// </summary>
public partial class ModelingToolboxView
{
    /// <summary>How long after the last change in the form the preview is calculated.</summary>
    internal static readonly TimeSpan PreviewDelay=TimeSpan.FromMilliseconds(300);
    private readonly DispatcherTimer previewTimer;
    private bool textEdited;

    public ModelingToolboxView()
    {
        InitializeComponent();
        previewTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=PreviewDelay};
        previewTimer.Tick+=OnPreviewTimer;
        // Whatever can change a value in the form: a box left after editing, a number stepped, a choice made, a box ticked, a row added or removed.
        AddHandler(PreviewTextInputEvent,new TextCompositionEventHandler((_,_)=>{if(Document is not {IsUpdatingFromViewport:true})textEdited=true;}),true);
        AddHandler(DataObject.PastingEvent,new DataObjectPastingEventHandler((_,_)=>{if(Document is not {IsUpdatingFromViewport:true})textEdited=true;}),true);
        AddHandler(LostKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((_,_)=>{bool edited=textEdited;textEdited=false;AskForPreview(userEdited:edited);}),true);
        AddHandler(Selector.SelectionChangedEvent,new SelectionChangedEventHandler((_,_)=>AskForPreview(userEdited:IsKeyboardFocusWithin)),true);
        AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((_,_)=>AskForPreview(userEdited:true)),true);
        AddHandler(MahApps.Metro.Controls.NumericUpDown.ValueChangedEvent,new RoutedPropertyChangedEventHandler<double?>((_,_)=>AskForPreview(userEdited:IsKeyboardFocusWithin)),true);
        AddHandler(KeyDownEvent,new KeyEventHandler(OnFormKeyDown),true);
        DataContextChanged+=(_,_)=>{textEdited=false;};
        Unloaded+=(_,_)=>{textEdited=false;previewTimer.Stop();};
    }

    private CadDocumentViewModel? Document=>(DataContext as PropertiesToolboxViewModel)?.Document;

    // The timer starts again with every change, so that a value being stepped or typed is previewed once, when it rests.
    private void AskForPreview(bool userEdited)
    {
        if(Document is not {} document||document.IsUpdatingFromViewport)return;
        // Only an actual user edit in the form gives up viewport mouse drawing (2026-12-06); merely focusing a field
        // (or mouse-driven updates while drawing in the 3D view) leaves viewport drawing active.
        if(userEdited)document.UseTypedValues();
        if(document.IsViewportConstructing)return;
        previewTimer.Stop();previewTimer.Start();
    }

    private void OnPreviewTimer(object? sender,EventArgs e)
    {
        previewTimer.Stop();
        _=PreviewChangedValuesAsync();
    }

    /// <summary>Calculates the preview if a value was changed since the last one. Also what the timer does when it has run out.</summary>
    internal async Task PreviewChangedValuesAsync()
    {
        if(Document is not {IsPreviewWanted:true} document)return;
        try{await document.PreviewChangedValuesAsync();}
        catch(Exception error){document.Report(error);}
    }

    private void OnFormKeyDown(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers!=ModifierKeys.None||e.Key is not (Key.Enter or Key.Escape)||Document is not {} document)return;
        if(TakesKey(e.OriginalSource as DependencyObject))return;
        if(e.Key==Key.Escape){previewTimer.Stop();document.CancelCommand.Execute(null);e.Handled=true;return;}
        // The value being typed is told first (a text box tells it when it is left), as in the editor windows.
        Cadoryx.wpf.Controls.DialogKeys.CommitFocused(Keyboard.FocusedElement as DependencyObject??e.OriginalSource as DependencyObject);
        // Enter in the form of a tool that still waits to be drawn: the values in the form are what is made.
        document.UseTypedValues();
        previewTimer.Stop();e.Handled=true;
        // After the box has finished with the key (a number box commits its text on Enter).
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{if(document.ApplyToolCommand.CanExecute(null))document.ApplyToolCommand.Execute(null);});
    }

    /// <summary>
    /// Whether Enter and Esc belong to the control they were pressed in: an open list of a combo box (they choose in it and close
    /// it), and a table (they end the editing of a cell).
    /// </summary>
    internal static bool TakesKey(DependencyObject? source)
    {
        for(var current=source;current is not null;current=current is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
        {
            if(current is ComboBox {IsDropDownOpen:true}||current is DataGrid)return true;
            if(current is ModelingToolboxView)return false;
        }
        return false;
    }
}
