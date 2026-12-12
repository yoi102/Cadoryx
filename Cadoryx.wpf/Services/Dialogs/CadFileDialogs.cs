using System.Windows;
using Microsoft.Win32;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.wpf.Views.Dialogs;
namespace Cadoryx.wpf.Services.Dialogs;
public sealed class CadFileDialogs:ICadFileDialogs
{
    private readonly DialogService dialogs;
    public CadFileDialogs(DialogService dialogs)=>this.dialogs=dialogs??throw new ArgumentNullException(nameof(dialogs));
    // A file chosen for an open editor belongs to the editor window, which stays above the main window.
    private static Window Owner=>Cadoryx.wpf.Views.EditorWindows.Current??System.Windows.Application.Current.MainWindow;
    public string? OpenDocument()
    {
        var dialog=new OpenFileDialog{Title=Strings.OpenCadDocumentTitle,Filter=Strings.CadoryxDocumentsFilter,CheckFileExists=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? OpenTemplate()
    {
        var dialog=new OpenFileDialog{Title=Strings.NewFromTemplateTitle,Filter=Strings.CadoryxDocumentFilter,CheckFileExists=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? ChooseFolder(string title,string? initial=null)
    {
        var dialog=new OpenFolderDialog{Title=title,InitialDirectory=initial??""};
        return dialog.ShowDialog(Owner)==true?dialog.FolderName:null;
    }
    public string? OpenAnyFile(string title)
    {
        var dialog=new OpenFileDialog{Title=title,CheckFileExists=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? SaveAnyFile(string title,string name)
    {
        var dialog=new SaveFileDialog{Title=title,FileName=SafeName(name),DefaultExt=System.IO.Path.GetExtension(name),AddExtension=true,OverwritePrompt=false};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? SaveViewImage(string name)
    {
        var dialog=new SaveFileDialog{Title=Strings.SaveViewImage,FileName=SafeName(name),Filter=Strings.ViewImageFilter,DefaultExt=".png",AddExtension=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? SaveViewPdf(string name)
    {
        var dialog=new SaveFileDialog{Title=Strings.ExportViewPdf,FileName=SafeName(name),Filter=Strings.ViewPdfFilter,DefaultExt=".pdf",AddExtension=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    // 2026-12-10: the flat pattern of a sheet-metal body for cutting.
    public string? SaveFlatPatternDxf(string name)
    {
        var dialog=new SaveFileDialog{Title=Strings.ExportFlatPatternDxf,FileName=SafeName(name),Filter=Strings.FlatPatternDxfFilter,DefaultExt=".dxf",AddExtension=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? SaveMarkup(string name)
    {
        var dialog=new SaveFileDialog{Title=Strings.MarkupSave,FileName=SafeName(name),Filter=Strings.MarkupFileFilter,DefaultExt=".cadmarkup",AddExtension=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? OpenMarkup()
    {
        var dialog=new OpenFileDialog{Title=Strings.MarkupLoad,Filter=Strings.MarkupFileFilter,CheckFileExists=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? SaveDocument(string name)
    {
        var dialog=new SaveFileDialog{Title=Strings.SaveCadoryxDocumentTitle,FileName=SafeName(name),Filter=Strings.CadoryxDocumentFilter,DefaultExt=".cadoryx",AddExtension=true};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden=false)=>ExportDocumentAsync(name,anyHidden,false);
    public async Task<CadImportRequest?> AskImportOptionsAsync(string path)
    {
        var options=new ImportOptionsDialog(path);
        var result=await dialogs.ShowDialogAsync(options);
        return result is string value&&value==bool.TrueString?options.Request:null;
    }
    public async Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden,bool hasPmi)
    {
        var dialog=new SaveFileDialog{Title=Strings.ExportModelTitle,FileName=SafeName(name),Filter=Strings.StepModelFilter+"|"+Strings.IgesModelFilter+"|"+Strings.StlModelFilter+"|"+(Strings.ResourceManager.GetString("ObjModelFilter",Strings.Culture)??"OBJ mesh (*.obj)|*.obj")+"|"+(Strings.ResourceManager.GetString("ThreeMfModelFilter",Strings.Culture)??"3MF (*.3mf)|*.3mf"),DefaultExt=".step",AddExtension=true};
        if(dialog.ShowDialog(Owner)!=true)return null;
        bool step=System.IO.Path.GetExtension(dialog.FileName).ToLowerInvariant() is ".step" or ".stp";
        if(!ExportOptionsDialog.AsksFor(dialog.FileName)&&!anyHidden&&!(step&&hasPmi))return ExportOptionsDialog.Direct(dialog.FileName);
        var options=new ExportOptionsDialog(dialog.FileName);
        var result=await dialogs.ShowDialogAsync(options);
        return result is string value&&value==bool.TrueString?options.Request:null;
    }
    public async Task<SaveDecision> ConfirmSaveAsync(string name)
    {
        var dialog=new ConfirmationDialog(Strings.CloseDocumentTitle,string.Format(Strings.SaveChangesQuestion,name),Strings.Save,Strings.DontSave);
        var result=await dialogs.ShowDialogAsync(dialog);
        return (result as string) switch
        {
            var value when value==ConfirmationDialogResult.Accept=>SaveDecision.Save,
            var value when value==ConfirmationDialogResult.Discard=>SaveDecision.Discard,
            _=>SaveDecision.Cancel
        };
    }
    public async Task<IReadOnlyList<SaveDecision>?> ConfirmSaveDocumentsAsync(IReadOnlyList<UnsavedDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var dialog=new UnsavedDocumentsDialog(documents);
        var result=await dialogs.ShowDialogAsync(dialog);
        return result is IReadOnlyList<SaveDecision> decisions?decisions:null;
    }
    private static string SafeName(string name)=>string.Concat(name.Select(c=>System.IO.Path.GetInvalidFileNameChars().Contains(c)?'_':c));
}
