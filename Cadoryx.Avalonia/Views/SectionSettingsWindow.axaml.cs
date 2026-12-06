using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The section plane options: fill, opacity and pattern of the cut faces of every section plane (Cadoryx.wpf/Views/SectionSettingsWindow).
/// A change applies at once; Close closes.
/// </summary>
public partial class SectionSettingsWindow : Window
{
    public SectionCapSettingsViewModel Editor {get;}

    /// <summary>For the XAML previewer only.</summary>
    public SectionSettingsWindow(){Editor=null!;InitializeComponent();}
    public SectionSettingsWindow(SectionCapSettingsViewModel editor)
    {
        Editor=editor??throw new ArgumentNullException(nameof(editor));
        InitializeComponent();
        DataContext=editor;
    }

    /// <summary>
    /// Shows the options of the document's review over <paramref name="owner"/>, modal as in the WPF interface, and completes when they
    /// are closed. Without an owner (none is shown) the window opens on its own.
    /// </summary>
    public static Task Show(DocumentReviewViewModel review,Window? owner)
    {
        var window=new SectionSettingsWindow(new SectionCapSettingsViewModel(review));
        if(owner is {IsVisible:true})return window.ShowDialog(owner);
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>closed.TrySetResult();
        window.Show();
        return closed.Task;
    }

    private void CloseClicked(object? sender,RoutedEventArgs e)=>Close();
}
