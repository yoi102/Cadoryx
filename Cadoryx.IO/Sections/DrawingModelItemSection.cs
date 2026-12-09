using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-09: optional required partition beside the drawings for the model items of a sheet (<see cref="TechnicalDrawingSheet.ModelItems"/>):
/// each item's source (a sketch's constraint or a feature's value), its view and occurrence, where its text stands, and the value and
/// place last worked out, so a file opens as it was saved before the model is evaluated again. A reader without this partition
/// refuses the file through its capability instead of dropping the items.
/// </summary>
public static class DrawingModelItemSection
{
    public const string Kind="drawing-model-items",Capability="cadoryx.drawing-model-items.1",Version=ExtendedModelingCapability.DrawingModelItemsVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(s=>!s.ModelItems.IsDefaultOrEmpty);
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        var rows=snapshot.DrawingSheets.Values.Where(s=>!s.ModelItems.IsDefaultOrEmpty).OrderBy(s=>s.Id).Select(s=>new ModelItemSheetData(s.Id,
            [..s.ModelItems.Select(i=>new ModelItemData(i.Id,i.ViewId,[..i.Path.Slots.Select(slot=>slot.Value)],i.Sketch?.Value,i.Constraint?.Value,
                i.Feature?.Value,i.Property is {} p?(int)p:null,i.TextOffset.X,i.TextOffset.Y,i.Argb,(int)i.Kind,i.Value,
                [..i.Anchors.SelectMany(a=>new[]{a.X,a.Y})],i.Direction.X,i.Direction.Y,i.Radius,i.StaleReason))])).ToArray();
        if(rows.Length==0)throw new CadMessage("IO.DrawingModelItemPartitionRequiresContent","Drawing model item partition requires content.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new ModelItemsData(rows),CadJson.Options.TypeInfo<ModelItemsData>());
    }
    public static ImmutableDictionary<Guid,TechnicalDrawingSheet> Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document,
        ImmutableDictionary<Guid,TechnicalDrawingSheet> sheets)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedDrawingModelItemPartition","Unsupported drawing model item partition.").Unsupported();
        var data=JsonSerializer.Deserialize<ModelItemsData>(bytes.Span,CadJson.Options.TypeInfo<ModelItemsData>());
        if(data?.Sheets is not {Length:>0} rows||rows.Any(r=>r?.Items is not {Length:>0} items||items.Any(i=>i?.Path is null||i.Anchors is null||i.Anchors.Length%2!=0))||
           rows.Select(r=>r.Sheet).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedDrawingModelItemPartition","Malformed drawing model item partition.").Corrupt();
        foreach(var row in rows)
        {
            if(!sheets.TryGetValue(row.Sheet,out var sheet))
                throw new CadMessage("IO.DrawingModelItemsReferMissingSheet","Drawing model items refer to a missing sheet.").Corrupt();
            var items=ImmutableArray.CreateBuilder<DrawingModelItem>();
            foreach(var i in row.Items)
            {
                if(i.Property is {} p&&!Enum.IsDefined((DrawingFeatureDimension)p)||!Enum.IsDefined((DrawingModelItemKind)i.Kind))
                    throw new CadMessage("IO.MalformedDrawingModelItemPartition","Malformed drawing model item partition.").Corrupt();
                items.Add(new DrawingModelItem(i.Id,i.View,new OccurrencePath(document,i.Path.Select(s=>new ComponentSlotId(s))),
                    i.Sketch is {} s?new SketchId(s):null,i.Constraint is {} c?new SketchConstraintId(c):null,i.Feature is {} f?new FeatureId(f):null,
                    i.Property is {} q?(DrawingFeatureDimension)q:null,new(i.TextX,i.TextY))
                {
                    Argb=i.Argb,Kind=(DrawingModelItemKind)i.Kind,Value=i.Value,Anchors=[..i.Anchors.Chunk(2).Select(a=>new Point2d(a[0],a[1]))],
                    Direction=new(i.DirectionX,i.DirectionY),Radius=i.Radius,StaleReason=i.Stale
                });
            }
            sheets=sheets.SetItem(sheet.Id,sheet with{ModelItems=items.ToImmutable()});
        }
        return sheets;
    }
    internal sealed record ModelItemData(Guid Id,Guid View,Guid[] Path,Guid? Sketch,Guid? Constraint,Guid? Feature,int? Property,double TextX,double TextY,
        uint Argb,int Kind,double Value,double[] Anchors,double DirectionX,double DirectionY,double Radius,string? Stale);
    internal sealed record ModelItemSheetData(Guid Sheet,ModelItemData[] Items);
    internal sealed record ModelItemsData(ModelItemSheetData[] Sheets);
}
