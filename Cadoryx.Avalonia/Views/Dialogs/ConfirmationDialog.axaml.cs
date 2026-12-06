using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Views.Dialogs;

public static class ConfirmationDialogResult
{
    public const string Accept="Accept";
    public const string Discard="Discard";
}

/// <summary>A question with an accepting button, an optional discarding one and Cancel (Cadoryx.wpf/Views/Dialogs/ConfirmationDialog).</summary>
public partial class ConfirmationDialog : UserControl
{
    public ConfirmationDialog():this("","",""){}
    public ConfirmationDialog(string title,string message,string acceptLabel,string? discardLabel=null)
    {
        InitializeComponent();
        MessageText.Text=message;AcceptButton.Content=acceptLabel;
        DiscardButton.Content=discardLabel;DiscardButton.IsVisible=discardLabel is not null;
    }
    private void AcceptClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,ConfirmationDialogResult.Accept);
    private void DiscardClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,ConfirmationDialogResult.Discard);
    private void CancelClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.FalseString);
}
