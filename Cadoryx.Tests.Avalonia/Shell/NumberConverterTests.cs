using System.Globalization;
using Avalonia.Data.Converters;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Views.Dialogs;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-16: the doubles of the view models in Avalonia's number boxes, whose values are decimals. Since .NET 11 a cast gives the binary
/// number in full: every box without a format showed 12.7 as 12.699999999999999289457264240.
/// </summary>
public sealed class NumberConverterTests
{
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(0.1,"0.1")][InlineData(0.3,"0.3")][InlineData(12.7,"12.7")][InlineData(25.4,"25.4")][InlineData(-0.44,"-0.44")][InlineData(1234.5678,"1234.5678")]
    [InlineData(0.00001,"0.00001")][InlineData(1e20,"100000000000000000000")][InlineData(0,"0")][InlineData(5,"5")]
    // What a calculation leaves is shown as WPF's boxes show it.
    [InlineData(45.00000000000001,"45.00000000000001")]
    public void ANumberIsShownAsItIsWrittenAndReadBackTheSame(double value,string text)
    {
        foreach(var converter in new IValueConverter[]{DoubleDecimalConverter.Instance,NullableNumberConverter.Instance})
        {
            var shown=Assert.IsType<decimal>(converter.Convert(value,typeof(decimal?),null,Invariant));
            Assert.Equal(text,shown.ToString(Invariant));
            Assert.Equal(value,converter.ConvertBack(shown,typeof(double),null,Invariant));
        }
    }

    [Theory]
    [InlineData(double.NaN)][InlineData(double.PositiveInfinity)][InlineData(double.NegativeInfinity)][InlineData(1e30)]
    public void WhatNoDecimalHoldsLeavesTheBoxEmpty(double value)
    {
        Assert.Null(DoubleDecimalConverter.Instance.Convert(value,typeof(decimal?),null,Invariant));
        Assert.Null(NullableNumberConverter.Instance.Convert(value,typeof(decimal?),null,Invariant));
    }

    [Fact]
    public void SinglesAndWholeNumbersAreShownAsTheyAreWrittenToo()
    {
        Assert.Equal(0.1m,DoubleDecimalConverter.Instance.Convert(0.1f,typeof(decimal?),null,Invariant));
        Assert.Equal(7m,DoubleDecimalConverter.Instance.Convert(7,typeof(decimal?),null,Invariant));
        Assert.Equal(0.1f,DoubleDecimalConverter.Instance.ConvertBack(0.1m,typeof(float),null,Invariant));
        Assert.Equal(7,DoubleDecimalConverter.Instance.ConvertBack(7m,typeof(int),null,Invariant));
    }
}
