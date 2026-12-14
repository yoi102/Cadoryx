using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>The saved exploded views of the assembly and their steps (2026-12-14); each change is a step of the document at once.</summary>
public partial class ExplodedViewEditorWindow:MetroWindow
{
    public ExplodedViewEditorViewModel Editor {get;}
    public ExplodedViewEditorWindow(ExplodedViewEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;Editor.CloseRequested+=OnClose;Closed+=(_,_)=>Editor.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}
public sealed class ExplodedViewEditorHost:IExplodedViewEditorHost
{
    public Task ShowAsync(ExplodedViewEditorViewModel editor)
    =>EditorWindows.ShowAsync(new ExplodedViewEditorWindow(editor));
}
