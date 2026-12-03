using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace Cadoryx.wpf.Views.Dialogs;

public enum MessageDialogButton
{
    //
    // 摘要:
    //     The message box displays an OK button.
    OK = 0,

    //
    // 摘要:
    //     The message box displays OK and Cancel buttons.
    OKCancel = 1,
}

/// <summary>
/// MessageDialog.xaml 的交互逻辑
/// </summary>
public partial class MessageDialog : UserControl
{
    public MessageDialog(string header, string message, MessageDialogButton buttonType = MessageDialogButton.OK)
    {
        InitializeComponent();
        HeaderTextBlock.Text = header;
        MessageTextBlock.Text = message;
        if (buttonType == MessageDialogButton.OKCancel)
        {
            SetMessageDialogButton(buttonType);
        }
    }

    public void SetHeight(double height)
    {
        Height = height;
    }

    public void SetWidth(double width)
    {
        Width = width;
    }

    public void SetButtonContent(string okButtonContent, string cancelButtonContent)
    {
        OkButton.Content = okButtonContent;
        CancelButton.Content = cancelButtonContent;
    }

    public void SetOKButtonContent(string okButtonContent)
    {
        OkButton.Content = okButtonContent;
    }

    public void SetCancelButtonContent(string cancelButtonContent)
    {
        CancelButton.Content = cancelButtonContent;
    }

    public void SetMessageDialogButton(MessageDialogButton messageDialogButton)
    {
        if (messageDialogButton == MessageDialogButton.OKCancel)
        {
            ButtonStackPanel.HorizontalAlignment = HorizontalAlignment.Right;
            OkButton.IsCancel = false;
            OkButton.IsDefault = true;
            CancelButton.IsCancel = true;
            // The default (OK) is the filled button and Cancel the flat one, as in the save and exit
            // confirmations; this dialog had them the other way round (2026-12-03 review).
            OkButton.ClearValue(StyleProperty); // The theme's button style; a null Style would drop it too.
            CancelButton.Style = (Style)FindResource("MaterialDesignFlatSecondaryButton");
            OkButton.Margin = new Thickness(0, 0, 20, 0);
            CancelButton.Visibility = Visibility.Visible;
        }
        else if (messageDialogButton == MessageDialogButton.OK)
        {
            ButtonStackPanel.HorizontalAlignment = HorizontalAlignment.Center;
            CancelButton.Visibility = Visibility.Collapsed;
            CancelButton.IsCancel = false;
            OkButton.IsCancel = true;
            OkButton.ClearValue(StyleProperty); // The theme's button style; a null Style would drop it too.
            CancelButton.ClearValue(StyleProperty);
        }
    }
}