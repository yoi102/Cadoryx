using System.Collections.Immutable;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-09: one row of a sheet's parts list, made from the bill of materials: the item number, the part, its name and how many are drawn.</summary>
public sealed record DrawingPartsListRow(int ItemNumber,DefinitionId Definition,string Name,int Quantity)
{
    public const int MaximumRows=512;
}

/// <summary>
/// 2026-12-09: the parts list of a sheet comes from the assembly's bill of materials, as in other CAD drawings, not from typed
/// balloon numbers: one row for each part drawn in the sheet's views, in the order of the bill of materials, numbered from 1.
/// Balloons take their numbers from it. The rows are a cache, made again with the views on every change of the document.
/// </summary>
public static class DrawingPartsLists
{
    public static ImmutableArray<DrawingPartsListRow> FromBom(DocumentSnapshot document,TechnicalDrawingSheet sheet)
    {
        var drawn=sheet.Views.SelectMany(v=>v.Sources).Select(s=>s.Path).ToHashSet();
        var definitions=document.EnumerateOccurrences().Where(o=>drawn.Contains(o.Path)).Select(o=>o.DefinitionId).ToHashSet();
        var parts=BillOfMaterials.Create(document,false).Parts.Where(p=>definitions.Contains(p.DefinitionId)).ToArray();
        if(parts.Length>DrawingPartsListRow.MaximumRows)throw CadMessage.Failure("Db.PartsListTooLong","A parts list holds at most 512 parts.");
        return[..parts.Select((part,index)=>new DrawingPartsListRow(index+1,part.DefinitionId,Name(part.Name),
            Math.Max(1,DrawingAssemblyParts.Quantity(document,sheet,part.DefinitionId))))];
        static string Name(string name)
        {
            var clean=new string(name.Select(c=>char.IsControl(c)?' ':c).ToArray()).Trim();
            return clean.Length==0?"Part":clean.Length>128?clean[..128]:clean;
        }
    }

    /// <summary>
    /// The sheet with these rows, its balloons numbered from them. A balloon on a part the list no longer holds (no longer drawn)
    /// is stale and keeps a number after the list's.
    /// </summary>
    public static TechnicalDrawingSheet With(TechnicalDrawingSheet sheet,ImmutableArray<DrawingPartsListRow> rows)
    {
        if(rows.IsEmpty)return sheet with{PartsList=rows};
        var numbers=rows.ToDictionary(r=>r.Definition,r=>r.ItemNumber);
        var outside=new Dictionary<DefinitionId,int>();
        var balloons=sheet.Balloons.Select(b=>numbers.TryGetValue(b.Source.DefinitionId,out var number)?b with{ItemNumber=number}:
            b with{ItemNumber=outside.TryGetValue(b.Source.DefinitionId,out var after)?after:outside[b.Source.DefinitionId]=rows.Length+outside.Count+1,
                StaleReason=b.StaleReason??"The part is no longer drawn on this sheet."}).ToImmutableArray();
        return sheet with{PartsList=rows,Balloons=balloons};
    }

    /// <summary>The item number a balloon on <paramref name="definition"/> takes from the sheet's parts list; null without a list.</summary>
    public static int? ItemNumber(TechnicalDrawingSheet sheet,DefinitionId definition)
    {
        if(sheet.PartsList.IsEmpty)return null;
        return sheet.PartsList.FirstOrDefault(r=>r.Definition==definition)?.ItemNumber??
            throw CadMessage.Failure("Db.BalloonPartNotInPartsList","The part is not in the sheet's parts list; draw it in a view first.");
    }
}
