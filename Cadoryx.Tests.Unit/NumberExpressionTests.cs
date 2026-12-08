using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Values typed as formulas (2026-12-08): arithmetic, units, the degree sign, full-width characters, a leading "=" and the active
/// document's parameters; lengths in millimetres, angles in degrees, and a refusal in the interface language for what is not a value.
/// </summary>
[Collection("Parameter lookup")]
public sealed class NumberExpressionTests
{
    private static double Value(string text,NumberQuantity quantity=NumberQuantity.Auto)
    {
        Assert.True(NumberExpression.TryEvaluate(text,quantity,out var value,out var error),error);return value;
    }
    private static string Refusal(string text,NumberQuantity quantity=NumberQuantity.Auto)
    {
        Assert.False(NumberExpression.TryEvaluate(text,quantity,out _,out var error));Assert.NotEmpty(error);return error;
    }

    [Fact]
    public void FormulasUnitsAndAnglesGiveTheValueInTheUnitsOfTheBoxes()
    {
        Assert.Equal(7,Value("2*3+1",NumberQuantity.Plain));
        Assert.Equal(20,Value("=10mm+1cm",NumberQuantity.Length),12);
        Assert.Equal(25.4,Value("1in",NumberQuantity.Length),12);
        Assert.Equal(12.5,Value(" (20+5)/2 ",NumberQuantity.Length),12);
        Assert.Equal(45,Value("45deg",NumberQuantity.Angle),12);Assert.Equal(45,Value("pi/4*1rad",NumberQuantity.Angle),12);
        Assert.Equal(30,Value("30°",NumberQuantity.Angle),12);Assert.Equal(30,Value("30",NumberQuantity.Angle),12);
        Assert.Equal(90,Value("45deg*2"),12);Assert.Equal(1000,Value("1m"),12);
        // Typed with the full-width keys of a Chinese or Japanese input method, or with typographic signs.
        Assert.Equal(15,Value("１２＋３"),12);Assert.Equal(6,Value("12÷2"),12);Assert.Equal(-6,Value("2×−3"),12);
    }

    [Fact]
    public void WhatIsNotAValueOfTheBoxIsRefusedInTheInterfaceLanguage()
    {
        Assert.Equal(string.Format(Strings.NumberExpressionNotPlainFormat,"10mm"),Refusal("10mm",NumberQuantity.Plain));
        Assert.Equal(string.Format(Strings.NumberExpressionNotLengthFormat,"10deg"),Refusal("10deg",NumberQuantity.Length));
        Assert.Equal(string.Format(Strings.NumberExpressionNotAngleFormat,"5mm"),Refusal("5mm",NumberQuantity.Angle));
        Assert.Equal(string.Format(Strings.NumberExpressionNoUnitFormat,"1mm*1mm"),Refusal("1mm*1mm"));
        Assert.Equal(string.Format(Strings.NumberExpressionInvalidFormat,"2+"),Refusal("2+"));
        Assert.Equal(string.Format(Strings.NumberExpressionInvalidFormat,"1/0"),Refusal("1/0"));
        Refusal("");Refusal(new string('1',300));
    }

    [Fact]
    public void ParametersOfTheActiveDocumentGiveTheirValues()
    {
        var before=NumberExpression.Parameters;
        try
        {
            NumberExpression.Parameters=name=>name.Equals("width",StringComparison.OrdinalIgnoreCase)?new ParameterQuantity(40,1):null;
            Assert.Equal(20,Value("Width/2",NumberQuantity.Length),12);
            Assert.Contains("height",Refusal("height+1",NumberQuantity.Length));
            Assert.Equal(string.Format(Strings.NumberExpressionNotPlainFormat,"width"),Refusal("width",NumberQuantity.Plain));
            NumberExpression.Parameters=null;
            Assert.Contains("width",Refusal("width"));
        }
        finally{NumberExpression.Parameters=before;}
    }

