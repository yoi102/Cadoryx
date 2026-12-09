using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The hole editor (Cadoryx.wpf/Views/HoleEditorWindow.xaml.cs).</summary>
public partial class HoleEditorWindow : Window
{
    private readonly EditorClosing closing;
    public HoleEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public HoleEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public HoleEditorWindow(HoleEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}

/// <summary>Opens the hole editor beside the 3D view (WPF: HoleEditorHost).</summary>
public sealed class HoleEditorHost : IHoleEditorHost,IThreadFeatureEditorHost
{
    public Task ShowAsync(HoleEditorViewModel editor)=>EditorWindows.ShowAsync(new HoleEditorWindow(editor));
    /// <summary>The thread on a cylinder (2026-12-09) opens beside the 3D view as the hole editor does.</summary>
    public Task ShowAsync(ThreadFeatureEditorViewModel editor)=>EditorWindows.ShowAsync(new ThreadFeatureEditorWindow(editor));
}