using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition, written only when a whole-region offset connects some corners differently from the rest.</summary>
public static class SketchRegionCornerSection
{
    public const string Kind="sketch-region-corners",Capability="cadoryx.region-corner-joins.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static bool Uses(CadSketch sketch)=>sketch.RegionOffsets.Any(g=>g.Sources.Any(l=>l.Any(s=>s.CornerJoin is not null)));
    public static byte[] Encode(IEnumerable<CadSketch> sketches)=>JsonSerializer.SerializeToUtf8Bytes(sketches.OrderBy(s=>s.Id.Value).SelectMany(s=>s.RegionOffsets.SelectMany(g=>
        g.Sources.SelectMany((l,i)=>l.Select((source,j)=>(source.CornerJoin,j)).Where(c=>c.CornerJoin is not null).Select(c=>new CornerData(s.Id.Value,g.Id,i,c.j,c.CornerJoin!.Value))))).ToArray(),CadJson.Options.TypeInfo<CornerData[]>());
    public static ImmutableDictionary<SketchId,CadSketch> Attach(ReadOnlyMemory<byte> bytes,string encoding,int version,ImmutableDictionary<SketchId,CadSketch> sketches)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedRegionCornerPartition","Unsupported region corner partition.").Unsupported();
        var data=JsonSerializer.Deserialize<CornerData[]>(bytes.Span,CadJson.Options.TypeInfo<CornerData[]>());
        if(data is not {Length:>0 and <=40960}||data.Any(c=>c is null||!Enum.IsDefined(c.Join)))throw new CadMessage("IO.MalformedRegionCornerPartition","Malformed region corner partition.").Corrupt();
        foreach(var corner in data)
        {
            if(!sketches.TryGetValue(new(corner.Sketch),out var sketch)||sketch.RegionOffsets.SingleOrDefault(g=>g.Id==corner.Group) is not {} group||
               corner.Loop<0||corner.Loop>=group.Sources.Length||corner.Slot<0||corner.Slot>=group.Sources[corner.Loop].Length||group.Sources[corner.Loop][corner.Slot].CornerJoin is not null)
                throw new CadMessage("IO.RegionCornerNamesMissingRepeated","A region corner names a missing or repeated source slot.").Corrupt();
            var loop=group.Sources[corner.Loop];
            var changed=group with{Sources=group.Sources.SetItem(corner.Loop,loop.SetItem(corner.Slot,loop[corner.Slot] with{CornerJoin=corner.Join}))};
            sketches=sketches.SetItem(sketch.Id,sketch with{RegionOffsets=sketch.RegionOffsets.Replace(group,changed)});
        }
        foreach(var id in data.Select(c=>new SketchId(c.Sketch)).Distinct())sketches[id].Validate();
        return sketches;
    }
    internal sealed record CornerData(Guid Sketch,Guid Group,int Loop,int Slot,SketchRegionAuthorJoin Join);
}
