using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Lang.Errors;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): what both drawing windows show for flat-pattern views: the sheet-metal
/// bodies to choose from, and the reasons drawings went stale in the language of the interface.
/// </summary>
public static class DrawingFlatPatternUi
{
    /// <summary>A sheet-metal body in the window's list; a body seen in several instances is numbered in each.</summary>
    public sealed record BodyItem(SheetMetalBodyChoice Choice,string Name)
    {
        public override string ToString()=>Name;
    }

    public static ImmutableArray<BodyItem> Bodies(DocumentSnapshot snapshot)
    {
        var all=SheetMetalFlatViewCommands.SheetMetalBodies(snapshot);
        return [..all.Select(c=>
        {
            var same=all.Where(o=>o.Body==c.Body).ToList();
            return new BodyItem(c,same.Count>1?$"{c.Name} [{same.IndexOf(c)+1}]":c.Name);
        })];
    }

    /// <summary>The body a flat-pattern view shows, among <paramref name="items"/>.</summary>
    public static BodyItem? Shown(IEnumerable<BodyItem> items,TechnicalDrawingView? view)=>
        view is {Kind:DrawingViewKind.FlatPattern,Sources:[var source,..]}?items.FirstOrDefault(i=>i.Choice.Body==source.Body&&i.Choice.Path.Equals(source.Path)):null;
}

/// <summary>
/// 2026-12-10: a stale reason is kept in the document in English (it is written to files); shown, it is the interface's text for the
/// refusal that has that English text, when one has no arguments; any other reason is shown as kept. 2026-12-14: a reason kept as a
/// language-neutral code (an error key without arguments, such as <see cref="UpdateTechnicalDrawings.DeferredReason"/>) is shown in the
/// interface language too.
/// </summary>
public static class DrawingStaleText
{
    private static readonly Lazy<Dictionary<string,string>> Keys=new(()=>
    {
        var keys=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var area in ErrorTexts.Areas)
        {
            var set=ErrorTexts.Manager(area).GetResourceSet(CultureInfo.InvariantCulture,true,true);
            if(set is null)continue;
            foreach(DictionaryEntry entry in set)
                if(entry.Key is string key&&entry.Value is string text&&!text.Contains('{'))keys.TryAdd(text,key);
        }
        return keys;
    });

    public static string Of(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if(reason.Length==0)return reason;
        if(ErrorTexts.Format(reason,Strings.Culture) is {} coded&&!coded.Contains('{'))return coded;
        return Keys.Value.TryGetValue(reason,out var key)&&ErrorTexts.Format(key,Strings.Culture) is {} text?text:reason;
    }
}
