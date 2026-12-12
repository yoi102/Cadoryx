using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The sketch editor's window (Cadoryx.wpf/Views/SketchEditorWindow.xaml.cs).</summary>
public partial class SketchEditorWindow : Window
{
    private readonly EditorClosing closing;
    private bool syncing;
    public SketchEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public SketchEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public SketchEditorWindow(SketchEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;
        Editor.NativeProjectionHost=new SketchNativeProjectionHost(this);
        Editor.RegionSourceSelectionHost=new SketchRegionSourceSelectionHost(this);
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Canvas.CancelGesture(),
            after:()=>{Editor.CloseRequested-=OnCloseRequested;Editor.DrawingChanged-=OnDrawingChanged;});
        editor.CloseRequested+=OnCloseRequested;editor.DrawingChanged+=OnDrawingChanged;
        AddHandler(KeyDownEvent,OnKey,RoutingStrategies.Tunnel);
        Loaded+=(_,_)=>Canvas.Fit();
        // A dimension added by clicking or from the relation buttons, and one double-clicked, is typed beside it on the canvas (P4, 2026-12-09).
        editor.DimensionAdded+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(Editor.SelectedConstraint is {} added)ShowInlineDimension(added.Id);else DimensionInput.Focus();});
        editor.DimensionEditRequested+=(_,id)=>Dispatcher.UIThread.Post(()=>ShowInlineDimension(id));
        // A dimension that would over-define the sketch became a reference dimension: nothing is typed for it (2026-12-09).
        editor.DimensionMadeReference+=(_,_)=>Dispatcher.UIThread.Post(HideInlineDimension);
        InlineDimensionInput.LostFocus+=(_,_)=>Dispatcher.UIThread.Post(()=>{if(!InlineDimensionInput.IsKeyboardFocusWithin)InlineDimensionInput.IsVisible=false;});
        editor.TextOutlines=SketchTextOutlines.Of;
    }
    private void OnFit(object? sender,RoutedEventArgs e)=>Canvas.Fit();
    /// <summary>Opens the value box beside the dimension on the canvas, its value selected to be typed over.</summary>
    internal void ShowInlineDimension(Cadoryx.Db.Sketches.SketchConstraintId id)
    {
        if(Editor.Sketch.Constraints.FirstOrDefault(c=>c.Id==id) is {IsReference:true})return;
        if(Canvas.DimensionLabelPoint(id) is not {} at){DimensionInput.Focus();return;}
        double x=Math.Clamp(at.X,0,Math.Max(0,Canvas.Bounds.Width-InlineDimensionInput.Width)),y=Math.Clamp(at.Y-4,0,Math.Max(0,Canvas.Bounds.Height-30));
        Avalonia.Controls.Canvas.SetLeft(InlineDimensionInput,x);Avalonia.Controls.Canvas.SetTop(InlineDimensionInput,y);
        InlineDimensionInput.IsVisible=true;
        Dispatcher.UIThread.Post(()=>
        {
            if(!InlineDimensionInput.IsVisible)return;
            if(InlineDimensionInput.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is {} box){box.Focus();box.SelectAll();}
            else InlineDimensionInput.Focus();
        },DispatcherPriority.Input);
    }
    private void HideInlineDimension()
    {
        bool focused=InlineDimensionInput.IsKeyboardFocusWithin;
        InlineDimensionInput.IsVisible=false;
        if(focused)Canvas.Focus();
    }
    private async void OnImportDxf(object? sender,RoutedEventArgs e)
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("DXF / DWG"){Patterns=["*.dxf","*.dwg"]}]
            });
            if(files.Count>0&&files[0].TryGetLocalPath() is {} path&&File.Exists(path)){await Editor.ImportDxfAsync(path);Canvas.Fit();}
        }
        catch(Exception ex){Editor.Status=CadMessageText.Of(ex);}
    }
    private void OnDrawingChanged(object? sender,EventArgs e)
    {
        syncing=true;
        try
        {
            var selected=EntityList.SelectedItems;
            if(selected is null)return;
            selected.Clear();foreach(var item in Editor.Entities.Where(x=>Editor.SelectedEntities.Contains(x.Id)))selected.Add(item);
        }
        finally{syncing=false;}
    }
    private void OnEntitySelection(object? sender,SelectionChangedEventArgs e)
    {
        if(syncing||!IsLoaded||EntityList.SelectedItems is not {} selected)return;
        // Collection rebuild removals must not erase the independent model selection.
        if(e.AddedItems.Count==0&&(Editor.Tool!="OffsetRegions"||e.RemovedItems.Cast<SketchEntityItem>().Any(item=>!Editor.Entities.Contains(item))))return;
        var ids=selected.Cast<SketchEntityItem>().Select(x=>x.Id).ToArray();Editor.Select(null);foreach(var id in ids)Editor.SelectedEntities.Add(id);
    }
    private async void OnKey(object? sender,KeyEventArgs e)
    {
        // The value box on the canvas: Enter keeps the value (a formula has been turned into its number already), Esc takes it back.
        if(InlineDimensionInput.IsVisible&&InlineDimensionInput.IsKeyboardFocusWithin&&e.Key is Key.Enter or Key.Escape)
        {
            if(e.Key==Key.Escape)Editor.RevertDimensionInput();
            else if(Editor.ApplyDimensionCommand.CanExecute(null))Editor.ApplyDimensionCommand.Execute(null);
            HideInlineDimension();e.Handled=true;return;
        }
        var focused=FocusManager?.GetFocusedElement() as Control;
        // An open drop-down and a multi-line box keep their own Esc and Enter.
        if(e.Key is Key.Escape or Key.Enter&&OwnsKeys(focused))return;
        // Values typed on the canvas while drawing (2026-12-08) take Backspace, Tab, Esc and Enter first: Esc clears them before it
        // steps back, and Enter places the point as typed instead of previewing. Tab does not move the focus off the canvas then.
        if(ReferenceEquals(focused,Canvas)&&e.Key is Key.Back or Key.Tab or Key.Escape or Key.Enter&&Canvas.TypedKey(e.Key))
        {e.Handled=true;return;}
        if(ReferenceEquals(focused,Canvas)&&e.Key==Key.Enter&&Canvas.FinishSpline()){e.Handled=true;return;}
        // Esc steps back one level: the gesture, then the drawing tool, then the selection. It never discards the
        // sketch; that is the Cancel button (before 2026-11-26 a second Esc closed the editor and lost the draft).
        if(e.Key==Key.Escape)
        {
            if(!Canvas.CancelGesture())
            {
                if(Editor.Tool!="Select")Editor.Tool="Select";
                else Editor.Select(null);
            }
            e.Handled=true;
        }
        else if(e.Key==Key.Enter&&Editor.CanEdit)
        {
            bool ctrl=(e.KeyModifiers&KeyModifiers.Control)!=0;
            // The value being typed reaches the editor before the sketch is solved (WPF's boxes had it already).
            e.Handled=true;DialogKeys.CommitFocused(focused);
            if(ctrl)
            {
                if(!Editor.CanConfirm)await Editor.PreviewCommand.ExecuteAsync(null);
                if(Editor.CanConfirm)await Editor.ConfirmCommand.ExecuteAsync(null);
            }
            else if(ReferenceEquals(focused,Canvas)&&Editor.CanConfirm)await Editor.ConfirmCommand.ExecuteAsync(null);
            else await Editor.PreviewCommand.ExecuteAsync(null);
        }
        else if((e.KeyModifiers&KeyModifiers.Control)!=0&&focused is not TextBox)
        {if(e.Key==Key.Z){Editor.UndoCommand.Execute(null);e.Handled=true;}if(e.Key==Key.Y){Editor.RedoCommand.Execute(null);e.Handled=true;}}
        else if(ReferenceEquals(focused,Canvas)&&(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Alt))==0&&!Canvas.IsTyping&&e.Key is Key.X or Key.A)
        {
            if(e.Key==Key.X)Editor.ToggleConstructionCommand.Execute(null);
            else Editor.Tool=Editor.Tool=="Line"?"TangentArc":"Line";
            e.Handled=true;
        }
        else if(e.Key==Key.Delete&&ReferenceEquals(focused,Canvas)){Editor.DeleteEntitiesCommand.Execute(null);e.Handled=true;}
    }
    /// <summary>Whether Esc and Enter belong to the control that has the focus: a multi-line box, or an open drop-down.</summary>
    internal static bool OwnsKeys(Control? focused)
    {
        if(focused is TextBox{AcceptsReturn:true})return true;
        return focused?.FindLogicalAncestorOfType<ComboBox>(true) is {IsDropDownOpen:true};
    }
    private void OnCloseRequested(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the sketch editor beside the 3D view (Cadoryx.wpf/Views/SketchEditorWindow.xaml.cs, SketchEditorHost).</summary>
public sealed class SketchEditorHost : ISketchEditorHost
{
    public Task ShowAsync(SketchEditorViewModel editor)=>EditorWindows.ShowAsync(new SketchEditorWindow(editor));
}
