using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The library of standard parts (in the WPF interface in Cadoryx.wpf/Views/MechanismEditorWindow.xaml.cs). Its position can be picked on
/// the model in the main 3D view; a pick that is still waiting ends with the window.
/// </summary>
public partial class StandardPartWindow : Window
{
    public StandardPartViewModel Library {get;}=null!;
    /// <summary>For the XAML loader only; the library is opened with its view model.</summary>
    public StandardPartWindow(){InitializeComponent();}
    public StandardPartWindow(StandardPartViewModel library)
    {
        Library=library;InitializeComponent();DataContext=library;library.CloseRequested+=OnClose;
        Closed+=(_,_)=>{library.CloseRequested-=OnClose;library.EndPick();};
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}

/// <summary>Opens the library of standard parts beside the 3D view.</summary>
public sealed class StandardPartHost : IStandardPartHost
{
    public Task ShowAsync(StandardPartViewModel library)=>EditorWindows.ShowAsync(new StandardPartWindow(library));
}
