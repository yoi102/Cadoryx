using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The vault window (Cadoryx.wpf/Views/PdmVaultWindow): an editor window with a dialog host of its own, where the vault asks before a
/// release or an obsolescence. Close (and Esc) closes it through the view model.
/// </summary>
public partial class PdmVaultWindow : Window
{
    public PdmVaultWindow()=>InitializeComponent();
    public PdmVaultWindow(PdmVaultViewModel vault):this()
    {
        vault.DialogIdentifier=EditorDialogs.Attach(this);DataContext=vault;
        vault.CloseRequested+=OnClose;Closed+=(_,_)=>vault.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}

/// <summary>Opens the vault as an editor window beside the 3D view (Cadoryx.wpf/Views/PdmVaultWindow.xaml.cs, PdmVaultHost).</summary>
public sealed class PdmVaultHost : IPdmVaultHost
{
    public Task ShowAsync(PdmVaultViewModel vault)=>EditorWindows.ShowAsync(new PdmVaultWindow(vault));
}

/// <summary>The order of the vault's columns by their rows' values, as the WPF grids sort their text columns (the size column by the length in bytes).</summary>
public static class VaultColumns
{
    public static readonly RowComparer<PdmItemRow> ItemName=new(r=>r.Name),ItemLatest=new(r=>r.Latest),ItemState=new(r=>r.State),ItemHolder=new(r=>r.Holder),ItemSince=new(r=>r.Since);
    public static readonly RowComparer<PdmVersionRow> VersionNumber=new(r=>r.Number),VersionState=new(r=>r.State),VersionTime=new(r=>r.Time),VersionAuthor=new(r=>r.Author),
        VersionComment=new(r=>r.Comment),VersionLength=new(r=>r.Length),VersionWriter=new(r=>r.Writer),VersionSha256=new(r=>r.Sha256);
    public static readonly RowComparer<PdmLinkRow> LinkDepth=new(r=>r.Depth),LinkKind=new(r=>r.Kind),LinkTarget=new(r=>r.Target),LinkOrigin=new(r=>r.Origin),LinkStatus=new(r=>r.Status);
    public static readonly RowComparer<PdmHistoryRow> HistoryTime=new(r=>r.Time),HistoryAuthor=new(r=>r.Author),HistoryAction=new(r=>r.Action),HistoryVersion=new(r=>r.Version),HistoryText=new(r=>r.Text);
}
