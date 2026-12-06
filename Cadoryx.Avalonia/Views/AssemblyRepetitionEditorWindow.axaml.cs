using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The editor of an assembly pattern of instances (Cadoryx.wpf/Views/AssemblyRepetitionEditorWindow.xaml.cs).</summary>
public partial class AssemblyRepetitionEditorWindow : Window
{
    private readonly EditorClosing closing;
    public AssemblyRepetitionEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public AssemblyRepetitionEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public AssemblyRepetitionEditorWindow(AssemblyRepetitionEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the assembly pattern editor beside the 3D view (WPF: AssemblyRepetitionEditorHost).</summary>
public sealed class AssemblyRepetitionEditorHost : IAssemblyRepetitionEditorHost
{
    public Task ShowAsync(AssemblyRepetitionEditorViewModel editor)=>EditorWindows.ShowAsync(new AssemblyRepetitionEditorWindow(editor));
}