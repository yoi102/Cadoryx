using System.Windows;
using System.Windows.Controls;
using Cadoryx.wpf.Views.Dialogs;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// A message that asks OK or Cancel shows OK, its default, as the filled button and Cancel as the flat one, as the save and exit
/// confirmations do (2026-12-03 review: the two were the other way round, and a reset style lost the theme's button look).
/// </summary>
[Collection("Hidden desktop")]
public sealed class MessageDialogWindowTests(HiddenDesktop desktop)
{
    [Fact]
    public Task OkIsTheFilledButtonAndCancelTheFlatOne()=>desktop.Run(async ()=>
    {
        var dialog=new MessageDialog("Header","Message",MessageDialogButton.OKCancel);
        var window=new Window{Width=420,Height=260,Content=dialog,ShowActivated=false};
        try
        {
            window.Show();await HiddenDesktop.Settle(50);
            var ok=(Button)dialog.FindName("OkButton");var cancel=(Button)dialog.FindName("CancelButton");
            var flat=(Style)dialog.FindResource("MaterialDesignFlatSecondaryButton");
            var filled=(Style)dialog.FindResource(typeof(Button));
            Assert.True(ok.IsDefault);Assert.False(ok.IsCancel);Assert.True(cancel.IsCancel);
            Assert.Equal(Visibility.Visible,cancel.Visibility);
            Assert.Same(filled,ok.Style);Assert.Same(flat,cancel.Style);

            dialog.SetMessageDialogButton(MessageDialogButton.OK);
            Assert.Equal(Visibility.Collapsed,cancel.Visibility);
            Assert.True(ok.IsCancel);
            Assert.Same(filled,ok.Style);
        }
        finally{window.Close();}
    });
}
