using System.Windows.Controls;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Paths, outlines and 3D sketch constraints are edited in tables and lists (2026-12-01: typed as one line of numbers, the constraints in
/// English keywords counted from 0); the text the editor stores follows them. A Confirm button that waits for a preview says so.
/// </summary>
public sealed partial class EditorWindowTests
{
    [Fact]
    public Task A3DSketchIsEditedPointByPointAndItsConstraintsAreChosen()=>InChinese(async ()=>{var d=await Document();return(new WeldmentEditorWindow(new(d,Kernel,WeldmentMode.Sketch3D)),d);},async (window,_)=>
    {
        var editor=((WeldmentEditorWindow)window).Editor;
        Assert.Equal(4,editor.PathPoints.Count);Assert.Equal(new[]{1,2,3,4},editor.PathPoints.Select(p=>p.Number));
        // Confirm cannot run before a preview; the button is not shown any more (2026-12-05), a line names the keys instead.
        var confirm=Find<Button>(window,"ConfirmButton");Assert.False(confirm.IsEnabled);Assert.False(confirm.IsVisible);
        Assert.Contains(Tree(window).OfType<TextBlock>(),hint=>hint.IsVisible&&hint.Text==Cadoryx.Lang.Strings.Strings.EditorKeysHint);
        // A point after the second, 100 mm along X from it; an edit in the table reaches the text.
        editor.SelectedPathPoint=editor.PathPoints[1];editor.AddPathPointCommand.Execute(null);
        Assert.Equal("0,0,0; 300,0,0; 400,0,0; 300,200,0; 300,200,150",editor.Path);
        editor.PathPoints[0].Z=5;Assert.StartsWith("0,0,5;",editor.Path);
        editor.RemovePathPointCommand.Execute(null);Assert.Equal(4,editor.PathPoints.Count);
        // Text typed or pasted fills the table.
        editor.Path="0,0,0; 100,0,0; 100,50,0";Assert.Equal(3,editor.PathPoints.Count);
        editor.NewConstraintKind=Sketch3DConstraintKind.Length;
        Assert.Equal(new[]{"段 1（点 1 → 点 2）","段 2（点 2 → 点 3）"},editor.FirstReferences.Select(r=>r.Label));Assert.False(editor.NewConstraintHasSecond);
        editor.NewConstraintValue=120;editor.AddConstraintCommand.Execute(null);
        Assert.Equal("length 0 120",editor.Constraints);Assert.Equal("段长度: 段 1 = 120 mm",Assert.Single(editor.ConstraintRows).Label);
        editor.NewConstraintKind=Sketch3DConstraintKind.Coincident;Assert.True(editor.NewConstraintHasSecond);Assert.StartsWith("点 1",editor.FirstReferences[0].Label);
        editor.SelectedConstraintRow=editor.ConstraintRows[0];editor.RemoveConstraintCommand.Execute(null);Assert.Equal("",editor.Constraints);Assert.Empty(editor.ConstraintRows);
        await Press(Find<Button>(window,"CancelButton"));
    });

    [Fact]
    public Task TheSheetMetalOutlineIsATableOfPointsAndBulges()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,_)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;
        Assert.Equal(4,editor.OutlinePoints.Count);
        editor.SelectedOutlinePoint=editor.OutlinePoints[0];editor.AddOutlinePointCommand.Execute(null);
        Assert.Equal("0,0; 50,0; 100,0; 100,60; 0,60",editor.Outline);
        editor.OutlinePoints[3].Bulge=0.25;Assert.Contains("100,60,0.25",editor.Outline);
        await Press(Find<Button>(window,"CancelButton"));
    });
}
