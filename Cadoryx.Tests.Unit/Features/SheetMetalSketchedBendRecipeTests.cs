using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Xunit;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The sketched bend recipe (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the bend allowance and where each bend position puts
/// the bend region against the sketch line, worked out by hand for T = 2, R = 1, K = 0.4 and 90° (BA = 0.9π); what it refuses, with its keys;
/// the order its lines are bent in; and the fields parameters drive.
/// </summary>
public sealed class SheetMetalSketchedBendRecipeTests
{
    private static readonly GeometryAssetRef Source=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(100,60,2)),6);
    private static SheetMetalBendLine Line(double x0,double y0,double x1,double y1)=>new(SketchEntityId.New(),new(x0,y0),new(x1,y1));
    private static SheetMetalSketchedBendRecipe Recipe(SheetMetalBendPosition position=SheetMetalBendPosition.BendCenterline,params SheetMetalBendLine[] lines)
    {
        System.Collections.Immutable.ImmutableArray<SheetMetalBendLine> chosen=lines.Length==0?[Line(40,0,40,60)]:[..lines];
        return new(Source,SketchId.New(),RigidTransform3d.Translate(0,0,2),chosen,new(10,10),90,SheetMetalBendDirection.Up,position,1,.4);
    }
    private static void Refused(string key,SheetMetalSketchedBendRecipe recipe)
    {
        var error=Assert.ThrowsAny<Exception>(recipe.Validate);
        Assert.Equal(key,(error.Data[CadMessage.DataKey] as CadMessage)?.Key);
    }

    [Theory]
    [InlineData(SheetMetalBendPosition.BendCenterline,-1.4137167,0)]
    [InlineData(SheetMetalBendPosition.MaterialInside,-3,-1.5862833)]
    [InlineData(SheetMetalBendPosition.MaterialOutside,-1,.4137167)]
    [InlineData(SheetMetalBendPosition.BendOutside,0,1.4137167)]
    public void EachPositionPutsTheBendRegionWhereItsRuleSays(SheetMetalBendPosition position,double start,double flatLine)
    {
        var recipe=Recipe(position);
        Assert.Equal(.9*Math.PI,recipe.Allowance(2),12);
        Assert.Equal(start,recipe.RegionStart(2),6);
        Assert.Equal(flatLine,recipe.FlatBendLineOffset(2),6);
        recipe.Validate();
    }

    [Fact]
    public void WhatCannotBeBentIsRefusedWithItsKey()
    {
        var good=Recipe();
        Refused("Db.SketchedBendNeedsLines",good with{Lines=[]});
        Refused("Db.SketchedBendAngleRange",good with{AngleDegrees=0});
        Refused("Db.SketchedBendAngleRange",good with{AngleDegrees=180});
        Refused("Db.SketchedBendAngleRange",good with{AngleDegrees=double.NaN});
        Refused("Db.SketchedBendUnknownOption",good with{Direction=(SheetMetalBendDirection)7});
        Refused("Db.SketchedBendUnknownOption",good with{Position=(SheetMetalBendPosition)9});
        Refused("Db.SketchedBendRadiusRange",good with{BendRadius=-.1});
        Refused("Db.SketchedBendRadiusRange",good with{BendRadius=10001});
        Refused("Db.SketchedBendKFactorRange",good with{KFactor=1.5});
        Refused("Db.SketchedBendLinesCross",Recipe(SheetMetalBendPosition.BendCenterline,Line(40,0,40,60),Line(0,30,100,30)));
        Refused("Db.SketchedBendLinesCross",Recipe(SheetMetalBendPosition.BendCenterline,Line(40,0,40,60),Line(40,30,100,30)));
        Refused("Db.SketchedBendFixedPointOnLine",good with{FixedPoint=new(40,25)});
        Refused("Db.DegenerateSketchLine",Recipe(SheetMetalBendPosition.BendCenterline,Line(40,0,40,0)));
        var once=Line(40,0,40,60);
        Refused("Db.DuplicateSketchEntityID",good with{Lines=[once,once with{Start=new(60,0),End=new(60,60)}]});
        Refused("Db.SketchedBendTooManyLines",good with{Lines=[..Enumerable.Range(0,SheetMetalSketchedBendRecipe.MaxLines+1).Select(i=>Line(20+i*.5,0,20+i*.5,60))]});
        // Parallel lines apart are bent one after the other.
        Recipe(SheetMetalBendPosition.BendCenterline,Line(40,0,40,60),Line(70,0,70,60)).Validate();
    }

    [Fact]
    public void LinesAreBentFromTheFixedPointOutAndTouchWhenTheyMeet()
    {
        SheetMetalBendLine far=Line(80,0,80,60),near=Line(30,0,30,60),middle=Line(55,0,55,60);
        var recipe=Recipe(SheetMetalBendPosition.BendCenterline,far,near,middle);
        Assert.Equal(new[]{near,middle,far},SheetMetalSketchedBends.Ordered(recipe));
        Assert.False(SheetMetalSketchedBends.Touch(near,far));
        Assert.True(SheetMetalSketchedBends.Touch(near,Line(0,30,100,30)));
        Assert.True(SheetMetalSketchedBends.Touch(near,Line(30,60,50,60)));
        Assert.True(SheetMetalSketchedBends.Touch(near,Line(30,50,30,70)));
        Assert.False(SheetMetalSketchedBends.Touch(near,Line(30,61,30,70)));
        Assert.Equal(10,near.DistanceTo(new(20,20)),12);Assert.Equal(5,near.DistanceTo(new(30,65)),12);Assert.Equal(60,near.Length,12);
    }

    [Fact]
    public void ParametersDriveTheAngleTheRadiusAndTheKFactor()
    {
        var recipe=Recipe();
        Assert.Equal(new[]{"Angle","BendRadius","KFactor"},SheetMetalSketchedBends.Keys);
        Assert.True(SheetMetalSketchedBends.Has("Angle"));Assert.False(SheetMetalSketchedBends.Has("Thickness"));
        // Angles are radians, as every angle parameter.
        Assert.Equal(Math.PI/2,SheetMetalSketchedBends.Read(recipe,"Angle"),12);
        Assert.Equal(60,SheetMetalSketchedBends.Write(recipe,"Angle",Math.PI/3).AngleDegrees,9);
        Assert.Equal(2.5,SheetMetalSketchedBends.Write(recipe,"BendRadius",2.5).BendRadius);
        Assert.Equal(.45,SheetMetalSketchedBends.Read(SheetMetalSketchedBends.Write(recipe,"KFactor",.45),"KFactor"));
        Assert.Equal(1,SheetMetalSketchedBends.Read(recipe,"BendRadius"));
        Assert.ThrowsAny<Exception>(()=>SheetMetalSketchedBends.Read(recipe,"Thickness"));
        Assert.ThrowsAny<Exception>(()=>SheetMetalSketchedBends.Write(recipe,"Thickness",1));
        // The recipe gives the radius and K-factor features made on its body start from.
        ISheetMetalFeatureRecipe sheet=recipe;Assert.Equal((1.0,.4),(sheet.BendRadius,sheet.KFactor));
    }
}
