using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsA;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The thread on a cylinder (Cadoryx.wpf/Views/ThreadFeatureEditorWindow.xaml.cs); shown by <see cref="HoleEditorHost"/>.</summary>
public partial class ThreadFeatureEditorWindow : Window
{
    private readonly EditorClosing closing;
    public ThreadFeatureEditorViewModel Editor {get;}
    /// <summary>For the XAML previewer only.</summary>
    public ThreadFeatureEditorWindow(){InitializeComponent();Editor=null!;closing=null!;}
    public ThreadFeatureEditorWindow(ThreadFeatureEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;
        closing=EditorClosing.Attach(this,()=>Editor.DisposeAsync(),before:()=>Editor.CloseRequested-=OnClose);
    }
    private void OnClose(object? sender,EventArgs e)=>closing.RequestClose();
}
