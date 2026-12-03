using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

/// <summary>One grabbable part of the move/rotate gizmo. Axis is 0..2 (X, Y, Z); -1 is the free (view-plane) handle.</summary>
public readonly record struct TransformGizmoPart(ViewerManipulatorMode Mode,int Axis)
{
    public static TransformGizmoPart Free=>new(ViewerManipulatorMode.TranslationPlane,-1);
    public bool IsFree=>Axis<0;
}

/// <summary>A pick ray in world coordinates.</summary>
public readonly record struct GizmoRay(Vector3d Origin,Vector3d Direction);

/// <summary>Which parts a gizmo shows and can be grabbed by.</summary>
[Flags]
public enum TransformGizmoParts
{
    None=0,ArrowX=1,ArrowY=2,ArrowZ=4,ArcX=8,ArcY=16,ArcZ=32,Center=64,
    Arrows=ArrowX|ArrowY|ArrowZ,Arcs=ArcX|ArcY|ArcZ,
    /// <summary>The move/rotate gizmo of a part.</summary>
    All=Arrows|Arcs|Center,
    /// <summary>A section plane (its normal is Z): moved along the normal by the arrow or the ball, turned about its two in-plane axes.</summary>
    SectionPlane=ArrowZ|ArcX|ArcY|Center,
}

/// <summary>
/// The gizmo's orientation: its X, Y and Z axes in world coordinates (orthonormal, right-handed). The gizmo follows the
/// orientation of the occurrence it moves, so its arrows and rings stay on the part's own axes after a rotation.
/// </summary>
public readonly record struct GizmoFrame(Vector3d X,Vector3d Y,Vector3d Z)
{
    public static GizmoFrame Identity=>new(new(1,0,0),new(0,1,0),new(0,0,1));
    public static GizmoFrame From(Quaterniond rotation)=>
        new(rotation.Rotate(new(1,0,0)),rotation.Rotate(new(0,1,0)),rotation.Rotate(new(0,0,1)));
    public Vector3d Axis(int axis)=>axis switch{0=>X,1=>Y,2=>Z,_=>throw new ArgumentOutOfRangeException(nameof(axis))};
    /// <summary>Maps a gizmo-local vector to world coordinates.</summary>
    public Vector3d ToWorld(Vector3d local)=>X*local.X+Y*local.Y+Z*local.Z;
    /// <summary>The frame turned by the rotation part of a row-major 3x4 world matrix.</summary>
    public GizmoFrame Rotated(double[] matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if(matrix.Length!=12)throw new ArgumentException("Expected a 3x4 matrix.",nameof(matrix));
        Vector3d Turn(Vector3d v)=>new(matrix[0]*v.X+matrix[1]*v.Y+matrix[2]*v.Z,
            matrix[4]*v.X+matrix[5]*v.Y+matrix[6]*v.Z,matrix[8]*v.X+matrix[9]*v.Y+matrix[10]*v.Z);
        // Re-orthonormalize so repeated drags cannot accumulate drift.
        var x=Turn(X).Normalized();var y=Turn(Y);y=(y-x*x.Dot(y)).Normalized();
        return new(x,y,x.Cross(y));
    }
}

/// <summary>
/// Layout, screen-space hit testing and drag math of the combined move/rotate gizmo. The gizmo is drawn with
/// zoom persistence, so its layout is in screen pixels around the anchor: axis arrows move along an axis, the
/// quarter arcs and their round knobs rotate about the axis perpendicular to the arc, and the center ball moves in the
/// view plane. (Until 2026-12-04 a small square where the arcs met each axis moved in the plane perpendicular to it.)
/// Everything here is pure so it can be tested without a viewer.
/// </summary>
public static class TransformGizmoMath
{
    // Sizes in device-independent pixels (1/96 inch); the viewer multiplies them by the display scale.
    public const double ArrowLength=124,ShaftLength=98,ConeRadius=9;
    public const double ArcRadius=76,KnobRadius=9,CenterRadius=10;
    /// <summary>Pixel tolerance for the thin parts (shafts and arcs).</summary>
    public const double LineTolerance=8;
    public const int ArcSamples=24;

    public static Vector3d Axis(int axis)=>axis switch{0=>new(1,0,0),1=>new(0,1,0),2=>new(0,0,1),
        _=>throw new ArgumentOutOfRangeException(nameof(axis))};
    /// <summary>The arc that rotates about <paramref name="axis"/> runs from axis (axis+1)%3 to axis (axis+2)%3.</summary>
    public static (int From,int To) ArcAxes(int axis)=>((axis+1)%3,(axis+2)%3);
    public static Vector3d ArcPoint(int axis,double angle)
    {
        var (from,to)=ArcAxes(axis);
        return (Axis(from)*Math.Cos(angle)+Axis(to)*Math.Sin(angle))*ArcRadius;
    }
    public static Vector3d KnobCenter(int axis)=>ArcPoint(axis,Math.PI/4);

