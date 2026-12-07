using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.History;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition holding the named feature branches; written only when there are any.</summary>
public static class FeatureBranchSectionStorage
{
    public const string Kind="feature-branches",Capability="cadoryx.feature-branches.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.FeatureBranches.IsEmpty)throw new CadMessage("IO.FeatureBranchPartitionRequiresBranches","Feature branch partition requires branches.").Corrupt();
        return JsonSerializer.SerializeToUtf8Bytes(new FeatureBranchesData([..snapshot.FeatureBranches.Values.OrderBy(b=>b.Id).Select(b=>
            new FeatureBranchData(b.Id,b.Name,b.Part.Value,b.Upstream.Value,[..b.Features.Select(f=>f.Value)]))]),CadJson.Options.TypeInfo<FeatureBranchesData>());
    }
    public static ImmutableDictionary<Guid,FeatureBranch> Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentSnapshot snapshot)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedFeatureBranchPartition","Unsupported feature branch partition.").Unsupported();
        var data=JsonSerializer.Deserialize<FeatureBranchesData>(bytes.Span,CadJson.Options.TypeInfo<FeatureBranchesData>());
        if(data?.Branches is not {Length:>0} rows||rows.Any(b=>b?.Features is null||b.Name is null)||rows.Select(b=>b.Id).Distinct().Count()!=rows.Length)
            throw new CadMessage("IO.MalformedFeatureBranchPartition","Malformed feature branch partition.").Corrupt();
        var result=rows.Select(b=>new FeatureBranch(b.Id,b.Name,new(b.Part),new(b.Upstream),[..b.Features.Select(f=>new FeatureId(f))])).ToImmutableDictionary(b=>b.Id);
        foreach(var b in result.Values)b.Validate(snapshot);
        return result;
    }
}

internal sealed record FeatureBranchData(Guid Id,string Name,Guid Part,Guid Upstream,Guid[] Features);
internal sealed record FeatureBranchesData(FeatureBranchData[] Branches);
