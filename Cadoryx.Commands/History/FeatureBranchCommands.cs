using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.History;

/// <summary>Adds, renames or (null) removes a named feature branch; no feature changes.</summary>
public sealed class SetFeatureBranchCommand(Guid id,FeatureBranch? branch):ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("FeatureBranchName",Strings.Culture)??"Feature branch";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();var doc=context.Snapshot;
        if(branch is null)
        {
            if(!doc.FeatureBranches.ContainsKey(id))throw CadMessage.Failure("Commands.FeatureBranchLongerExists","Feature branch no longer exists.");
            return Task.FromResult(new PreparedDocumentEdit((doc with{FeatureBranches=doc.FeatureBranches.Remove(id)}).WithNewState()));
        }
        branch.Validate(doc);
        if(branch.Id!=id)throw new CadValidationException("Feature branch identity mismatch.");
        if(doc.FeatureBranches.Values.Any(b=>b.Id!=id&&b.Part==branch.Part&&string.Equals(b.Name.Trim(),branch.Name.Trim(),StringComparison.OrdinalIgnoreCase)))
            throw CadMessage.Failure("Commands.BranchNameInUse",$"This part already has a branch named \"{branch.Name}\".",branch.Name);
        return Task.FromResult(new PreparedDocumentEdit((doc with{FeatureBranches=doc.FeatureBranches.SetItem(id,branch)}).WithNewState()));
    }
}

