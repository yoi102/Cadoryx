using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>2026-12-16: a list stands beside the form of its selected row where there is room for both, and above it in a narrow window.</summary>
public sealed class ListFormShareTests
{
    [Theory]
    // The planes of the datum editor: 300 for the list, 16 between, 360 for the form.
    [InlineData(676,true)][InlineData(675,false)][InlineData(760,true)][InlineData(400,false)][InlineData(0,false)][InlineData(double.PositiveInfinity,true)]
    public void TheyStandBesideEachOtherWhereBothHaveTheirWidth(double width,bool beside)=>Assert.Equal(beside,ListFormShare.Beside(width,300,360));

    [Theory]
    // About a third of the height, whatever rows there are, within limits.
    [InlineData(500,170)][InlineData(600,204)]
    // A high window leaves the rest to the form; in a low one the list keeps a header and a few rows.
    [InlineData(900,220)][InlineData(double.PositiveInfinity,220)][InlineData(300,120)]
    // Where there is hardly any room the form has no less of it than the list.
    [InlineData(200,92)][InlineData(16,0)][InlineData(0,0)]
    public void TheListAboveTheFormHasAPartOfTheHeight(double height,double expected)=>Assert.Equal(expected,ListFormShare.ListHeight(height),6);
}
