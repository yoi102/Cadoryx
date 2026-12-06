using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Views.Dialogs;

public enum MessageDialogButton {OK=0,OKCancel=1}

/// <summary>A message with OK, or OK and Cancel; closes with "True" or "False" (Cadoryx.wpf/Views/Dialogs/MessageDialog).</summary>
public partial class MessageDialog : UserControl
{
    public MessageDialog():this("","",MessageDialogButton.OK){}
    public MessageDialog(string header,string message,MessageDialogButton buttonType=MessageDialogButton.OK)
    {
        InitializeComponent();
        HeaderTextBlock.Text=header;HeaderTextBlock.IsVisible=!string.IsNullOrEmpty(header);
        MessageTextBlock.Text=message;
        SetMessageDialogButton(buttonType);
    }
    public void SetMessageDialogButton(MessageDialogButton buttons)
    {
        bool withCancel=buttons==MessageDialogButton.OKCancel;
        // With Cancel: OK is the filled default button, Cancel the flat one, on the right (2026-12-03 review); alone, OK also cancels.
        ButtonStackPanel.HorizontalAlignment=withCancel?HorizontalAlignment.Right:HorizontalAlignment.Center;
        CancelButton.IsVisible=withCancel;CancelButton.IsCancel=withCancel;OkButton.IsCancel=!withCancel;
    }
    public void SetButtonContent(string ok,string cancel){OkButton.Content=ok;CancelButton.Content=cancel;}
    private void OnOk(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.TrueString);
    private void OnCancel(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.FalseString);
}
