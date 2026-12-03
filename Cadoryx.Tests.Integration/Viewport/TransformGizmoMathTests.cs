using Cadoryx.Db;
using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

public sealed class TransformGizmoMathTests
{
    // An isometric-like screen projection of gizmo-local pixel offsets: Z up, X to the lower right, Y to the lower left.
    private static (double X,double Y) Project(Vector3d v)=>(200+0.87*(v.X-v.Y),200-v.Z+0.5*(v.X+v.Y));
    private static (double X,double Y) Screen(Vector3d v)=>Project(v);

    [Fact]
    public void EveryHandleIsHitAtItsDrawnPosition()
    {
        Assert.Equal(TransformGizmoPart.Free,TransformGizmoMath.Hit(Project,Screen(Vector3d.Zero)));
        for(int axis=0;axis<3;axis++)
        {
            var direction=TransformGizmoMath.Axis(axis);
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation,axis),
                TransformGizmoMath.Hit(Project,Screen(direction*(TransformGizmoMath.ArrowLength-4))));
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation,axis),
                TransformGizmoMath.Hit(Project,Screen(direction*30)));
            // Where the arcs meet an axis there is no square any more (2026-12-04): the axis arrow itself is there.
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation,axis),
                TransformGizmoMath.Hit(Project,Screen(direction*TransformGizmoMath.ArcRadius)));
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Rotation,axis),
                TransformGizmoMath.Hit(Project,Screen(TransformGizmoMath.KnobCenter(axis))));
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Rotation,axis),
                TransformGizmoMath.Hit(Project,Screen(TransformGizmoMath.ArcPoint(axis,Math.PI/8))));
        }
        Assert.Null(TransformGizmoMath.Hit(Project,(200+150,200+150)));
    }

    [Fact]
    public void NoPointOfTheGizmoMovesThePartInAPlaneOfOneAxis()
    {
        // The user asked to drop the squares where the arcs meet the axes; only the center ball moves in a plane (the view plane).
        for(int x=0;x<=400;x+=2)
            for(int y=0;y<=400;y+=2)
                if(TransformGizmoMath.Hit(Project,(x,y)) is {Mode:ViewerManipulatorMode.TranslationPlane} part)
                    Assert.True(part.IsFree,$"A plane handle of axis {part.Axis} is hit at ({x},{y}).");
    }

    [Fact]
    public void ArcsRunBetweenTheOtherTwoAxesAtTheArcRadius()
    {
        for(int axis=0;axis<3;axis++)
        {
            var (from,to)=TransformGizmoMath.ArcAxes(axis);
            Assert.NotEqual(axis,from);Assert.NotEqual(axis,to);Assert.NotEqual(from,to);
            Assert.Equal(TransformGizmoMath.Axis(from)*TransformGizmoMath.ArcRadius,TransformGizmoMath.ArcPoint(axis,0));
            var end=TransformGizmoMath.ArcPoint(axis,Math.PI/2);
            Assert.True((end-TransformGizmoMath.Axis(to)*TransformGizmoMath.ArcRadius).Length<1e-9);
            Assert.Equal(0,TransformGizmoMath.KnobCenter(axis).Dot(TransformGizmoMath.Axis(axis)),9);
        }
    }

    [Fact]
    public void AxisDragFollowsTheClosestPointOnTheAxisEvenWhenTheRayMissesIt()
    {
        var down=new Vector3d(0,0,-1);
        var delta=TransformGizmoMath.AxisTranslation(new(1,0,0),new(1,0,0),new(new(2,0,10),down),new(new(5,3,10),down));
        Assert.Equal(3,delta.X,9);Assert.Equal(0,delta.Y,9);Assert.Equal(0,delta.Z,9);
        // A ray along the axis carries no information, so the drag stays put.
        Assert.Equal(Vector3d.Zero,TransformGizmoMath.AxisTranslation(Vector3d.Zero,new(1,0,0),new(new(-5,0,0),new(1,0,0)),new(new(-5,0,0),new(1,0,0))));
    }

    [Fact]
    public void PlaneDragStaysInThePlane()
    {
        var down=new Vector3d(0,0.2,-1);
        var delta=TransformGizmoMath.PlaneTranslation(new(0,0,1),new(0,0,1),new(new(0,0,10),down),new(new(2,3,10),down));
        Assert.Equal(2,delta.X,9);Assert.Equal(3,delta.Y,9);Assert.Equal(0,delta.Z,9);
    }

    [Fact]
    public void RotationAngleIsSignedAboutTheAxisAndSurvivesAnEdgeOnView()
    {
        var down=new Vector3d(0,0,-1);
        Assert.Equal(Math.PI/2,TransformGizmoMath.RotationAngle(Vector3d.Zero,new(0,0,1),new(new(1,0,5),down),new(new(0,1,5),down)),9);
        Assert.Equal(-Math.PI/2,TransformGizmoMath.RotationAngle(Vector3d.Zero,new(0,0,1),new(new(0,1,5),down),new(new(1,0,5),down)),9);
        // Looking straight down onto a rotation about X: the plane is edge-on, the closest points still give the sweep.
        Assert.Equal(Math.PI/2,TransformGizmoMath.RotationAngle(Vector3d.Zero,new(1,0,0),new(new(0,1,5),down),new(new(0,0,5),new(0,-1,0))),9);
    }

    [Fact]
    public void DragMatricesAreRigidAndRotateAboutTheGizmoCenter()
    {
        var center=new Vector3d(10,-4,3);
        var rotation=TransformGizmoMath.RotationMatrix(center,new(0,0,1),Math.PI/2);
        var (rigid,scale)=OccurrenceGizmoMath.Decompose(rotation);
        Assert.Equal(1,scale,9);
        Vector3d Apply(double[] m,Vector3d p)=>new(m[0]*p.X+m[1]*p.Y+m[2]*p.Z+m[3],m[4]*p.X+m[5]*p.Y+m[6]*p.Z+m[7],m[8]*p.X+m[9]*p.Y+m[10]*p.Z+m[11]);
        Assert.True((Apply(rotation,center)-center).Length<1e-9);
        Assert.True((Apply(rotation,center+new Vector3d(1,0,0))-(center+new Vector3d(0,1,0))).Length<1e-9);
        Assert.True((rigid.Rotation.Rotate(new(1,0,0))-new Vector3d(0,1,0)).Length<1e-9);

        var move=TransformGizmoMath.DragMatrix(new(ViewerManipulatorMode.Translation,1),center,new(0,0,-1),
            new(new(10,-4,20),new(0,0,-1)),new(new(10,1,20),new(0,0,-1)));
        Assert.Equal([1,0,0,0,0,1,0,5,0,0,1,0],move.Select(v=>Math.Round(v,9)).ToArray());
        var free=TransformGizmoMath.DragMatrix(TransformGizmoPart.Free,center,new(0,0,-1),
            new(new(10,-4,20),new(0,0,-1)),new(new(12,-1,20),new(0,0,-1)));
        Assert.Equal([1,0,0,2,0,1,0,3,0,0,1,0],free.Select(v=>Math.Round(v,9)).ToArray());
    }

    [Fact]
    public void ATurnedGizmoMovesAndRotatesAlongItsOwnAxesAndTurnsWithTheRotation()
    {
        // The occurrence was turned 90 degrees about Z: the gizmo X axis now points along world Y.
        var frame=GizmoFrame.From(Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/2));
        Assert.True((frame.X-new Vector3d(0,1,0)).Length<1e-12&&(frame.Y-new Vector3d(-1,0,0)).Length<1e-12);
        var center=new Vector3d(10,-4,3);var down=new Vector3d(0,0,-1);
        // Dragging the X arrow by 5 along world Y moves the part 5 along world Y; motion along world X is ignored.
        var move=TransformGizmoMath.DragMatrix(new(ViewerManipulatorMode.Translation,0),center,down,
            new(new(10,-4,20),down),new(new(17,1,20),down),frame);
        Assert.Equal([1,0,0,0,0,1,0,5,0,0,1,0],move.Select(v=>Math.Round(v,9)).ToArray());
        // The identity frame keeps the old behaviour exactly.
        Assert.Equal(TransformGizmoMath.DragMatrix(new(ViewerManipulatorMode.Translation,0),center,down,new(new(10,-4,20),down),new(new(17,1,20),down)),
            TransformGizmoMath.DragMatrix(new(ViewerManipulatorMode.Translation,0),center,down,new(new(10,-4,20),down),new(new(17,1,20),down),GizmoFrame.Identity));

        // Rotating about the gizmo X axis (world Y) by a quarter turn, then turning the frame with that rotation.
        var turned=GizmoFrame.From(Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2));
        var rotation=TransformGizmoMath.RotationMatrix(center,turned.X,Math.PI/2);
        var after=turned.Rotated(rotation);
        Assert.True((after.X-turned.X).Length<1e-12);
        Assert.True((after.Y-turned.Z).Length<1e-12);
        Assert.True((after.Z+turned.Y).Length<1e-12);
        Assert.Equal(1,after.X.Length,12);Assert.Equal(1,after.Y.Length,12);Assert.Equal(0,after.X.Dot(after.Y),12);
        Assert.True((after.X.Cross(after.Y)-after.Z).Length<1e-12);
        // Many small turns stay orthonormal.
        var drift=GizmoFrame.Identity;var step=TransformGizmoMath.RotationMatrix(Vector3d.Zero,new Vector3d(1,2,3).Normalized(),0.001);
        for(int i=0;i<20000;i++)drift=drift.Rotated(step);
        Assert.Equal(1,drift.Z.Length,9);Assert.Equal(0,drift.X.Dot(drift.Z),9);
    }
}