    /// <summary>
    /// Finds the part under the mouse. <paramref name="project"/> maps a gizmo-local offset (in pixels) to screen pixels.
    /// Round handles win over the thin shafts and arcs they sit on. <paramref name="scale"/> is the display scale the
    /// gizmo is drawn at (device pixels per device-independent pixel); it widens the tolerances to match.
    /// </summary>
    public static TransformGizmoPart? Hit(Func<Vector3d,(double X,double Y)> project,(double X,double Y) mouse,double scale=1)=>
        Hit(project,mouse,scale,TransformGizmoParts.All);

    /// <summary>As above, considering only the <paramref name="parts"/> the gizmo shows.</summary>
    public static TransformGizmoPart? Hit(Func<Vector3d,(double X,double Y)> project,(double X,double Y) mouse,double scale,TransformGizmoParts parts)
    {
        ArgumentNullException.ThrowIfNull(project);
        if(!double.IsFinite(scale)||scale<=0)throw new ArgumentOutOfRangeException(nameof(scale));
        TransformGizmoPart? best=null;double bestScore=double.PositiveInfinity;
        void Consider(TransformGizmoPart part,double distance,double tolerance,double priority)
        {
            tolerance*=scale;
            if(distance>tolerance)return;
            double score=distance/tolerance+priority;
            if(score<bestScore){bestScore=score;best=part;}
        }
        if(parts.HasFlag(TransformGizmoParts.Center))Consider(TransformGizmoPart.Free,Distance(project(Vector3d.Zero),mouse),CenterRadius+2,0);
        for(int axis=0;axis<3;axis++)
        {
            bool arrow=parts.HasFlag(Arrow(axis)),rotation=parts.HasFlag(Arc(axis));
            if(rotation)Consider(new(ViewerManipulatorMode.Rotation,axis),Distance(project(KnobCenter(axis)),mouse),KnobRadius+2,0);
            if(arrow)
            {
                // The cone is the widest part of the arrow; the shaft starts outside the center ball.
                Consider(new(ViewerManipulatorMode.Translation,axis),SegmentDistance(project(Axis(axis)*ShaftLength),project(Axis(axis)*ArrowLength),mouse),ConeRadius+2,0.5);
                Consider(new(ViewerManipulatorMode.Translation,axis),SegmentDistance(project(Axis(axis)*(CenterRadius+2)),project(Axis(axis)*ShaftLength),mouse),LineTolerance,1);
            }
            if(!rotation)continue;
            double arc=double.PositiveInfinity;var previous=project(ArcPoint(axis,0));
            for(int i=1;i<=ArcSamples;i++)
            {
                var next=project(ArcPoint(axis,Math.PI/2*i/ArcSamples));
                arc=Math.Min(arc,SegmentDistance(previous,next,mouse));previous=next;
            }
            // The arcs end on the axes. Where an arc end crosses a shaft the shaft wins (since the squares that covered the crossings went,
            // 2026-12-04); an arc is still grabbed anywhere else along it and at its knob.
            Consider(new(ViewerManipulatorMode.Rotation,axis),arc,LineTolerance,1.1);
        }
        return best;
    }

    public static TransformGizmoParts Arrow(int axis)=>axis switch{0=>TransformGizmoParts.ArrowX,1=>TransformGizmoParts.ArrowY,2=>TransformGizmoParts.ArrowZ,
        _=>throw new ArgumentOutOfRangeException(nameof(axis))};
    public static TransformGizmoParts Arc(int axis)=>axis switch{0=>TransformGizmoParts.ArcX,1=>TransformGizmoParts.ArcY,2=>TransformGizmoParts.ArcZ,
        _=>throw new ArgumentOutOfRangeException(nameof(axis))};

