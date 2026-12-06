using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels.Services.Platform;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>The unsaved documents when several close at once, each saved or not (Cadoryx.wpf/Views/Dialogs/UnsavedDocumentsDialog).</summary>
public partial class UnsavedDocumentsDialog : UserControl
{
    public IReadOnlyList<UnsavedDocumentRow> Rows {get;}
    public UnsavedDocumentsDialog():this([]){}
    public UnsavedDocumentsDialog(IReadOnlyList<UnsavedDocument> documents)
    {
        Rows=[..documents.Select(document=>new UnsavedDocumentRow(document))];
        InitializeComponent();DataContext=this;
    }
    private void SaveSelectedClicked(object? sender,RoutedEventArgs e)=>Complete(false);
    private void DiscardAllClicked(object? sender,RoutedEventArgs e)=>Complete(true);
    private void CancelClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,null);
    private void Complete(bool discardAll)=>DialogHost.CloseDialog(this,Rows.Select(row=>!discardAll&&row.Save?SaveDecision.Save:SaveDecision.Discard).ToArray());
}

/// <summary>One document of the list.</summary>
public sealed class UnsavedDocumentRow(UnsavedDocument document)
{
    public string Name=>document.Name;
    public string DisplayPath=>document.FilePath??Strings.UnsavedDocumentNoPath;
    public bool Save {get;set;}=true;
}
