using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The editor of an extrusion's options (Cadoryx.wpf/Views/ExtrusionEditorWindow.xaml.cs).</summary>
public partial class ExtrusionEditorWindow : Window
{
    private readonly EditorClosing closing;
    public ExtrusionEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public ExtrusionEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public ExtrusionEditorWindow(ExtrusionEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the extrusion editor beside the 3D view (WPF: ExtrusionEditorHost).</summary>
public sealed class ExtrusionEditorHost : IExtrusionEditorHost
{
    public Task ShowAsync(ExtrusionEditorViewModel editor)=>EditorWindows.ShowAsync(new ExtrusionEditorWindow(editor));
}