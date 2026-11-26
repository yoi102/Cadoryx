namespace Cadoryx.Db;

/// <summary>Format identity and original writer provenance, independent of the current reader.</summary>
public sealed record AssetFormat(string MediaType,string Encoding,int FormatVersion,
    string? Kernel=null,string? KernelVersion=null,string? Writer=null,string? WriterVersion=null)
{
    public const string BRepMediaType="application/vnd.opencascade.brep";
    public const string XdeMediaType="application/vnd.opencascade.xde";
    public const string ReferenceTableMediaType="application/vnd.cadoryx.occt-reference-table";
    public const string OccurrenceTableMediaType="application/vnd.cadoryx.occt-occurrence-table";
    public static AssetFormat Opaque {get;}=new("application/octet-stream","opaque",1);
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(MediaType)||!MediaType.Contains('/')||MediaType.Length>128||
            string.IsNullOrWhiteSpace(Encoding)||Encoding.Length>64||FormatVersion<1)
            throw CadMessage.Failure("Db.InvalidAssetFormatIdentity","Invalid asset format identity.");
        foreach(var value in new[]{Kernel,KernelVersion,Writer,WriterVersion})
            if(value is not null&&(string.IsNullOrWhiteSpace(value)||value.Length>128))throw CadMessage.Failure("Db.InvalidAssetProvenance","Invalid asset provenance.");
        if(KernelVersion is not null&&Kernel is null||WriterVersion is not null&&Writer is null)
            throw CadMessage.Failure("Db.VersionRequiresIdentifiedProducer","Version requires an identified producer.");
    }
}
