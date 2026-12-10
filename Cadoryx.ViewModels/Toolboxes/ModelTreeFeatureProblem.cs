using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>Whether a feature row is marked as failed (it could not be made itself) or as a warning (something it is built on failed).</summary>
public enum FeatureProblemKind{None,Warning,Error}

/// <summary>
/// The mark and the reason of a feature that could not be rebuilt (G1, 2026-12-09). The tree only added " · stale" to the kind, and
/// its tip said only the kind; other CAD trees mark a failed feature in red and the features after it in yellow, and say why. The
/// reason is worked out from the document, the same checks the recompute makes before it freezes a feature.
/// </summary>
public static class ModelTreeFeatureProblem
{
    public static (FeatureProblemKind Kind,string Text) Of(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(!feature.IsStale||feature.IsSuppressed)return(FeatureProblemKind.None,"");
        string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
        // Built on a feature that failed or is suppressed: the cause is upstream, this one is only waiting.
        if(feature.Inputs.FirstOrDefault(id=>doc.Features.TryGetValue(id,out var input)&&(input.IsStale||input.IsSuppressed)) is var upstream&&
           doc.Features.TryGetValue(upstream,out var cause))
            return(FeatureProblemKind.Warning,string.Format(cause.IsSuppressed?
                Text("FeatureProblemInputSuppressedFormat","Not rebuilt: it is built on \"{0}\", which is suppressed."):
                Text("FeatureProblemInputFailedFormat","Not rebuilt: it is built on \"{0}\", which could not be rebuilt."),cause.Name));
        if(DatumPlanes.HasStaleInput(doc,feature.Id))
            return(FeatureProblemKind.Error,Text("FeatureProblemDatum","Not rebuilt: the datum plane or axis it uses is missing or could not be rebuilt. Edit the feature and choose another."));
        if(feature.SketchSource?.HasUnavailableEntities(doc)==true||GuidedAuthoringSources.HasUnavailableEntities(doc,feature.Recipe))
            return(FeatureProblemKind.Error,Text("FeatureProblemSketch","Not rebuilt: sketch geometry it uses has been deleted or changed. Edit the feature and choose the profile again."));
        // 2026-12-10: a forming tool stops when the planar face it is placed on is not found again with all its points on it.
        if(feature.Recipe is SheetMetalFormRecipe)
            return(FeatureProblemKind.Error,Text("FeatureProblemSheetMetalForm","Not rebuilt: the planar face the form is placed on is no longer there, or not every point of the form is on it. Edit the form and pick the face and points again."));
        return(FeatureProblemKind.Error,Text("FeatureProblemGeometry","Not rebuilt: a face, edge or other reference it uses no longer exists, or the geometry cannot be made with these values. Edit the feature to pick or change them."));
    }
}
