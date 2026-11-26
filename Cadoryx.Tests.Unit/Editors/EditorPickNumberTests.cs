using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Editors;

/// <summary>How a member picked in an editor's view becomes the number its recipe stores, and how a typed number is named back.</summary>
// The interface language is process-wide (Strings.Culture, CurrentUICulture); these classes change or read it, so they run one at a time.
[Collection("Interface language")]
public sealed class EditorPickNumberTests
{
    private static SheetMetalRecipe Plate(RigidTransform3d placement,params double[] bulges)=>
        new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[],placement){Bulges=[..bulges]};

    [Fact]
    public void AnEdgeOfTheBasePlateIsTheOutlineEdgeItLiesOnAndACornerIsNone()
    {
        var plate=Plate(RigidTransform3d.Identity);
        Assert.Equal(0,SheetMetalEditorViewModel.OutlineEdge(plate,new(50,0,0)));Assert.Equal(0,SheetMetalEditorViewModel.OutlineEdge(plate,new(50,0,2)));
        Assert.Equal(1,SheetMetalEditorViewModel.OutlineEdge(plate,new(100,30,2)));Assert.Equal(2,SheetMetalEditorViewModel.OutlineEdge(plate,new(50,60,0)));
        Assert.Equal(3,SheetMetalEditorViewModel.OutlineEdge(plate,new(0,30,1)));
        // A corner edge (its middle at a corner of the outline) touches two edges; a cut-out edge and an edge off the plate touch none.
        Assert.Null(SheetMetalEditorViewModel.OutlineEdge(plate,new(100,60,1)));Assert.Null(SheetMetalEditorViewModel.OutlineEdge(plate,new(50,30,0)));
        Assert.Null(SheetMetalEditorViewModel.OutlineEdge(plate,new(50,0,9)));
    }

    [Fact]
    public void ThePlacementOfThePartAndCurvedEdgesAreFollowed()
    {
        var turned=Plate(new(new(10,20,5),Quaterniond.FromAxisAngle(new(0,0,1),Math.PI/2)));
        // Turned a quarter about Z and moved: local (50,0) is at (10,70) and local (100,30) at (-20,120).
        Assert.Equal(0,SheetMetalEditorViewModel.OutlineEdge(turned,new(10,70,5)));Assert.Equal(1,SheetMetalEditorViewModel.OutlineEdge(turned,new(-20,120,7)));
        Assert.Null(SheetMetalEditorViewModel.OutlineEdge(turned,new(50,0,5)));
        // Edge 0 bulges out by a half circle (bulge 1 turning counter-clockwise): its middle is 50 below the chord.
        var arched=Plate(RigidTransform3d.Identity,1,0,0,0);
        Assert.Equal(0,SheetMetalEditorViewModel.OutlineEdge(arched,new(50,-50,0)));Assert.Null(SheetMetalEditorViewModel.OutlineEdge(arched,new(50,0,0)));
        Assert.Equal(0,SheetMetalEditorViewModel.OutlineEdge(arched,new(50+50*Math.Cos(-Math.PI/4),50*Math.Sin(-Math.PI/4),2)));
    }

    [Fact]
    public void ANumberNamesItsMembersAndAPickedMemberItsNumber()
    {
        var numbers=new PickNumbers(new string('a',64),"adapter",HistoryShapeKind.Edge,[[3,4,5],[9],[]]);
        Assert.Equal(0,numbers.NumberOf(4));Assert.Equal(1,numbers.NumberOf(9));Assert.Equal(-1,numbers.NumberOf(7));
        var grid=new ControlPointGrid(3,4,[..Enumerable.Range(0,12).Select(i=>new Vector3d(i,0,0))]);
        Assert.True(grid.IsBorder(0));Assert.True(grid.IsBorder(3));Assert.True(grid.IsBorder(8));Assert.False(grid.IsBorder(5));Assert.False(grid.IsBorder(6));Assert.True(grid.IsBorder(7));
    }

    [Fact]
    public void AControlPointIsNamedByItsRowAndColumnOrByTheRangeOfTheGrid()
    {
        var culture=CultureInfo.CurrentUICulture;var format=CultureInfo.CurrentCulture;
        CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try
        {
            var grid=new ControlPointGrid(3,4,[..Enumerable.Range(0,12).Select(i=>new Vector3d(i,0,0))]);
            Assert.Equal("控制点 6：3 × 4 网格的行 1、列 2（从 0 起）。",SurfaceEditorViewModel.ControlPointText(grid,6));
            Assert.Equal("该面有 3 × 4 个控制点：请选择 0 到 11。",SurfaceEditorViewModel.ControlPointText(grid,12));
            Assert.Equal("该面有 3 × 4 个控制点：请选择 0 到 11。",SurfaceEditorViewModel.ControlPointText(grid,-1));
            var large=new ControlPointGrid(100,100,[..Enumerable.Range(0,10000).Select(i=>new Vector3d(i,0,0))]);
            Assert.Equal("该面有 10000 个控制点，过多无法显示：请输入编号。",SurfaceEditorViewModel.ControlPointText(large,5));
        }
        finally{CultureInfo.CurrentUICulture=culture;CultureInfo.CurrentCulture=format;}
    }
}
