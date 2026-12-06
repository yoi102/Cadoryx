using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Settings;
using Material.Icons;
using Xunit;
using RadialVisual=Cadoryx.Ava.Controls.CadoryxRadialMenuPopup.RadialVisual;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>The radial menu of the 3D view: its eight sectors, the sector under the pointer, its pages and its icons.</summary>
public sealed class RadialMenuTests
{
    private static Point At(int sector,double radius)
    {
        double angle=-Math.PI/2+sector*Math.PI/4;
        return new(RadialVisual.Mid.X+radius*Math.Cos(angle),RadialVisual.Mid.Y+radius*Math.Sin(angle));
    }

    [Fact]
    public void TheSectorUnderThePointerCountsClockwiseFromStraightUp()
    {
        Assert.Equal(new Point(148,148),RadialVisual.Mid);
        // The middle circle selects nothing.
        Assert.Equal(-1,RadialVisual.SectorAt(RadialVisual.Mid));
        Assert.Equal(-1,RadialVisual.SectorAt(At(0,RadialVisual.Inner-1)));
        for(int sector=0;sector<8;sector++)
        {
            Assert.Equal(sector,RadialVisual.SectorAt(At(sector,RadialVisual.Inner+1)));
            Assert.Equal(sector,RadialVisual.SectorAt(At(sector,RadialVisual.IconRadius)));
            // Beyond the ring the direction still counts, as the pointer may leave the ring while the key is held.
            Assert.Equal(sector,RadialVisual.SectorAt(At(sector,400)));
            // Each sector is centred on its direction: 22 degrees either side are still in it, 23 are in the next.
            double Angle(double degrees)=>-Math.PI/2+sector*Math.PI/4+degrees*Math.PI/180;
            Point PointAt(double degrees)=>new(148+100*Math.Cos(Angle(degrees)),148+100*Math.Sin(Angle(degrees)));
            Assert.Equal(sector,RadialVisual.SectorAt(PointAt(22)));Assert.Equal(sector,RadialVisual.SectorAt(PointAt(-22)));
            Assert.Equal((sector+1)%8,RadialVisual.SectorAt(PointAt(23)));Assert.Equal((sector+7)%8,RadialVisual.SectorAt(PointAt(-23)));
        }
        // The icons stand in the middle of their sectors, on the circle between the two rings.
        Assert.Equal(new Point(148,148-91),RadialVisual.IconCenter(0),new PointComparer());
        Assert.Equal(new Point(148+91,148),RadialVisual.IconCenter(2),new PointComparer());
        Assert.Equal(new Point(148,148+91),RadialVisual.IconCenter(4),new PointComparer());
    }
    private sealed class PointComparer : IEqualityComparer<Point>
    {
        public bool Equals(Point a,Point b)=>Math.Abs(a.X-b.X)<1e-9&&Math.Abs(a.Y-b.Y)<1e-9;
        public int GetHashCode(Point point)=>0;
    }

    [AvaloniaFact]
    public void TheSelectedSectorNamesItsActionAndEmptySectorsShowNoIcon()
    {
        var visual=new RadialVisual();
        CadoryxRadialAction[] actions=[CadoryxRadialAction.Fit,CadoryxRadialAction.Top,CadoryxRadialAction.None,CadoryxRadialAction.Undo];
        visual.SetActions(actions);
        // The rest of the eight are empty.
        Assert.True(visual.Icon(0).IsVisible);Assert.False(visual.Icon(2).IsVisible);Assert.False(visual.Icon(7).IsVisible);
        Assert.Equal(MaterialIconKind.FitToScreen,visual.Icon(0).Kind);Assert.Equal(MaterialIconKind.Undo,visual.Icon(3).Kind);
        Assert.Equal(CadoryxRadialAction.None,visual.SelectedAction);Assert.Equal("",visual.CenterText);
        visual.UpdatePointer(At(1,RadialVisual.IconRadius));
        Assert.Equal(1,visual.SelectedSector);Assert.Equal(CadoryxRadialAction.Top,visual.SelectedAction);
        Assert.Equal(RadialMenuApplicationSettingsViewModel.Name(CadoryxRadialAction.Top),visual.CenterText);
        // An empty sector selects no action.
        visual.UpdatePointer(At(5,RadialVisual.IconRadius));
        Assert.Equal(CadoryxRadialAction.None,visual.SelectedAction);
        visual.UpdatePointer(RadialVisual.Mid);Assert.Equal(-1,visual.SelectedSector);
        // The pages under the ring: the current one stands out.
        visual.SetPage(2);Assert.Equal(2,visual.Page);
        Assert.NotEqual(((Avalonia.Media.ISolidColorBrush)visual.PageMarker(2).Background!).Color,((Avalonia.Media.ISolidColorBrush)visual.PageMarker(0).Background!).Color);
        Assert.Throws<ArgumentOutOfRangeException>(()=>visual.SetPage(4));
    }

