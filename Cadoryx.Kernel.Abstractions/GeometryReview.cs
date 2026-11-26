using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

public sealed record CuttingPlane(Vector3d Normal,double OffsetMm)
{
    public void Validate()
    {
        Normal.Validate();
        if(Math.Abs(Normal.Length-1)>1e-10||!double.IsFinite(OffsetMm)||Math.Abs(OffsetMm)>1e9)
            throw CadMessage.Failure("Kernel.SectionPlaneInvalid","Section normal must be a unit vector and offset must be finite within ±1e9 mm.");
    }
}
public enum BodyPairRelation { Separated,Touching,Contained,Interfering }
public sealed record BodyPairFinding(GeometryInstance First,GeometryInstance Second,BodyPairRelation Relation,double DistanceMm,double OverlapVolumeMm3);
public sealed record InterferenceReport(ImmutableArray<BodyPairFinding> Pairs,double ToleranceMm,int BroadPhaseSeparatedPairs=0);
public interface IGeometryReviewKernel
{
    Task<GeometryResult> SectionAsync(IReadOnlyList<GeometryInstance> instances,CuttingPlane plane,IAssetStore assets,CancellationToken token=default);
    Task<GeometryResult> SectionFacesAsync(IReadOnlyList<GeometryInstance> instances,CuttingPlane plane,IAssetStore assets,CancellationToken token=default)
        =>throw new NotSupportedException("Section faces are unavailable in this kernel.");
    Task<InterferenceReport> CheckInterferenceAsync(IReadOnlyList<GeometryInstance> instances,double toleranceMm,IAssetStore assets,CancellationToken token=default);
    Task<InterferenceReport> CheckInterferenceCandidatesAsync(IReadOnlyList<GeometryInstance> instances,double toleranceMm,IAssetStore assets,CancellationToken token=default)
        =>CheckInterferenceAsync(instances,toleranceMm,assets,token);
}

public static class GeometryInstanceGuard
{
    public static void Validate(DocumentSnapshot snapshot,IReadOnlyList<GeometryInstance> inputs)
    {
        var paths=snapshot.EnumerateOccurrences().ToDictionary(o=>o.Path);
        foreach(var input in inputs)
        {
            if(input.Path.DocumentId!=snapshot.Id||!paths.TryGetValue(input.Path,out var occurrence)||
                !snapshot.Bodies.TryGetValue(input.BodyId,out var body)||body.PartId!=occurrence.DefinitionId||
                body.Geometry!=input.Geometry||occurrence.WorldTransform!=input.WorldTransform||
                body.Producer is {} producer&&snapshot.Features[producer].IsStale)
                throw CadMessage.Failure("Kernel.ReviewInputStale","Review input no longer matches this document instance and geometry.");
        }
    }
}
