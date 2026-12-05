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

    /// <summary>
    /// Turns the picture about the line of sight (2026-12-04, FreeCAD's "Rotate left" and "Rotate right"): a positive angle
    /// turns what is seen counter-clockwise. The eye, the target and the scale stay.
    /// </summary>
    public static CadCamera Roll(CadCamera camera,double degrees)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(degrees))throw new ArgumentOutOfRangeException(nameof(degrees));
        var back=camera.Eye-camera.Target;
        if(back.Length<=0||degrees==0)return camera;
        // The picture turns one way when the camera's own up turns the other way about the axis that points at the eye.
        return camera with{Up=Rotate(camera.Up,back.Normalized(),-degrees).Normalized()};
    }

    /// <summary>
    /// Moves the camera sideways and up by parts of the height of what it shows (2026-12-04, Blender's Ctrl+keypad 4, 6, 8, 2):
    /// (0.5, 0) brings what was at the right-hand edge of a square view to its centre. The direction of sight and the scale stay.
    /// </summary>
    public static CadCamera Pan(CadCamera camera,double right,double up)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(right)||!double.IsFinite(up))throw new ArgumentOutOfRangeException(nameof(right));
        var back=camera.Eye-camera.Target;double distance=back.Length;
        if(distance<=0||right==0&&up==0)return camera;
        var sideways=camera.Up.Cross(back);
        if(sideways.Length<=0)return camera;
        double height=camera.Perspective?2*distance*Math.Tan(camera.FieldOfViewY*Math.PI/360):camera.Scale;
        var shift=sideways.Normalized()*(right*height)+camera.Up.Normalized()*(up*height);
        return camera with{Eye=camera.Eye+shift,Target=camera.Target+shift};
    }

    /// <summary>The steepest the line of sight may be while walking, in degrees from level.</summary>
    public const double WalkPitchLimit=89;

    // The direction the camera faces along the ground (unit, in the world's XY plane), and how steeply it looks up, in degrees.
    // Looking straight down or up the picture's upright gives the facing: what is "up" on the screen is ahead on the ground.
    private static (Vector3d Heading,double Elevation) Facing(CadCamera camera)
    {
        var sight=(camera.Target-camera.Eye).Normalized();
        var heading=new Vector3d(sight.X,sight.Y,0);
        if(heading.Length<1e-6)
        {
            var up=new Vector3d(camera.Up.X,camera.Up.Y,0);
            heading=up.Length<1e-9?new Vector3d(0,1,0):sight.Z<0?up:up*-1;
        }
        return(heading.Normalized(),Math.Asin(Math.Clamp(sight.Z,-1,1))*180/Math.PI);
    }

    /// <summary>
    /// Turns the line of sight about the eye (2026-12-05, Blender's walk navigation): <paramref name="yawDegrees"/> to the
    /// right about the vertical (world Z) and <paramref name="pitchDegrees"/> upwards, no steeper than
    /// <see cref="WalkPitchLimit"/>. The eye stays, the target keeps its distance, and the picture stands level.
    /// </summary>
    public static CadCamera Look(CadCamera camera,double yawDegrees,double pitchDegrees)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(yawDegrees)||!double.IsFinite(pitchDegrees))throw new ArgumentOutOfRangeException(nameof(yawDegrees));
        double distance=(camera.Target-camera.Eye).Length;
        if(distance<=0)return camera;
        var (heading,elevation)=Facing(camera);
        // To the right is clockwise seen from above.
        heading=Rotate(heading,Vector3d.UnitZ,-yawDegrees).Normalized();
        elevation=Math.Clamp(elevation+pitchDegrees,-WalkPitchLimit,WalkPitchLimit);
        double radians=elevation*Math.PI/180;
        var sight=heading*Math.Cos(radians)+Vector3d.UnitZ*Math.Sin(radians);
        var right=sight.Cross(Vector3d.UnitZ).Normalized();
        return camera with{Target=camera.Eye+sight*distance,Up=right.Cross(sight).Normalized()};
    }

    /// <summary>
    /// Moves the eye and the target together (Blender's walk navigation): <paramref name="forward"/> along the line of
    /// sight, <paramref name="right"/> sideways along the ground and <paramref name="up"/> along the world's Z, in millimetres.
    /// The direction of sight stays.
    /// </summary>
    public static CadCamera Walk(CadCamera camera,double forward,double right,double up)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(forward)||!double.IsFinite(right)||!double.IsFinite(up))throw new ArgumentOutOfRangeException(nameof(forward));
        var sight=camera.Target-camera.Eye;
        if(sight.Length<=0||forward==0&&right==0&&up==0)return camera;
        var (heading,_)=Facing(camera);
        var sideways=heading.Cross(Vector3d.UnitZ).Normalized();
        var shift=sight.Normalized()*forward+sideways*right+Vector3d.UnitZ*up;
        return camera with{Eye=camera.Eye+shift,Target=camera.Target+shift};
    }

    /// <summary>
    /// Looks straight at a plane (2026-12-04, FreeCAD's "Align to selection", the "Normal to" of other CAD programs): the point
    /// comes to the view's centre and the eye onto the plane's normal through it, on the side it is on now and as far away as
    /// it was. The picture stands upright by the world's axes: of X, Y, Z and their opposites laid on the plane, the one nearest
    /// to the picture's present upright is up (Z before Y before X when two are equally near), so a face of an axis-aligned part
    /// is seen square and not turned by the angle the view happened to have. The scale stays.
    /// </summary>
    public static CadCamera FaceOn(CadCamera camera,Vector3d point,Vector3d normal)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if(!double.IsFinite(point.X+point.Y+point.Z)||!double.IsFinite(normal.X+normal.Y+normal.Z)||normal.Length<=1e-12)throw new ArgumentOutOfRangeException(nameof(normal));
        var back=camera.Eye-camera.Target;double distance=back.Length;
        if(distance<=0)return camera;
        var toward=normal.Normalized();
        // The side of the plane the eye is on now: the face clicked is seen from there.
        if(toward.Dot(back)<0)toward=toward*-1;
        Vector3d Flat(Vector3d vector)=>vector-toward*vector.Dot(toward);
        var present=Flat(camera.Up);Vector3d? up=null;double nearest=double.NegativeInfinity;
        foreach(var axis in new[]{Vector3d.UnitZ,new Vector3d(0,1,0),new Vector3d(1,0,0),new Vector3d(0,0,-1),new Vector3d(0,-1,0),new Vector3d(-1,0,0)})
        {
            var laid=Flat(axis);
            if(laid.Length<1e-6)continue;
            laid=laid.Normalized();
            double fit=present.Length<1e-6?0:laid.Dot(present.Normalized());
            if(fit>nearest+1e-6){nearest=fit;up=laid;}
        }
        return camera with{Target=point,Eye=point+toward*distance,Up=up!.Value};
    }

    // Rodrigues' rotation of a vector about a unit axis.
    private static Vector3d Rotate(Vector3d vector,Vector3d axis,double degrees)
    {
        double radians=degrees*Math.PI/180,cosine=Math.Cos(radians),sine=Math.Sin(radians);
        return vector*cosine+axis.Cross(vector)*sine+axis*(axis.Dot(vector)*(1-cosine));
    }
}
