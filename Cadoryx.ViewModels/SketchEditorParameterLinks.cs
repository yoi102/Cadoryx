using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;

namespace Cadoryx.ViewModels;

/// <summary>
/// P12 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09) in the sketch: a parameter's name typed as the value of a dimension, alone or in a
/// formula, beside it on the canvas or in the panel, keeps the dimension linked to it once the sketch is confirmed, in the same step of
/// the history. Before, the dimension took the value the formula had then, and a link was made in the parameter table. A number typed
/// takes a link the dimension had away.
/// </summary>
public partial class SketchEditorViewModel
{
    /// <summary>What was typed for each dimension: the formula to link, or null to take its link away, with the value it gave.</summary>
    private readonly Dictionary<SketchConstraintId,(string? Formula,double Value)> parameterLinks=[];
    private ParameterLinkSlot? dimensionLink;
    /// <summary>The slot of the value boxes of the selected dimension (the one beside it on the canvas and the one in the panel).</summary>
    public ParameterLinkSlot DimensionLink=>dimensionLink??=new(()=>{if(!loadingInputs&&SelectedConstraint is not null){pendingDimension=true;Invalidate();}});

    private static string LinkProperty(SketchConstraint constraint)=>constraint is FixPointConstraint?"X":"Value";

    /// <summary>A dimension was selected: what drives it, the formula typed for it in this editor or the parameter it is bound to.</summary>
    private void LoadDimensionLink(SketchConstraint? constraint)
    {
        if(constraint is null){DimensionLink.Reset();return;}
        if(parameterLinks.TryGetValue(constraint.Id,out var typed)&&SketchConstraintEditing.Value(constraint)==typed.Value){DimensionLink.Reset(typed.Formula);return;}
        DimensionLink.Reset(ParameterLinks.DrivenBy(baseline.Snapshot,ParameterTarget.Sketch(Sketch.Id,constraint.Id,LinkProperty(constraint))));
    }

    /// <summary>The value of the selected dimension was applied: what its box was given goes with it.</summary>
    private void KeepDimensionLink(SketchConstraintId id)
    {
        if(DimensionLink.Changed)parameterLinks[id]=(DimensionLink.Formula,DimensionValue);
    }

    /// <summary>
    /// The sketch's command with the links of the formulas typed for its dimensions. A dimension deleted since, or whose value was
    /// changed again some other way (a step undone), has none.
    /// </summary>
    private ICadDocumentCommand WithParameterLinks(ICadDocumentCommand command)
    {
        if(parameterLinks.Count==0)return command;
        var typed=parameterLinks.ToArray();var sketchId=Sketch.Id;
        return new LinkParametersCommand(command,(_,after)=>
        {
            if(!after.Sketches.TryGetValue(sketchId,out var sketch))return [];
            var links=new List<ParameterLink>();
            foreach(var (id,(formula,value)) in typed)
            {
                if(sketch.Constraints.FirstOrDefault(c=>c.Id==id) is not {IsReference:false} constraint||SketchConstraintEditing.Value(constraint) is not {} now||Math.Abs(now-value)>1e-9*Math.Max(1,Math.Abs(value)))continue;
                var target=ParameterTarget.Sketch(sketchId,id,LinkProperty(constraint));
                if(formula is not null||after.Parameters?.Bindings.Any(b=>b.Target==target)==true)links.Add(new(target,formula));
            }
            return links;
        });
    }
}
