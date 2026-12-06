using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The editor of the document's parameters (Cadoryx.wpf/Views/ParameterEditorWindow.xaml.cs).</summary>
public partial class ParameterEditorWindow : Window
{
    private readonly EditorClosing closing;
    public ParameterEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public ParameterEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public ParameterEditorWindow(ParameterEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the parameter editor beside the 3D view (WPF: ParameterEditorHost).</summary>
public sealed class ParameterEditorHost : IParameterEditorHost
{
    public Task ShowAsync(ParameterEditorViewModel editor)=>EditorWindows.ShowAsync(new ParameterEditorWindow(editor));
}