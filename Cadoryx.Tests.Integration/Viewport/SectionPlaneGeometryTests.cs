using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>2026-12-04: a section plane can be turned by its gizmo, so its sheet and gizmo follow its normal.</summary>
public sealed class SectionPlaneGeometryTests
{
    private static void Near(Vector3d expected,Vector3d actual)=>Assert.True((expected-actual).Length<1e-9,$"Expected {expected}, got {actual}.");

    [Theory][InlineData(SectionAxis.X)][InlineData(SectionAxis.Y)][InlineData(SectionAxis.Z)]
    public void AnUntiltedPlaneHasARightHandedFrameAroundItsAxis(SectionAxis axis)
    {
        var n=SectionPlaneGeometry.BaseNormal(axis);var (u,v,normal)=SectionPlaneGeometry.Frame(axis,n);
        Near(n,normal);Assert.Equal(0,u.Dot(n),12);Assert.Equal(0,v.Dot(n),12);Near(n,u.Cross(v));
        // Turned a little, the frame turns a little with it (no jump between the in-plane axes).
        var tilted=Quaterniond.FromAxisAngle(u,0.05).Rotate(n);var (u2,v2,n2)=SectionPlaneGeometry.Frame(axis,tilted);
        Near(tilted,n2);Assert.True(u.Dot(u2)>0.99&&v.Dot(v2)>0.99);Near(n2,u2.Cross(v2));
        // Upside down it is still a proper frame.
        var (u3,v3,n3)=SectionPlaneGeometry.Frame(axis,n*-1);Near(n*-1,n3);Near(n3,u3.Cross(v3));
    }

    [Fact]
    public void TheRangeAndTheCenterFollowTheNormal()
    {
        var box=new Bounds3d(Vector3d.Zero,new(10,20,30));
        Assert.Equal((0d,30d),SectionPlaneGeometry.Range(box,Vector3d.UnitZ));
        var diagonal=new Vector3d(1,1,0).Normalized();var (min,max)=SectionPlaneGeometry.Range(box,diagonal);
        Assert.Equal(0,min,12);Assert.Equal(30/Math.Sqrt(2),max,12);
        // The point of the plane nearest the box's center (5, 10, 15).
        Near(new(5,10,7),SectionPlaneGeometry.Center(box,Vector3d.UnitZ,7));
        var c=SectionPlaneGeometry.Center(box,diagonal,4);Assert.Equal(4,c.Dot(diagonal),12);var middle=new Vector3d(5,10,15);Near(middle-diagonal*(diagonal.Dot(middle)-4),c);
    }

    [Fact]
    public void TurningAPlaneKeepsItsPivotOnIt()
    {
        var pivot=new Vector3d(3,4,5);
        var (n,d)=SectionPlaneGeometry.Turn(Vector3d.UnitZ,pivot,new(1,0,0),Math.PI/2);
        Near(new(0,-1,0),n);Assert.Equal(n.Dot(pivot),d,12);
        var (back,offset)=SectionPlaneGeometry.Turn(n,pivot,new(1,0,0),-Math.PI/2);Near(Vector3d.UnitZ,back);Assert.Equal(5,offset,12);
    }

    [Fact]
    public void TheSectionGizmoHasOnlyItsNormalArrowTwoArcsAndTheBall()
    {
        static (double X,double Y) Project(Vector3d v)=>(200+0.87*(v.X-v.Y),200-v.Z+0.5*(v.X+v.Y));
        var parts=TransformGizmoParts.SectionPlane;
        Assert.Equal(TransformGizmoPart.Free,TransformGizmoMath.Hit(Project,Project(Vector3d.Zero),1,parts));
        Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation,2),TransformGizmoMath.Hit(Project,Project(new(0,0,TransformGizmoMath.ArrowLength-4)),1,parts));
        for(int axis=0;axis<2;axis++)
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Rotation,axis),TransformGizmoMath.Hit(Project,Project(TransformGizmoMath.KnobCenter(axis)),1,parts));
        // No arrows in the plane and no arc about the normal (turning a plane about its own normal changes nothing).
        Assert.Null(TransformGizmoMath.Hit(Project,Project(new(TransformGizmoMath.ArrowLength-4,0,0)),1,parts));
        Assert.Null(TransformGizmoMath.Hit(Project,Project(new(0,TransformGizmoMath.ArrowLength-4,0)),1,parts));
        Assert.Null(TransformGizmoMath.Hit(Project,Project(TransformGizmoMath.KnobCenter(2)),1,parts));
    }
}
