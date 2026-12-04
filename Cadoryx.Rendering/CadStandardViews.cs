using Cadoryx.Db;

namespace Cadoryx.Rendering;

/// <summary>
/// The dimetric and trimetric views (2026-12-04, FreeCAD's "Dimetric" and "Trimetric"). Each is the rotation of a camera that
/// looks along −Z with +Y up, as FreeCAD keeps it; the numbers are the constants found in the installed FreeCAD 1.1.3 (they are
/// also in its source), where the isometric one of the same table, (0.424708, 0.17592, 0.339851, 0.820473), looks from the front
/// right above as this program's axonometric view does.
/// </summary>
public static class CadStandardViews
{
    /// <summary>The camera rotation of a view that is given by one, as (x, y, z, w); null for the views the viewer has its own way to.</summary>
    public static Quaterniond? Rotation(CadProjection projection)=>projection switch
    {
        CadProjection.Dimetric=>Unit(0.567952,0.103751,0.146726,0.803205),
        CadProjection.Trimetric=>Unit(0.446015,0.119509,0.229575,0.856787),
        _=>null
    };

    /// <summary>The camera turned to a rotation about its target: the eye as far away as it was, the scale as it was.</summary>
    public static CadCamera Look(CadCamera camera,Quaterniond rotation)
    {
        ArgumentNullException.ThrowIfNull(camera);
        double distance=(camera.Eye-camera.Target).Length;
        if(distance<=0)return camera;
        // The camera looks along −Z, so the eye is on +Z of the target.
        return camera with{Eye=camera.Target+rotation.Rotate(new(0,0,1)).Normalized()*distance,Up=rotation.Rotate(new(0,1,0)).Normalized()};
    }

    // The constants have six digits: made a unit rotation exactly.
    private static Quaterniond Unit(double x,double y,double z,double w)
    {
        double length=Math.Sqrt(x*x+y*y+z*z+w*w);
        return new(x/length,y/length,z/length,w/length);
    }
}
