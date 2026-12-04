using Cadoryx.Db;

namespace Cadoryx.Rendering;

/// <summary>
/// Camera states a view command moves to: closer or farther about the view's centre, a framed part of the view, a turn by a
/// fixed angle. Each returns a new state; the view animates to it.
/// </summary>
public static class CadCameraMoves
{
    /// <summary>The view height (parallel) and eye distance (perspective) the zoom commands stay within, in mm.</summary>
    public const double MinimumExtent=1e-6,MaximumExtent=1e9;

    /// <summary>
    /// Zooms about the view's centre: a factor above 1 comes closer. A parallel view changes its scale and keeps the eye;
    /// a perspective view moves the eye along the line of sight.
    /// </summary>
    public static CadCamera Zoom(CadCamera camera,double factor)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(factor)||factor<=0)throw new ArgumentOutOfRangeException(nameof(factor));
        if(!camera.Perspective)
            return camera with{Scale=Math.Clamp(camera.Scale/factor,MinimumExtent,MaximumExtent)};
        var back=camera.Eye-camera.Target;double distance=back.Length;
        if(distance<=0)return camera;
        double next=Math.Clamp(distance/factor,MinimumExtent,MaximumExtent);
        return camera with{Eye=camera.Target+back*(next/distance),AutoFitDepth=true};
    }

    /// <summary>
    /// Brings <paramref name="center"/>, a point of the plane through the camera's target that faces the eye, to the view's
    /// centre and zooms by <paramref name="factor"/>: what a rectangle dragged around that point showed fills the view.
    /// </summary>
    public static CadCamera Frame(CadCamera camera,Vector3d center,double factor)
    {
        ArgumentNullException.ThrowIfNull(camera);
        var shift=center-camera.Target;
        return Zoom(camera with{Target=center,Eye=camera.Eye+shift},factor);
    }

    /// <summary>
    /// Turns the view about its target: <paramref name="yawDegrees"/> about the vertical (world Z, as a turntable; a positive
    /// angle moves the eye to the right, so the model turns to the left) and <paramref name="pitchDegrees"/> about the view's
    /// horizontal (a positive angle raises the eye). The distance and the scale stay.
    /// </summary>
    public static CadCamera Orbit(CadCamera camera,double yawDegrees,double pitchDegrees)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(yawDegrees)||!double.IsFinite(pitchDegrees))throw new ArgumentOutOfRangeException(nameof(yawDegrees));
        var back=camera.Eye-camera.Target;var up=camera.Up;
        if(back.Length<=0)return camera;
        if(yawDegrees!=0)
        {
            var vertical=Vector3d.UnitZ;
            back=Rotate(back,vertical,yawDegrees);up=Rotate(up,vertical,yawDegrees);
        }
        if(pitchDegrees!=0)
        {
            var right=up.Cross(back);
            if(right.Length>0)
            {
                // Raising the eye turns the line of sight about the view's right-hand axis, clockwise seen along it.
                right=right.Normalized();
                back=Rotate(back,right,-pitchDegrees);up=Rotate(up,right,-pitchDegrees);
            }
        }
        return camera with{Eye=camera.Target+back,Up=up.Normalized()};
    }

    // Rodrigues' rotation of a vector about a unit axis.
    private static Vector3d Rotate(Vector3d vector,Vector3d axis,double degrees)
    {
        double radians=degrees*Math.PI/180,cosine=Math.Cos(radians),sine=Math.Sin(radians);
        return vector*cosine+axis.Cross(vector)*sine+axis*(axis.Dot(vector)*(1-cosine));
    }
}
