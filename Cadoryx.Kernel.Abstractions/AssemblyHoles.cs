using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// A hole a bolt, a nut or a washer is put in (2026-12-09, A5 of docs/CAD_WORKFLOW_COMPARISON.md), in the coordinates of its body: the
/// round wall that was clicked, the flat face the part sits on at the end it goes in from (the face round the opening, or the floor of a
/// counterbore), the centre of the hole on that face, and the way into the material from there.
/// </summary>
public sealed record AssemblyHole(int WallFace,int SeatFace,Vector3d Seat,Vector3d Inward,double DiameterMm,bool Through,bool Counterbored);

/// <summary>
/// What of a bolt, a nut or a washer goes on a hole, as full topology indices of its body's exact map (<see cref="Fingerprint"/>): its
/// underside (the plane z = 0 facing -Z in the part's coordinates) and its round face about Z (the shank of a bolt, the bore of a nut or a
/// washer).
/// </summary>
public sealed record FastenerSeat(int Underside,int Round,string Fingerprint);

/// <summary>Reads a hole from a clicked round wall, as the manufacturing hole inspection proves it, and the faces of a fastener that go on it.</summary>
public interface IAssemblyHoleReader
{
    /// <summary>The underside and the round datum of radius <paramref name="radiusMm"/> of a fastener's body; refused when either is not exactly one.</summary>
    Task<FastenerSeat> ReadFastenerSeatAsync(GeometryAssetRef body,double radiusMm,IAssetStore assets,CancellationToken token=default);
    /// <summary>
    /// The hole whose wall is face <paramref name="fullTopologyIndex"/> of the body, or (2026-12-09) whose rim is that edge. A hole open at
    /// both ends is entered from the end nearer <paramref name="localClick"/> (the clicked point, in the body's coordinates), or from the
    /// end of the clicked rim. Refused with the reason when the face is not the wall of a complete hole, the edge not a rim of one, or
    /// when that end is countersunk or does not open onto one flat face.
    /// </summary>
    Task<AssemblyHole> ReadAssemblyHoleAsync(DocumentSnapshot document,OccurrencePath path,BodyId bodyId,int fullTopologyIndex,string fingerprint,
        Vector3d localClick,IAssetStore assets,CancellationToken token=default);
}
