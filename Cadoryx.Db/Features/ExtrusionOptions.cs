using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

public enum ExtrusionSide { Positive=0, Negative=1, Symmetric=2, TwoSides=3 }
/// <summary>Next stops at the first target material boundary reached from the profile (Fuse/Cut only);
/// Vertex stops on the plane through the point stored as <see cref="ExtrusionOptions.LimitPlane"/>'s translation,
/// normal to the extrusion direction.</summary>
public enum ExtrusionTermination { Distance=0, Through=1, Plane=2, PlanarFace=3, FiniteSurface=4, Next=5, Vertex=6 }
public enum ExtrusionOperation { NewBody=0, Fuse=1, Cut=2 }
public enum ExtrusionSurfaceBranch { Near=0, Far=1 }
/// <summary>Additional extrusion semantics. A symmetric Distance is total thickness; TwoSides uses Distance forward and Backward behind;
/// each side of a TwoSides extrusion may instead stop up to next (Fuse/Cut) or up to a vertex (<see cref="LimitPlane"/> forward,
/// <see cref="BackwardLimit"/> behind), in which case its distance is 0.</summary>
public sealed record ExtrusionOptions(ExtrusionSide Side=ExtrusionSide.Positive,double Backward=0,
    ExtrusionOperation Operation=ExtrusionOperation.NewBody,GeometryAssetRef? Source=null,
    ExtrusionTermination Termination=ExtrusionTermination.Distance,RigidTransform3d? LimitPlane=null,
    Guid? Datum=null,Guid? DatumRevision=null,ExactTopologySelection? LimitFace=null,GeometryAssetRef? LimitGeometry=null,
    ExactTopologySelection? SupportFace=null,ExtrusionSurfaceBranch? SurfaceBranch=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] FiniteSurfaceReference? FromSurface=null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] ExtrusionTermination BackwardTermination=ExtrusionTermination.Distance,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RigidTransform3d? BackwardLimit=null)
{
    public IEnumerable<GeometryAssetRef> AssetInputs
    {get{if(Source is {} source)yield return source;if(LimitGeometry is {} limit)yield return limit;if(FromSurface is {} fromSurface)yield return fromSurface.Geometry;}}
    /// <summary>Both author roles; the support face remains a separate native construction input.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public FiniteSurfaceSpanReference? SurfaceSpan=>FromSurface is {} fromSurface&&LimitFace is {} untilFace&&
        LimitGeometry is {} untilGeometry&&SurfaceBranch is {} untilBranch?
        new(fromSurface,new(untilFace,untilGeometry,untilBranch)):null;
    public void Validate(double distance)
    {
        CadGuard.Finite(Backward,distance);Source?.Validate();LimitGeometry?.Validate();LimitFace?.Validate();LimitPlane?.Validate();BackwardLimit?.Validate();SupportFace?.Validate();FromSurface?.Validate();
        if(!Enum.IsDefined(Side)||!Enum.IsDefined(Operation)||!Enum.IsDefined(Termination)||!Enum.IsDefined(BackwardTermination)||
            (Operation==ExtrusionOperation.NewBody)!=(Source is null)||
            (Termination is ExtrusionTermination.Plane or ExtrusionTermination.Vertex)!=(LimitPlane is not null)||
            (Termination is ExtrusionTermination.PlanarFace or ExtrusionTermination.FiniteSurface)!=(LimitFace is not null)||
            (LimitFace is null)!=(LimitGeometry is null)||LimitFace is {Kind:not HistoryShapeKind.Face}||
            (Termination==ExtrusionTermination.FiniteSurface&&Operation!=ExtrusionOperation.NewBody)!=(SupportFace is not null)||
            (Termination==ExtrusionTermination.FiniteSurface)!=(SurfaceBranch is not null)||
            SupportFace is {Kind:not HistoryShapeKind.Face}||SurfaceBranch is {} branch&&!Enum.IsDefined(branch)||
            SupportFace is {} support&&(Source is null||support.Asset!=Source.AssetId||support.Revision!=Source.Revision)||
            (Datum is null)!=(DatumRevision is null)||Datum==Guid.Empty||DatumRevision==Guid.Empty||
            Datum is not null&&Termination!=ExtrusionTermination.Plane||
            Termination!=ExtrusionTermination.Distance&&distance!=0||
            Termination==ExtrusionTermination.Through&&Operation!=ExtrusionOperation.Cut||
            Termination==ExtrusionTermination.Next&&Operation==ExtrusionOperation.NewBody||
            Side==ExtrusionSide.TwoSides&&(Termination is not (ExtrusionTermination.Distance or ExtrusionTermination.Next or ExtrusionTermination.Vertex)||
                BackwardTermination is not (ExtrusionTermination.Distance or ExtrusionTermination.Next or ExtrusionTermination.Vertex)||
                (BackwardTermination==ExtrusionTermination.Distance?Backward<=1e-6||Backward>1_000_000:Backward!=0))||
            Side!=ExtrusionSide.TwoSides&&(Backward!=0||BackwardTermination!=ExtrusionTermination.Distance)||
            (BackwardTermination==ExtrusionTermination.Vertex)!=(BackwardLimit is not null)||
            BackwardTermination==ExtrusionTermination.Next&&Operation==ExtrusionOperation.NewBody||
            Termination is ExtrusionTermination.Plane or ExtrusionTermination.PlanarFace or ExtrusionTermination.FiniteSurface&&Side is not (ExtrusionSide.Positive or ExtrusionSide.Negative)||
            Termination is ExtrusionTermination.Next or ExtrusionTermination.Vertex&&Side is ExtrusionSide.Symmetric)
            throw CadMessage.Failure("Db.InvalidExtrusionDirectionOperationTermination","Invalid extrusion direction, operation, termination or reference payload.");
        if(FromSurface is not null)
        {
            if(Termination!=ExtrusionTermination.FiniteSurface||SurfaceSpan is not {} span)
                throw CadMessage.Failure("Db.ExplicitSurfaceRequiresCompleteFinite","An explicit From surface requires a complete finite Until surface author.");
            span.Validate();
        }
        if(Termination==ExtrusionTermination.Distance&&(distance<=1e-6||distance>1_000_000))
            throw CadMessage.Failure("Db.ExtrusionDistanceOutsideBounds","Extrusion distance is outside its bounds.");
    }
    public ExtrusionOptions Refresh(DocumentSnapshot doc,DefinitionId part)
    {
        if(Datum is not {} id)return this;
        if(!doc.Datums.Planes.TryGetValue(id,out var plane)||plane.PartId!=part)
            throw CadMessage.Failure("Db.ExtrusionLimitDatumMissingBelongs","Extrusion limit datum is missing or belongs to another part.");
        if(plane.IsStale)throw new DatumSourceUnavailableException();
        return this with{LimitPlane=plane.Frame,DatumRevision=plane.Revision};
    }
    public bool HasCurrentFace(DocumentSnapshot doc)=>(LimitFace is not {} face||
        doc.Features.TryGetValue(face.FeatureId,out var feature)&&!feature.IsStale&&!feature.IsSuppressed&&feature.Result==LimitGeometry&&
        feature.Result.Revision==face.Revision&&feature.Result.AssetId==face.Asset)&&
        (SupportFace is not {} support||doc.Features.TryGetValue(support.FeatureId,out var target)&&!target.IsStale&&!target.IsSuppressed&&
            target.Result==Source&&target.Result.AssetId==support.Asset&&target.Result.Revision==support.Revision)&&
        (FromSurface is null||SurfaceSpan is {} span&&LimitFace is {} untilSelection&&
            doc.Features.TryGetValue(untilSelection.FeatureId,out var untilFeature)&&span.HasCurrentSources(doc,untilFeature.PartId));
    public void ValidateApplied(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(FromSurface is not null)
        {
            if(SurfaceSpan is not {} span)throw CadMessage.Failure("Db.FiniteFromUntilAuthorReferencesIncomplete","Finite FromUntil author references are incomplete.");
            // Stale authors keep their original references for explicit reselection.
            // Validate every identity and owner even when current outputs are frozen.
            span.Validate();
            if(span.From.Selection.DocumentId!=doc.Id||span.Until.Selection.DocumentId!=doc.Id||
                !doc.Features.TryGetValue(span.From.Selection.FeatureId,out var fromFeature)||fromFeature.PartId!=feature.PartId)
                throw CadMessage.Failure("Db.SurfaceBelongsAnotherExactDocument","The From surface belongs to another exact document/part context.");
            if(!feature.IsStale)span.ValidateApplied(doc,feature.PartId);
        }
        if(feature.Inputs.Length!=(Source is null?0:1))throw CadMessage.Failure("Db.ExtrusionTargetDependencyDiffersOperation","Extrusion target dependency differs from its operation.");
        if(Source is {} source&&(!doc.Features.TryGetValue(feature.Inputs[0],out var target)||target.PartId!=feature.PartId||
            !feature.IsStale&&(target.Result!=source||target.IsStale||target.IsSuppressed)))
            throw CadMessage.Failure("Db.ExtrusionTargetIdentityNotCurrent","Extrusion target identity is not current.");
        if(LimitFace is {} face&&(face.DocumentId!=doc.Id||!doc.Features.TryGetValue(face.FeatureId,out var limit)||limit.PartId!=feature.PartId||
            face.Asset!=LimitGeometry!.AssetId||face.Revision!=LimitGeometry.Revision||!feature.IsStale&&!HasCurrentFace(doc)))
            throw CadMessage.Failure("Db.ExtrusionLimitFaceStaleAnother","Extrusion limit face is stale or in another context. Reselect explicitly.");
        // A frozen extrusion keeps the support it was picked on, also when its input is now another feature of the part (2026-12-14).
        if(SupportFace is {} support&&(support.DocumentId!=doc.Id||feature.Inputs.Length!=1||!feature.IsStale&&feature.Inputs[0]!=support.FeatureId||
            !doc.Features.TryGetValue(support.FeatureId,out var supportTarget)||supportTarget.PartId!=feature.PartId||
            support.Asset!=Source!.AssetId||support.Revision!=Source.Revision||!feature.IsStale&&!HasCurrentFace(doc)))
            throw CadMessage.Failure("Db.ExtrusionStartingSupportStaleBelongs","Extrusion starting support is stale or belongs to another exact target. Reselect explicitly.");
        var current=feature.IsStale?this:Refresh(doc,feature.PartId);
        if(!feature.IsStale&&(current.DatumRevision!=DatumRevision||
            LimitPlane is {} a&&current.LimitPlane is {} b&&!DatumPlanes.SameFrame(a,b)))
            throw CadMessage.Failure("Db.ExtrusionLimitDatumCacheStale","Extrusion limit datum cache is stale.");
    }
}
