using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition holding saved multi-step exploded views; written only when non-empty.</summary>
public static class ExplodedViewSectionStorage
{
    public const string Kind="exploded-views",Capability="cadoryx.exploded-views.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.ExplodedViews.IsEmpty)throw new CadMessage("IO.MalformedConfigurationPartition","Exploded views partition requires views.").Corrupt();
        snapshot.ExplodedViews.Validate();
        var book=snapshot.ExplodedViews;
        var data=new ExplodedViewBookData(
            book.Views.Select(v=>new ExplodedViewData(v.Id,v.Name,
                v.Steps.Select(s=>new ExplodedViewStepData(s.Slot.Value,s.Direction.X,s.Direction.Y,s.Direction.Z,s.DistanceMm)).ToArray())).ToArray(),
            book.Active);
        return JsonSerializer.SerializeToUtf8Bytes(data,CadJson.Options.TypeInfo<ExplodedViewBookData>());
    }
    public static ExplodedViewBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedConfigurationPartition","Unsupported exploded views partition.").Unsupported();
        var data=JsonSerializer.Deserialize<ExplodedViewBookData>(bytes.Span,CadJson.Options.TypeInfo<ExplodedViewBookData>());
        if(data?.Views is null||data.Views.Any(v=>v?.Name is null||v.Steps is null))
            throw new CadMessage("IO.MalformedConfigurationPartition","Malformed exploded views partition.").Corrupt();
        var book=new ExplodedViewBook(
            [..data.Views.Select(v=>new ExplodedViewDefinition(v.Id,v.Name,
                [..v.Steps.Select(s=>new ExplodedViewStep(new(s.Slot),new(s.DirX,s.DirY,s.DirZ),s.DistanceMm))]))],
            data.Active);
        if(book.IsEmpty)throw new CadMessage("IO.MalformedConfigurationPartition","Empty exploded views partition.").Corrupt();
        book.Validate();return book;
    }
}

internal sealed record ExplodedViewStepData(Guid Slot,double DirX,double DirY,double DirZ,double DistanceMm);
internal sealed record ExplodedViewData(Guid Id,string Name,ExplodedViewStepData[] Steps);
internal sealed record ExplodedViewBookData(ExplodedViewData[] Views,Guid? Active);
