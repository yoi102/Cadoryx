using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Panels;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The values of the tool at work, in the Properties panel (Cadoryx.wpf/Views/Toolboxes/ModelingToolboxView.xaml.cs). It has no buttons to
/// calculate the preview, to confirm and to cancel (2026-12-05, user: "不要这些吧、都没用的"): a value changed here is previewed by itself a
/// moment later, Enter keeps the result and Esc gives it up, as they do in the 3D view.
/// </summary>
public partial class ModelingToolboxView : UserControl
{
    /// <summary>How long after the last change in the form the preview is calculated.</summary>
    internal static readonly TimeSpan PreviewDelay=TimeSpan.FromMilliseconds(300);
    private readonly DispatcherTimer previewTimer;
    // Whether the key going down was pressed in a control that keeps Enter and Esc (seen on the way in, before that control used it).
    private bool keyTaken;
    private bool textEdited;

    public ModelingToolboxView()
    {
        InitializeComponent();
        EditorLock.Attach(this);
        previewTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=PreviewDelay};
        previewTimer.Tick+=OnPreviewTimer;
        // Whatever can change a value in the form: a box left after editing, a number stepped, a choice made, a box ticked, a row added or removed.
        AddHandler(TextInputEvent,(_,_)=>{if(Document is not {IsUpdatingFromViewport:true})textEdited=true;},RoutingStrategies.Tunnel,true);
        AddHandler(LostFocusEvent,(_,_)=>{bool edited=textEdited;textEdited=false;AskForPreview(userEdited:edited);},RoutingStrategies.Bubble,true);
        AddHandler(SelectingItemsControl.SelectionChangedEvent,(_,_)=>AskForPreview(userEdited:IsKeyboardFocusWithin),RoutingStrategies.Bubble,true);
        AddHandler(Button.ClickEvent,(_,_)=>AskForPreview(userEdited:true),RoutingStrategies.Bubble,true);
        AddHandler(NumericUpDown.ValueChangedEvent,(_,_)=>AskForPreview(userEdited:IsKeyboardFocusWithin),RoutingStrategies.Bubble,true);
        AddHandler(KeyDownEvent,(_,e)=>keyTaken=TakesKey(e.Source as Visual),RoutingStrategies.Tunnel,true);
        AddHandler(KeyDownEvent,OnFormKeyDown,RoutingStrategies.Bubble,true);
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

    private void OnFormKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.KeyModifiers!=KeyModifiers.None||e.Key is not (Key.Enter or Key.Escape)||Document is not {} document)return;
        if(keyTaken||TakesKey(e.Source as Visual))return;
        if(e.Key==Key.Escape){previewTimer.Stop();document.CancelCommand.Execute(null);e.Handled=true;return;}
        // The value being typed is told first (a text box tells it when it is left), as in the editor windows.
        DialogKeys.CommitFocused(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control??e.Source as Control);
        // Enter in the form of a tool that still waits to be drawn: the values in the form are what is made.
        document.UseTypedValues();
        previewTimer.Stop();e.Handled=true;
        // After the box has finished with the key (a number box commits its text on Enter).
        Dispatcher.UIThread.Post(()=>{if(document.ApplyToolCommand.CanExecute(null))document.ApplyToolCommand.Execute(null);},DispatcherPriority.Input);
    }

    /// <summary>
    /// Whether Enter and Esc belong to the control they were pressed in: an open list of a combo box (they choose in it and close it), and a
    /// table (they end the editing of a cell).
    /// </summary>
    internal static bool TakesKey(Visual? source)
    {
        for(var current=source;current is not null;current=current.GetVisualParent()??(current as ILogical)?.LogicalParent as Visual)
        {
            if(current is ComboBox {IsDropDownOpen:true}||current is DataGrid)return true;
            if(current is ModelingToolboxView)return false;
        }
        return false;
    }
}
