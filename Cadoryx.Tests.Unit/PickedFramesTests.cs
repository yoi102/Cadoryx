using Cadoryx.Db;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>The frames the editors take from a picked plane, axis or line (2026-12-01).</summary>
public sealed class PickedFramesTests
{
    private static bool Same(Vector3d a,Vector3d b,double tolerance=1e-12)=>(a-b).Length<tolerance;
    private static Vector3d X(RigidTransform3d f)=>f.Rotation.Rotate(new(1,0,0));
    private static Vector3d Y(RigidTransform3d f)=>f.Rotation.Rotate(new(0,1,0));
    private static Vector3d Z(RigidTransform3d f)=>f.Rotation.Rotate(Vector3d.UnitZ);
    public static TheoryData<double,double,double> Normals()=>new(){{0,0,1},{0,0,-1},{1,0,0},{-1,0,0},{0,1,0},{0,-1,0},{0.6,0,0.8},{1,2,-2}};

    /// <summary>A plane's origin is the foot of the part origin; its X follows the part's X axis (Y on a plane facing X), so positions on it read like the part's.</summary>
    [Theory][MemberData(nameof(Normals))]
    public void APlaneFrameLiesOnThePlaneWithItsZAlongTheNormal(double nx,double ny,double nz)
    {
        var normal=new Vector3d(nx,ny,nz).Normalized();var point=new Vector3d(3,-4,5)+normal*7;
        var frame=PickedFrames.OnPlane(point,normal);
        Assert.True(Same(Z(frame),normal));Assert.True(PickedFrames.IsOnPlane(frame,point,normal));
        Assert.True(Same(frame.Translation,normal*point.Dot(normal)));
        Assert.False(PickedFrames.IsOnPlane(frame,point,normal*-1));Assert.False(PickedFrames.IsOnPlane(frame,point+normal*0.01,normal));
        Vector3d u=Math.Abs(normal.X)<0.9?new(1,0,0):new(0,1,0);Assert.True(Same(X(frame),(u-normal*u.Dot(normal)).Normalized()));
    }

    [Fact]
    public void TheTopOfABlockReadsInThePartsXAndY()
    {
        var top=PickedFrames.OnPlane(new(17,4,10),new(0,0,1));
        Assert.Equal(new Vector3d(0,0,10),top.Translation);Assert.True(Same(X(top),new(1,0,0)));Assert.True(Same(Y(top),new(0,1,0)));
        var local=top.Inverse().Apply(new(12,7,10));Assert.Equal(12,local.X,12);Assert.Equal(7,local.Y,12);Assert.Equal(0,local.Z,12);
    }

    [Fact]
    public void AnAxisFrameStandsOnTheAxisAtTheFootOfTheOrigin()
    {
        var frame=PickedFrames.OnAxis(new(60,0,5),new(0,0,-1));
        Assert.True(Same(frame.Translation,new(60,0,0)));Assert.True(Same(Z(frame),new(0,0,-1)));
    }

    /// <summary>A direction turns X onto it and keeps the origin and as much of Y as is square to it.</summary>
    [Fact]
    public void ADirectionTurnsXOntoItAndKeepsTheOriginAndY()
    {
        var current=new RigidTransform3d(new(1,2,3),Quaterniond.Identity);
        var along=PickedFrames.Along(current,new(1,1,0));
        Assert.Equal(current.Translation,along.Translation);Assert.True(Same(X(along),new Vector3d(1,1,0).Normalized()));
        Assert.True(Same(Z(along),new(0,0,1)));
        // Along the old Y the old Z is kept instead.
        var turned=PickedFrames.Along(current,new(0,-1,0));
        Assert.True(Same(X(turned),new(0,-1,0)));Assert.True(Same(Y(turned),new(0,0,1)));
    }

    /// <summary>
    /// The rounded degrees an editor shows for a picked frame give back that frame (within a millionth of a millimetre at a metre), also
    /// with X along Z where the Y angle is ±90°: what is shown is what is made when the inputs are edited.
    /// </summary>
    [Theory][MemberData(nameof(Normals))]
    public void TheShownDegreesGiveBackThePickedFrame(double nx,double ny,double nz)
    {
        var normal=new Vector3d(nx,ny,nz).Normalized();
        foreach(var frame in new[]{PickedFrames.OnPlane(normal*4,normal),PickedFrames.OnAxis(normal*4,normal),PickedFrames.Along(RigidTransform3d.Identity,normal)})
        {
            var e=frame.Rotation.ToEulerDegrees();
            var shown=Quaterniond.FromEulerDegrees(PickedFrames.Shown(e.X),PickedFrames.Shown(e.Y),PickedFrames.Shown(e.Z));
            foreach(var axis in new Vector3d[]{new(1,0,0),new(0,1,0),Vector3d.UnitZ})
                Assert.True(Same(shown.Rotate(axis),frame.Rotation.Rotate(axis),1e-9),$"{normal}: {axis} became {shown.Rotate(axis)} instead of {frame.Rotation.Rotate(axis)} (shown {e}).");
        }
    }

    [Fact]
    public void AClickIsKeptToTheThousandthAndNoNegativeZeroIsShown()
    {
        Assert.Equal(5.0,PickedFrames.Clicked(5.0004));Assert.Equal(12.346,PickedFrames.Clicked(12.34567));
        Assert.False(double.IsNegative(PickedFrames.Shown(-1e-15)));Assert.False(double.IsNegative(PickedFrames.Clicked(-0.0001)));
    }

    [Fact]
    public void GridSnapRoundsClicksToGridSpacingOnlyWhenEnabledAndValid()
    {
        Assert.Equal(15.0,PickedFrames.Clicked(12.6,true,5));
        Assert.Equal(10.0,PickedFrames.Clicked(12.4,true,5));
        Assert.Equal(-10.0,PickedFrames.Clicked(-12.4,true,5));
        Assert.Equal(12.5,PickedFrames.Clicked(12.6,true,2.5));
        Assert.False(double.IsNegative(PickedFrames.Clicked(-0.1,true,5)));
        // Disabled or invalid spacing falls back to thousandth-mm rounding.
        Assert.Equal(12.346,PickedFrames.Clicked(12.34567,false,5));
        Assert.Equal(12.346,PickedFrames.Clicked(12.34567,true,0));
        Assert.Equal(12.346,PickedFrames.Clicked(12.34567,true,-5));
        Assert.Equal(12.346,PickedFrames.Clicked(12.34567,true,double.NaN));
    }
}
