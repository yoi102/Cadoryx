using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

/// <summary>One explicitly selected finite From or Until face, never a native support/seed face.</summary>
public sealed record FiniteSurfaceReference(ExactTopologySelection Selection,GeometryAssetRef Geometry,
    ExtrusionSurfaceBranch Branch)
{
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Selection);ArgumentNullException.ThrowIfNull(Geometry);
        Selection.Validate();Geometry.Validate();
        if(Selection.Kind!=HistoryShapeKind.Face||!Enum.IsDefined(Branch)||
            Geometry.Kind is BodyKind.Empty or BodyKind.Wire or BodyKind.Mesh||
            Selection.Asset!=Geometry.AssetId||Selection.Revision!=Geometry.Revision)
            throw CadMessage.Failure("Db.FiniteSurfaceReferenceRequiresExact","A finite surface reference requires one exact face, its original geometry/revision and an explicit branch.");
    }
}

/// <summary>
/// Author references for a finite FromUntil span, persisted by features schema 44.
/// Native authoring requires separate kernel proof. This contract neither constructs geometry nor
/// certifies native topology, directional order, trimming or material coverage.
/// </summary>
public sealed record FiniteSurfaceSpanReference(FiniteSurfaceReference From,FiniteSurfaceReference Until,int SchemaVersion=1)
{
    // Retain both roles even when their geometry asset is shared. Geometry-table
    // deduplication and lease acquisition must not erase which face was selected.
    public IEnumerable<GeometryAssetRef> AssetInputs=>[From.Geometry,Until.Geometry];
    public IEnumerable<FeatureId> FeatureDependencies=>new[]{From.Selection.FeatureId,Until.Selection.FeatureId}.Distinct();

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(From);ArgumentNullException.ThrowIfNull(Until);
        From.Validate();Until.Validate();
        if(SchemaVersion!=1||From.Selection.DocumentId!=Until.Selection.DocumentId||
            From.Selection==Until.Selection&&From.Branch==Until.Branch)
            throw CadMessage.Failure("Db.FiniteFromUntilReferencesRequireDocument","Finite FromUntil references require one document, distinct directed limits and a supported author schema.");
    }

    /// <summary>Checks business-state membership only; the kernel must still confirm both exact native selections.</summary>
    public bool HasCurrentSources(DocumentSnapshot document,DefinitionId owner)
    {
        ArgumentNullException.ThrowIfNull(document);Validate();CadGuard.Id(owner);
        return document.Definitions.TryGetValue(owner,out var definition)&&definition is PartDefinition part&&
            Current(document,part,From)&&Current(document,part,Until);
    }

    public void ValidateApplied(DocumentSnapshot document,DefinitionId owner)
    {
        ArgumentNullException.ThrowIfNull(document);Validate();CadGuard.Id(owner);
        if(!document.Definitions.TryGetValue(owner,out var definition)||definition is not PartDefinition part)
            throw CadMessage.Failure("Db.FiniteFromUntilReferencesRequireExisting","Finite FromUntil references require an existing owning part.");
        if(!Current(document,part,From))
            throw CadMessage.Failure("Db.SurfaceStaleSuppressedBelongsAnother","The From surface is stale, suppressed or belongs to another exact document/part output. Reselect explicitly.");
        if(!Current(document,part,Until))
            throw CadMessage.Failure("Db.UntilSurfaceStaleSuppressedBelongs","The Until surface is stale, suppressed or belongs to another exact document/part output. Reselect explicitly.");
    }

    private static bool Current(DocumentSnapshot document,PartDefinition part,FiniteSurfaceReference reference)
    {
        var selection=reference.Selection;
        return selection.DocumentId==document.Id&&part.Features.Contains(selection.FeatureId)&&
            document.Features.TryGetValue(selection.FeatureId,out var feature)&&feature.PartId==part.Id&&
            !feature.IsStale&&!feature.IsSuppressed&&feature.Result==reference.Geometry;
    }
}
