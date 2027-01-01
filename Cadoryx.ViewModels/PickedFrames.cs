using Cadoryx.Db;

namespace Cadoryx.ViewModels;

/// <summary>
/// The frames the editors take from a face or edge picked in the main view, in the coordinates of the part. A plane gets its origin at
/// the foot of the part origin and its X axis along the part's X axis seen on the plane (its Y axis when the plane faces X), so that
/// positions on a face line up with the part's own coordinates.
/// </summary>
public static class PickedFrames
{
    private static readonly Vector3d UnitX=new(1,0,0),UnitY=new(0,1,0);
    private static Vector3d InPlaneX(Vector3d normal)=>Math.Abs(normal.X)<0.9?UnitX:UnitY;

    /// <summary>The plane through <paramref name="point"/> with Z along <paramref name="normal"/>.</summary>
    public static RigidTransform3d OnPlane(Vector3d point,Vector3d normal)
    {normal=normal.Normalized();return DatumConstructions.Frame(normal*point.Dot(normal),normal,InPlaneX(normal));}

    /// <summary>The frame at <paramref name="point"/> with Z along <paramref name="normal"/> and X as on <see cref="OnPlane"/>: a part standing on a face.</summary>
    public static RigidTransform3d At(Vector3d point,Vector3d normal)
    {normal=normal.Normalized();return DatumConstructions.Frame(point,normal,InPlaneX(normal));}

    /// <summary>The frame with Z along the axis through <paramref name="point"/>; its origin is the foot of the part origin on the axis.</summary>
    public static RigidTransform3d OnAxis(Vector3d point,Vector3d axis)
    {axis=axis.Normalized();return DatumConstructions.AxisFrame(point-axis*point.Dot(axis),axis);}

    /// <summary>The frame with X along <paramref name="direction"/> at the origin of <paramref name="current"/>, keeping as much of its Y as is at right angles to the direction.</summary>
    public static RigidTransform3d Along(RigidTransform3d current,Vector3d direction)
    {
        direction=direction.Normalized();
        Vector3d Square(Vector3d v)=>v-direction*v.Dot(direction);
        var y=Square(current.Rotation.Rotate(UnitY));
        if(y.Length<1e-6)y=Square(current.Rotation.Rotate(Vector3d.UnitZ));
        return DatumConstructions.Frame(current.Translation,direction.Cross(y.Normalized()),direction);
    }

    /// <summary>Whether <paramref name="point"/> lies on the XY plane of <paramref name="frame"/> and the frame's Z is <paramref name="normal"/>.</summary>
    public static bool IsOnPlane(RigidTransform3d frame,Vector3d point,Vector3d normal)
    {
        var z=frame.Rotation.Rotate(Vector3d.UnitZ);
        return z.Dot(normal.Normalized())>1-1e-9&&Math.Abs((point-frame.Translation).Dot(z))<=1e-6*Math.Max(1,point.Length);
    }

    /// <summary>A clicked position, to the thousandth of a millimetre (a click is not more exact than that).</summary>
    public static double Clicked(double value)=>Math.Round(value,3)+0.0;
    /// <summary>A clicked coordinate: snapped to the work grid when grid snapping is enabled, otherwise rounded cleanly to 0.001 mm.</summary>
    public static double Clicked(double value,bool snapToGrid,double gridSpacingMm)=>
        snapToGrid&&double.IsFinite(gridSpacingMm)&&gridSpacingMm>0?Math.Round(Math.Round(value/gridSpacingMm)*gridSpacingMm,6)+0.0:Clicked(value);
    /// <summary>A computed frame value for display, without the last bits of rounding noise (and without a negative zero).</summary>
    public static double Shown(double value)=>Math.Round(value,9)+0.0;
}
