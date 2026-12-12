using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.History;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>Projected 2D display underlay of one model edge in a sketch's local plane, with exact topology identity for 1-click projection.</summary>
public sealed record SketchUnderlayEdge(ExactTopologySelection Selection,ImmutableArray<Point2d> Points,bool Coplanar);

/// <summary>Copied exact author values from one explicitly selected native edge; no borrowed handles.</summary>
public sealed record ExactSketchEdgeProjection(DefinitionId Part,ExactTopologySelection Selection,
    GeometryAssetRef Source,RigidTransform3d TargetPlane,ExactSketchCurve Curve)
{
    public void Validate()
    {
        CadGuard.Id(Part);Selection.Validate();Source.Validate();TargetPlane.Validate();Curve.Validate();
        if(Selection.Kind!=HistoryShapeKind.Edge||Selection.Asset!=Source.AssetId||Selection.Revision!=Source.Revision)
            throw CadMessage.Failure("Kernel.EdgeProjectionIdentityDiffers","Edge projection identity differs from its exact asset.");
    }
}
public interface ISketchEdgeProjector
{
    Task<ExactSketchEdgeProjection> ProjectEdgeAsync(DocumentSnapshot document,DefinitionId part,ExactTopologySelection selection,
        RigidTransform3d targetPlane,IAssetStore assets,CancellationToken token=default);
    Task ConfirmEdgeProjectionAsync(ExactSketchEdgeProjection evidence,IAssetStore assets,CancellationToken token=default);
    Task<ImmutableArray<SketchUnderlayEdge>> ReadUnderlayEdgesAsync(DocumentSnapshot document,DefinitionId part,
        RigidTransform3d targetPlane,IAssetStore assets,CancellationToken token=default)=>
        Task.FromResult(ImmutableArray<SketchUnderlayEdge>.Empty);
}
