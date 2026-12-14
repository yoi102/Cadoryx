using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The saved exploded views of the assembly and their steps (Cadoryx.wpf/Views/ExplodedViewEditorWindow.xaml.cs, 2026-12-14); each change
/// is a step of the document at once, so nothing is asked when it closes.
/// </summary>
public partial class ExplodedViewEditorWindow : Window
{
    public ExplodedViewEditorViewModel Editor {get;}=null!;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public ExplodedViewEditorWindow(){InitializeComponent();}
    public ExplodedViewEditorWindow(ExplodedViewEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Editor.CloseRequested+=OnClose;
        Closed+=(_,_)=>Editor.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}

/// <summary>Opens the exploded view editor beside the 3D view.</summary>
public sealed class ExplodedViewEditorHost : IExplodedViewEditorHost
{
    public Task ShowAsync(ExplodedViewEditorViewModel editor)=>EditorWindows.ShowAsync(new ExplodedViewEditorWindow(editor));
}
