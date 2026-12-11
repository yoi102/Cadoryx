using System.Globalization;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>
    /// 2026-12-10: the sheet-metal body the flat DXF is written for: the one selected body when it is sheet metal, else, with no body
    /// selected, the only sheet-metal body of the document (in the selected instance, when one is selected). Refused otherwise.
    /// </summary>
    public GeometryInstance FlatPatternBody()
    {
        var snapshot=Session.Snapshot;var bodies=Selection.Items.DistinctBy(i=>(i.Path,i.BodyId)).ToArray();
        if(bodies.Length>1)throw CadMessage.Failure("Commands.FlatViewChooseBody","Choose the one sheet-metal body the flat pattern shows.");
        return bodies.Length==1?SheetMetalFlatViewCommands.Choose(snapshot,bodies[0].Path,bodies[0].BodyId):
            SheetMetalFlatViewCommands.Choose(snapshot,Selection.Occurrence,null);
    }
    /// <summary>Whether exactly one body is selected and it is sheet metal: the body's right-click menu then offers the flat DXF.</summary>
    public bool IsSheetMetalSelected=>Selection.Items.Select(i=>i.BodyId).Distinct().ToArray() is [var body]&&SheetMetalFlatViewCommands.IsSheetMetal(Session.Snapshot,body);
}

public partial class MainWindowViewModel
{
    /// <summary>The language of the bend notes in drawings and in the flat DXF: the language the application shows.</summary>
    public static DrawingCaptionLanguage InterfaceCaptionLanguage=>(Strings.Culture??CultureInfo.CurrentUICulture).TwoLetterISOLanguageName switch
        {"zh"=>DrawingCaptionLanguage.Chinese,"ja"=>DrawingCaptionLanguage.Japanese,_=>DrawingCaptionLanguage.English};

    /// <summary>
    /// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the developed blank of a sheet-metal body as a DXF file for cutting,
    /// 1:1 in millimetres (File menu, and the right-click menu of a sheet-metal body in the view and in the model tree). The model stays
    /// folded. A blank that cannot be written exactly is refused with the reason.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task ExportFlatPatternDxfAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        if(doc.Session.IsRolledBack){doc.Report(new CadValidationException(Strings.HistoryExportRequiresEnd));return;}
        GeometryInstance chosen;
        try{chosen=doc.FlatPatternBody();}catch(CadValidationException error){doc.Report(error);return;}
        var path=files.SaveFlatPatternDxf(doc.Session.Snapshot.Bodies[chosen.BodyId].Name);if(path is null)return;
        var language=InterfaceCaptionLanguage;
        await RunAsync(async()=>
        {
            using var capture=doc.Session.Capture();
            if(doc.Session.IsRolledBack)throw new CadValidationException(Strings.HistoryExportRequiresEnd);
            var flat=kernel as ISheetMetalFlatPatternKernel??throw new NotSupportedException("Flat pattern kernel unavailable.");
            var writer=flatDxfWriter??throw new NotSupportedException("Flat pattern DXF writer unavailable.");
            var blank=await flat.DevelopFlatPatternAsync(capture.Snapshot,chosen.BodyId,assets);
            await Task.Run(()=>writer.Write(blank,language,path));
            StatusText=string.Format(Strings.FlatPatternDxfExportedFormat,Path.GetFileName(path));
            CommandLine.RecordAction(StatusText);
        });
    }
}
