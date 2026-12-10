using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using MessagePack;

namespace Cadoryx.IO.Sections;

[MessagePackObject]
public sealed record PackCustomProperty([property:Key(0)] string Name,[property:Key(1)] int Type,[property:Key(2)] string Value,[property:Key(3)] int Link);
/// <summary>The properties of one owner: a definition, or the document itself when <see cref="Definition"/> is null. Key 2 is kept for values of one configuration, which this version neither writes nor reads.</summary>
[MessagePackObject]
public sealed record PackPropertyOwner([property:Key(0)] Guid? Definition,[property:Key(1)] PackCustomProperty[] Properties,[property:Key(2)] Guid? Configuration=null);
[MessagePackObject]
public sealed record PackSurfaceArea([property:Key(0)] Guid Revision,[property:Key(1)] double AreaMm2);
[MessagePackObject]
public sealed record PackPartsListColumn([property:Key(0)] int Kind,[property:Key(1)] string Header,[property:Key(2)] double Width,
    [property:Key(3)] int Alignment,[property:Key(4)] string? Property=null);
[MessagePackObject]
public sealed record PackSheetColumns([property:Key(0)] Guid Sheet,[property:Key(1)] PackPartsListColumn[] Columns);
[MessagePackObject]
public sealed record PackPartProperties([property:Key(0)] PackPropertyOwner[] Owners,[property:Key(1)] PackSurfaceArea[] Areas,
    [property:Key(2)] PackSheetColumns[] Sheets);

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a required partition beside the model and the drawings for custom
/// properties of the document and its definitions, the surface areas measured for linked areas and the parts list columns of
/// sheets. A file that carries any of them declares <see cref="Capability"/> and is written as
/// <see cref="ExtendedModelingCapability.DrawingDataVersion"/>, so an older reader refuses it instead of dropping them; a file
/// without them keeps its earlier form.
/// </summary>
public static class PartPropertySection
{
    public const string Kind="part-properties",Capability="cadoryx.part-properties.1",Version=ExtendedModelingCapability.DrawingDataVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"messagepack");
    private static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard
        .WithSecurity(MessagePackSecurity.UntrustedData.WithMaximumObjectGraphDepth(16));
    public static bool Uses(DocumentSnapshot snapshot)=>!snapshot.CustomProperties.Of(null).IsEmpty||snapshot.CustomProperties.Definitions.Keys.Any(snapshot.Definitions.ContainsKey)||
        snapshot.DrawingSheets.Values.Any(s=>!s.PartsListColumns.IsDefaultOrEmpty);
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        var book=snapshot.CustomProperties;
        static PackCustomProperty[] Pack(ImmutableArray<CustomProperty> list)=>[..list.Select(p=>new PackCustomProperty(p.Name,(int)p.Type,p.Value,(int)p.Link))];
        var owners=new List<PackPropertyOwner>();
        if(!book.Of(null).IsEmpty)owners.Add(new(null,Pack(book.Of(null))));
        owners.AddRange(book.Definitions.Where(e=>snapshot.Definitions.ContainsKey(e.Key)).OrderBy(e=>e.Key.Value).Select(e=>new PackPropertyOwner(e.Key.Value,Pack(e.Value))));
        // Areas are kept only while a linked area may need them.
        var areas=book.UsesLink(CustomPropertyLink.SurfaceArea)?book.SurfaceAreas.OrderBy(e=>e.Key.Value).Select(e=>new PackSurfaceArea(e.Key.Value,e.Value)).ToArray():[];
        var sheets=snapshot.DrawingSheets.Values.Where(s=>!s.PartsListColumns.IsDefaultOrEmpty).OrderBy(s=>s.Id).Select(s=>new PackSheetColumns(s.Id,
            [..s.PartsListColumns.Select(c=>new PackPartsListColumn((int)c.Kind,c.Header,c.WidthMm,(int)c.Alignment,c.Property))])).ToArray();
        if(owners.Count==0&&sheets.Length==0)throw new CadMessage("IO.PartPropertyPartitionRequiresContent","The part properties partition requires content.").Corrupt();
        return MessagePackSerializer.Serialize(new PackPartProperties([..owners],areas,sheets),Options);
    }
    public static DocumentSnapshot Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentSnapshot snapshot)
    {
        if(version!=1||encoding!="messagepack")throw new CadMessage("IO.UnsupportedPartPropertyPartition","Unsupported part properties partition.").Unsupported();
        var reader=new MessagePackReader(bytes);
        var data=MessagePackSerializer.Deserialize<PackPartProperties>(ref reader,Options);
        if(!reader.End||data?.Owners is null||data.Areas is null||data.Sheets is null||data.Owners.Length==0&&data.Sheets.Length==0||
           data.Owners.Any(o=>o?.Properties is not {Length:>0}||o.Properties.Any(p=>p?.Name is null||p.Value is null))||
           data.Areas.Any(a=>a is null)||data.Sheets.Any(s=>s?.Columns is not {Length:>0}||s.Columns.Any(c=>c?.Header is null))||
           data.Owners.Select(o=>o.Definition).Distinct().Count()!=data.Owners.Length||data.Sheets.Select(s=>s.Sheet).Distinct().Count()!=data.Sheets.Length||
           data.Areas.Select(a=>a.Revision).Distinct().Count()!=data.Areas.Length)
            throw new CadMessage("IO.MalformedPartPropertyPartition","Malformed part properties partition.").Corrupt();
        // Values of one configuration are left to a later version, which declares them with its own capability.
        if(data.Owners.Any(o=>o.Configuration is not null))
            throw new CadMessage("IO.UnsupportedPartPropertyPartition","Unsupported part properties partition.").Unsupported();
        var book=CustomPropertyBook.Empty;
        foreach(var owner in data.Owners)
        {
            DefinitionId? id=owner.Definition is {} definition?new DefinitionId(definition):null;
            if(id is {} known&&!snapshot.Definitions.ContainsKey(known))
                throw new CadMessage("IO.PartPropertiesReferMissing","Part properties refer to a missing part, assembly or sheet.").Corrupt();
            book=book.With(id,[..owner.Properties.Select(p=>new CustomProperty(p.Name,(CustomPropertyType)p.Type,p.Value,(CustomPropertyLink)p.Link))]);
        }
        book=book with{SurfaceAreas=data.Areas.ToImmutableDictionary(a=>new GeometryRevisionId(a.Revision),a=>a.AreaMm2)};
        book.Validate();
        var sheets=snapshot.DrawingSheets;
        foreach(var entry in data.Sheets)
        {
            if(!sheets.TryGetValue(entry.Sheet,out var sheet))
                throw new CadMessage("IO.PartPropertiesReferMissing","Part properties refer to a missing part, assembly or sheet.").Corrupt();
            ImmutableArray<DrawingPartsListColumn> columns=[..entry.Columns.Select(c=>new DrawingPartsListColumn((DrawingPartsListColumnKind)c.Kind,c.Header,c.Width,(DrawingTextAlignment)c.Alignment,c.Property))];
            DrawingPartsListColumns.Validate(columns);
            sheets=sheets.SetItem(sheet.Id,sheet with{PartsListColumns=columns});
        }
        return snapshot with{CustomProperties=book,DrawingSheets=sheets};
    }
}
