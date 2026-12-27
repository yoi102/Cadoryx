using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-16: WPF takes an underscore in a menu item's header for the mark of an access key and leaves it out, so a file named "part_1" was
/// "part1" among the recent files, and so were the feature branches and the bodies of "Select other" (NavigationWindowTests). Avalonia does the
/// same: Cadoryx.Tests.Avalonia/Shell/NameTextTests.cs.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheMenusShowTheUnderscoresOfNames()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        // The characters that are drawn: the text that looks for an access key does not say what it leaves out.
        static string Shown(MenuItem item)
        {
            var drawn=new System.Text.StringBuilder();
            void Read(Drawing? drawing)
            {
                if(drawing is DrawingGroup group)foreach(var part in group.Children)Read(part);
                else if(drawing is GlyphRunDrawing {GlyphRun.Characters:{} characters})drawn.Append([..characters]);
            }
            foreach(var element in Tree(item).OfType<UIElement>().Where(e=>e.IsVisible))Read(VisualTreeHelper.GetDrawing(element));
            return drawn.ToString();
        }
        static string Said(MenuItem item)=>UIElementAutomationPeer.CreatePeerForElement(item).GetName();

        // File > Recent files: the name whole, to the eye and to a screen reader, its path as the tooltip; a click asks for that file.
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-"+Guid.NewGuid().ToString("N"),"支架_1 v_2.cadoryx");main.Recent.Add(path);
        var file=Tree(window).OfType<Menu>().SelectMany(m=>m.Items.OfType<MenuItem>()).Single(m=>m.Items.OfType<MenuItem>().Any(i=>ReferenceEquals(i.ItemsSource,main.Recent.Items)));
        var recent=file.Items.OfType<MenuItem>().Single(i=>ReferenceEquals(i.ItemsSource,main.Recent.Items));
        // (The menu at the top cannot take the mouse on the hidden desktop and closes at once: its entry is opened in a menu that can.)
        file.Items.Remove(recent);var host=new ContextMenu{DataContext=main,PlacementTarget=window,Items={recent}};
        host.IsOpen=true;await HiddenDesktop.Settle(150);recent.IsSubmenuOpen=true;
        MenuItem? entry=null;
        await Until(()=>(entry=recent.ItemContainerGenerator.ContainerFromIndex(0) as MenuItem) is {IsVisible:true}&&Shown(entry).Length>0,()=>"The recent file is not shown.");
        Assert.Equal("支架_1 v_2.cadoryx",Shown(entry!));Assert.Equal("支架_1 v_2.cadoryx",Said(entry!));Assert.Equal(path,entry!.ToolTip);
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await HiddenDesktop.Settle(100);
        Assert.Equal(string.Format(Strings.RecentFileMissingFormat,path),main.StatusText);Assert.Empty(main.Recent.Items);
        host.IsOpen=false;await HiddenDesktop.Settle(50);

        // "Replay a branch after this" in a feature's menu lists the branches by name.
        var session=main.ActiveDocument!.Session;
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
        var small=session.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe {X:5}).Id;
        await session.ExecuteAsync(BodyEditCommands.Scale(session.Snapshot.Bodies.Values.Single(b=>b.Name=="Block").Id,2,new()));
        var branch=FeatureBranch.From(session.Snapshot,session.Snapshot.Features.Values.Single(f=>f.Recipe is ScaleRecipe).Id,"变体_1");
        await session.ExecuteAsync(new SetFeatureBranchCommand(branch.Id,branch));
        TreeViewItem? row=null;
        await Until(()=>{foreach(var r in Tree(window).OfType<TreeViewItem>())r.IsExpanded=true;
            return (row=Tree(window).OfType<TreeViewItem>().FirstOrDefault(r=>r.DataContext is ModelTreeItemViewModel {Feature:{} id}&&id==small)) is not null;},()=>"The feature has no row.");
        var inside=Tree(row!).OfType<TextBlock>().First(t=>t.IsVisible&&t.Text.Length>0);
        var opening=(ContextMenuEventArgs)typeof(ContextMenuEventArgs).GetConstructor(BindingFlags.NonPublic|BindingFlags.Instance,[typeof(object),typeof(bool)])!.Invoke([inside,true]);
        opening.RoutedEvent=FrameworkElement.ContextMenuOpeningEvent;inside.RaiseEvent(opening);
        var menu=row!.ContextMenu!;menu.PlacementTarget=row;menu.IsOpen=true;await HiddenDesktop.Settle(150);
        try
        {
            var replay=menu.Items.OfType<MenuItem>().Single(m=>m.Header as string==Strings.ResourceManager.GetString("ReplayBranchHere",Strings.Culture));
            replay.IsSubmenuOpen=true;await HiddenDesktop.Settle(150);
            var offered=Assert.Single(replay.Items.OfType<MenuItem>());
            Assert.Equal("变体_1",Shown(offered));Assert.Equal("变体_1",Said(offered));
        }
        finally{menu.IsOpen=false;await HiddenDesktop.Settle(50);}
    });
}
