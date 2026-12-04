using Cadoryx.Db;
using Cadoryx.Rendering;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-04, fourth batch (Blender's G and R): the keys of a move or a turn steered from the keyboard. X, Y, Z choose the axis,
/// digits type the amount, Enter confirms and Esc cancels; the mouse gives the amount until one is typed.
/// </summary>
public sealed class KeyedTransformInputTests
{
    private const int X=0x58,Y=0x59,Z=0x5A,Enter=0x0D,Esc=0x1B,Back=0x08,Minus=0xBD,Point=0xBE,KeypadMinus=0x6D,KeypadPoint=0x6E;
    private static int Digit(int digit)=>0x30+digit;
    private static int Keypad(int digit)=>0x60+digit;

    [Fact]
    public void AnAxisThenAnAmountThenEnter()
    {
        var input=new KeyedTransformInput(KeyedTransformKind.Move);
        Assert.Equal(-1,input.Axis);Assert.False(input.CanConfirm);Assert.Equal(0,input.Value);
        // A digit before an axis is not an amount; Enter with nothing to do cancels.
        Assert.Equal(KeyedTransformStep.None,input.Key(Digit(5)));Assert.Equal("",input.Text);
        Assert.Equal(KeyedTransformStep.Cancel,new KeyedTransformInput(KeyedTransformKind.Move).Key(Enter));

        Assert.Equal(KeyedTransformStep.Changed,input.Key(X));Assert.Equal(0,input.Axis);
        Assert.Equal(KeyedTransformStep.None,input.Key(X));
        foreach(var key in new[]{Digit(1),Keypad(2),Point,Digit(5)})Assert.Equal(KeyedTransformStep.Changed,input.Key(key));
        Assert.Equal("12.5",input.Text);Assert.Equal(12.5,input.Value);Assert.True(input.IsTyped);Assert.True(input.CanConfirm);
        // One point only; the minus sign turns the amount round, on either minus key, and back.
        Assert.Equal(KeyedTransformStep.None,input.Key(KeypadPoint));
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Minus));Assert.Equal(-12.5,input.Value);
        Assert.Equal(KeyedTransformStep.Changed,input.Key(KeypadMinus));Assert.Equal(12.5,input.Value);
        // Another axis keeps what is typed.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Z));Assert.Equal(2,input.Axis);Assert.Equal(12.5,input.Value);
        Assert.Equal(KeyedTransformStep.Confirm,input.Key(Enter));
        // Backspace takes the characters back one by one; with none left the amount is the mouse's again.
        foreach(var expected in new[]{"12.","12","1",""}){Assert.Equal(KeyedTransformStep.Changed,input.Key(Back));Assert.Equal(expected,input.Text);}
        Assert.Equal(KeyedTransformStep.None,input.Key(Back));Assert.False(input.IsTyped);
        Assert.Equal(KeyedTransformStep.Cancel,input.Key(Enter));
        Assert.Equal(KeyedTransformStep.Cancel,input.Key(Esc));
        // Other keys are not its keys.
        Assert.Equal(KeyedTransformStep.None,input.Key(0x41));Assert.Equal(KeyedTransformStep.None,input.Key(0x09));
        // Space confirms as Enter does (Blender), and cancels as Enter does when there is nothing to confirm.
        Assert.Equal(KeyedTransformStep.Cancel,input.Key(0x20));input.Key(Digit(3));Assert.Equal(KeyedTransformStep.Confirm,input.Key(0x20));
    }

    [Fact]
    public void TheMouseGivesTheAmountUntilOneIsTyped()
    {
        var input=new KeyedTransformInput(KeyedTransformKind.Turn);
        // Without an axis the mouse measures along nothing.
        Assert.False(input.Follow(30));Assert.Equal(0,input.Value);
        input.Key(Y);Assert.True(input.Follow(30));Assert.Equal(30,input.Value);Assert.True(input.CanConfirm);Assert.False(input.IsTyped);
        Assert.False(input.Follow(30));Assert.False(input.Follow(double.NaN));Assert.Equal(30,input.Value);
        // Another axis starts the mouse's amount from nothing.
        input.Key(X);Assert.Equal(0,input.Value);Assert.True(input.Follow(-45));Assert.Equal(-45,input.Value);
        // A typed amount takes over, even while it is only a minus sign (then it is nothing yet).
        input.Key(Minus);Assert.True(input.IsTyped);Assert.Equal(0,input.Value);Assert.False(input.CanConfirm);
        Assert.False(input.Follow(10));Assert.Equal(0,input.Value);
        input.Key(Digit(9));input.Key(Digit(0));Assert.Equal(-90,input.Value);Assert.Equal(KeyedTransformStep.Confirm,input.Key(Enter));
        // The amount stays within its limit.
        var far=new KeyedTransformInput(KeyedTransformKind.Move);far.Key(X);
        for(int i=0;i<20;i++)far.Key(Digit(9));
        Assert.Equal(14,far.Text.Length);Assert.Equal(KeyedTransformInput.Limit,far.Value);
        var dragged=new KeyedTransformInput(KeyedTransformKind.Move);dragged.Key(Z);dragged.Follow(-1e12);Assert.Equal(-KeyedTransformInput.Limit,dragged.Value);
        Assert.Throws<ArgumentOutOfRangeException>(()=>new KeyedTransformInput((KeyedTransformKind)7));
    }

    [Fact]
    public void AMoveStaysInAPlaneOrFollowsTheMouseFreely()
    {
        const int C=0x43;
        var input=new KeyedTransformInput(KeyedTransformKind.Move);
        // Shift+Z: the plane across Z. The mouse alone says where to: digits and the minus sign are no amount there.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Z,true));Assert.True(input.IsPlane);Assert.Equal(2,input.Axis);Assert.False(input.CanConfirm);
        Assert.Equal(KeyedTransformStep.None,input.Key(Z,true));
        Assert.Equal(KeyedTransformStep.None,input.Key(Digit(5)));Assert.Equal(KeyedTransformStep.None,input.Key(Minus));Assert.Equal("",input.Text);
        Assert.False(input.Follow(3));Assert.Equal(KeyedTransformStep.Cancel,input.Key(Enter));
        Assert.True(input.FollowPlane(new(4,-2,0)));Assert.False(input.FollowPlane(new(4,-2,0)));Assert.True(input.CanConfirm);
        Assert.False(input.FollowPlane(new(double.NaN,0,0)));Assert.False(input.FollowPlane(new(2e6,0,0)));Assert.Equal(new Vector3d(4,-2,0),input.PlaneDelta);
        Assert.Equal(KeyedTransformStep.Confirm,input.Key(Enter));Assert.Equal(KeyedTransformStep.Confirm,input.Key(0x20));
        // Another plane starts from nothing.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(X,true));Assert.Equal(0,input.Axis);Assert.Equal(default,input.PlaneDelta);
        // C lets go of the axis: the plane that faces the eye.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(C));Assert.True(input.IsPlane);Assert.Equal(-1,input.Axis);
        Assert.Equal(KeyedTransformStep.None,input.Key(C));Assert.True(input.FollowPlane(new(1,1,1)));
        // A plain axis key is the move along that axis again, from nothing, and an amount can be typed.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Y));Assert.False(input.IsPlane);Assert.Equal(1,input.Axis);Assert.Equal(default,input.PlaneDelta);
        Assert.False(input.CanConfirm);Assert.False(input.FollowPlane(new(1,0,0)));
        input.Key(Digit(7));Assert.Equal(7,input.Value);
        // A plane lets go of what was typed; the same letter without Shift leaves the plane.
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Y,true));Assert.Equal("",input.Text);Assert.Equal(0,input.Value);
        Assert.Equal(KeyedTransformStep.Changed,input.Key(Y));Assert.False(input.IsPlane);
        // Shift with another key is not one of its keys.
        Assert.Equal(KeyedTransformStep.None,input.Key(Digit(1),true));Assert.Equal(KeyedTransformStep.None,input.Key(Enter,true));
        // A turn has no plane and no free move.
        var turn=new KeyedTransformInput(KeyedTransformKind.Turn);
        Assert.Equal(KeyedTransformStep.None,turn.Key(X,true));Assert.Equal(KeyedTransformStep.None,turn.Key(C));Assert.False(turn.IsPlane);Assert.False(turn.FollowPlane(new(1,0,0)));
    }
}
