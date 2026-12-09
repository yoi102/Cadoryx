using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// A complete cylindrical face a thread is put on (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2), in the coordinates of its body:
/// the centre of the end the thread starts from, the axis from there along the face, its diameter and length, and whether it is a shaft
/// (the material is inside it) or a hole wall.
/// </summary>
public sealed record ThreadFace(Vector3d Start,Vector3d Direction,double DiameterMm,double LengthMm,bool External)
{
    /// <summary>The thread's frame: its origin at <see cref="Start"/>, its Z axis along <see cref="Direction"/>.</summary>
    public RigidTransform3d Frame=>new(Start,ZTo(Direction));
    /// <summary>The shortest rotation taking +Z to <paramref name="direction"/>.</summary>
    public static Quaterniond ZTo(Vector3d direction)
    {
        var d=direction.Normalized();var axis=Vector3d.UnitZ.Cross(d);double sine=axis.Length,cosine=d.Z;
        if(sine<1e-12)return cosine>0?Quaterniond.Identity:Quaterniond.FromAxisAngle(new(1,0,0),Math.PI);
        return Quaterniond.FromAxisAngle(axis,Math.Atan2(sine,cosine));
    }
}

/// <summary>Reads the cylindrical face a thread is put on.</summary>
public interface IThreadFaceReader
{
    /// <summary>
    /// The face <paramref name="fullTopologyIndex"/> of <paramref name="geometry"/>, which must be a complete cylinder with two round
    /// ends; the thread starts from the end nearer <paramref name="localClick"/>. Refused with the reason otherwise.
    /// </summary>
    Task<ThreadFace> ReadThreadFaceAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,Vector3d localClick,
        IAssetStore assets,CancellationToken token=default);
}
