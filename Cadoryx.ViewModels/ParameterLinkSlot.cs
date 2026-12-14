using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>
/// What the box of one driving value was given (P12 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09): nothing yet, a formula that names
/// a parameter (the field is to stay linked to it), or a value without one (a link the field had is to go). The number box tells it the
/// formula after it has put the formula's value in place; any other change of the value (a number typed, a handle dragged) takes the
/// formula away. <c>given</c> runs after a formula was told, whose value may be the one the field had already. <see cref="Tip"/> says
/// what drives the field: the formula typed, or the parameter it is bound to in the document.
/// </summary>
public sealed partial class ParameterLinkSlot(Action? given=null):ObservableObject
{
    [ObservableProperty] private string? tip;
    /// <summary>What drives the field in the document since it was loaded, or null.</summary>
    private string? drivenBy;
    /// <summary>Whether the box was given something since the tool or the feature was loaded.</summary>
    public bool Changed {get;private set;}
    /// <summary>The formula to link, while <see cref="Changed"/>; null takes the field's link away.</summary>
    public string? Formula {get;private set;}
    /// <summary>The formula the field is to have once applied: the one given, else what drives it in the document.</summary>
    public string? Link=>Changed?Formula:drivenBy;
    /// <summary>The number box committed <paramref name="formula"/>: a parameter expression, or null for a value without parameters.</summary>
    public void Typed(string? formula){Changed=true;Formula=formula;Tip=formula is null?null:"= "+formula;given?.Invoke();}
    /// <summary>The value changed some other way than by a formula.</summary>
    public void ValueChanged(){Changed=true;Formula=null;Tip=null;}
    /// <summary>A tool or a feature was loaded: nothing to change, and <paramref name="drivenBy"/> is what drives the field now.</summary>
    public void Reset(string? drivenBy=null){this.drivenBy=drivenBy;Changed=false;Formula=null;Tip=drivenBy is null?null:"= "+drivenBy;}
    /// <summary>
    /// The field takes the link of <paramref name="source"/>, whose value it was given: a row of a uniform size follows the row typed in,
    /// its parameter included (2026-12-14 audit: the value alone came over, and it took the other rows' links away). The callback does not run.
    /// </summary>
    public void Follow(ParameterLinkSlot source)
    {
        if(!Changed&&source.Link==drivenBy)return;
        Changed=true;Formula=source.Link;Tip=Formula is null?null:"= "+Formula;
    }
}

/// <summary>Shared helper so feature editor dialogs persist "=expr" parameter links in the same history step as the feature.</summary>
public static class EditorParameterLinks
{
    public static void Reset(DocumentSnapshot doc,FeatureId? feature,IEnumerable<(ParameterLinkSlot Slot,string Property)> pairs)
    {
        foreach(var (slot,property) in pairs)
            slot.Reset(feature is {} id?ParameterLinks.DrivenBy(doc,ParameterTarget.Feature(id,property)):null);
    }

    public static ICadDocumentCommand Wrap(ICadDocumentCommand command,FeatureId? editing,IEnumerable<(ParameterLinkSlot Slot,string Property)> pairs)
    {
        var list=pairs.ToArray();
        var given=list.Where(p=>p.Slot.Changed).ToArray();
        if(given.Length==0)return command;
        return new LinkParametersCommand(command,(before,after)=>
        {
            var id=editing??after.Features.Keys.Where(k=>!before.Features.ContainsKey(k)).Select(k=>(FeatureId?)k).LastOrDefault();
            if(id is not {} feature||!after.Features.ContainsKey(feature))return [];
            var links=new List<ParameterLink>();
            foreach(var (slot,property) in given)
            {
                var target=ParameterTarget.Feature(feature,property);
                try{ParameterTargets.Read(after,target);}catch(CadValidationException){continue;}
                if(slot.Formula is not null||after.Parameters?.Bindings.Any(b=>b.Target==target)==true)
                    links.Add(new(target,slot.Formula));
            }
            return links;
        });
    }
}
