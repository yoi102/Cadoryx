using System.Windows;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class PdmVaultWindow:MetroWindow
{
    public PdmVaultWindow(PdmVaultViewModel vault)
    {
        InitializeComponent();vault.DialogIdentifier=EditorDialogs.Attach(this);DataContext=vault;vault.CloseRequested+=OnClose;Closed+=(_,_)=>vault.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}
public sealed class PdmVaultHost:IPdmVaultHost
{
    public Task ShowAsync(PdmVaultViewModel vault)
    {new PdmVaultWindow(vault){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
}
