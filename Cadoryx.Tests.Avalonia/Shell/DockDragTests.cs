using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using AvalonDock.Core;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Application;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// Moving a side panel to another zone by dragging it, as the WPF interface's AvalonDock does (ToggleDockButtonBar's drag overlay): a
/// panel's side button or its header, dragged further than a click moves, starts the drag; dropped on a section of a side strip or on a
/// half of an open column or of the bottom row, the panel moves there and opens, and the layout file keeps it. The headless platform has
/// no drag source: the start of the drag is seen on the host, and the drag over the window and the drop are raised on the window as the
/// system raises them, at the zones' places.
/// </summary>
public sealed class DockDragTests
{
    private static readonly DockZone[] Zones=[DockZone.LeftTop,DockZone.LeftBottom,DockZone.RightTop,DockZone.RightBottom,DockZone.BottomLeft,DockZone.BottomRight];

    private static IToolbox Toolbox(MainWindowViewModel main,string id)=>main.LayoutService.Anchorables.OfType<IToolbox>().Single(t=>t.Id==id);
    private static ToggleButton SideButton(Window window,string id)=>
        Ui.All<ToggleButton>(window).Single(b=>AutomationProperties.GetAutomationId(b)=="ToggleDockButton_"+id);
    private static Point Center(Control control,Visual to)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),to)!.Value;
    /// <summary>A point of the host (where its drop zones are) in its window, where the system's drag events come.</summary>
    private static Point InWindow(ToggleDockHost dock,Point point)=>dock.TranslatePoint(point,TopLevel.GetTopLevel(dock)!)!.Value;

    /// <summary>Presses on <paramref name="at"/>, moves the pointer 10 px with the button down and lets go: the host starts a drag of the panel.</summary>
    private static IToolbox? PressAndMove(Window window,ToggleDockHost dock,Point at)
    {
        IToolbox? started=null;
        void OnStarted(object? sender,IToolbox toolbox)=>started=toolbox;
        dock.DragStarted+=OnStarted;
        try
        {
            window.MouseMove(at,RawInputModifiers.None);
            window.MouseDown(at,MouseButton.Left,RawInputModifiers.None);
            // Less than the least drag distance is still a click.
            window.MouseMove(at+new Point(2,1),RawInputModifiers.LeftMouseButton);
            Assert.Null(started);
            window.MouseMove(at+new Point(10,4),RawInputModifiers.LeftMouseButton);
            window.MouseUp(at+new Point(10,4),MouseButton.Left,RawInputModifiers.None);
            Ui.Settle(window);
        }
        finally{dock.DragStarted-=OnStarted;}
        return started;
    }
    /// <summary>The system's drag of <paramref name="toolbox"/> over the window to <paramref name="at"/>, checked while it hovers, and its drop.</summary>
    private static void DragOnto(Window window,ToggleDockHost dock,IToolbox toolbox,Point at,DockZone zone,bool onPanel)
    {
        DataTransfer Transfer(){var transfer=new DataTransfer();transfer.Add(DataTransferItem.Create(ToggleDockHost.DragFormat,toolbox));return transfer;}
        window.DragDrop(at,RawDragEventType.DragEnter,Transfer(),DragDropEffects.Move,RawInputModifiers.None);
        window.DragDrop(at,RawDragEventType.DragOver,Transfer(),DragDropEffects.Move,RawInputModifiers.None);
        // The zones are shown, the one under the pointer more strongly; a strip's section only while the panel is over it.
        Assert.True(dock.ShowsDropZones);
        Assert.Equal(zone,dock.HoveredTarget?.Zone);Assert.Equal(onPanel,dock.HoveredTarget?.OnPanel);
        var shown=dock.DropLayer.Children.OfType<Border>().Where(b=>b.IsVisible).Select(AutomationProperties.GetAutomationId).ToArray();
        Assert.Contains($"ToggleDockDropZone_{zone}_{(onPanel?"Panel":"Strip")}",shown);
        Assert.DoesNotContain(shown,id=>id is not null&&id.EndsWith("_Strip",StringComparison.Ordinal)&&id!=$"ToggleDockDropZone_{zone}_Strip");
        window.DragDrop(at,RawDragEventType.Drop,Transfer(),DragDropEffects.Move,RawInputModifiers.None);
        Ui.Settle(window);
        Assert.False(dock.ShowsDropZones);
    }
    /// <summary>The frame of a zone's panel: the parent of the header's panel.</summary>
    private static Control Frame(ToggleDockHost dock,DockZone zone)=>Assert.IsType<Border>(dock.Header(zone).Parent?.Parent);
    private static ToggleDockHost.DropTarget Target(ToggleDockHost dock,DockZone zone,bool onPanel)=>
        Assert.Single(dock.DropTargets(),t=>t.Zone==zone&&t.OnPanel==onPanel);

    [AvaloniaFact]
    public async Task ASideButtonDraggedOntoEachZoneOfTheStripsMovesItsPanelThereAndTheLayoutKeepsIt()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Ui.Settle(window);
                var dock=window.Dock;
                var messages=Toolbox(main,"toolbox.messages");
                Assert.Equal(DockZone.BottomLeft,messages.Zone);Assert.False(messages.IsOpen);
                // Every strip has its three sections, one above the other, inside the strip.
                var strips=dock.DropTargets().Where(t=>!t.OnPanel).ToArray();
                Assert.Equal(Zones.Order(),strips.Select(t=>t.Zone).Order());
                foreach(var side in new[]{strips.Where(t=>t.Zone is DockZone.LeftTop or DockZone.LeftBottom or DockZone.BottomLeft),strips.Where(t=>t.Zone is DockZone.RightTop or DockZone.RightBottom or DockZone.BottomRight)})
                {
                    var sections=side.OrderBy(t=>t.Rect.Top).ToArray();
                    Assert.Equal(3,sections.Length);
                    Assert.Equal(sections[0].Rect.Bottom,sections[1].Rect.Top,3);Assert.Equal(sections[1].Rect.Bottom,sections[2].Rect.Top,3);
                    Assert.All(sections,s=>Assert.True(s.Rect.Height>=dock.ButtonSize));
                }
                foreach(var zone in new[]{DockZone.RightTop,DockZone.LeftBottom,DockZone.BottomRight,DockZone.LeftTop,DockZone.RightBottom,DockZone.BottomLeft})
                {
                    bool wasOpen=messages.IsOpen;
                    var button=SideButton(window,"toolbox.messages");
                    Assert.Same(messages,PressAndMove(window,dock,Center(button,window)));
                    // The release that ended the drag was no click: the panel is as it was.
                    Assert.Equal(wasOpen,messages.IsOpen);
                    Assert.False(dock.ShowsDropZones);
                    var target=Target(dock,zone,onPanel:false);
                    DragOnto(window,dock,messages,InWindow(dock,target.Rect.Center),zone,onPanel:false);
                    Assert.Equal(zone,messages.Zone);Assert.True(messages.IsOpen);
                    // One panel per zone, and the button is on the zone's part of the strip.
                    Assert.Single(main.LayoutService.Anchorables.OfType<IToolbox>(),t=>t.Zone==zone&&t.IsOpen);
                    var moved=SideButton(window,"toolbox.messages");
                    Assert.True(moved.IsChecked);
                    Assert.Equal("ToggleDockBar_"+zone,AutomationProperties.GetAutomationId(Assert.IsAssignableFrom<Control>(moved.Parent)));
                }
                // A click without a move still opens and closes the panel.
                ShellUi.Click(window,SideButton(window,"toolbox.messages"));
                Assert.False(messages.IsOpen);
                ShellUi.Click(window,SideButton(window,"toolbox.messages"));
                Assert.True(messages.IsOpen);
                // The right-click menu still moves it too.
                var menu=SideButton(window,"toolbox.messages").ContextMenu!;
                Assert.Equal(7,menu.Items.OfType<MenuItem>().Count());
                // The layout file keeps the zone the panel was dragged to.
                var store=services.GetRequiredService<ToolboxLayoutStore>();
                await Ui.Until(()=>store.Load() is {} saved&&saved.Zones.GetValueOrDefault("toolbox.messages")==nameof(DockZone.BottomLeft)&&saved.Open.GetValueOrDefault("toolbox.messages"),
                    ()=>string.Join(", ",store.Load()?.Zones.Select(z=>z.Key+"="+z.Value)??[]));
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task APanelsHeaderDraggedOntoEachZoneOfTheOpenColumnsMovesItThereAndANewWindowRestoresIt()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Ui.Settle(window);
                var dock=window.Dock;
                // A panel open in every zone: both columns and the bottom row show both their zones.
                string[] ids=["toolbox.model-tree","toolbox.properties","toolbox.review","toolbox.ai-assistant","toolbox.command-line","toolbox.messages"];
                var all=main.LayoutService.Anchorables.OfType<IToolbox>().ToArray();
                // The bill of materials (2026-12-09) stays closed in its own place, the top of the right column.
                Assert.Equal(ids.Append("toolbox.bom").Order(),all.Select(t=>t.Id).Order());
                for(int i=0;i<Zones.Length;i++){dock.MoveTo(Toolbox(main,ids[i]),Zones[i]);Toolbox(main,ids[i]).IsOpen=true;}
                Ui.Settle(window);
                Assert.All(Zones,zone=>Assert.Single(all,t=>t.Zone==zone&&t.IsOpen));
                var panels=dock.DropTargets().Where(t=>t.OnPanel).ToArray();
                Assert.Equal(Zones.Order(),panels.Select(t=>t.Zone).Order());
                // Each half is the open panel of its zone: the split is the splitter between the two.
                foreach(var zone in Zones)
                {
                    var frame=Frame(dock,zone);
                    Assert.Equal(ids[Array.IndexOf(Zones,zone)],AutomationProperties.GetAutomationId(frame));
                    var place=frame.TranslatePoint(default,dock)!.Value;
                    var rect=Target(dock,zone,onPanel:true).Rect;
                    Assert.True(rect.Contains(new Rect(place,frame.Bounds.Size).Center),$"{zone}: {rect} does not hold the panel at {place}");
                }

                var tree=Toolbox(main,"toolbox.model-tree");
                foreach(var zone in new[]{DockZone.RightBottom,DockZone.BottomRight,DockZone.LeftTop,DockZone.BottomLeft,DockZone.RightTop,DockZone.LeftBottom})
                {
                    var from=tree.Zone;
                    var header=dock.Header(from);
                    Assert.True(header.IsEffectivelyVisible);
                    // Pressed on its title, not on its close button.
                    var at=header.TranslatePoint(new Point(24,header.Bounds.Height/2),window)!.Value;
                    Assert.Same(tree,PressAndMove(window,dock,at));
                    Assert.True(tree.IsOpen);Assert.Equal(from,tree.Zone);
                    var target=Target(dock,zone,onPanel:true);
                    DragOnto(window,dock,tree,InWindow(dock,target.Rect.Center),zone,onPanel:true);
                    Assert.Equal(zone,tree.Zone);Assert.True(tree.IsOpen);
                    Assert.Single(all,t=>t.Zone==zone&&t.IsOpen);
                    Assert.True(Frame(dock,zone).IsEffectivelyVisible);
                    Assert.Equal("toolbox.model-tree",AutomationProperties.GetAutomationId(Frame(dock,zone)));
                }
                // Dropped on the documents, or on its own zone, the panel stays where it is.
                var documents=window.DocumentTabs;
                DragNowhere(window,dock,tree,Center(documents,window));
                Assert.Equal(DockZone.LeftBottom,tree.Zone);
                var store=services.GetRequiredService<ToolboxLayoutStore>();
                await Ui.Until(()=>store.Load()?.Zones.GetValueOrDefault("toolbox.model-tree")==nameof(DockZone.LeftBottom));
            }
            finally{window.CloseAfterSmoke();}
        }
        // The next start puts the panel where it was dragged.
        var (services2,window2,main2)=MainWindowTests.Open();
        await using(services2)
        {
            try
            {
                Assert.Equal(DockZone.LeftBottom,Toolbox(main2,"toolbox.model-tree").Zone);
                Assert.True(Toolbox(main2,"toolbox.model-tree").IsOpen);
                Assert.Equal(DockZone.BottomRight,Toolbox(main2,"toolbox.messages").Zone);
            }
            finally{window2.CloseAfterSmoke();}
        }
    }
    private static void DragNowhere(Window window,ToggleDockHost dock,IToolbox toolbox,Point at)
    {
        var transfer=new DataTransfer();transfer.Add(DataTransferItem.Create(ToggleDockHost.DragFormat,toolbox));
        window.DragDrop(at,RawDragEventType.DragEnter,transfer,DragDropEffects.Move,RawInputModifiers.None);
        window.DragDrop(at,RawDragEventType.DragOver,transfer,DragDropEffects.Move,RawInputModifiers.None);
        Assert.Null(dock.HoveredTarget);
        window.DragDrop(at,RawDragEventType.Drop,transfer,DragDropEffects.Move,RawInputModifiers.None);
        Ui.Settle(window);
        Assert.False(dock.ShowsDropZones);
    }
}
