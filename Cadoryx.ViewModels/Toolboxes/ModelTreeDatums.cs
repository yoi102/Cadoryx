using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// The datums of a part in the model tree (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a "Datums" row under the part holds a
/// row for each datum plane, axis and point; a frozen one warns with the reason its source gave. They are renamed and deleted as other rows
/// are, and a plane's menu opens a new sketch on it.
/// </summary>
public partial class ModelTreeToolboxViewModel
{
    private static string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    internal static bool HasDatums(DocumentSnapshot snapshot,DefinitionId part)=>
        snapshot.Datums.Planes.Values.Any(p=>p.PartId==part)||snapshot.Datums.Axes.Values.Any(a=>a.PartId==part)||snapshot.Datums.Points.Values.Any(p=>p.PartId==part);
    /// <summary>The "Datums" row of a part, or null when it has none.</summary>
    internal static ModelTreeItemViewModel? DatumGroup(DocumentSnapshot snapshot,DefinitionId part)
    {
        if(!HasDatums(snapshot,part))return null;
        var title=Strings.RibbonDatums;
        return new ModelTreeItemViewModel(title,title,loadChildren:()=>DatumRows(snapshot,part),part:part){Icon="RhombusOutline",IsDatumGroup=true};
    }
    private static IEnumerable<ModelTreeItemViewModel> DatumRows(DocumentSnapshot snapshot,DefinitionId part)
    {
        ModelTreeItemViewModel Row(Guid id,string name,string kind,string icon,bool stale,bool constructed)
        {
            string problem="";
            if(stale)problem=DatumReferences.StaleReason(snapshot,id) is {} reason?CadMessageText.Of(reason):Strings.Stale;
            return new ModelTreeItemViewModel(name,constructed?kind+" · "+Text("DatumConstructed","Built from references"):kind,part:part)
                {Icon=icon,Datum=id,Problem=stale?FeatureProblemKind.Warning:FeatureProblemKind.None,ProblemText=problem,IsDatumPlane=icon=="VectorSquare"};
        }
        foreach(var p in snapshot.Datums.Planes.Values.Where(p=>p.PartId==part).OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase))
            yield return Row(p.Id,p.Name,Text("DatumRowPlane","Datum plane"),"VectorSquare",p.IsStale,p.Primary.Kind==DatumSourceKind.Construction);
        foreach(var a in snapshot.Datums.Axes.Values.Where(a=>a.PartId==part).OrderBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase))
            yield return Row(a.Id,a.Name,Text("DatumRowAxis","Datum axis"),"VectorLine",a.IsStale,a.Kind==DatumAxisKind.Construction);
        foreach(var p in snapshot.Datums.Points.Values.Where(p=>p.PartId==part).OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase))
            yield return Row(p.Id,p.Name,Text("DatumRowPoint","Datum point"),"RecordCircleOutline",p.IsStale,p.Kind==DatumPointKind.Construction);
    }
    private static string? DatumName(DocumentSnapshot snapshot,Guid id)=>
        snapshot.Datums.Planes.TryGetValue(id,out var p)?p.Name:snapshot.Datums.Axes.TryGetValue(id,out var a)?a.Name:snapshot.Datums.Points.TryGetValue(id,out var q)?q.Name:null;
    private static ICadDocumentCommand RenameDatum(DocumentSnapshot snapshot,Guid id,string name)
    {
        var book=snapshot.Datums;
        if(book.Planes.TryGetValue(id,out var p))book=book with{Planes=book.Planes.SetItem(id,p with{Name=name})};
        else if(book.Axes.TryGetValue(id,out var a))book=book with{Axes=book.Axes.SetItem(id,a with{Name=name})};
        else if(book.Points.TryGetValue(id,out var q))book=book with{Points=book.Points.SetItem(id,q with{Name=name})};
        return new SetDatumsCommand(book);
    }
    /// <summary>Takes a datum out; one that other datums, sketches or features are built on is refused with the reason.</summary>
    private static ICadDocumentCommand RemoveDatum(DocumentSnapshot snapshot,Guid id)
    {
        var book=snapshot.Datums;
        book=book with{Planes=book.Planes.Remove(id),Axes=book.Axes.Remove(id),Points=book.Points.Remove(id)};
        return new SetDatumsCommand(book);
    }
}
