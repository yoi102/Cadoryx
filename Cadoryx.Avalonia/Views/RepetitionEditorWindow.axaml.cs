using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The editor of a feature's repetition (pattern or mirror) (Cadoryx.wpf/Views/RepetitionEditorWindow.xaml.cs).</summary>
public partial class RepetitionEditorWindow : Window
{
    private readonly EditorClosing closing;
    public RepetitionEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public RepetitionEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public RepetitionEditorWindow(RepetitionEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the repetition editor beside the 3D view (WPF: RepetitionEditorHost).</summary>
public sealed class RepetitionEditorHost : IRepetitionEditorHost
{
    public Task ShowAsync(RepetitionEditorViewModel editor)=>EditorWindows.ShowAsync(new RepetitionEditorWindow(editor));
}