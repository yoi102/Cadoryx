using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Cam;

namespace Cadoryx.IO.Sections;

/// <summary>
/// Optional required partition with the machining setups and the tool table; written only when there are any. Version 2 (2026-12-14) is
/// written only when a setup keeps its control or program number: a reader of version 1 refuses the partition instead of failing on members it
/// does not know, and every other file is written as version 1, as before.
/// </summary>
public static class CamSectionStorage
{
    public const string Kind="cam-setups",Capability="cadoryx.cam-setups.1";
    public const int ProgramOptionsVersion=2;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static SectionFormat ProgramOptionsFormat {get;}=new(Kind,ProgramOptionsVersion,"json");
    /// <summary>The version the machining data of <paramref name="snapshot"/> is written with.</summary>
    public static SectionFormat FormatFor(DocumentSnapshot snapshot)=>snapshot.Cam.Setups.Any(s=>s.HasProgramOptions)?ProgramOptionsFormat:Format;
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.Cam.IsEmpty)throw new CadMessage("IO.MachiningPartitionRequiresToolsSetups","Machining partition requires tools or setups.").Corrupt();
        snapshot.Cam.Validate(snapshot.Id);
        return JsonSerializer.SerializeToUtf8Bytes(snapshot.Cam,CadJson.Options.TypeInfo<CamBook>());
    }
    public static CamBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version is not (1 or ProgramOptionsVersion)||encoding!="json")throw new CadMessage("IO.UnsupportedMachiningPartition","Unsupported machining partition.").Unsupported();
        var book=JsonSerializer.Deserialize<CamBook>(bytes.Span,CadJson.Options.TypeInfo<CamBook>())??throw new CadMessage("IO.MalformedMachiningPartition","Malformed machining partition.").Corrupt();
        book.Validate(document);
        if(book.IsEmpty)throw new CadMessage("IO.EmptyMachiningPartition","Empty machining partition.").Corrupt();
        // Version 1 has no controls or program numbers: a partition that claims it and has them was not written by Cadoryx.
        if(version==1&&book.Setups.Any(s=>s.HasProgramOptions))throw new CadMessage("IO.MalformedMachiningPartition","Malformed machining partition.").Corrupt();
        return book;
    }
}
