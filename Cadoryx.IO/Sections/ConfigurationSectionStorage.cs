using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition holding the part family (configuration) table; written only when it has rows.</summary>
public static class ConfigurationSectionStorage
{
    public const string Kind="configurations",Capability="cadoryx.configurations.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.Configurations.IsEmpty)throw new CadMessage("IO.ConfigurationPartitionRequiresConfigurations","Configuration partition requires configurations.").Corrupt();
        snapshot.Configurations.Validate(snapshot.Parameters);
        var book=snapshot.Configurations;
        var data=new ConfigurationTableData(book.Configurations.Select(c=>new ConfigurationData(
            c.Id,c.Name,c.Values.Select(v=>new ConfigurationValueData(v.Parameter,v.Expression)).ToArray(),
            // A list never captured is left out (null); a captured one is written even when empty: it restores everything.
            c.SetsFeatureSuppression?c.SuppressedFeatures.Select(f=>f.Value).ToArray():null,
            c.SetsSlotSuppression?c.SuppressedSlots.Select(s=>s.Value).ToArray():null)).ToArray(),book.Active);
        return JsonSerializer.SerializeToUtf8Bytes(data,CadJson.Options.TypeInfo<ConfigurationTableData>());
    }
    public static ConfigurationBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,ParameterBook parameters)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedConfigurationPartition","Unsupported configuration partition.").Unsupported();
        var data=JsonSerializer.Deserialize<ConfigurationTableData>(bytes.Span,CadJson.Options.TypeInfo<ConfigurationTableData>());
        if(data?.Configurations is null||data.Configurations.Any(c=>c?.Values is null||c.Name is null||c.Values.Any(v=>v?.Expression is null)))
            throw new CadMessage("IO.MalformedConfigurationPartition","Malformed configuration partition.").Corrupt();
        var book=new ConfigurationBook([..data.Configurations.Select(c=>new ParameterConfiguration(
            c.Id,c.Name,[..c.Values.Select(v=>new ConfigurationValue(v.Parameter,v.Expression))],
            c.SuppressedFeatures is {} sf?[..sf.Select(id=>new FeatureId(id))]:default,
            c.SuppressedSlots is {} ss?[..ss.Select(id=>new ComponentSlotId(id))]:default))],data.Active);
        if(book.IsEmpty)throw new CadMessage("IO.EmptyConfigurationPartition","Empty configuration partition.").Corrupt();
        book.Validate(parameters);return book;
    }
}

internal sealed record ConfigurationValueData(Guid Parameter,string Expression);
internal sealed record ConfigurationData(Guid Id,string Name,ConfigurationValueData[] Values,Guid[]? SuppressedFeatures=null,Guid[]? SuppressedSlots=null);
internal sealed record ConfigurationTableData(ConfigurationData[] Configurations,Guid? Active);