/// <summary>
/// Moves a branch onto another upstream feature and recomputes its features in their own order. Faces and edges the branch picked on its
/// old upstream are followed by proven native history; when one cannot be, nothing is changed and the features to reselect are listed.
/// A later member whose picked topology belongs to a recomputed shape is frozen for explicit reselection, as after any edit.
/// </summary>
public sealed class ReplayFeatureBranchCommand(Guid branchId,FeatureId target):ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("ReplayFeatureBranch",Strings.Culture)??"Replay branch";
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var doc=context.Snapshot;
        var branch=doc.FeatureBranches.GetValueOrDefault(branchId)??throw CadMessage.Failure("Commands.FeatureBranchLongerExists","Feature branch no longer exists.");
        branch.Validate(doc);
        var destination=doc.Features.GetValueOrDefault(target)??throw CadMessage.Failure("Commands.FeatureLongerExists","Feature no longer exists.");
        var part=(PartDefinition)doc.Definitions[branch.Part];
        if(doc.ExternalParts.ContainsKey(part.Id))throw CadMessage.Failure("Commands.DetachExternalPartEditing","Detach the external part before editing its geometry.");
        if(destination.PartId!=branch.Part||target==branch.Upstream||branch.Features.Contains(target))
            throw CadMessage.Failure("Commands.ChooseAnotherFeatureSame","Choose another feature of the same part, outside the branch.");
        if(destination.IsStale||destination.IsSuppressed||destination.Result.Kind==BodyKind.Empty)
            throw CadMessage.Failure("Commands.NoCurrentResultToBuildOn",$"\"{destination.Name}\" has no current result to build on.",destination.Name);
        // Everything the target needs must stay independent of the branch.
        var dependencies=DatumPlanes.FeatureDependencies(doc);var needed=new HashSet<FeatureId>{target};var queue=new Queue<FeatureId>(needed);
        while(queue.TryDequeue(out var id))foreach(var d in dependencies[id])if(needed.Add(d))queue.Enqueue(d);
        if(branch.Features.Any(needed.Contains))throw CadMessage.Failure("Commands.BuiltOnThisBranch",$"\"{destination.Name}\" is built on this branch.",destination.Name);
        var heads=part.Features.Where(id=>branch.Features.Contains(id)&&doc.Features[id].Inputs.Contains(branch.Upstream)).ToArray();
        if(heads.Length==0)throw CadMessage.Failure("Commands.NoFeatureBuildsOnUpstream",$"No feature of \"{branch.Name}\" builds on \"{doc.Features[branch.Upstream].Name}\" any more.",branch.Name,doc.Features[branch.Upstream].Name);
        var blocked=new List<CadMessage>();var staged=doc;
        foreach(var id in heads)
        {
            token.ThrowIfCancellationRequested();var feature=doc.Features[id];
            try{staged=staged with{Features=staged.Features.SetItem(id,await MoveAsync(context,feature,branch.Upstream,destination,token).ConfigureAwait(false))};}
            catch(CadValidationException error){blocked.Add(new CadMessage("Commands.QuotedNameReason",$"\"{feature.Name}\": {error.Message}",feature.Name,CommandMessages.Reason(error)));}
        }
        if(blocked.Count>0)
        {
            // The interface text of the refusal, with one translated line per feature.
            var lines=CommandMessages.Join(blocked,"\n");
            throw new CadMessage("ReplayBranchBlockedFormat",string.Format(Strings.ResourceManager.GetString("ReplayBranchBlockedFormat",Strings.Culture)??
                "The branch was not moved; these features need their references reselected first:\n{0}",lines.Text),lines).Failure();
        }
        // The members keep their order and follow their new upstream.
        var members=branch.Features.ToHashSet();var rest=part.Features.Where(id=>!members.Contains(id)).ToList();
        int at=Math.Max(rest.IndexOf(target)+1,rest.FindLastIndex(id=>branch.Features.Any(m=>DependsOn(dependencies,m,id)))+1);
        rest.InsertRange(at,part.Features.Where(members.Contains));
        staged=staged with
        {
            Definitions=staged.Definitions.SetItem(part.Id,part with{Features=[..rest]}),
            FeatureBranches=staged.FeatureBranches.SetItem(branchId,branch with{Upstream=target,Features=part.Features.Where(members.Contains).ToImmutableArray()})
        };
        FeatureTimeline.ValidateOrder(staged,part.Id,[..rest]);
        return await FeatureRecompute.PrepareAsync(context with{Snapshot=staged},heads,null,token,reconcileOutputs:true,geometryBaseline:doc).ConfigureAwait(false);
    }
    private static bool DependsOn(IReadOnlyDictionary<FeatureId,ImmutableHashSet<FeatureId>> dependencies,FeatureId feature,FeatureId on)=>dependencies[feature].Contains(on);

    /// <summary>The members of a branch that are frozen now and were not before: the references to reselect, in order.</summary>
    public static ImmutableArray<FeatureId> NeedsReselection(DocumentSnapshot before,DocumentSnapshot after,Guid branch)=>
        after.FeatureBranches.GetValueOrDefault(branch) is not {} b?[]:
            [..b.Features.Where(id=>after.Features.GetValueOrDefault(id) is {IsStale:true}&&before.Features.GetValueOrDefault(id) is {IsStale:false})];

    private static async Task<FeatureDefinition> MoveAsync(DocumentCommandContext context,FeatureDefinition feature,FeatureId from,FeatureDefinition to,CancellationToken token)
    {
        if(feature.Inputs.Contains(to.Id))throw CadMessage.Failure("Commands.AlreadyBuildsOn",$"it already builds on \"{to.Name}\".",to.Name);
        async Task<ExactTopologySelection> Follow(ExactTopologySelection old)
        {
            if(old.FeatureId!=from)return old;
            if(context.Kernel is not IExactTopologyHistoryResolver resolver)throw new NotSupportedException("Kernel has no exact history resolver.");
            var traced=await resolver.TraceExactAsync(context.Snapshot,old,to.Id,context.Assets,token).ConfigureAwait(false);
            if(traced.Status!=HistoryResolutionStatus.Resolved||traced.Target is not {} at||to.TopologyHistory is not {} history)
                throw CadMessage.Failure("Commands.ShapeCannotBeFollowed",$"{(old.Kind==HistoryShapeKind.Face?"face":"edge")} #{old.FullTopologyIndex} cannot be followed ({traced.Diagnostic}).",old.Kind==HistoryShapeKind.Face?new CadMessage("Commands.ShapeFace","face"):new CadMessage("Commands.ShapeEdge","edge"),old.FullTopologyIndex,traced.Diagnostic);
            return new(old.DocumentId,to.Id,at.Revision,at.Asset,history.ResultFingerprint,at.FullTopologyIndex,old.Kind,old.AdapterVersion);
        }
        async Task<ImmutableArray<ExactTopologySelection>> FollowAll(IEnumerable<ExactTopologySelection> old)
        {
            var moved=ImmutableArray.CreateBuilder<ExactTopologySelection>();
            foreach(var s in old)moved.Add(await Follow(s).ConfigureAwait(false));
            if(moved.Distinct().Count()!=moved.Count)throw CadMessage.Failure("Commands.SeveralPickedFacesBecame","several picked faces became one.");
            return moved.ToImmutable();
        }
        var recipe=feature.Recipe;var binding=feature.TopologyBinding;var result=to.Result;
        switch(recipe)
        {
            case ShellRecipe shell:
                var closing=await FollowAll(shell.ClosingFaces).ConfigureAwait(false);var own=await FollowAll(shell.FaceThicknesses.Select(t=>t.Face)).ConfigureAwait(false);
                recipe=shell with{Source=result,ClosingFaces=closing,FaceThicknesses=[..shell.FaceThicknesses.Select((t,i)=>t with{Face=own[i]})]};break;
            case DraftRecipe draft:
                var drafted=await FollowAll(draft.Programs.Select(p=>p.Face)).ConfigureAwait(false);
                recipe=draft with{Source=result,Programs=[..draft.Programs.Select((p,i)=>p with{Face=drafted[i]})]};break;
            case DefeatureRecipe defeature:recipe=defeature with{Source=result,Faces=await FollowAll(defeature.Faces).ConfigureAwait(false)};break;
            case FaceOffsetRecipe offset:recipe=offset with{Source=result,Faces=await FollowAll(offset.Faces).ConfigureAwait(false)};break;
            case FaceFilletRecipe faceFillet:recipe=faceFillet with{Source=result,FirstFaces=await FollowAll(faceFillet.FirstFaces).ConfigureAwait(false),SecondFaces=await FollowAll(faceFillet.SecondFaces).ConfigureAwait(false)};break;
            case FullRoundFilletRecipe round:recipe=round with{Source=result,FirstSide=await FollowAll(round.FirstSide).ConfigureAwait(false),Centre=await FollowAll(round.Centre).ConfigureAwait(false),SecondSide=await FollowAll(round.SecondSide).ConfigureAwait(false)};break;
            case PlanarPushPullRecipe push:recipe=push with{Source=result,Face=await Follow(push.Face).ConfigureAwait(false)};break;
            case HistoryFilletRecipe or HistoryChamferRecipe when binding is not null:
                if(binding.ExactEdge is {} edge)
                {
                    var moved=await Follow(edge).ConfigureAwait(false);
                    binding=binding with{TargetFeatureId=to.Id,TargetRevision=moved.Revision,TargetAsset=moved.Asset,FullTopologyIndex=moved.FullTopologyIndex,ExactEdge=moved,
                        SupportFace=binding.SupportFace is {} face?await Follow(face).ConfigureAwait(false):null};
                }
                else
                {
                    if(context.Kernel is not ITopologyHistoryResolver resolver)throw new NotSupportedException("Kernel has no history resolver.");
                    var traced=await resolver.TraceAsync(context.Snapshot,binding.Origin!,to.Id,context.Assets,token).ConfigureAwait(false);
                    if(traced.Status!=HistoryResolutionStatus.Resolved||traced.Target is not {} at)throw CadMessage.Failure("Commands.EdgeFollowed",$"its edge cannot be followed ({traced.Diagnostic}).",traced.Diagnostic);
                    binding=binding with{TargetFeatureId=to.Id,TargetRevision=at.Revision,TargetAsset=at.Asset,FullTopologyIndex=at.FullTopologyIndex,
                        SupportFace=binding.SupportFace is {} face?await Follow(face).ConfigureAwait(false):null};
                }
                recipe=recipe switch
                {
                    HistoryFilletRecipe fillet=>fillet with{Source=result,FullTopologyIndex=binding.FullTopologyIndex},
                    HistoryChamferRecipe chamfer=>chamfer with{Source=result,FullTopologyIndex=binding.FullTopologyIndex,SupportFaceIndex=binding.SupportFace!.FullTopologyIndex},
                    _=>recipe
                };
                break;
            case ExtrudeRecipe {Options:{} options} extrude:
                if(options.FromSurface is not null||options.SupportFace is not null)throw CadMessage.Failure("Commands.SurfaceLimitsPicked","its surface limits must be picked again.");
                recipe=extrude with{Options=options with{Source=options.Source is null?null:result,
                    LimitFace=options.LimitFace is {} limit?await Follow(limit).ConfigureAwait(false):null,
                    LimitGeometry=options.LimitFace is {} current&&current.FeatureId==from?result:options.LimitGeometry}};break;
            // A revolution added to or cut from a body (P11, 2026-12-09) keeps its operation and takes the new source.
            case RevolveRecipe {Source:not null} revolution:recipe=revolution with{Source=result};break;
            // These read their source from the feature they consume when they are recomputed.
            case BooleanRecipe or SurfaceEditRecipe or TransformRecipe or SolidOffsetRecipe or ScaleRecipe or SplitRecipe or SideDraftRecipe or ThinWallRecipe or ThickenRecipe or
                CurvePatternRecipe or RibRecipe or RepetitionRecipe or HoleRecipe:break;
            // 2026-12-09: a thread finds its face again on its new source when it is recomputed.
            case ThreadFeatureRecipe:break;
            // 2026-12-10: a conversion to sheet metal finds its fixed face and bend edges again on its new source when it is recomputed.
            case SheetMetalConversionRecipe:break;
            // 2026-12-10: a sketched bend reads its source and its sketch lines again when it is recomputed.
            case SheetMetalSketchedBendRecipe:break;
            // 2026-12-10: an edge flange finds its edges again on its new source when it is recomputed, or goes stale.
            case SheetMetalEdgeFlangeRecipe:break;
            // 2026-12-10: a forming tool finds its face again on its new source when it is recomputed.
            case SheetMetalFormRecipe:break;
            case LocalFeatureRecipe:throw CadMessage.Failure("Commands.PicksEdgesBoxName","it picks edges of a box by name, so it can only follow a box.");
            case ContourLocalRecipe:throw CadMessage.Failure("Commands.EdgeChainsPicked","its edge chains must be picked again.");
            case HolePatternRecipe or ExtrusionPatternRecipe or FeaturePatternRecipe:throw CadMessage.Failure("Commands.RepeatsSeedFeature","it repeats its own seed feature.");
            default:throw CadMessage.Failure("Commands.KindFeatureMovedAnother","this kind of feature cannot be moved to another source.");
        }
        return feature with{Recipe=recipe,TopologyBinding=binding,Inputs=[..feature.Inputs.Select(i=>i==from?to.Id:i)],TopologyHistory=null};
    }
}
