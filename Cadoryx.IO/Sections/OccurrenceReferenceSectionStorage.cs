using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using MessagePack;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.IO.Sections;

[MessagePackObject]
public sealed record PackOccurrenceReferences([property:Key(0)] PackOccurrenceReference[] Entries);
[MessagePackObject]
public sealed record PackOccurrenceReference([property:Key(0)] Guid Revision,[property:Key(1)] string BoundaryHash,
    [property:Key(2)] string TableHash,[property:Key(3)] int SchemaVersion);

/// <summary>Independent required partition. Old geometry/inline DTO schemas carry no new proof fields.</summary>
public static class OccurrenceReferenceSectionStorage
{
    public const string Kind="occurrence-references",Capability="cadoryx.native-occurrence-tables.1";
    public static SectionFormat Format{get;}=new(Kind,1,"messagepack");
    private static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard
        .WithSecurity(MessagePackSecurity.UntrustedData.WithMaximumObjectGraphDepth(128));
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        var geometries=snapshot.ReferencedGeometry().GroupBy(g=>g.Revision).Select(group=>
        {
            var first=group.First();if(group.Any(g=>g!=first))throw new CadMessage("IO.ConflictingGeometryOccurrenceRevision","Conflicting geometry occurrence revision.").Corrupt();return first;
        });
        var entries=geometries.Where(g=>g.SerializedOccurrences is not null).OrderBy(g=>g.Revision.Value)
            .Select(g=>new PackOccurrenceReference(g.Revision.Value,g.AssetId.Sha256,g.SerializedOccurrences!.TableAssetId.Sha256,g.SerializedOccurrences.SchemaVersion)).ToArray();
        if(entries.Length==0)throw new CadMessage("IO.OccurrencePartitionContainActualGeometry","An occurrence partition must contain actual geometry declarations.").Corrupt();
        return MessagePackSerializer.Serialize(new PackOccurrenceReferences(entries),Options);
    }
    public static PackOccurrenceReference[] Read(ReadOnlyMemory<byte> bytes,string encoding,int version)
    {
        if(encoding!="messagepack"||version!=1)throw new CadMessage("IO.UnsupportedOccurrenceReferencePartition","Unsupported occurrence reference partition.").Unsupported();
        var reader=new MessagePackReader(bytes);var data=MessagePackSerializer.Deserialize<PackOccurrenceReferences>(ref reader,Options);
        if(!reader.End||data?.Entries is not {Length:>0}||data.Entries.Any(e=>e is null)||
            data.Entries.Select(e=>e.Revision).Distinct().Count()!=data.Entries.Length)
            throw new CadMessage("IO.EmptyDuplicateMalformedOccurrenceReference","Empty, duplicate or malformed occurrence reference partition.").Corrupt();
        foreach(var entry in data.Entries)
        {
            if(entry.Revision==Guid.Empty||entry.SchemaVersion!=1)throw new CadMessage("IO.InvalidOccurrenceGeometryRevisionSchema","Invalid occurrence geometry revision/schema.").Corrupt();
            new AssetId(entry.BoundaryHash).Validate();new AssetId(entry.TableHash).Validate();
        }
        return data.Entries;
    }
    public static void AddAssetRoles(PackOccurrenceReference[] entries,ReadOnlyMemory<byte> geometryBytes,Dictionary<AssetId,string> roles)
    {
        var table=MessagePackSerializer.Deserialize<PackGeometryTable>(geometryBytes,Options);
        foreach(var entry in entries)
        {
            var geometry=table.Items.SingleOrDefault(g=>g.Revision==entry.Revision);
            if(geometry is null||geometry.Hash!=entry.BoundaryHash||geometry.SerializedReferences is not null)
                throw new CadMessage("IO.OccurrenceDeclarationMissingForeignMixed","Occurrence declaration is missing, foreign or mixed with an independent legacy capture.").Corrupt();
            var id=new AssetId(entry.TableHash);
            if(roles.TryGetValue(id,out var role)&&role!=AssetFormat.OccurrenceTableMediaType)throw new CadMessage("IO.ConflictingNativeOccurrenceAssetRole","Conflicting native occurrence asset role.").Corrupt();
            roles[id]=AssetFormat.OccurrenceTableMediaType;
        }
    }
    public static DocumentSnapshot Attach(DocumentSnapshot snapshot,PackOccurrenceReference[] entries,IReadOnlyDictionary<AssetId,AssetFormat> formats)
    {
        var declarations=entries.ToDictionary(e=>new GeometryRevisionId(e.Revision));
        var cache=new Dictionary<GeometryRevisionId,(GeometryAssetRef Original,GeometryAssetRef Attached)>();
        var used=new HashSet<GeometryRevisionId>();
        GeometryAssetRef Attach(GeometryAssetRef original)
        {
            if(cache.TryGetValue(original.Revision,out var saved))
            {
                if(saved.Original!=original)throw new CadMessage("IO.ConflictingMetadataOneOccurrenceGeometry","Conflicting metadata for one occurrence geometry revision.").Corrupt();return saved.Attached;
            }
            var attached=original;
            if(declarations.TryGetValue(original.Revision,out var entry))
            {
                if(original.AssetId.Sha256!=entry.BoundaryHash||original.SerializedReferences is not null||original.SerializedOccurrences is not null)
                    throw new CadMessage("IO.OccurrencePartitionNotBelongPrimary","Occurrence partition does not belong to this primary geometry.").Corrupt();
                var id=new AssetId(entry.TableHash);
                if(!formats.TryGetValue(id,out var format))throw new CadMessage("IO.OccurrenceTableMissingAssetCatalog","Occurrence table missing from asset catalog.").Corrupt();
                AssetFormatPolicy.RequireOccurrenceTable(format);
                attached=original with{SerializedOccurrences=new(id,entry.SchemaVersion,format)};attached.Validate();used.Add(original.Revision);
            }
            cache.Add(original.Revision,(original,attached));return attached;
        }
        var result=GeometryReferenceAttachment.Map(snapshot,Attach);
        if(!used.SetEquals(declarations.Keys))throw new CadMessage("IO.UnreferencedOccurrenceDeclarations","Unreferenced occurrence declarations.").Corrupt();return result;
    }
}
