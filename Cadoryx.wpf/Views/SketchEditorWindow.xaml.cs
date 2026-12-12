using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cadoryx.ViewModels;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class SketchEditorWindow:MetroWindow
{
    private bool closeReady;
    private bool closing;
    private bool syncing;
    public SketchEditorViewModel Editor {get;}
    public SketchEditorWindow(SketchEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;
        Editor.NativeProjectionHost=new SketchNativeProjectionHost(this);
        Editor.RegionSourceSelectionHost=new SketchRegionSourceSelectionHost(this);
        editor.CloseRequested+=OnCloseRequested;editor.DrawingChanged+=OnDrawingChanged;Closing+=OnClosing;PreviewKeyDown+=OnKey;
        Loaded+=(_,_)=>Canvas.Fit();
        // A dimension added by clicking or from the relation buttons, and one double-clicked, is typed beside it on the canvas (P4, 2026-12-09).
        editor.DimensionAdded+=(_,_)=>Dispatcher.BeginInvoke(()=>{if(Editor.SelectedConstraint is {} added)ShowInlineDimension(added.Id);else DimensionInput.Focus();});
        editor.DimensionEditRequested+=(_,id)=>Dispatcher.BeginInvoke(()=>ShowInlineDimension(id));
        // A dimension that would over-define the sketch became a reference dimension: nothing is typed for it (2026-12-09).
        editor.DimensionMadeReference+=(_,_)=>Dispatcher.BeginInvoke(HideInlineDimension);
        InlineDimensionInput.IsKeyboardFocusWithinChanged+=(_,e)=>{if(e.NewValue is false)InlineDimensionInput.Visibility=Visibility.Collapsed;};
        editor.TextOutlines=TextOutlines;
    }
    /// <summary>The text's glyph outlines as closed polylines in sketch millimetres (cap height <paramref name="height"/>, baseline at 0).</summary>
    internal static IReadOnlyList<IReadOnlyList<Cadoryx.Db.Features.Point2d>> TextOutlines(string text,double height)
    {
        var typeface=new System.Windows.Media.Typeface(SystemFonts.MessageFontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        // Lay out at a large size for smooth outlines, then scale the em to the requested height.
        const double em=100;
        var formatted=new System.Windows.Media.FormattedText(text,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,typeface,em,
            System.Windows.Media.Brushes.Black,1.0);
        var geometry=formatted.BuildGeometry(new Point(0,0)).GetFlattenedPathGeometry(0.5,System.Windows.Media.ToleranceType.Absolute);
        double scale=height/(formatted.Baseline*0.72),baseline=formatted.Baseline;
        return geometry.Figures.Select(figure=>(IReadOnlyList<Cadoryx.Db.Features.Point2d>)new[]{figure.StartPoint}
            .Concat(figure.Segments.SelectMany(segment=>segment switch
            {
                System.Windows.Media.PolyLineSegment poly=>poly.Points.AsEnumerable(),
                System.Windows.Media.LineSegment line=>[line.Point],
                _=>[]
            }))
            .Select(p=>new Cadoryx.Db.Features.Point2d(p.X*scale,(baseline-p.Y)*scale)).ToArray()).ToArray();
    }
    private void OnFit(object sender,RoutedEventArgs e)=>Canvas.Fit();
    /// <summary>Opens the value box beside the dimension on the canvas, its value selected to be typed over.</summary>
    internal void ShowInlineDimension(Cadoryx.Db.Sketches.SketchConstraintId id)
    {
        if(Editor.Sketch.Constraints.FirstOrDefault(c=>c.Id==id) is {IsReference:true})return;
        Canvas.UpdateLayout();
        if(Canvas.DimensionLabelPoint(id) is not {} at){DimensionInput.Focus();return;}
        double x=Math.Clamp(at.X,0,Math.Max(0,Canvas.ActualWidth-InlineDimensionInput.Width)),y=Math.Clamp(at.Y-4,0,Math.Max(0,Canvas.ActualHeight-30));
        System.Windows.Controls.Canvas.SetLeft(InlineDimensionInput,x);System.Windows.Controls.Canvas.SetTop(InlineDimensionInput,y);
        InlineDimensionInput.Visibility=Visibility.Visible;InlineDimensionInput.UpdateLayout();
        if(InlineDimensionInput.Template?.FindName("PART_TextBox",InlineDimensionInput) is TextBox box){box.Focus();Keyboard.Focus(box);box.SelectAll();}
        else InlineDimensionInput.Focus();
    }
    private void HideInlineDimension()
    {
        bool focused=InlineDimensionInput.IsKeyboardFocusWithin;
        InlineDimensionInput.Visibility=Visibility.Collapsed;
        if(focused)Canvas.Focus();
    }
    private async void OnImportDxf(object sender,RoutedEventArgs e)
    {
        try
        {
            var dialog=new Microsoft.Win32.OpenFileDialog{Filter="DXF / DWG|*.dxf;*.dwg",CheckFileExists=true};
            if(dialog.ShowDialog(this)==true){await Editor.ImportDxfAsync(dialog.FileName);Canvas.Fit();}
        }
        catch(Exception ex){Editor.Status=CadMessageText.Of(ex);}
    }
    private void OnDrawingChanged(object? sender,EventArgs e)
    {
        syncing=true;
        try{EntityList.SelectedItems.Clear();foreach(var item in Editor.Entities.Where(e=>Editor.SelectedEntities.Contains(e.Id)))EntityList.SelectedItems.Add(item);}
        finally{syncing=false;}
    }
    private void OnEntitySelection(object sender,SelectionChangedEventArgs e)
    {
        if(syncing||!IsLoaded)return;
        // Collection rebuild removals must not erase the independent model selection.
        if(e.AddedItems.Count==0&&(Editor.Tool!="OffsetRegions"||e.RemovedItems.Cast<SketchEntityItem>().Any(item=>!Editor.Entities.Contains(item))))return;
        var ids=EntityList.SelectedItems.Cast<SketchEntityItem>().Select(x=>x.Id).ToArray();Editor.Select(null);foreach(var id in ids)Editor.SelectedEntities.Add(id);
    }
    private async void OnKey(object sender,KeyEventArgs e)
    {
        // The value box on the canvas: Enter keeps the value (a formula has been turned into its number already), Esc takes it back.
        if(InlineDimensionInput.IsVisible&&InlineDimensionInput.IsKeyboardFocusWithin&&e.Key is Key.Enter or Key.Escape)
        {
            if(e.Key==Key.Escape)Editor.RevertDimensionInput();
            else if(Editor.ApplyDimensionCommand.CanExecute(null))Editor.ApplyDimensionCommand.Execute(null);
            HideInlineDimension();e.Handled=true;return;
        }
        // An open drop-down and a multi-line box keep their own Esc and Enter.
        if(e.Key is Key.Escape or Key.Enter&&OwnsKeys(Keyboard.FocusedElement as DependencyObject))return;
        // Values typed on the canvas while drawing (2026-12-08) take Backspace, Tab, Esc and Enter first: Esc clears them before it
        // steps back, and Enter places the point as typed instead of previewing.
        if(Keyboard.FocusedElement==Canvas&&e.Key is Key.Back or Key.Tab or Key.Escape or Key.Enter&&Canvas.TypedKey(e.Key)){e.Handled=true;return;}
        if(Keyboard.FocusedElement==Canvas&&e.Key==Key.Enter&&Canvas.FinishSpline()){e.Handled=true;return;}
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
            bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            e.Handled=true;
            if(ctrl)
            {
                if(!Editor.CanConfirm)await Editor.PreviewCommand.ExecuteAsync(null);
                if(Editor.CanConfirm)await Editor.ConfirmCommand.ExecuteAsync(null);
            }
            else if(Keyboard.FocusedElement==Canvas&&Editor.CanConfirm)await Editor.ConfirmCommand.ExecuteAsync(null);
            else await Editor.PreviewCommand.ExecuteAsync(null);
        }
        else if((Keyboard.Modifiers&ModifierKeys.Control)!=0&&Keyboard.FocusedElement is not TextBox)
        {if(e.Key==Key.Z){Editor.UndoCommand.Execute(null);e.Handled=true;}if(e.Key==Key.Y){Editor.RedoCommand.Execute(null);e.Handled=true;}}
        else if(Keyboard.FocusedElement==Canvas&&(Keyboard.Modifiers&(ModifierKeys.Control|ModifierKeys.Alt))==0&&!Canvas.IsTyping&&e.Key is Key.X or Key.A)
        {
            if(e.Key==Key.X)Editor.ToggleConstructionCommand.Execute(null);
            else Editor.Tool=Editor.Tool=="Line"?"TangentArc":"Line";
            e.Handled=true;
        }
        else if(e.Key==Key.Delete&&Keyboard.FocusedElement==Canvas){Editor.DeleteEntitiesCommand.Execute(null);e.Handled=true;}
    }
    internal static bool OwnsKeys(DependencyObject? focused)
    {
        if(focused is TextBox{AcceptsReturn:true})return true;
        for(var node=focused;node is not null;node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(node is ComboBox{IsDropDownOpen:true})return true;
        return false;
    }
    private void OnCloseRequested(object? sender,EventArgs e){if(!closing)Close();}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Canvas.CancelGesture();
        try{await Editor.DisposeAsync();}
        finally
        {
            Editor.CloseRequested-=OnCloseRequested;Editor.DrawingChanged-=OnDrawingChanged;closeReady=true;
            // Disposal can complete synchronously; leave the active Closing event before closing again.
            _=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(Close));
        }
    }
}

public sealed class SketchEditorHost:ISketchEditorHost
{
    public Task ShowAsync(SketchEditorViewModel editor)
    {
        return EditorWindows.ShowAsync(new SketchEditorWindow(editor));
    }
}
