using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>
/// The file and folder choices of the view models (Cadoryx.wpf/Services/Dialogs/CadFileDialogs.cs). The view models ask for them
/// synchronously, as WPF's common dialogs answer; Avalonia's storage provider answers asynchronously, so its dialog is waited for in a
/// nested dispatcher frame (the window stays drawn, as under a modal dialog). The filters are the same resource texts.
/// </summary>
public sealed class CadFileDialogs(DialogService dialogs) : ICadFileDialogs
{
    private static IStorageProvider Storage=>(MainWindows.Owner as TopLevel??throw new InvalidOperationException("There is no window to show a file dialog in.")).StorageProvider;

    public string? OpenDocument()=>Open(Strings.OpenCadDocumentTitle,Strings.CadoryxDocumentsFilter);
    public string? OpenTemplate()=>Open(Strings.NewFromTemplateTitle,Strings.CadoryxDocumentFilter);
    public string? ChooseFolder(string title,string? initial=null)=>Wait(async ()=>
    {
        var start=initial is {Length:>0}&&Directory.Exists(initial)?await Storage.TryGetFolderFromPathAsync(initial):null;
        var folders=await Storage.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title=title,SuggestedStartLocation=start,AllowMultiple=false});
        return folders.Count>0?folders[0].TryGetLocalPath():null;
    });
    public string? OpenAnyFile(string title)=>Open(title,null);
    public string? SaveAnyFile(string title,string name)=>Save(title,name,null,Path.GetExtension(name),overwritePrompt:false);
    public string? SaveViewImage(string name)=>Save(Strings.SaveViewImage,name,Strings.ViewImageFilter,".png");
    public string? SaveViewPdf(string name)=>Save(Strings.ExportViewPdf,name,Strings.ViewPdfFilter,".pdf");
    // 2026-12-10: the flat pattern of a sheet-metal body for cutting.
    public string? SaveFlatPatternDxf(string name)=>Save(Strings.ExportFlatPatternDxf,name,Strings.FlatPatternDxfFilter,".dxf");
    public string? SaveMarkup(string name)=>Save(Strings.MarkupSave,name,Strings.MarkupFileFilter,".cadmarkup");
    public string? OpenMarkup()=>Open(Strings.MarkupLoad,Strings.MarkupFileFilter);
    public string? SaveDocument(string name)=>Save(Strings.SaveCadoryxDocumentTitle,name,Strings.CadoryxDocumentFilter,".cadoryx");
    public Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden=false)=>ExportDocumentAsync(name,anyHidden,false);
    public async Task<CadImportRequest?> AskImportOptionsAsync(string path)
    {
        var options=new ImportOptionsDialog(path);
        return await dialogs.ShowDialogAsync(options) is string value&&value==bool.TrueString?options.Request:null;
    }
    public async Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden,bool hasPmi)
    {
        var filter=Strings.StepModelFilter+"|"+Strings.IgesModelFilter+"|"+Strings.StlModelFilter+"|"+
            (Strings.ResourceManager.GetString("ObjModelFilter",Strings.Culture)??"OBJ mesh (*.obj)|*.obj")+"|"+
            (Strings.ResourceManager.GetString("ThreeMfModelFilter",Strings.Culture)??"3MF (*.3mf)|*.3mf");
        var path=Save(Strings.ExportModelTitle,name,filter,".step");
        if(path is null)return null;
        bool step=Path.GetExtension(path).ToLowerInvariant() is ".step" or ".stp";
        if(!ExportOptionsDialog.AsksFor(path)&&!anyHidden&&!(step&&hasPmi))return ExportOptionsDialog.Direct(path);
        var options=new ExportOptionsDialog(path);
        return await dialogs.ShowDialogAsync(options) is string value&&value==bool.TrueString?options.Request:null;
    }
    public async Task<SaveDecision> ConfirmSaveAsync(string name)
    {
        var dialog=new ConfirmationDialog(Strings.CloseDocumentTitle,string.Format(Strings.SaveChangesQuestion,name),Strings.Save,Strings.DontSave);
        return (await dialogs.ShowDialogAsync(dialog) as string) switch
        {
            ConfirmationDialogResult.Accept=>SaveDecision.Save,
            ConfirmationDialogResult.Discard=>SaveDecision.Discard,
            _=>SaveDecision.Cancel
        };
    }
    public async Task<IReadOnlyList<SaveDecision>?> ConfirmSaveDocumentsAsync(IReadOnlyList<UnsavedDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var dialog=new UnsavedDocumentsDialog(documents);
        return await dialogs.ShowDialogAsync(dialog) is IReadOnlyList<SaveDecision> decisions?decisions:null;
    }

    private static string? Open(string title,string? filter)=>Wait(async ()=>
    {
        var files=await Storage.OpenFilePickerAsync(new FilePickerOpenOptions{Title=title,AllowMultiple=false,FileTypeFilter=Types(filter)});
        return files.Count>0?files[0].TryGetLocalPath():null;
    });
    private static string? Save(string title,string name,string? filter,string? extension,bool overwritePrompt=true)=>Wait(async ()=>
    {
        var file=await Storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title=title,SuggestedFileName=SafeName(name),DefaultExtension=extension?.TrimStart('.'),FileTypeChoices=Types(filter),ShowOverwritePrompt=overwritePrompt
        });
        return file?.TryGetLocalPath();
    });
    /// <summary>A WPF filter ("Name|*.a;*.b|Other|*.c") as Avalonia's file types.</summary>
    internal static IReadOnlyList<FilePickerFileType>? Types(string? filter)
    {
        if(string.IsNullOrWhiteSpace(filter))return null;
        var parts=filter.Split('|');var types=new List<FilePickerFileType>();
        for(int i=0;i+1<parts.Length;i+=2)
            types.Add(new FilePickerFileType(parts[i]){Patterns=[..parts[i+1].Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)]});
        return types;
    }
    internal static string SafeName(string name)=>string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));
    /// <summary>Waits for <paramref name="dialog"/> in a nested frame of the UI thread, as a modal dialog does.</summary>
    internal static T Wait<T>(Func<Task<T>> dialog)
    {
        var task=dialog();
        if(!task.IsCompleted)
        {
            var frame=new DispatcherFrame();
            task.ContinueWith(_=>Dispatcher.UIThread.Post(()=>frame.Continue=false),TaskScheduler.Default);
            Dispatcher.UIThread.PushFrame(frame);
        }
        // If the nested dispatcher frame exited early (for example during application shutdown), do not deadlock the UI thread.
        return task.IsCompleted?task.GetAwaiter().GetResult():default!;
    }
}
