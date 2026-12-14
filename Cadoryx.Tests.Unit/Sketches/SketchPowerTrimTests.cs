using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>
/// The power trim of both sketch canvases (2026-12-14): the press trims what it is on; a drag trims what the pointer crosses only once it has
/// gone the threshold from the press, so the hand's small movement during a click does not trim the neighbouring piece.
/// </summary>
public sealed class SketchPowerTrimTests
{
    private static readonly SketchEntityId A=new(Guid.NewGuid()),B=new(Guid.NewGuid()),C=new(Guid.NewGuid());

    [Fact]
    public void AClickTrimsOnlyWhatItIsOn()
    {
        var trim=new SketchPowerTrim();
        Assert.Equal(A,trim.Press(100,100,A));Assert.True(trim.IsActive);Assert.False(trim.IsDragging);
        // Jitter within the threshold over a neighbouring piece trims nothing.
        Assert.Null(trim.Move(102,101,B));Assert.Null(trim.Move(100+SketchPowerTrim.Threshold-0.01,100,B));Assert.False(trim.IsDragging);
        trim.End();Assert.False(trim.IsActive);Assert.Null(trim.Move(200,200,C));
    }

    [Fact]
    public void ADragTrimsEachPieceItCrossesOnce()
    {
        var trim=new SketchPowerTrim();
        Assert.Null(trim.Press(0,0,null));
        Assert.Null(trim.Move(1,0,A));
        // Past the threshold the drag trims what is under the pointer, each piece once while the pointer stays on it.
        Assert.Equal(A,trim.Move(SketchPowerTrim.Threshold,0,A));Assert.True(trim.IsDragging);
        Assert.Null(trim.Move(6,0,A));
        Assert.Equal(B,trim.Move(8,0,B));Assert.Null(trim.Move(9,0,B));
        // Leaving a piece and coming back trims what is there then.
        Assert.Null(trim.Move(10,0,null));Assert.Equal(B,trim.Move(11,0,B));
        Assert.Equal(C,trim.Move(12,0,C));
        // The piece the press trimmed is not trimmed again by the drag's first move over it.
        trim.End();Assert.Equal(A,trim.Press(0,0,A));Assert.Null(trim.Move(10,0,A));Assert.Equal(B,trim.Move(12,0,B));
    }
}
