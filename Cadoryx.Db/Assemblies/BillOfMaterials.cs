using System.Collections.Immutable;

namespace Cadoryx.Db.Assemblies;

public sealed record BomOccurrence(string Path,string? ParentPath,int Depth,DefinitionId DefinitionId,
    string Name,string DefinitionName,bool IsAssembly,bool IsVisible,int BodyCount,double? VolumeMm3,double? MassKg);
public sealed record BomPart(DefinitionId DefinitionId,string Name,int Quantity,int BodiesPerInstance,
    double? UnitVolumeMm3,double? UnitMassKg,double? TotalMassKg);
public sealed record BillOfMaterials(DocumentId DocumentId,DocumentStateId StateId,bool VisibleOnly,
    ImmutableArray<BomOccurrence> Occurrences,ImmutableArray<BomPart> Parts)
{
    // Values are cached geometry metadata, not a fresh kernel measurement. Unknown mass stays unknown.
    public static BillOfMaterials Create(DocumentSnapshot document,bool visibleOnly=true,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();document.Validate();
        var rows=ImmutableArray.CreateBuilder<BomOccurrence>();
        foreach(var o in document.EnumerateOccurrences())
        {
            // A suppressed instance is out of the model: it is not listed, not even with the hidden ones.
            token.ThrowIfCancellationRequested();if(o.IsSuppressed||visibleOnly&&!o.IsVisible)continue;
            var definition=document.Definitions[o.DefinitionId];
            var bodies=definition is PartDefinition p?p.Bodies.Select(id=>document.Bodies[id])
                .Where(b=>!visibleOnly||b.IsVisible&&document.Layers[b.LayerId].IsVisible).ToArray():[];
            if(definition is PartDefinition&&visibleOnly&&bodies.Length==0)continue;
            bool measurable=bodies.Length>0&&bodies.All(b=>b.Geometry.Kind==BodyKind.Solid&&
                (b.Producer is not {} producer||!document.Features[producer].IsStale));
            double? volume=measurable?bodies.Sum(b=>b.Geometry.VolumeMm3):null;
            double? mass=measurable&&bodies.All(b=>b.MaterialId.HasValue)?
                bodies.Sum(b=>b.Geometry.VolumeMm3*document.Materials[b.MaterialId!.Value].DensityKgPerMm3):null;
            if(volume is {} v&&!double.IsFinite(v)||mass is {} m&&!double.IsFinite(m))throw CadMessage.Failure("Db.BOMTotalsOverflow","BOM totals overflow.");
            rows.Add(new(o.Path.ToString(),o.Path.Slots.Length==1?null:new OccurrencePath(document.Id,o.Path.Slots.RemoveAt(o.Path.Slots.Length-1)).ToString(),
                o.Path.Slots.Length,o.DefinitionId,o.Name,definition.Name,definition is AssemblyDefinition,o.IsVisible,bodies.Length,volume,mass));
        }
        var parts=rows.Where(r=>!r.IsAssembly).GroupBy(r=>r.DefinitionId).Select(group=>
        {
            var first=group.First();var count=group.Count();double? total=first.MassKg*count;
            if(total is {} m&&!double.IsFinite(m))throw CadMessage.Failure("Db.BOMMassOverflow","BOM mass overflow.");
            return new BomPart(group.Key,first.DefinitionName,count,first.BodyCount,first.VolumeMm3,first.MassKg,total);
        }).OrderBy(p=>p.Name,StringComparer.Ordinal).ThenBy(p=>p.DefinitionId.ToString(),StringComparer.Ordinal).ToImmutableArray();
        return new(document.Id,document.StateId,visibleOnly,rows.ToImmutable(),parts);
    }

    /// <summary>
    /// The parts as CSV, the one format of the engineering delivery and of the BOM panel (2026-12-14: the panel wrote other columns and
    /// no formula guard): DefinitionId, Name, Quantity, BodiesPerInstance, UnitVolumeMm3, UnitMassKg, TotalMassKg, VisibleOnly, DocumentId,
    /// StateId, then with <paramref name="document"/> a column for each custom property the listed parts have, in the order the BOM panel
    /// shows them (empty where a part has none). Every cell is quoted and neutralised (<see cref="CsvText"/>). <paramref name="fileName"/>
    /// is the document's file name without extension, for a property linked to it.
    /// </summary>
    public string ToCsv(DocumentSnapshot? document=null,string? fileName=null)
    {
        static string N(double? value)=>value?.ToString("G17",System.Globalization.CultureInfo.InvariantCulture)??"";
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        var properties=document is null?ImmutableArray<string>.Empty:CustomPropertyValues.NamesOf(document,Parts.Select(p=>p.DefinitionId));
        var b=new System.Text.StringBuilder("DefinitionId,Name,Quantity,BodiesPerInstance,UnitVolumeMm3,UnitMassKg,TotalMassKg,VisibleOnly,DocumentId,StateId");
        foreach(var name in properties)b.Append(',').Append(CsvText.Cell(name,true));
        b.Append("\r\n");
        foreach(var p in Parts)
            b.Append(string.Join(",",new[]{p.DefinitionId.ToString(),p.Name,p.Quantity.ToString(invariant),p.BodiesPerInstance.ToString(invariant),
                N(p.UnitVolumeMm3),N(p.UnitMassKg),N(p.TotalMassKg),VisibleOnly.ToString(),DocumentId.ToString(),StateId.ToString()}
                .Concat(properties.Select(name=>CustomPropertyValues.Find(document!,p.DefinitionId,name,fileName)??"")).Select(c=>CsvText.Cell(c,true)))).Append("\r\n");
        return b.ToString();
    }
}
