using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;

namespace Cadoryx.Pdm;

public sealed record VaultManifest(string Format,int SchemaVersion,Guid Id,DateTimeOffset CreatedUtc,string CreatedBy,ImmutableArray<string> RequiredCapabilities)
{
    public const string FormatName="Cadoryx.Vault",Capability="cadoryx.vault.1";
    public const int CurrentSchema=1;
}
/// <summary>How many records the journal has and the hash of the last one; missing records at the end are noticed by it.</summary>
internal sealed record VaultHead(Guid VaultId,long Count,string Hash);
internal sealed record VaultContent(int Number,string Comment,string Sha256,long Length,VaultDocument? Document);

/// <summary>One record of the journal. It names the vault and the hash of the record before it, so records cannot be swapped,
/// renumbered, removed from the middle or taken from another vault without being noticed.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName="kind",UnknownDerivedTypeHandling=JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(ItemAdded),"item-added")]
[JsonDerivedType(typeof(VersionAdded),"version-added")]
[JsonDerivedType(typeof(CheckedOut),"checked-out")]
[JsonDerivedType(typeof(CheckOutCancelled),"check-out-cancelled")]
[JsonDerivedType(typeof(LockReleased),"lock-released")]
[JsonDerivedType(typeof(StateChanged),"state-changed")]
[JsonDerivedType(typeof(RelationAdded),"relation-added")]
[JsonDerivedType(typeof(RelationRemoved),"relation-removed")]
internal abstract record VaultEvent(Guid ItemId)
{
    public Guid VaultId { get; init; }
    public long Sequence { get; init; }
    public string Previous { get; init; }="";
    public DateTimeOffset TimeUtc { get; init; }
    public string Author { get; init; }="";
}
internal sealed record ItemAdded(Guid ItemId,string Name,VaultContent Content) : VaultEvent(ItemId);
internal sealed record VersionAdded(Guid ItemId,VaultContent Content) : VaultEvent(ItemId);
internal sealed record CheckedOut(Guid ItemId,int BaseVersion) : VaultEvent(ItemId);
internal sealed record CheckOutCancelled(Guid ItemId) : VaultEvent(ItemId);
internal sealed record LockReleased(Guid ItemId,string Holder,string Reason) : VaultEvent(ItemId);
internal sealed record StateChanged(Guid ItemId,int Version,VaultVersionState From,VaultVersionState To,string Comment) : VaultEvent(ItemId);
internal sealed record RelationAdded(Guid ItemId,int Version,VaultRelationKind Relation,Guid TargetItem,int TargetVersion) : VaultEvent(ItemId);
internal sealed record RelationRemoved(Guid ItemId,int Version,VaultRelationKind Relation,Guid TargetItem,int TargetVersion) : VaultEvent(ItemId);

/// <summary>A stored record: {"sha256":"…","body":{…}}, where the hash is over the exact bytes of the body.</summary>
internal static class VaultRecords
{
    private const string Opening="{\"sha256\":\"",Middle="\",\"body\":";
    // The hash is over these bytes, so the generated metadata must write exactly what the reflection-based one writes.
    internal static JsonSerializerOptions Json {get;}=CadJsonMetadata.UseReflection?CadJsonMetadata.Reflection(new JsonSerializerOptions
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        Converters={new JsonStringEnumConverter(null,allowIntegerValues:false)}
    }):PdmJsonContext.Default.Options;
    public static (byte[] Bytes,string Hash) Encode<T>(T value)
    {
        var body=JsonSerializer.SerializeToUtf8Bytes(value,Json.TypeInfo<T>());var hash=Convert.ToHexStringLower(SHA256.HashData(body));
        return ([..Encoding.ASCII.GetBytes(Opening+hash+Middle),..body,(byte)'}'],hash);
    }
    public static (T Value,string Hash) Decode<T>(byte[] bytes)
    {
        int prefix=Opening.Length+64+Middle.Length;
        if(bytes.Length<=prefix+2||bytes[^1]!=(byte)'}')throw new CadMessage("IO.TruncatedRecord","Truncated record.").Corrupt();
        var head=Encoding.ASCII.GetString(bytes,0,prefix);var hash=head.Substring(Opening.Length,64);
        if(head!=Opening+hash+Middle||!VaultText.IsHash(hash))throw new CadMessage("IO.MalformedRecord","Malformed record.").Corrupt();
        var body=bytes.AsSpan(prefix,bytes.Length-prefix-1);
        if(Convert.ToHexStringLower(SHA256.HashData(body))!=hash)throw new CadMessage("IO.RecordSha256Mismatch","Record SHA-256 mismatch.").Corrupt();
        try{return (JsonSerializer.Deserialize<T>(body,Json.TypeInfo<T>())??throw new CadMessage("IO.EmptyRecord","Empty record.").Corrupt(),hash);}
        catch(Exception e) when(e is JsonException or NotSupportedException or ArgumentException)
        {throw new CadMessage("IO.UnreadableRecord","Unreadable record: "+e.Message,e.Message).Corrupt(e);}
    }
}
