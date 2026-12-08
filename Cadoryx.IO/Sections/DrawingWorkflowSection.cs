using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-09: optional required partition beside the drawings for what the drawing workflow adds to a sheet: projected views kept
/// in line with their parent (<see cref="TechnicalDrawingView.AlignedToParent"/>) and parts lists made from the bill of materials
/// (<see cref="TechnicalDrawingSheet.PartsList"/>). The drawing partition itself keeps its format; a reader without this partition
/// refuses the file through its capability instead of dropping either.
/// </summary>
public static class DrawingWorkflowSection
{
    public const string Kind="drawing-workflow",Capability="cadoryx.drawing-workflow.1",Version=ExtendedModelingCapability.DrawingWorkflowVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    private static bool Uses(TechnicalDrawingSheet s)=>!s.PartsList.IsDefaultOrEmpty||s.Views.Any(v=>v.AlignedToParent);
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(Uses);
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        var rows=snapshot.DrawingSheets.Values.Where(Uses).OrderBy(s=>s.Id).Select(s=>new WorkflowSheetData(s.Id,
            [..s.Views.Where(v=>v.AlignedToParent).Select(v=>v.Id)],
            [..s.PartsList.Select(r=>new WorkflowPartData(r.ItemNumber,r.Definition.Value,r.Name,r.Quantity))])).ToArray();
        if(rows.Length==0)throw new CadMessage("IO.DrawingWorkflowPartitionRequiresContent","Drawing workflow partition requires content.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new WorkflowData(rows),CadJson.Options.TypeInfo<WorkflowData>());
    }
    public static ImmutableDictionary<Guid,TechnicalDrawingSheet> Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,ImmutableDictionary<Guid,TechnicalDrawingSheet> sheets)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedDrawingWorkflowPartition","Unsupported drawing workflow partition.").Unsupported();
        var data=JsonSerializer.Deserialize<WorkflowData>(bytes.Span,CadJson.Options.TypeInfo<WorkflowData>());
        if(data?.Sheets is not {Length:>0} rows||rows.Any(r=>r?.AlignedViews is null||r.Parts is null||r.AlignedViews.Length==0&&r.Parts.Length==0||
            r.Parts.Any(p=>p?.Name is null)||r.AlignedViews.Distinct().Count()!=r.AlignedViews.Length)||rows.Select(r=>r.Sheet).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedDrawingWorkflowPartition","Malformed drawing workflow partition.").Corrupt();
        foreach(var row in rows)
        {
            if(!sheets.TryGetValue(row.Sheet,out var sheet)||row.AlignedViews.Any(id=>sheet.Views.All(v=>v.Id!=id)))
                throw new CadMessage("IO.DrawingWorkflowDataRefersMissing","Drawing workflow data refers to a missing sheet or view.").Corrupt();
            var aligned=row.AlignedViews.ToHashSet();
            sheets=sheets.SetItem(sheet.Id,sheet with
            {
                Views=[..sheet.Views.Select(v=>aligned.Contains(v.Id)?v with{AlignedToParent=true}:v)],
                PartsList=[..row.Parts.Select(p=>new DrawingPartsListRow(p.Item,new DefinitionId(p.Definition),p.Name,p.Quantity))]
            });
        }
        return sheets;
    }
    internal sealed record WorkflowPartData(int Item,Guid Definition,string Name,int Quantity);
    internal sealed record WorkflowSheetData(Guid Sheet,Guid[] AlignedViews,WorkflowPartData[] Parts);
    internal sealed record WorkflowData(WorkflowSheetData[] Sheets);
}
