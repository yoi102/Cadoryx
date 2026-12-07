using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

/// <summary>
/// Optional required partition beside the drawings: fits, interrupted views, centre lines, revision tables and the extended weld symbol fields.
/// The drawing partition itself keeps its format.
/// </summary>
public static class DrawingManufacturingSection
{
    public const string Kind="drawing-manufacturing",Capability="cadoryx.drawing-manufacturing.1",Version=ExtendedModelingCapability.DrawingManufacturingVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    private static bool Uses(TechnicalDrawingSheet s)=>!s.CentreMarks.IsEmpty||!s.Revisions.IsEmpty||s.RevisionTablePositionMm is not null||s.Views.Any(v=>!v.Gaps.IsEmpty)||
        s.Dimensions.Any(d=>d.Fit is not null||DrawingLinearDimensions.IsDirectional(d.Kind))||s.WeldSymbols.Any(w=>w.Detail is not null);
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(Uses);
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        var rows=snapshot.DrawingSheets.Values.Where(Uses).OrderBy(s=>s.Id).Select(s=>new SheetData(s.Id,
            [..s.Views.Where(v=>!v.Gaps.IsEmpty).Select(v=>new GapData(v.Id,[..v.Gaps]))],
            [..s.Dimensions.Where(d=>d.Fit is not null).Select(d=>new FitData(d.Id,d.Fit!))],
            [..s.WeldSymbols.Where(w=>w.Detail is not null).Select(w=>new WeldData(w.Id,w.Detail!))],
            [..s.CentreMarks],[..s.Revisions],s.RevisionTablePositionMm)).ToArray();
        if(rows.Length==0)throw new CadMessage("IO.DrawingManufacturingPartitionRequiresContent","Drawing manufacturing partition requires content.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new ManufacturingData(rows),Json.TypeInfo<ManufacturingData>());
    }
    public static ImmutableDictionary<Guid,TechnicalDrawingSheet> Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,ImmutableDictionary<Guid,TechnicalDrawingSheet> sheets)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedDrawingManufacturingPartition","Unsupported drawing manufacturing partition.").Unsupported();
        var data=JsonSerializer.Deserialize<ManufacturingData>(bytes.Span,Json.TypeInfo<ManufacturingData>());
        if(data?.Sheets is not {Length:>0} rows||rows.Any(r=>r?.Gaps is null||r.Fits is null||r.Welds is null||r.CentreMarks is null||r.Revisions is null||
            r.Gaps.Any(g=>g?.Gaps is not {Length:>0})||r.Fits.Any(x=>x?.Fit is null)||r.Welds.Any(w=>w?.Detail is null))||rows.Select(r=>r.Sheet).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedDrawingManufacturingPartition","Malformed drawing manufacturing partition.").Corrupt();
        foreach(var row in rows)
        {
            if(!sheets.TryGetValue(row.Sheet,out var sheet))throw new CadMessage("IO.DrawingManufacturingDataRefersMissing","Drawing manufacturing data refers to a missing sheet.").Corrupt();
            ImmutableArray<T> Join<T>(ImmutableArray<T> items,Func<T,Guid> id,IEnumerable<(Guid Id,Func<T,T> Change)> changes)
            {
                var seen=new HashSet<Guid>();
                foreach(var (key,change) in changes)
                {
                    int index=-1;for(int i=0;i<items.Length;i++)if(id(items[i])==key){index=i;break;}
                    if(index<0||!seen.Add(key))throw new CadMessage("IO.DrawingManufacturingDataRefersMissingRepeated","Drawing manufacturing data refers to a missing or repeated object.").Corrupt();
                    items=items.SetItem(index,change(items[index]));
                }
                return items;
            }
            sheets=sheets.SetItem(sheet.Id,sheet with
            {
                Views=Join(sheet.Views,v=>v.Id,row.Gaps.Select(g=>(g.View,(Func<TechnicalDrawingView,TechnicalDrawingView>)(v=>v with{Gaps=[..g.Gaps]})))),
                Dimensions=Join(sheet.Dimensions,d=>d.Id,row.Fits.Select(x=>(x.Dimension,(Func<TechnicalDrawingDimension,TechnicalDrawingDimension>)(d=>d with{Fit=x.Fit})))),
                WeldSymbols=Join(sheet.WeldSymbols,w=>w.Id,row.Welds.Select(x=>(x.Weld,(Func<DrawingWeldSymbol,DrawingWeldSymbol>)(w=>w with{Detail=x.Detail})))),
                CentreMarks=[..row.CentreMarks],Revisions=[..row.Revisions],RevisionTablePositionMm=row.RevisionTable
            });
        }
        return sheets;
    }
    private static readonly JsonSerializerOptions Json=CadJsonMetadata.ReadOnly(new(CadJson.Options){Converters={new PathConverter()}});
    private sealed class PathConverter:JsonConverter<OccurrencePath>
    {
        public override OccurrencePath Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {
            var data=JsonSerializer.Deserialize<PathData>(ref reader,CadJson.Options.TypeInfo<PathData>());
            return data?.Slots is {Length:>0} slots?new(new DocumentId(data.Document),slots.Select(s=>new ComponentSlotId(s))):throw new CadMessage("IO.MalformedInstancePath","Malformed instance path.").As(t=>new JsonException(t));
        }
        public override void Write(Utf8JsonWriter writer,OccurrencePath value,JsonSerializerOptions options)=>
            JsonSerializer.Serialize(writer,new PathData(value.DocumentId.Value,[..value.Slots.Select(s=>s.Value)]),CadJson.Options.TypeInfo<PathData>());
    }
    internal sealed record PathData(Guid Document,Guid[] Slots);
    internal sealed record GapData(Guid View,DrawingViewGap[] Gaps);
    internal sealed record FitData(Guid Dimension,string Fit);
    internal sealed record WeldData(Guid Weld,DrawingWeldDetail Detail);
    internal sealed record SheetData(Guid Sheet,GapData[] Gaps,FitData[] Fits,WeldData[] Welds,DrawingCentreMark[] CentreMarks,DrawingRevision[] Revisions,Point2d? RevisionTable);
    internal sealed record ManufacturingData(SheetData[] Sheets);
}
