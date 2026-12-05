using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using AvalonDock.Core;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 ("Xaml的要注意绑定错误啊！绑定错误的要修正"): what the static check of the binding paths cannot see is asked of WPF
/// itself. The main window is taken through its states (every ribbon tab, a tool at work, a selection, a pending boolean,
/// the view's menu, every side panel, the start page) while WPF's data binding trace is listened to; it must report no error.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheMainWindowReportsNoBindingErrorInAnyOfItsStates()
    {
        var errors=new Errors();var source=PresentationTraceSources.DataBindingSource;SourceLevels level=default;
        return InMainWindow(settings=>
        {
            settings.General.CultureLcid=2052;
            // From before the window is made: the bindings of the first layout are heard too.
            PresentationTraceSources.Refresh();level=source.Switch.Level;source.Listeners.Add(errors);source.Switch.Level=SourceLevels.Error;
        },async (window,main,provider)=>
        {
            try
            {
                window.Width=1366;window.Height=768;await HiddenDesktop.Settle(400);
                var document=main.ActiveDocument!;
                // Every ribbon tab, so that every button of the ribbon has been made and bound.
                var ribbon=Tree(window).OfType<MainRibbonView>().Single();
                foreach(var tab in Tree(ribbon).OfType<TabItem>().ToArray()){tab.IsSelected=true;await HiddenDesktop.Settle(120);}
                // A tool at work: its values in the Properties panel; typed, previewed and confirmed.
                await main.StartToolCommand.ExecuteAsync("Box");document.CancelViewportConstruction();await HiddenDesktop.Settle(200);
                document.PositionX=0;document.PositionY=0;document.PositionZ=0;document.SizeX=40;document.SizeY=30;document.SizeZ=20;
                await document.PreviewCommand.ExecuteAsync(null);await document.ConfirmCommand.ExecuteAsync(null);
                await Until(()=>!document.IsWorking,()=>document.ToolStatus);await HiddenDesktop.Settle(300);
                foreach(string tool in new[]{"Cylinder","Sphere","Cone","Torus","Wedge","Extrude","Revolve"})
                {await main.StartToolCommand.ExecuteAsync(tool);await HiddenDesktop.Settle(120);}
                document.CancelCommand.Execute(null);await HiddenDesktop.Settle(150);
                // A selection, then the editing of its feature, then a second body and a union waiting to be confirmed.
                var first=Assert.Single(document.Scene.Items);
                document.Selection.Replace([Pick(document,first.BodyId)]);await HiddenDesktop.Settle(300);
                document.EditFeature(document.SelectedBodyFeature!.Value);await HiddenDesktop.Settle(200);document.CancelCommand.Execute(null);await HiddenDesktop.Settle(150);
                await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,20,RigidTransform3d.Translate(30,10,5)),"Second"));
                await Until(()=>document.Scene.Items.Length==2);await HiddenDesktop.Settle(200);
                document.SelectAllBodies();await HiddenDesktop.Settle(200);
                // A union, done at once, and taken back.
                await main.StartBooleanCommand.ExecuteAsync("Fuse");await Until(()=>document.Scene.Items.Length==1&&!document.IsWorking,()=>document.ToolStatus);await HiddenDesktop.Settle(200);
                main.UndoCommand.Execute(null);await Until(()=>document.Scene.Items.Length==2);await HiddenDesktop.Settle(200);
                document.CancelCommand.Execute(null);await HiddenDesktop.Settle(150);
                // The view's menu, opened as a right click opens it.
                var pane=Tree(window).OfType<ViewportPane>().First();var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);
                var (w,h)=Size(host);pane.OpenReviewMenu(host.PointToScreen(new Point(w/2,h/2)));await HiddenDesktop.Settle(250);
                foreach(var item in pane.ReviewMenu.Items.OfType<MenuItem>().Where(m=>m.HasItems)){item.IsSubmenuOpen=true;await HiddenDesktop.Settle(80);item.IsSubmenuOpen=false;}
                pane.ReviewMenu.IsOpen=false;await HiddenDesktop.Settle(100);
                // The ribbon's own menus.
                foreach(var button in Tree(ribbon).OfType<Button>().Where(b=>b.ContextMenu is not null).ToArray())
                {button.ContextMenu!.DataContext=main;button.ContextMenu.PlacementTarget=button;button.ContextMenu.IsOpen=true;await HiddenDesktop.Settle(100);button.ContextMenu.IsOpen=false;}
                // Every side panel, in turn.
                foreach(var panel in new IDockable[]{main.Review,main.Messages,main.AiAssistant,main.CommandLine,main.Properties,main.ModelTree})
                {main.LayoutService.ShowAnchorable(panel);await HiddenDesktop.Settle(250);}
                main.LayoutService.HideAnchorable(main.AiAssistant);main.LayoutService.HideAnchorable(main.Review);await HiddenDesktop.Settle(200);
                // An instance selected: its placement and the assembly relations in the Properties panel.
                document.Selection.Replace([]);document.Selection.SelectOccurrence(first.Path);await HiddenDesktop.Settle(300);
                // No document: the start page.
                using var files=new TestFiles();var storage=(Cadoryx.Kernel.Abstractions.IDocumentStorage)provider.GetService(typeof(Cadoryx.Kernel.Abstractions.IDocumentStorage))!;
                await document.Session.SaveAsync(storage,files.PathFor("saved.cadoryx"));
                Assert.True(await main.CloseAllAsync());await HiddenDesktop.Settle(400);
                Assert.True(main.IsStartPageVisible);
            }
            finally{source.Listeners.Remove(errors);source.Switch.Level=level;}
            Assert.True(errors.Items.Count==0,$"{errors.Items.Count} binding errors:{Environment.NewLine}{string.Join(Environment.NewLine,errors.Items.Distinct().Take(40))}");
        });
    }
}
