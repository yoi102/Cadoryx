using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition with the engineering properties of materials; written only when some material has them.</summary>
public static class MaterialEngineeringSectionStorage
{
    public const string Kind="material-engineering",Capability="cadoryx.material-engineering.1",Version=ExtendedModelingCapability.MaterialEngineeringVersion;
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Materials.Values.Any(m=>m.Engineering is not null);
    public static byte[] Encode(IEnumerable<CadMaterial> materials)
    {
        var rows=materials.Where(m=>m.Engineering is not null).OrderBy(m=>m.Id.Value).Select(m=>new MaterialEngineeringData(m.Id.Value,m.Engineering!)).ToArray();
        if(rows.Length==0)throw new CadMessage("IO.MaterialEngineeringPartitionRequiresProperties","Material engineering partition requires properties.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new MaterialEngineeringTable(rows),CadJson.Options.TypeInfo<MaterialEngineeringTable>());
    }
    public static ImmutableDictionary<MaterialId,CadMaterial> Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,ImmutableDictionary<MaterialId,CadMaterial> materials)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedMaterialEngineeringPartition","Unsupported material engineering partition.").Unsupported();
        var data=JsonSerializer.Deserialize<MaterialEngineeringTable>(bytes.Span,CadJson.Options.TypeInfo<MaterialEngineeringTable>());
        if(data?.Materials is not {Length:>0} rows||rows.Any(r=>r?.Engineering is null)||rows.Select(r=>r.Material).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedMaterialEngineeringPartition","Malformed material engineering partition.").Corrupt();
        foreach(var row in rows)
        {
            row.Engineering.Validate();
            if(!materials.TryGetValue(new(row.Material),out var material))throw new CadMessage("IO.EngineeringPropertiesReferMissingMaterial","Engineering properties refer to a missing material.").Corrupt();
            materials=materials.SetItem(material.Id,material with{Engineering=row.Engineering});
        }
        return materials;
    }
}

internal sealed record MaterialEngineeringData(Guid Material,MaterialEngineering Engineering);
internal sealed record MaterialEngineeringTable(MaterialEngineeringData[] Materials);
