using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// The 3D view on paper (2026-12-05; FreeCAD's "Print" and "Export PDF"): printed, or saved as a one-page PDF. Both show the
/// model as the view draws it, on white as the page is.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Saves the active 3D view as a one-page PDF file the user chooses.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void ExportViewPdf()
    {
        if(ActiveDocument is not {} doc||files.SaveViewPdf(doc.Title) is not {} path)return;
        try
        {
            if(!doc.SaveViewPdf(path)){StatusText=Strings.ViewImageUnavailable;return;}
            StatusText=string.Format(Strings.ViewPdfSavedFormat,path);CommandLine.RecordAction(StatusText);
        }
        catch(Exception ex){Report(ex);}
    }

    /// <summary>Prints the active 3D view on the printer the user chooses.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void PrintView()
    {
        if(ActiveDocument is not {} doc)return;
        try
        {
            var (done,printer)=doc.PrintView();
            if(!done){StatusText=Strings.ViewImageUnavailable;return;}
            if(printer is null){StatusText=Strings.ViewPrintCanceled;return;}
            StatusText=string.Format(Strings.ViewPrintedFormat,printer);CommandLine.RecordAction(StatusText);
        }
        catch(Exception ex){Report(ex);}
    }
}
