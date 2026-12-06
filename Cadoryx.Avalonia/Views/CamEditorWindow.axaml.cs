using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The machining editor (Cadoryx.wpf/Views/CamEditorWindow.xaml.cs): the body's features are read when the window is there; the setups,
/// tools and operations keep their changes until Save, so the window asks before they are lost.
/// </summary>
public partial class CamEditorWindow : Window
{
    public CamEditorViewModel Editor {get;}=null!;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public CamEditorWindow(){InitializeComponent();}
    public CamEditorWindow(CamEditorViewModel editor)
    {Editor=editor;InitializeComponent();ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;Loaded+=OnLoaded;Closed+=OnClosed;}
    private async void OnLoaded(object? sender,Avalonia.Interactivity.RoutedEventArgs e)=>await Editor.ReadBodyAsync();
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Editor.CloseRequested-=OnClose;await Editor.DisposeAsync();}
}

/// <summary>Opens the machining editor beside the 3D view, and asks where its G-code goes.</summary>
public sealed class CamEditorHost : ICamEditorHost
{
    public Task ShowAsync(CamEditorViewModel editor)=>EditorWindows.ShowAsync(new CamEditorWindow(editor));
    /// <summary>
    /// A path for the program, as the WPF interface's save dialog gives it (G-code, *.nc by default, asking before a file is replaced), in
    /// the system's dialog over the open editor; the editor asks synchronously, so the dialog is waited for as a modal one.
    /// </summary>
    public string? ChooseProgram(string name)=>CadFileDialogs.Wait(async ()=>
    {
        if(MainWindows.Owner is not TopLevel owner)return null;
        var file=await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title=Strings.CamExport,SuggestedFileName=CadFileDialogs.SafeName(name),DefaultExtension="nc",
            FileTypeChoices=CadFileDialogs.Types("G-code (*.nc)|*.nc|*.*|*.*"),ShowOverwritePrompt=true
        });
        return file?.TryGetLocalPath();
    });
}
