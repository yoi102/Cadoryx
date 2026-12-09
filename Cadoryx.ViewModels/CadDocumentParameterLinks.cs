using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.ViewModels;

/// <summary>
/// P12 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): a parameter's name typed in a value box of the tool form, alone or in a formula,
/// keeps the value linked to it, as SOLIDWORKS' "=" in a dimension box and FreeCAD's expressions do. Before, the box took the value the
/// formula had then, and a link was made in the parameter table by choosing the field from a list. The link is made when the feature
/// is confirmed, in the same step of the history; a number typed in a linked box, or a handle dragged, takes the link away.
/// </summary>
public partial class CadDocumentViewModel
{
    private ParameterLinkSlot? sizeXLink,sizeYLink,sizeZLink,sizeWLink,extrusionBackwardLink,angleLink;
    public ParameterLinkSlot SizeXLink=>sizeXLink??=NewLinkSlot();
    public ParameterLinkSlot SizeYLink=>sizeYLink??=NewLinkSlot();
    public ParameterLinkSlot SizeZLink=>sizeZLink??=NewLinkSlot();
    public ParameterLinkSlot SizeWLink=>sizeWLink??=NewLinkSlot();
    public ParameterLinkSlot ExtrusionBackwardLink=>extrusionBackwardLink??=NewLinkSlot();
    public ParameterLinkSlot AngleLink=>angleLink??=NewLinkSlot();
    // A formula told to a box asks for a new preview even when its value is the one the field had: the link is part of what is confirmed.
    private ParameterLinkSlot NewLinkSlot()=>new(InvalidatePreview);
    private IEnumerable<ParameterLinkSlot> LinkSlots=>[SizeXLink,SizeYLink,SizeZLink,SizeWLink,ExtrusionBackwardLink,AngleLink];

    /// <summary>The boxes of the tool form that drive a field of <paramref name="recipe"/>, with the field's name.</summary>
    private IEnumerable<(ParameterLinkSlot Slot,string Property)> LinkedFields(GeometryRecipe recipe)=>recipe switch
    {
        BoxRecipe=>[(SizeXLink,"X"),(SizeYLink,"Y"),(SizeZLink,"Z")],
        CylinderRecipe=>[(SizeXLink,"Radius"),(SizeZLink,"Height")],
        SphereRecipe=>[(SizeXLink,"Radius")],
        ConeRecipe=>[(SizeXLink,"BottomRadius"),(SizeYLink,"TopRadius"),(SizeZLink,"Height")],
        TorusRecipe=>[(SizeXLink,"MajorRadius"),(SizeYLink,"MinorRadius")],
        WedgeRecipe=>[(SizeXLink,"X"),(SizeYLink,"Y"),(SizeZLink,"Z"),(SizeWLink,"TopX")],
        ExtrudeRecipe=>[(SizeZLink,"Distance"),(ExtrusionBackwardLink,"Backward")],
        RevolveRecipe=>[(AngleLink,"Angle")],
        _=>[]
    };

    /// <summary>A value of the tool form changed: the box's slot loses the formula it was given, unless the box gives it again.</summary>
    private void OnLinkedValueChanged(string? property)
    {
        var slot=property switch
        {
            nameof(SizeX)=>SizeXLink,nameof(SizeY)=>SizeYLink,nameof(SizeZ)=>SizeZLink,nameof(SizeW)=>SizeWLink,
            nameof(ExtrusionBackward)=>ExtrusionBackwardLink,nameof(AngleDegrees)=>AngleLink,_=>null
        };
        slot?.ValueChanged();
    }

    /// <summary>
    /// After a tool was started or a feature loaded: no box has been given anything, and the boxes of a feature's fields that are bound
    /// to a parameter say which.
    /// </summary>
    private void ResetParameterLinks(FeatureId? feature)
    {
        foreach(var slot in LinkSlots)slot.Reset();
        if(feature is not {} id||!Session.Snapshot.Features.TryGetValue(id,out var definition))return;
        foreach(var (slot,property) in LinkedFields(definition.Recipe))slot.Reset(ParameterLinks.DrivenBy(Session.Snapshot,ParameterTarget.Feature(id,property)));
    }

    /// <summary>
    /// The tool's command with the links of the formulas typed in its boxes; the command itself when no box was given anything, or
    /// for a feature inserted while the history is rolled back (it is linked in the parameter table; one above the cursor edited then is linked).
    /// </summary>
    private ICadDocumentCommand WithParameterLinks(ICadDocumentCommand command)
    {
        if(Session.FeatureCursor is not null&&EditingFeature is null)return command;
        var given=LinkSlots.Where(s=>s.Changed).ToDictionary(s=>s,s=>s.Formula);
        if(given.Count==0)return command;
        var editing=EditingFeature;
        return new LinkParametersCommand(command,(before,after)=>
        {
            var id=editing??after.Features.Values.Where(f=>!before.Features.ContainsKey(f.Id)&&LinkedFields(f.Recipe).Any()).Select(f=>(FeatureId?)f.Id).LastOrDefault();
            if(id is not {} feature||!after.Features.TryGetValue(feature,out var definition))return [];
            var links=new List<ParameterLink>();
            foreach(var (slot,property) in LinkedFields(definition.Recipe))
            {
                if(!given.TryGetValue(slot,out var formula))continue;
                var target=ParameterTarget.Feature(feature,property);
                // A field the feature does not have as it is now (the backward depth of a one-sided extrusion, the depth of one up to a face).
                try{ParameterTargets.Read(after,target);}catch(CadValidationException){continue;}
                if(formula is not null||after.Parameters?.Bindings.Any(b=>b.Target==target)==true)links.Add(new(target,formula));
            }
            return links;
        });
    }
}
