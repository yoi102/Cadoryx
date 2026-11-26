using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.History;

/// <summary>
/// A named run of one part's features, in history order, that builds on one upstream feature. The name only marks them;
/// replaying moves them, with the same identities, onto another upstream feature.
/// </summary>
public sealed record FeatureBranch(Guid Id,string Name,DefinitionId Part,FeatureId Upstream,ImmutableArray<FeatureId> Features)
{
    public bool Equals(FeatureBranch? other)=>other is not null&&Id==other.Id&&Name==other.Name&&Part==other.Part&&Upstream==other.Upstream&&Features.SequenceEqual(other.Features);
    public override int GetHashCode()=>HashCode.Combine(Id,Name,Part,Upstream,Features.Length);
    public void Validate(DocumentSnapshot doc)
    {
        if(Id==Guid.Empty||Features.IsDefaultOrEmpty||Features.Length>10000||Features.Distinct().Count()!=Features.Length||Features.Contains(Upstream))
            throw CadMessage.Failure("Db.InvalidFeatureBranch","Invalid feature branch.");
        CadGuard.Name(Name);
        if(doc.Definitions.GetValueOrDefault(Part) is not PartDefinition part||!part.Features.Contains(Upstream)||Features.Any(f=>!part.Features.Contains(f)))
            throw CadMessage.Failure("Db.FeatureBranchNameFeaturesOwn","A feature branch must name features of its own part.");
    }
    /// <summary>The feature and everything after it that is built on it, as a branch of the feature it consumes.</summary>
    public static FeatureBranch From(DocumentSnapshot doc,FeatureId first,string name)
    {
        var feature=doc.Features.GetValueOrDefault(first)??throw CadMessage.Failure("Db.FeatureNoLongerExists","Feature no longer exists.");
        if(feature.Inputs.Length!=1)throw CadMessage.Failure("Db.NotContinueExactlyEarlierFeature",$"\"{feature.Name}\" does not continue exactly one earlier feature, so no branch can start there.",feature.Name);
        var part=(PartDefinition)doc.Definitions[feature.PartId];var members=new HashSet<FeatureId>{first};
        bool added;
        do{added=false;foreach(var id in part.Features)if(!members.Contains(id)&&doc.Features[id].Inputs.Any(members.Contains))added|=members.Add(id);}while(added);
        return new(Guid.NewGuid(),name,part.Id,feature.Inputs[0],part.Features.Where(members.Contains).ToImmutableArray());
    }
    /// <summary>Branches without the features that are gone; a branch that lost its upstream or every member goes too.</summary>
    public static DocumentSnapshot Prune(DocumentSnapshot doc)
    {
        if(doc.FeatureBranches.IsEmpty)return doc;
        var kept=doc.FeatureBranches;
        foreach(var b in doc.FeatureBranches.Values)
        {
            var features=b.Features.Where(doc.Features.ContainsKey).ToImmutableArray();
            kept=features.IsEmpty||!doc.Features.ContainsKey(b.Upstream)||!doc.Definitions.ContainsKey(b.Part)?kept.Remove(b.Id):
                features.Length==b.Features.Length?kept:kept.SetItem(b.Id,b with{Features=features});
        }
        return ReferenceEquals(kept,doc.FeatureBranches)?doc:doc with{FeatureBranches=kept};
    }
}
