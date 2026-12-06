using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// New source curves for a region offset's loops (Cadoryx.wpf/Views/SketchRegionSourceSelectionWindow.xaml.cs), a modal dialog of the
/// sketch editor. The canvas shows the sketch the choice would make and is fitted to it whenever a new preview comes.
/// </summary>
public partial class SketchRegionSourceSelectionWindow : Window
{
    private readonly EditorClosing closing;
    public SketchRegionSourceSelectionViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public SketchRegionSourceSelectionWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public SketchRegionSourceSelectionWindow(SketchRegionSourceSelectionViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>{Editor.CloseRequested-=OnClose;Editor.PropertyChanged-=OnEditorChanged;});
        editor.PropertyChanged+=OnEditorChanged;
        Loaded+=(_,_)=>Canvas.Fit();
    }
    private void OnEditorChanged(object? sender,PropertyChangedEventArgs e)
    {if(!closing.IsClosing&&e.PropertyName==nameof(Editor.PreviewEditor))Dispatcher.UIThread.Post(Canvas.Fit);}
    private void OnFit(object? sender,RoutedEventArgs e)=>Canvas.Fit();
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Shows the choice of new sources as a modal dialog of the sketch editor (WPF: ShowDialog with the editor as owner).</summary>
public sealed class SketchRegionSourceSelectionHost(Window owner) : ISketchRegionSourceSelectionHost
{
    public Task ShowAsync(SketchRegionSourceSelectionViewModel editor)=>new SketchRegionSourceSelectionWindow(editor).ShowDialog(owner);
}
