using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>
/// The recovery window (Cadoryx.wpf/Views/Dialogs/RecoveryDialog). It lists the rows when it is shown; its questions are asked in its own
/// dialog host (<see cref="QuestionIdentifier"/>); it closes by "Later" or when nothing is left to restore or discard.
/// </summary>
public partial class RecoveryDialog : UserControl
{
    /// <summary>The identifier of the dialog host inside this window, where its questions are asked.</summary>
    public string QuestionIdentifier {get;}="Recovery."+Guid.NewGuid().ToString("N");
    private RecoveryCenterViewModel? model;

    public RecoveryDialog()=>InitializeComponent();
    // The question host is known by its identifier while the window is shown.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DialogHosts.Register(QuestionIdentifier,QuestionHost);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DialogHosts.Unregister(QuestionIdentifier);
    }
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if(DataContext is RecoveryCenterViewModel center)await center.RefreshCommand.ExecuteAsync(null);
    }
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if(model is not null)model.Emptied-=OnEmptied;
        model=DataContext as RecoveryCenterViewModel;
        if(model is not null)model.Emptied+=OnEmptied;
    }
    /// <summary>Nothing is left to restore or discard: the window closes, as "Later" closes it.</summary>
    private void OnEmptied(object? sender,EventArgs e)=>Close();
    private void LaterClicked(object? sender,RoutedEventArgs e)=>Close();
    // This control's own host is the main window's; the buttons are inside the question host, whose dialog is not this one.
    private void Close()=>DialogHost.CloseDialog(this,bool.FalseString);
}

/// <summary>The order of the recovery rows by their columns, as the WPF grid sorts them.</summary>
public static class RecoveryColumns
{
    public static readonly RowComparer<Kernel.Abstractions.RecoveryEntry> Name=new(e=>e.Name),OriginalPath=new(e=>e.OriginalPath),
        CapturedAt=new(e=>e.CapturedAt),SnapshotCount=new(e=>e.SnapshotCount);
}
