using System.Windows;
using Cadoryx.ViewModels.Services.Platform;
using MaterialDesignThemes.Wpf;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.wpf.Views.Dialogs;

public partial class UnsavedDocumentsDialog
{
    public IReadOnlyList<DocumentRow> Rows {get;}
    public UnsavedDocumentsDialog(IReadOnlyList<UnsavedDocument> documents)
    {
        Rows=documents.Select(document=>new DocumentRow(document)).ToArray();
        InitializeComponent();DataContext=this;
    }
    private void SaveSelectedClicked(object sender,RoutedEventArgs e)=>Complete(false);
    private void DiscardAllClicked(object sender,RoutedEventArgs e)=>Complete(true);
    private void Complete(bool discardAll)=>DialogHost.CloseDialogCommand.Execute(
        Rows.Select(row=>!discardAll&&row.Save?SaveDecision.Save:SaveDecision.Discard).ToArray(),this);

    public sealed class DocumentRow(UnsavedDocument document)
    {
        public string Name=>document.Name;
        public string DisplayPath=>document.FilePath??Strings.UnsavedDocumentNoPath;
        public bool Save {get;set;}=true;
    }
}
