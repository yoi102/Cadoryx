using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Pdm;
using Xunit;

namespace Cadoryx.Tests.Json;

/// <summary>
/// The vault's generated JSON (NativeAOT, or CADORYX_JSON_SOURCE_GENERATION_ONLY=1) writes the bytes the reflection-based options wrote: each
/// record's hash is taken over them and the next record names it, so a vault written by either reads with the other.
/// </summary>
public sealed class PdmGeneratedJsonTests
{
    private static JsonSerializerOptions Reflection()=>new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        Converters={new JsonStringEnumConverter(null,allowIntegerValues:false)}
    };
    private static readonly Guid Vault=Guid.Parse("5d9e0c1a-2b3f-4a5c-8d6e-7f8091a2b3c4"),Item=Guid.Parse("0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9");
    private static VaultEvent Stamped(VaultEvent change,long sequence)=>change with
        {VaultId=Vault,Sequence=sequence,Previous=new string('0',64),TimeUtc=new DateTimeOffset(2026,12,6,10,11,12,TimeSpan.FromHours(9)),Author="yo é"};
    private static IEnumerable<VaultEvent> Events()
    {
        var document=new VaultDocument(Guid.NewGuid(),Guid.NewGuid(),"1.2.3",["cap.a","cap.b"],[new VaultDocumentSource(Guid.NewGuid(),Guid.NewGuid(),new string('e',64),"part \"1\".cadoryx",2)]);
        yield return Stamped(new ItemAdded(Item,"Bracket <A>",new VaultContent(1,"first",new string('a',64),1234,document)),1);
        yield return Stamped(new VersionAdded(Item,new VaultContent(2,"",new string('b',64),5678,null)),2);
        yield return Stamped(new CheckedOut(Item,2),3);
        yield return Stamped(new CheckOutCancelled(Item),4);
        yield return Stamped(new LockReleased(Item,"someone","stale"),5);
        yield return Stamped(new StateChanged(Item,2,VaultVersionState.InWork,VaultVersionState.Released,"released"),6);
        yield return Stamped(new RelationAdded(Item,2,VaultRelationKind.DrawingOf,Guid.NewGuid(),1),7);
        yield return Stamped(new RelationRemoved(Item,2,VaultRelationKind.ExportedFrom,Guid.NewGuid(),3),8);
    }

    [Fact]
    public void VaultRecordsHaveTheReflectionContract()
    {
        var generated=PdmJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(Reflection(),generated);
        var types=SourceGeneratedJson.AssertSameContracts(Reflection(),generated,typeof(VaultManifest),typeof(VaultHead),typeof(VaultEvent));
        // Every enumeration a record carries is listed in the context's converters (names only, integers refused).
        Assert.Equal(new[]{"VaultRelationKind","VaultVersionState"},types.Where(t=>t.IsEnum).Select(t=>t.Name).Order(StringComparer.Ordinal));
        Assert.Contains(typeof(RelationRemoved),types);
    }

    [Fact]
    public void VaultRecordsAreWrittenAsReflectionWroteThem()
    {
        var reflection=Reflection();var generated=PdmJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameText(new VaultManifest(VaultManifest.FormatName,VaultManifest.CurrentSchema,Vault,
            new DateTimeOffset(2026,12,6,0,0,0,TimeSpan.Zero),"creator",[VaultManifest.Capability]),reflection,generated);
        SourceGeneratedJson.AssertSameText(new VaultHead(Vault,8,new string('f',64)),reflection,generated);
        foreach(var change in Events())
        {
            SourceGeneratedJson.AssertSameText(change,reflection,generated);
            // The stored record is {"sha256":…,"body":…} over the same body in either mode.
            var (bytes,hash)=VaultRecords.Encode(change);
            var body=JsonSerializer.SerializeToUtf8Bytes(change,reflection);
            Assert.Equal(Encoding.ASCII.GetBytes("{\"sha256\":\""+hash+"\",\"body\":").Concat(body).Append((byte)'}'),bytes);
            Assert.Equal(body,JsonSerializer.SerializeToUtf8Bytes(VaultRecords.Decode<VaultEvent>(bytes).Value,reflection));
        }
        // A missing required member and an integer enumeration are refused by both.
        foreach(var options in new[]{reflection,generated})
        {
            Assert.ThrowsAny<JsonException>(()=>JsonSerializer.Deserialize<VaultHead>("""{"vaultId":"5d9e0c1a-2b3f-4a5c-8d6e-7f8091a2b3c4","count":1}""",options));
            Assert.ThrowsAny<JsonException>(()=>JsonSerializer.Deserialize<VaultEvent>(
                """{"kind":"state-changed","itemId":"0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9","version":1,"from":0,"to":"Released","comment":""}""",options));
        }
    }
}
