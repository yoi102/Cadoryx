using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    private (BodyId Body,DocumentStateId State,GeometryResult Flat)? flattenedSheetMetal;
    /// <summary>True when a sheet-metal body is currently displayed in non-destructive 3D flat-blank preview mode.</summary>
    [ObservableProperty] private bool isSheetMetalFlattened;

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

    /// <summary>Non-destructively toggles 3D Flatten / Fold display for the active sheet-metal body without mutating feature history.</summary>
    public async Task<bool> ToggleSheetMetalFlatAsync(IGeometryKernel kernel,CancellationToken token=default)
    {
        if(flattenedSheetMetal is {} existing)
        {
            ClearSheetMetalFlat();
            SceneChanged?.Invoke(this,EventArgs.Empty);
            ToolStatus=Strings.ResourceManager.GetString("SheetMetalFoldedStatus",Strings.Culture)??"The sheet-metal body is folded again.";
            return false;
        }
        var chosen=FlatPatternBody();
        var flatKernel=kernel as ISheetMetalFlatPatternKernel??throw new NotSupportedException("Flat pattern kernel unavailable.");
        var snapshot=Session.Snapshot;
        var flat=await flatKernel.DevelopFlatBodyAsync(snapshot,chosen.BodyId,Session.Assets,token);
        if(IsDetached||Session.Snapshot.StateId!=snapshot.StateId){flat.Dispose();return false;}
        flattenedSheetMetal=(chosen.BodyId,snapshot.StateId,flat);
        IsSheetMetalFlattened=true;
        SceneChanged?.Invoke(this,EventArgs.Empty);
        ToolStatus=Strings.ResourceManager.GetString("SheetMetalFlattenedStatus",Strings.Culture)??"The sheet-metal body is shown flattened; the history is unchanged. Its right-click menu folds it again.";
        return true;
    }

    internal void ClearSheetMetalFlat()
    {
        if(flattenedSheetMetal is {} existing)
        {
            flattenedSheetMetal=null;
            existing.Flat.Dispose();
        }
        if(IsSheetMetalFlattened)IsSheetMetalFlattened=false;
    }

    internal CadScene ApplySheetMetalFlat(CadScene scene)
    {
        if(flattenedSheetMetal is not {} active||active.State!=scene.StateId)return scene;
        return scene with{Items=[..scene.Items.Select(item=>item.BodyId==active.Body?item with{Geometry=active.Flat.Geometry}:item)]};
    }

    /// <summary>
    /// The selection a pick in the view makes of <paramref name="items"/>: those that are bodies of the document as it is now. A body shown
    /// flattened has the flat blank's geometry in the scene, not its own revision; it is picked as the body itself (2026-12-14: it could
    /// not be picked at all, so neither its menu nor Fold could be reached from it).
    /// </summary>
    public SelectionTarget[] SelectionTargetsOf(IEnumerable<SceneItem> items)
    {
        var snapshot=Session.Snapshot;var flat=flattenedSheetMetal is {} active&&active.State==snapshot.StateId?active:default((BodyId Body,DocumentStateId State,GeometryResult Flat)?);
        return [..items.Where(item=>item.Path.DocumentId==snapshot.Id).Select(item=>
            snapshot.Bodies.TryGetValue(item.BodyId,out var body)&&(body.Geometry.Revision==item.Geometry.Revision||
                flat is {} shown&&shown.Body==item.BodyId&&shown.Flat.Geometry.Revision==item.Geometry.Revision)?
                new SelectionTarget(item.Path,item.BodyId,body.Geometry.Revision):null).OfType<SelectionTarget>()];
    }
}

public partial class MainWindowViewModel
{
    /// <summary>The language of the bend notes in drawings and in the flat DXF: the language the application shows.</summary>
    public static DrawingCaptionLanguage InterfaceCaptionLanguage=>(Strings.Culture??CultureInfo.CurrentUICulture).TwoLetterISOLanguageName switch
        {"zh"=>DrawingCaptionLanguage.Chinese,"ja"=>DrawingCaptionLanguage.Japanese,_=>DrawingCaptionLanguage.English};

    /// <summary>Non-destructively toggles 3D Flatten / Fold display of the selected sheet-metal body.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task ToggleSheetMetalFlatAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        await RunAsync(async()=>
        {
            bool flattened=await doc.ToggleSheetMetalFlatAsync(kernel);
            StatusText=doc.ToolStatus;
            CommandLine.RecordAction(StatusText);
        });
    }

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
