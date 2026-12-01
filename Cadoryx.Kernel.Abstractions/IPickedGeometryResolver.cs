using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>What a face or edge picked in the view gives an editor.</summary>
public enum PickedGeometryKind
{
    /// <summary>A planar face: a point on it and its outward normal.</summary>
    Plane,
    /// <summary>A round face (cylinder, cone, torus) or a circular edge: a point on its axis and the axis.</summary>
    Axis,
    /// <summary>A straight edge: its start and its direction from start to end.</summary>
    Line,
}

/// <summary>The geometry of a picked face or edge in the coordinates of its body (the part's own coordinates).</summary>
public sealed record PickedGeometry(PickedGeometryKind Kind,Vector3d Point,Vector3d Direction);

/// <summary>Resolves a face or edge picked in the view (the exact topology index of the body's BRep map) to a plane, an axis or a line.</summary>
public interface IPickedGeometryResolver
{
    Task<PickedGeometry> ResolvePickedGeometryAsync(DocumentSnapshot document,OccurrencePath path,BodyId bodyId,int fullTopologyIndex,
        string fingerprint,IAssetStore assets,CancellationToken token=default);
}