    [Fact]
    public void EveryActionHasAnIconOfItsOwn()
    {
        var actions=Enum.GetValues<CadoryxRadialAction>().Where(a=>a!=CadoryxRadialAction.None).ToArray();
        var kinds=actions.Select(CadoryxRadialActionIcon.KindFor).ToArray();
        Assert.Equal(kinds.Length,kinds.Distinct().Count());
        Assert.DoesNotContain(MaterialIconKind.CircleOutline,kinds);
        Assert.Equal(MaterialIconKind.CircleOutline,CadoryxRadialActionIcon.KindFor(CadoryxRadialAction.None));
    }

    [AvaloniaFact]
    public void TheActionIconFollowsItsActionAndShowsAnEmptySlotFaint()
    {
        var icon=new CadoryxRadialActionIcon();
        var shown=Assert.IsType<Material.Icons.Avalonia.MaterialIcon>(icon.Content);
        Assert.Equal(MaterialIconKind.CircleOutline,shown.Kind);Assert.Equal(0.35,shown.Opacity);
        icon.Action=CadoryxRadialAction.Save;
        shown=Assert.IsType<Material.Icons.Avalonia.MaterialIcon>(icon.Content);
        Assert.Equal(MaterialIconKind.ContentSaveOutline,shown.Kind);Assert.Equal(1,shown.Opacity);
    }

    [AvaloniaFact]
    public void ThePopupOpensCentredOnItsPointAndCompletesWithTheSectorUnderThePointer()
    {
        var target=new Border{Width=600,Height=500};
        var window=new Window{Width=600,Height=500,Content=target};window.Show();
        using var menu=new CadoryxRadialMenuPopup();
        try
        {
            Dispatcher.UIThread.RunJobs();
            menu.Show(target,new Point(300,250),[CadoryxRadialAction.Fit,CadoryxRadialAction.Top,CadoryxRadialAction.Front],(int)CadoryxRadialPage.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.True(menu.IsOpen);Assert.Equal(1,menu.Page);
            // The centre is where the menu was asked to open.
            var expected=target.PointToScreen(new Point(300,250));
            Assert.True(Math.Abs(menu.ScreenCenter.X-expected.X)<=1&&Math.Abs(menu.ScreenCenter.Y-expected.Y)<=1,$"{menu.ScreenCenter} for {expected}");
            menu.CenterAtScreen(menu.ScreenCenter);
            // Another page keeps it open with its actions.
            menu.SetPage(3,[CadoryxRadialAction.Undo,CadoryxRadialAction.Redo]);
            Assert.Equal(3,menu.Page);Assert.True(menu.IsOpen);
            var right=new Point(menu.ScreenCenter.X+91,menu.ScreenCenter.Y);
            menu.Update(new Point(menu.ScreenCenter.X,menu.ScreenCenter.Y-91));
            Assert.Equal(CadoryxRadialAction.Undo,menu.SelectedAction);
            // Completing at the right selects the third sector, empty on this page: no action, and the menu closes.
            Assert.Equal(CadoryxRadialAction.None,menu.Complete(right));
            Assert.False(menu.IsOpen);
            Assert.Equal(CadoryxRadialAction.None,menu.Complete(right));
        }
        finally{window.Close();}
    }
}
