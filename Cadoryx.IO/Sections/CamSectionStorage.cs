using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Cam;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition with the machining setups and the tool table; written only when there are any.</summary>
public static class CamSectionStorage
{
    public const string Kind="cam-setups",Capability="cadoryx.cam-setups.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.Cam.IsEmpty)throw new CadMessage("IO.MachiningPartitionRequiresToolsSetups","Machining partition requires tools or setups.").Corrupt();
        snapshot.Cam.Validate(snapshot.Id);
        return JsonSerializer.SerializeToUtf8Bytes(snapshot.Cam,CadJson.Options.TypeInfo<CamBook>());
    }
    public static CamBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedMachiningPartition","Unsupported machining partition.").Unsupported();
        var book=JsonSerializer.Deserialize<CamBook>(bytes.Span,CadJson.Options.TypeInfo<CamBook>())??throw new CadMessage("IO.MalformedMachiningPartition","Malformed machining partition.").Corrupt();
        book.Validate(document);
        if(book.IsEmpty)throw new CadMessage("IO.EmptyMachiningPartition","Empty machining partition.").Corrupt();
        return book;
    }
}
