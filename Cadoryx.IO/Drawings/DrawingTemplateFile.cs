using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;

namespace Cadoryx.IO.Drawings;

/// <summary>A single detached template; the format cannot carry model topology, assets or views.</summary>
public static class DrawingTemplateFile
{
    internal sealed record Envelope(int Version,DrawingTemplateDefinition Template);
    private static readonly JsonSerializerOptions Options=CadJsonMetadata.UseReflection?CadJsonMetadata.Reflection(new()
        {WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=16}):DrawingTemplateJsonContext.Default.Options;
    public static DrawingTemplateDefinition Read(string path)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>128*1024)throw new CadMessage("IO.DrawingTemplateExceeds128KiB","Drawing template exceeds 128 KiB.").Corrupt();
        try
        {
            var envelope=JsonSerializer.Deserialize<Envelope>(stream,Options.TypeInfo<Envelope>())??throw new CadMessage("IO.EmptyDrawingTemplate","Empty drawing template.").Corrupt();
            if(envelope.Version!=1||envelope.Template is null)throw new CadMessage("IO.UnsupportedDrawingTemplateVersion","Unsupported drawing template version.").Corrupt();
            envelope.Template.Validate();return envelope.Template;
        }
        catch(Exception error) when(error is JsonException or CadValidationException or ArgumentException)
        {throw new CadMessage("IO.InvalidDrawingTemplate","Invalid drawing template.").Corrupt(error);}
    }
    public static void Write(DrawingTemplateDefinition entry,string path)
    {
        entry.Validate();var bytes=JsonSerializer.SerializeToUtf8Bytes(new Envelope(1,entry),Options.TypeInfo<Envelope>());
        if(bytes.Length>128*1024)throw new CadMessage("IO.DrawingTemplateExceeds128KiB","Drawing template exceeds 128 KiB.").Corrupt();
        var full=Path.GetFullPath(path);var temporary=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,full,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
