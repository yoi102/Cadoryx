using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06 (user: "三维视图右键菜单 太多要、简化。有些要选中时候才显示的，有些平常显示的，重复的要删除掉"): the 3D view's menu
/// was 26 rows whatever was selected, most of them greyed out. It shows the view's and the scene's rows with nothing selected,
/// and what is done to the selection with one; a row that could change nothing is not in it.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewsMenuShowsWhatFitsTheSelectionAndNothingThatCouldDoNothing()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var pane=Tree(window).OfType<ViewportPane>().First();var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,20,RigidTransform3d.Translate(80,10,5)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);await HiddenDesktop.Settle(200);
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        // The rows that are shown, top to bottom, with "-" for a separator.
        async Task<string[]> Rows()
        {
            var (w,h)=Size(host);pane.ReviewMenu.IsOpen=false;await HiddenDesktop.Settle(50);
            pane.OpenReviewMenu(host.PointToScreen(new Point(w-20,h-20)));await HiddenDesktop.Settle(150);
            return [..pane.ReviewMenu.Items.Cast<object>().Where(entry=>entry is UIElement {Visibility:Visibility.Visible})
                .Select(entry=>entry is MenuItem row?(string)row.Header:"-")];
        }
        MenuItem Row(string header)=>pane.ReviewMenu.Items.OfType<MenuItem>().Single(row=>(string)row.Header==header);

        // Nothing selected, nothing hidden: the view and the whole scene. Three rows, where there were twenty-six.
        document.Selection.Replace([]);await HiddenDesktop.Settle(150);
        Assert.Equal(new[]{"适应窗口","正视于面…","-","全部隐藏"},await Rows());
        // No separator at the top or the bottom, and none after another.
        // The selection level is on the status bar and not here a second time; the gizmo's one tick shows with a selection only.
        Assert.DoesNotContain(pane.ReviewMenu.Items.OfType<MenuItem>(),row=>row.Tag is "SelectionEntity" or "SelectionFace" or "SelectionEdge" or "GizmoMove");
        // 29 rows since 2026-12-12: 22 prior + 7 direct modeling / sheet-metal flatten / mate entries added in Checkpoint E.
        Assert.Equal(29,pane.ReviewMenu.Items.OfType<MenuItem>().Count());

        // A right click on a body that is not selected selects it: the menu is about what was clicked. Beside the model (the
        // corner, where Rows() clicks) the selection stays as it is, and one more right click on the body keeps it too.
        var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(host);var on=viewport.WorldToScreen(new(20,15,10));
        var onBody=host.PointToScreen(new Point(on.X/dpi.DpiScaleX,on.Y/dpi.DpiScaleY));
        pane.ReviewMenu.IsOpen=false;await HiddenDesktop.Settle(50);
        pane.OpenReviewMenu(onBody);await HiddenDesktop.Settle(200);
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);
        Assert.Equal(Visibility.Visible,Row("删除").Visibility);Assert.Equal(Visibility.Collapsed,Row("全部隐藏").Visibility);
        Assert.Contains("删除",await Rows());Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);
        document.Selection.Replace([Pick(document,item.BodyId),Pick(document,second)]);await HiddenDesktop.Settle(150);
        pane.ReviewMenu.IsOpen=false;pane.OpenReviewMenu(onBody);await HiddenDesktop.Settle(200);
        Assert.Equal(2,document.Selection.Items.Length);Assert.Equal(Visibility.Visible,Row("布尔运算").Visibility);

        // One body: its feature, hiding, the keyed move and turn, its tools in one submenu, deleting; then the view.
        document.Selection.Replace([Pick(document,item.BodyId)]);await HiddenDesktop.Settle(250);
        var one=await Rows();
        Assert.Equal(new[]{"编辑特征","-","临时隐藏","隔离选择","切换透明","-"},one.Take(6));
        Assert.Contains("实体编辑",one);Assert.DoesNotContain("布尔运算",one);Assert.Contains("删除",one);
        Assert.Equal(new[]{"适应窗口","正视于面…"},one.SkipWhile(row=>row!="适应窗口").Take(2));
        Assert.DoesNotContain("全部隐藏",one);Assert.DoesNotContain("恢复显示",one);Assert.DoesNotContain("显示和隐藏互换",one);Assert.DoesNotContain("全部恢复不透明",one);
        // Twelve rows; "Selection back" joins them here because the steps above left an earlier selection to go back to.
        Assert.Equal(12,one.Count(row=>row is not ("-" or "上一个选择" or "下一个选择")));Assert.Contains("上一个选择",one);
        Assert.NotEqual("-",one[0]);Assert.NotEqual("-",one[^1]);
        Assert.DoesNotContain(one.Zip(one.Skip(1)),pair=>pair.First=="-"&&pair.Second=="-");
        var tools=Row("实体编辑");
        Assert.Equal(new object[]{"移动/复制实体…","缩放实体…"},tools.Items.OfType<MenuItem>().Take(2).Select(row=>row.Header));
        Assert.Equal(6,tools.Items.OfType<MenuItem>().Count());
        // The gizmo's size mode is one tick: ticked it sizes the primitive, unticked it moves and turns again.
        var size=Assert.Single(pane.ReviewMenu.Items.OfType<MenuItem>(),row=>row.Tag is "GizmoScale");
        if(viewport.CanScaleOccurrence)
        {
            Assert.Equal(Visibility.Visible,size.Visibility);Assert.False(size.IsChecked);
            size.IsChecked=true;size.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(OccurrenceGizmoMode.Scale,viewport.GizmoMode);
            await Rows();Assert.True(size.IsChecked);
            size.IsChecked=false;size.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(OccurrenceGizmoMode.Move,viewport.GizmoMode);
        }
        else Assert.Equal(Visibility.Collapsed,size.Visibility);

        // Two bodies: the booleans come, the tools of one body go.
        document.Selection.Replace([Pick(document,item.BodyId),Pick(document,second)]);await HiddenDesktop.Settle(250);
        var two=await Rows();
        Assert.Contains("布尔运算",two);Assert.DoesNotContain("实体编辑",two);Assert.DoesNotContain("编辑特征",two);
        Assert.NotEqual("-",two[0]);

        // Something hidden: "Show all" is offered, and with nothing selected the swap as well. The earlier selection can be gone back to.
        document.Selection.Replace([Pick(document,second)]);await HiddenDesktop.Settle(150);
        document.Review.HideCommand.Execute(null);await HiddenDesktop.Settle(250);
        document.Selection.Replace([]);await HiddenDesktop.Settle(150);
        var hidden=await Rows();
        Assert.Contains("恢复显示",hidden);Assert.Contains("显示和隐藏互换",hidden);Assert.Contains("全部隐藏",hidden);
        Assert.Contains("上一个选择",hidden);Assert.DoesNotContain("临时隐藏",hidden);Assert.DoesNotContain("删除",hidden);
        Row("恢复显示").Command.Execute(null);await HiddenDesktop.Settle(250);
        Assert.DoesNotContain("恢复显示",await Rows());
        pane.ReviewMenu.IsOpen=false;
    });

    [Fact]
    public Task TheSeparatorsOfAMenuStandOnlyBetweenShownGroups()=>desktop.Run(()=>
    {
        static MenuItem Row(string name,bool shown=true)=>new(){Header=name,Visibility=shown?Visibility.Visible:Visibility.Collapsed};
        static string Shown(ContextMenu menu)=>string.Join(" ",menu.Items.Cast<UIElement>().Where(entry=>entry.Visibility==Visibility.Visible).Select(entry=>entry is MenuItem row?(string)row.Header:"-"));
        var menu=new ContextMenu{Items={new Separator(),Row("a",false),new Separator(),Row("b"),new Separator(),new Separator(),Row("c",false),new Separator(),Row("d"),Row("e"),new Separator(),Row("f",false),new Separator()}};
        ViewportPane.TidySeparators(menu);
        Assert.Equal("b - d e",Shown(menu));
        // Rows shown again: their separators come back.
        foreach(var row in menu.Items.OfType<MenuItem>())row.Visibility=Visibility.Visible;
        ViewportPane.TidySeparators(menu);
        Assert.Equal("a - b - c - d e - f",Shown(menu));
        // Nothing shown: no line alone.
        foreach(var row in menu.Items.OfType<MenuItem>())row.Visibility=Visibility.Collapsed;
        ViewportPane.TidySeparators(menu);
        Assert.Equal("",Shown(menu));
        return Task.CompletedTask;
    });
}
