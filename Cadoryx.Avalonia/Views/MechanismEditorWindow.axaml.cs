using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The mechanism: joints, relations, loops and the motion study (Cadoryx.wpf/Views/MechanismEditorWindow.xaml.cs). The tables keep their
/// changes until Save, so the window asks before they are lost.
/// </summary>
public partial class MechanismEditorWindow : Window
{
    public MechanismEditorViewModel Editor {get;}=null!;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public MechanismEditorWindow(){InitializeComponent();}
    public MechanismEditorWindow(MechanismEditorViewModel editor)
    {Editor=editor;InitializeComponent();ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;Closed+=OnClosed;}
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Editor.CloseRequested-=OnClose;await Editor.DisposeAsync();}
}

/// <summary>Opens the mechanism beside the 3D view.</summary>
public sealed class MechanismEditorHost : IMechanismEditorHost
{
    public Task ShowAsync(MechanismEditorViewModel editor)=>EditorWindows.ShowAsync(new MechanismEditorWindow(editor));
}
