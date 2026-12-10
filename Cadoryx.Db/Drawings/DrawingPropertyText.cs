using System.Text.RegularExpressions;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): links to custom properties in drawing texts. A title block line, a
/// template field, a template note or any other sheet text may hold <c>$PRP:"Name"</c>; it shows the property of that name of the
/// model drawn in the sheet's first view (a part or an assembly), else the document's own. A name neither has stays as written.
/// </summary>
public static partial class DrawingPropertyText
{
    [GeneratedRegex("\\$PRP:\"([^\"\\r\\n]{1,64})\"",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Link();
    /// <summary>Whether <paramref name="text"/> holds a link to a property.</summary>
    public static bool HasLinks(string? text)=>text is not null&&text.Contains("$PRP:",StringComparison.OrdinalIgnoreCase);
    /// <summary><paramref name="text"/> with each <c>$PRP:"Name"</c> replaced by the property's value (see the class).</summary>
    public static string Resolve(DocumentSnapshot document,TechnicalDrawingSheet sheet,string text)=>Resolve(document,sheet,text,null);
    /// <summary>As <see cref="Resolve(DocumentSnapshot,TechnicalDrawingSheet,string)"/>, with the document's file name (without extension) for a linked file name.</summary>
    public static string Resolve(DocumentSnapshot document,TechnicalDrawingSheet sheet,string text,string? fileName)
    {
        ArgumentNullException.ThrowIfNull(document);ArgumentNullException.ThrowIfNull(sheet);
        if(!HasLinks(text))return text;
        var model=ModelOf(document,sheet);
        return Link().Replace(text,match=>
        {
            var name=match.Groups[1].Value;
            return (model is {} drawn?CustomPropertyValues.Find(document,drawn,name,fileName):null)??
                CustomPropertyValues.Find(document,null,name,fileName)??match.Value;
        });
    }
    /// <summary>
    /// The part or assembly drawn in the sheet's first view: the definition of the instance all its bodies share, else of the
    /// deepest assembly instance holding them all (the root assembly when they share none); null without a view.
    /// </summary>
    public static DefinitionId? ModelOf(DocumentSnapshot document,TechnicalDrawingSheet sheet)
    {
        if(sheet.Views.IsDefaultOrEmpty||sheet.Views[0].Sources.IsDefaultOrEmpty)return null;
        var paths=sheet.Views[0].Sources.Select(s=>s.Path.Slots).ToArray();
        int shared=paths.Min(p=>p.Length);
        for(int i=0;i<shared;i++)if(paths.Any(p=>p[i]!=paths[0][i])){shared=i;break;}
        if(shared==0)return document.RootAssemblyId;
        try{return OccurrencePlacement.Resolve(document,new OccurrencePath(document.Id,paths[0].Take(shared))).Slot.DefinitionId;}
        catch(Exception error) when(error is CadValidationException or KeyNotFoundException){return null;}
    }
}
