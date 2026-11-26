using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>A way an operation counts the members of a body, as the kernel counts them when it evaluates the recipe.</summary>
public enum PickNumbering
{
    /// <summary>Every face of one solid: the face a replace face swaps.</summary>
    SolidFaces,
    /// <summary>The planar faces of one solid, largest first: the face an unfold keeps in place.</summary>
    PlanarFacesByArea,
    /// <summary>The closed free boundaries of an open sheet, longest first: the boundary a fill caps.</summary>
    FreeBoundariesByLength,
    /// <summary>Every face of a body in the order of its exact map (number n names the n-th face): the face a freeform sweep support copies.</summary>
    AllFaces
}

/// <summary>
/// Number n of a numbering names <see cref="Members"/>[n]: the full topology indices (the exact-selection index) of the faces or edges it is made
/// of. <see cref="Fingerprint"/> and <see cref="AdapterVersion"/> name the exact map the indices belong to.
/// </summary>
public sealed record PickNumbers(string Fingerprint,string AdapterVersion,HistoryShapeKind Kind,ImmutableArray<ImmutableArray<int>> Members)
{
    /// <summary>The number that names a picked member, or −1 when no number names it.</summary>
    public int NumberOf(int fullTopologyIndex)
    {
        for(int n=0;n<Members.Length;n++)if(Members[n].Contains(fullTopologyIndex))return n;
        return -1;
    }
}

/// <summary>The control points of a face row by row (number = row × <see cref="VCount"/> + column), in the coordinates of its body.</summary>
public sealed record ControlPointGrid(int UCount,int VCount,ImmutableArray<Vector3d> Points)
{
    public bool IsBorder(int index)
    {
        int row=index/VCount,column=index%VCount;
        return row==0||column==0||row==UCount-1||column==VCount-1;
    }
}

/// <summary>An edge of a body and the point halfway along it, in the coordinates of the body.</summary>
public sealed record EdgeMiddle(int FullTopologyIndex,Vector3d Point);
/// <summary>Every edge of a body with its middle; <see cref="Fingerprint"/> and <see cref="AdapterVersion"/> name the exact map of the indices.</summary>
public sealed record EdgeMiddles(string Fingerprint,string AdapterVersion,ImmutableArray<EdgeMiddle> Edges);

/// <summary>Reads what a pick in a 3D view needs to become the number a recipe stores, and what to show for a number typed instead.</summary>
public interface ITopologyPickReader
{
    Task<PickNumbers> ReadNumbersAsync(GeometryAssetRef body,PickNumbering numbering,IAssetStore assets,CancellationToken token=default);
    /// <summary>
    /// The control points of face <paramref name="face"/> (a full topology index; it must be a Bézier or B-spline face), or with null those of the
    /// one face of a sheet, an analytic face written as a B-spline as moving a control point of the sheet does.
    /// </summary>
    Task<ControlPointGrid> ReadControlPointsAsync(GeometryAssetRef body,int? face,IAssetStore assets,CancellationToken token=default);
    Task<EdgeMiddles> ReadEdgeMiddlesAsync(GeometryAssetRef body,IAssetStore assets,CancellationToken token=default);
}
