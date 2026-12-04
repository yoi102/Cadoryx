using Cadoryx.Db;

namespace Cadoryx.Rendering;

/// <summary>
/// Where the key light of the 3D view comes from: with the eye (the default, every face seen is lit), or from a side fixed in
/// the model's space, as the sun is (left front, right front, or almost straight above; Z is up).
/// </summary>
public enum CadLighting { Headlight, SunLeft, SunRight, SunTop }

/// <summary>
/// The visual effects of the 3D view (2026-12-04, fifth batch, after Blender's viewport shading and the lights of ODA Viewer):
/// the key light, shadows cast by it, and a ground under the model that takes them.
/// </summary>
public readonly record struct CadVisualEffects(CadLighting Lighting,bool Shadows,bool Ground)
{
    /// <summary>
    /// Shadows are cast only by a light fixed in the model's space: the shadows of a light that comes with the eye fall behind
    /// what casts them, where the eye cannot see them.
    /// </summary>
    public bool CastsShadows=>Shadows&&Lighting!=CadLighting.Headlight;

    /// <summary>The unit direction in which a fixed light shines (Z up, the front of the model towards −Y); null for the headlight.</summary>
    public static Vector3d? SunDirection(CadLighting lighting)=>lighting switch
    {
        CadLighting.SunLeft=>Unit(0.55,0.35,-0.76),
        CadLighting.SunRight=>Unit(-0.55,0.35,-0.76),
        CadLighting.SunTop=>Unit(0.12,0.2,-0.97),
        CadLighting.Headlight=>null,
        _=>throw new ArgumentOutOfRangeException(nameof(lighting))
    };

    /// <summary>
    /// The ground under a model with these bounds: a horizontal rectangle just below its lowest point, centred under it and wide
    /// enough to take the shadows of the fixed lights (they are no longer than the model is high). Null when the bounds are not finite.
    /// </summary>
    public static (Vector3d Center,double HalfX,double HalfY)? GroundUnder(Vector3d minimum,Vector3d maximum)
    {
        var size=maximum-minimum;
        if(!double.IsFinite(size.X)||!double.IsFinite(size.Y)||!double.IsFinite(size.Z)||size.X<0||size.Y<0||size.Z<0||
           !double.IsFinite(minimum.X+minimum.Y+minimum.Z))return null;
        double footprint=Math.Max(Math.Max(size.X,size.Y),1),diagonal=Math.Max(size.Length,1);
        double margin=Math.Max(size.Z,footprint*0.75);
        // A hair below the model, so that a face lying on the ground is not drawn into it.
        double gap=Math.Max(diagonal*0.002,0.01);
        return (new((minimum.X+maximum.X)/2,(minimum.Y+maximum.Y)/2,minimum.Z-gap),size.X/2+margin,size.Y/2+margin);
    }

    private static Vector3d Unit(double x,double y,double z){var v=new Vector3d(x,y,z);return v*(1/v.Length);}
}
