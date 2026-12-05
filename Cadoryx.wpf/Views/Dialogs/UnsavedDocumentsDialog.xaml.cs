using System.Windows;
using Cadoryx.ViewModels.Services.Platform;
using MaterialDesignThemes.Wpf;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.wpf.Views.Dialogs;

public partial class UnsavedDocumentsDialog
{
    public IReadOnlyList<UnsavedDocumentRow> Rows {get;}
    public UnsavedDocumentsDialog(IReadOnlyList<UnsavedDocument> documents)
    {
        Rows=documents.Select(document=>new UnsavedDocumentRow(document)).ToArray();
        InitializeComponent();DataContext=this;
    }
    private void SaveSelectedClicked(object sender,RoutedEventArgs e)=>Complete(false);
    private void DiscardAllClicked(object sender,RoutedEventArgs e)=>Complete(true);
    private void Complete(bool discardAll)=>DialogHost.CloseDialogCommand.Execute(
        Rows.Select(row=>!discardAll&&row.Save?SaveDecision.Save:SaveDecision.Discard).ToArray(),this);
}

/// <summary>
/// One document of the list. A class of its own, not one inside the dialog, so that the row template can name it as its
/// data type (2026-12-05: XAML cannot name a nested type, and the binding check needs the type of every template).
/// </summary>
public sealed class UnsavedDocumentRow(UnsavedDocument document)
{
    public string Name=>document.Name;
    public string DisplayPath=>document.FilePath??Strings.UnsavedDocumentNoPath;
    public bool Save {get;set;}=true;
}