    [Theory]
    [InlineData("12.5",false)][InlineData("-3",false)][InlineData("1e3",false)][InlineData("",false)]
    [InlineData("12+1",true)][InlineData("=5",true)][InlineData("10mm",true)][InlineData("width",true)]
    public void AFormulaIsMoreThanAPlainNumber(string text,bool expression)=>Assert.Equal(expression,NumberExpression.IsExpression(text));

    /// <summary>The values typed while drawing a line, a circle, a rectangle, a move, a turn and a scale, with the pointer giving the rest.</summary>
    [Fact]
    public void TypedSketchValuesPlaceTheNextPoint()
    {
        Assert.Null(SketchTypedInput.For("ArcSegment",1));Assert.Null(SketchTypedInput.For("Line",0));
        var line=SketchTypedInput.For("Line",1)!;Assert.Equal(["Length","Angle"],line.Fields.Select(f=>f.Name));
        Assert.True(line.Next());Assert.Equal(1,line.Active);line.Next();Assert.Equal(0,line.Active);
        Assert.True(line.Type("25"));Assert.Equal(25,line.ValueOf(0));Assert.True(line.IsTyped);
        // The pointer gives the direction; within 3° of an axis it is the axis.
        var end=line.Target([new(0,0)],new(10,0.3));Assert.Equal(25,end.X,9);Assert.Equal(0,end.Y,12);
        end=line.Target([new(1,1)],new(4,5));Assert.Equal(1+25*0.6,end.X,9);Assert.Equal(1+25*0.8,end.Y,9);
        line.Next();line.Type("90");end=line.Target([new(0,0)],new(10,0));Assert.Equal(0,end.X,9);Assert.Equal(25,end.Y,9);
        Assert.Contains(Strings.SketchTypedLength,line.Describe([new(0,0)],new(1,0)));Assert.Contains("[",line.Describe([new(0,0)],new(1,0)));
        Assert.True(line.Backspace());Assert.True(line.Backspace());Assert.False(line.Backspace());
        Assert.True(line.Clear());Assert.False(line.IsTyped);Assert.False(line.Clear());Assert.Equal(0,line.Active);
        // Untyped values follow the pointer.
        Assert.Equal(5,line.Current(0,[new(0,0)],new(3,4)),9);Assert.Equal(Math.Atan2(4,3)*180/Math.PI,line.Current(1,[new(0,0)],new(3,4)),9);

        var circle=SketchTypedInput.For("Circle",1)!;circle.Type("2*3");Assert.False(circle.Next());
        var rim=circle.Target([new(1,1)],new(1,9));Assert.Equal(6,double.Hypot(rim.X-1,rim.Y-1),9);

        var rectangle=SketchTypedInput.For("Rectangle",1)!;rectangle.Type("10");
        var corner=rectangle.Target([new(0,0)],new(-1,2));Assert.Equal(-10,corner.X,12);Assert.Equal(2,corner.Y,12);

        var turn=SketchTypedInput.For("RotateEntities",2)!;turn.Type("90");
        var turned=turn.Target([new(0,0),new(1,0)],new(5,5));Assert.Equal(0,turned.X,12);Assert.Equal(1,turned.Y,12);
        var scale=SketchTypedInput.For("ScaleEntities",2)!;scale.Type("3");Assert.Equal(new Point2d(4,1),scale.Target([new(1,1),new(2,1)],new(9,9)));
        var move=SketchTypedInput.For("MoveEntities",1)!;move.Type("10");move.Next();move.Type("180");
        var moved=move.Target([new(5,5)],new(9,9));Assert.Equal(-5,moved.X,9);Assert.Equal(5,moved.Y,9);

        // What is not a value says why and places nothing as typed.
        var wrong=SketchTypedInput.For("Line",1)!;wrong.Type("5deg");Assert.Null(wrong.ValueOf(0));
        Assert.Equal(string.Format(Strings.NumberExpressionNotLengthFormat,"5deg"),wrong.Error);
        Assert.Null(SketchTypedInput.For("Line",1)!.Error);
        Assert.False(wrong.Type("\b"));
    }
}

[CollectionDefinition("Parameter lookup",DisableParallelization=true)]
public sealed class ParameterLookupCollection;
