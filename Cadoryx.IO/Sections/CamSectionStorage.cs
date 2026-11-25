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
        if(snapshot.Cam.IsEmpty)throw new InvalidDataException("Machining partition requires tools or setups.");
        snapshot.Cam.Validate(snapshot.Id);
        return JsonSerializer.SerializeToUtf8Bytes(snapshot.Cam,CadJson.Options);
    }
    public static CamBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version!=1||encoding!="json")throw new NotSupportedException("Unsupported machining partition.");
        var book=JsonSerializer.Deserialize<CamBook>(bytes.Span,CadJson.Options)??throw new InvalidDataException("Malformed machining partition.");
        book.Validate(document);
        if(book.IsEmpty)throw new InvalidDataException("Empty machining partition.");
        return book;
    }
}