    private static double Distance((double X,double Y) a,(double X,double Y) b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private static double SegmentDistance((double X,double Y) a,(double X,double Y) b,(double X,double Y) p)
    {
        double dx=b.X-a.X,dy=b.Y-a.Y,length=dx*dx+dy*dy;
        double t=length<1e-12?0:Math.Clamp(((p.X-a.X)*dx+(p.Y-a.Y)*dy)/length,0,1);
        return Distance((a.X+t*dx,a.Y+t*dy),p);
    }

    /// <summary>Signed parameter along the axis line of the point closest to the ray; null when the ray runs along the axis.</summary>
    public static double? AxisParameter(Vector3d center,Vector3d axis,GizmoRay ray)
    {
        var u=axis.Normalized();var v=ray.Direction.Normalized();var w=center-ray.Origin;
        double b=u.Dot(v),denominator=1-b*b;
        if(denominator<1e-6)return null;
        return (b*v.Dot(w)-u.Dot(w))/denominator;
    }

    /// <summary>World translation for dragging along an axis from <paramref name="start"/> to <paramref name="current"/>.</summary>
    public static Vector3d AxisTranslation(Vector3d center,Vector3d axis,GizmoRay start,GizmoRay current)
    {
        if(AxisParameter(center,axis,start) is not {} t0||AxisParameter(center,axis,current) is not {} t1)return Vector3d.Zero;
        return axis.Normalized()*(t1-t0);
    }

    public static Vector3d? PlaneIntersection(Vector3d center,Vector3d normal,GizmoRay ray)
    {
        var n=normal.Normalized();var d=ray.Direction.Normalized();double denominator=n.Dot(d);
        if(Math.Abs(denominator)<1e-6)return null;
        return ray.Origin+d*(n.Dot(center-ray.Origin)/denominator);
    }

    /// <summary>World translation for dragging within the plane through <paramref name="center"/> with the given normal.</summary>
    public static Vector3d PlaneTranslation(Vector3d center,Vector3d normal,GizmoRay start,GizmoRay current)
    {
        if(PlaneIntersection(center,normal,start) is not {} p0||PlaneIntersection(center,normal,current) is not {} p1)return Vector3d.Zero;
        var n=normal.Normalized();var delta=p1-p0;
        return delta-n*n.Dot(delta);
    }

    /// <summary>
    /// Signed angle (radians, right-handed about <paramref name="axis"/>) swept from the start ray to the current ray.
    /// When the rotation plane is seen nearly edge-on, the points of the rays closest to the center are used instead.
    /// </summary>
    public static double RotationAngle(Vector3d center,Vector3d axis,GizmoRay start,GizmoRay current)
    {
        var n=axis.Normalized();
        Vector3d Arm(GizmoRay ray)
        {
            var d=ray.Direction.Normalized();
            var point=Math.Abs(n.Dot(d))>0.08&&PlaneIntersection(center,n,ray) is {} hit?hit:ray.Origin+d*d.Dot(center-ray.Origin);
            var arm=point-center;return arm-n*n.Dot(arm);
        }
        var a=Arm(start);var b=Arm(current);
        if(a.Length<1e-9||b.Length<1e-9)return 0;
        return Math.Atan2(n.Dot(a.Cross(b)),a.Dot(b));
    }

    /// <summary>Row-major 3x4 world matrix (the layout OccurrenceGizmoMath.Decompose reads).</summary>
    public static double[] TranslationMatrix(Vector3d delta)=>[1,0,0,delta.X,0,1,0,delta.Y,0,0,1,delta.Z];

    /// <summary>Row-major 3x4 world matrix rotating by <paramref name="angle"/> about the axis through <paramref name="center"/>.</summary>
    public static double[] RotationMatrix(Vector3d center,Vector3d axis,double angle)
    {
        var n=axis.Normalized();double c=Math.Cos(angle),s=Math.Sin(angle),t=1-c;
        double r00=t*n.X*n.X+c,r01=t*n.X*n.Y-s*n.Z,r02=t*n.X*n.Z+s*n.Y;
        double r10=t*n.X*n.Y+s*n.Z,r11=t*n.Y*n.Y+c,r12=t*n.Y*n.Z-s*n.X;
        double r20=t*n.X*n.Z-s*n.Y,r21=t*n.Y*n.Z+s*n.X,r22=t*n.Z*n.Z+c;
        var rotated=new Vector3d(r00*center.X+r01*center.Y+r02*center.Z,r10*center.X+r11*center.Y+r12*center.Z,r20*center.X+r21*center.Y+r22*center.Z);
        var move=center-rotated;
        return [r00,r01,r02,move.X,r10,r11,r12,move.Y,r20,r21,r22,move.Z];
    }

    /// <summary>The world matrix for dragging <paramref name="part"/>; <paramref name="viewDirection"/> is used by the free handle.</summary>
    public static double[] DragMatrix(TransformGizmoPart part,Vector3d center,Vector3d viewDirection,GizmoRay start,GizmoRay current)=>
        DragMatrix(part,center,viewDirection,start,current,GizmoFrame.Identity);

    /// <summary>As above, with the gizmo's axes taken from <paramref name="frame"/>.</summary>
    public static double[] DragMatrix(TransformGizmoPart part,Vector3d center,Vector3d viewDirection,GizmoRay start,GizmoRay current,GizmoFrame frame)=>part switch
    {
        {Mode:ViewerManipulatorMode.Translation} p=>TranslationMatrix(AxisTranslation(center,frame.Axis(p.Axis),start,current)),
        {Mode:ViewerManipulatorMode.TranslationPlane,IsFree:true}=>TranslationMatrix(PlaneTranslation(center,viewDirection,start,current)),
        {Mode:ViewerManipulatorMode.Rotation} p=>RotationMatrix(center,frame.Axis(p.Axis),RotationAngle(center,frame.Axis(p.Axis),start,current)),
        _=>throw new ArgumentOutOfRangeException(nameof(part))
    };
}

/// <summary>A section plane n·p = OffsetMm the viewport asks the document to take, named by the axis it was added on.</summary>
public readonly record struct SectionPlaneRequest(Cadoryx.Rendering.SectionAxis Axis,Vector3d Normal,double OffsetMm);
