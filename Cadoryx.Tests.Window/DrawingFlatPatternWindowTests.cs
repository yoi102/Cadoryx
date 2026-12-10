using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.wpf.Services.Dialogs;
using Cadoryx.wpf.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, as Cadoryx.Tests.Avalonia's FlatPatternWindowTests): the flat-pattern view in
/// the drawing window — chosen by its kind and body, placed with a click, turned, flipped, given its overall size, a bend table and a size
/// picked on two bend lines, and stale with the reason when its feature is suppressed — and the flat DXF from the File menu and from the
/// body's right-click menu in the view of the main window.
/// </summary>
public sealed partial class EditorWindowTests
{
    /// <summary>A 100 × 60 tray, 2 mm thick, inner radius 1, K 0.44, its far wall bent down, with a Ø10 hole at (20, 30).</summary>
    private static SheetMetalRecipe FlatTray=>new([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.44,
        [..Enumerable.Range(0,4).Select(i=>new SheetMetalFlange(i,20,90,i==2?SheetMetalBendDirection.Down:SheetMetalBendDirection.Up))],
        RigidTransform3d.Identity){RoundCutouts=[new(new(20,30),5)]};
    private static readonly double FlatAllowance=Math.PI/2*(1+.44*2);
    private static readonly BoxRecipe AsideBlock=new(20,20,20,RigidTransform3d.Translate(200,0,0));

    /// <summary>The file dialogs of the application, except that the flat DXF is saved where the test says.</summary>
    public class FlatDxfDialogs:DispatchProxy
    {
        internal ICadFileDialogs Inner {get;set;}=null!;
        internal string? Path {get;set;}
        internal int Asked {get;private set;}
        protected override object? Invoke(MethodInfo? method,object?[]? args)
        {
            if(method!.Name==nameof(ICadFileDialogs.SaveFlatPatternDxf)){Asked++;return Path;}
            try{return method.Invoke(Inner,args);}
            catch(TargetInvocationException error) when(error.InnerException is not null){throw error.InnerException;}
        }
    }
    /// <summary>The written DXF read back: its outline's size, its round hole and its up and down bend lines.</summary>
    private static void AssertTrayDxf(string path)
    {
        ACadSharp.CadDocument read;using(var stream=File.OpenRead(path))read=DxfReader.Read(stream);
        var entities=read.Entities.ToArray();
        var ends=entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer).SelectMany(l=>new[]{l.StartPoint,l.EndPoint}).ToArray();
        Assert.Equal(100+2*(20+FlatAllowance),ends.Max(p=>p.X)-ends.Min(p=>p.X),9);Assert.Equal(60+2*(20+FlatAllowance),ends.Max(p=>p.Y)-ends.Min(p=>p.Y),9);
        Assert.Equal(5,Assert.Single(entities.OfType<Circle>().Where(c=>c is not Arc)).Radius,9);
        Assert.Equal(3,entities.OfType<Line>().Count(l=>l.Layer.Name==SheetMetalFlatDxf.BendUpLayer));
        Assert.Single(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.BendDownLayer));
        Assert.Contains(entities.OfType<TextEntity>(),t=>t.Value=="UP 90° R1");
    }

    [Fact]
    public Task AFlatPatternViewIsPlacedTurnedSizedAndGivenABendTable()=>Show(async ()=>
    {
        var d=await Document((FlatTray,"Tray"),(AsideBlock,"Block"));return(new TechnicalDrawingWindow(d),d);
    },async (window,document)=>
    {
        var drawing=(TechnicalDrawingWindow)window;var status=Find<TextBlock>(window,"Status");
        TechnicalDrawingSheet Sheet()=>OnlySheet(document);
        var options=Find<Expander>(window,"FlatPatternOptions");var bodies=Find<ComboBox>(window,"FlatBodyChoice");
        var turnLeft=Find<Button>(window,"FlatTurnLeftButton");var flip=Find<Button>(window,"FlatFlipButton");var overall=Find<Button>(window,"FlatOverallSizeButton");
        var create=Find<Button>(window,"CreateBendTableButton");var delete=Find<Button>(window,"DeleteBendTableButton");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        Assert.Equal(Visibility.Collapsed,options.Visibility);
        // The kind "Flat pattern" shows its options; only the sheet-metal body is offered.
        var kinds=Find<ComboBox>(window,"KindChoice");
        kinds.SelectedItem=kinds.Items.Cast<object>().Single(i=>Equals(i.GetType().GetProperty("Kind")!.GetValue(i),DrawingViewKind.FlatPattern));
        await HiddenDesktop.Settle();
        Assert.Equal(Visibility.Visible,options.Visibility);Assert.Equal(Strings.DrawingViewFlatPattern,options.Header);
        Assert.Equal(new[]{"Tray"},bodies.Items.OfType<DrawingFlatPatternUi.BodyItem>().Select(i=>i.Name));
        Assert.Equal("DrawingFlatBody",AutomationProperties.GetAutomationId(bodies));
        Assert.False(turnLeft.IsEnabled);Assert.False(create.IsEnabled);
        // Placed with a click; it is the sheet's only view.
        Find<TextBox>(window,"ViewScale").Text="1:2";
        await Press(Find<Button>(window,"AddViewButton"));await ClickPaper(window,new(140,100));
        await Until(()=>Sheet().Views.Length==1,()=>status.Text);await HiddenDesktop.Settle(100);
        var view=Sheet().Views[0];
        Assert.Equal((DrawingViewKind.FlatPattern,.5,new Point2d(140,100)),(view.Kind,view.Scale,view.CenterMm));Assert.Null(view.StaleReason);
        Assert.Equal(3,view.Strokes.Count(s=>s.Kind==DrawingLineKind.BendUp));
        Find<ListBox>(window,"ViewList").SelectedIndex=0;await HiddenDesktop.Settle();
        Assert.True(turnLeft.IsEnabled&&flip.IsEnabled&&overall.IsEnabled&&create.IsEnabled);Assert.False(delete.IsEnabled);
        // Turned a quarter and flipped.
        await Press(turnLeft);await Until(()=>Sheet().Views[0].FlatOrientation==new FlatPatternOrientation(1,false),()=>status.Text);
        await Press(flip);await Until(()=>Sheet().Views[0].FlatOrientation==new FlatPatternOrientation(3,true),()=>status.Text);
        Assert.Equal(3,Sheet().Views[0].Strokes.Count(s=>s.Kind==DrawingLineKind.BendDown));
        // The overall size of the blank.
        await Press(overall);await Until(()=>Sheet().FlatSizes.Length==2,()=>status.Text);
        Assert.Equal(60+2*(20+FlatAllowance),Sheet().FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).Value,9);
        // The bend table: placed, moved by its field, deleted.
        Find<TextBox>(window,"BendTableName").Text="Bends";var x=Find<TextBox>(window,"BendTableX");x.Text="25";Find<TextBox>(window,"BendTableY").Text="30";
        await HiddenDesktop.Settle();
        await Press(create);await Until(()=>Sheet().BendTables.Length==1,()=>status.Text);await HiddenDesktop.Settle();
        Assert.Equal(("Bends",new Point2d(25,30)),(Sheet().BendTables[0].Name,Sheet().BendTables[0].PositionMm));
        Assert.True(delete.IsEnabled);Assert.False(create.IsEnabled);
        x.Text="40";await drawing.CommitAsync(x);
        await Until(()=>Sheet().BendTables[0].PositionMm.X==40,()=>status.Text);await HiddenDesktop.Settle();
        await Press(delete);await Until(()=>Sheet().BendTables.IsEmpty,()=>status.Text);await HiddenDesktop.Settle();
        // A size picked on the sheet: the two long walls' bend lines, then the place of its text. They are the base plus BA apart.
        Find<ComboBox>(window,"MeasureChoice").SelectedIndex=(int)DrawingMeasureKind.Length;await HiddenDesktop.Settle();
        view=Sheet().Views[0];var shown=SheetMetalFlatViews.Shown(view)!;var map=DrawingViewMap.Create(view)!;
        Point2d Middle(FlatPatternBend bend)=>map.ToPage(new((bend.Start.X+bend.End.X)/2,(bend.Start.Y+bend.End.Y)/2));
        await Press(Find<Button>(window,"AddDimensionButton"));
        await ClickPaper(window,Middle(shown.Bends[0]));await HiddenDesktop.Settle();
        await ClickPaper(window,Middle(shown.Bends[2]));await HiddenDesktop.Settle();
        await ClickPaper(window,new(60,40));
        await Until(()=>Sheet().FlatSizes.Length==3,()=>status.Text);
        Assert.Equal(60+FlatAllowance,Sheet().FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.Length).Value,9);
        // Suppressed, the view keeps its last blank and the window says why, in the language of the interface.
        var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalRecipe).Id;
        await document.Session.ExecuteAsync(new SetFeatureSuppressionCommand(feature,true));
        await Until(()=>Sheet().Views[0].StaleReason is not null,()=>status.Text);await HiddenDesktop.Settle(100);
        Assert.Equal(DrawingStaleText.Of(Sheet().Views[0].StaleReason!),status.Text);
        Assert.False(overall.IsEnabled);
        await document.Session.ExecuteAsync(new SetFeatureSuppressionCommand(feature,false));
        await Until(()=>Sheet().Views[0].StaleReason is null,()=>status.Text);
        Assert.All(Sheet().FlatSizes,s=>Assert.Null(s.StaleReason));
    });

    [ViewportFact]
    public Task TheFlatDxfIsWrittenFromTheFileMenuAndFromTheBodysMenuInTheView()
    {
        var files=DispatchProxy.Create<ICadFileDialogs,FlatDxfDialogs>();var proxy=(FlatDxfDialogs)(object)files;
        return InMainWindow(settings=>settings.General.CultureLcid=1033,async (window,main,_)=>
        {
            var document=main.ActiveDocument!;
            await document.Session.ExecuteAsync(new AddBodyCommand(FlatTray,"Tray"));await document.Session.ExecuteAsync(new AddBodyCommand(AsideBlock,"Block"));
            await Until(()=>document.Scene.Items.Length==2);await HiddenDesktop.Settle(200);
            BodyId Body(string name)=>document.Session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id;
            async Task Select(BodyId body)
            {
                var item=document.Scene.Items.Single(i=>i.BodyId==body);
                document.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(100);
            }
            var item=Logical(window).OfType<MenuItem>().Single(m=>AutomationProperties.GetAutomationId(m)=="FileExportFlatPatternDxf");
            Assert.Same(main.ExportFlatPatternDxfCommand,item.Command);
            // Nothing selected: the document's one sheet-metal body is written, 1:1 in millimetres.
            var folder=Directory.CreateTempSubdirectory("cadoryx-flat-dxf-").FullName;
            try
            {
                string path=System.IO.Path.Combine(folder,"tray.dxf");proxy.Path=path;
                item.Command.Execute(null);
                await Until(()=>main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"tray.dxf"),()=>main.StatusText);
                Assert.Equal(1,proxy.Asked);AssertTrayDxf(path);
                // The block selected: it is not sheet metal, so the view's menu does not offer it and the File menu writes nothing.
                var pane=Tree(window).OfType<ViewportPane>().First();
                MenuItem Row()=>pane.ReviewMenu.Items.OfType<MenuItem>().Single(row=>Equals(row.Tag,"FlatPatternDxf"));
                await Select(Body("Block"));pane.ArrangeReviewMenu(default);
                Assert.Equal(Visibility.Collapsed,Row().Visibility);
                item.Command.Execute(null);await HiddenDesktop.Settle(100);Assert.Equal(1,proxy.Asked);
                // The tray selected: its right-click menu writes it.
                await Select(Body("Tray"));pane.ArrangeReviewMenu(default);
                Assert.True(Row().Visibility==Visibility.Visible&&Row().IsEnabled);Assert.Equal("ViewportFlatPatternDxf",AutomationProperties.GetAutomationId(Row()));
                string again=System.IO.Path.Combine(folder,"from-menu.dxf");proxy.Path=again;
                Row().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Until(()=>File.Exists(again)&&main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"from-menu.dxf"),()=>main.StatusText);
                Assert.Equal(2,proxy.Asked);AssertTrayDxf(again);
                // The model tree's rows: only the tray's right-click menu offers its flat DXF.
                var tree=main.ModelTree;
                IEnumerable<Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel> Rows(IEnumerable<Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel> rows)
                {foreach(var row in rows){yield return row;foreach(var child in Rows(row.Children))yield return child;}}
                for(bool opened=true;opened;){opened=false;foreach(var row in Rows(tree.Items).ToList())if(!row.IsExpanded&&row.Children.Count>0){row.IsExpanded=true;opened=true;}}
                var bodyRows=Rows(tree.Items).Where(r=>r.Target is not null).ToArray();
                Assert.True(tree.IsSheetMetalRow(bodyRows.Single(r=>r.Name=="Tray")));Assert.False(tree.IsSheetMetalRow(bodyRows.Single(r=>r.Name=="Block")));
                // Their right-click menus: the tray's offers the flat DXF as well and writes it, the block's does not.
                async Task<ContextMenu> RowMenu(string name)
                {
                    TreeViewItem? row=null;
                    await Until(()=>{foreach(var r in Tree(window).OfType<TreeViewItem>())r.IsExpanded=true;
                        return(row=Tree(window).OfType<TreeViewItem>().FirstOrDefault(r=>r.DataContext is Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel{Target:not null} m&&m.Name==name)) is not null;});
                    var inside=Tree(row!).OfType<TextBlock>().First(t=>t.Text==name);
                    var opening=(ContextMenuEventArgs)typeof(ContextMenuEventArgs).GetConstructor(BindingFlags.NonPublic|BindingFlags.Instance,[typeof(object),typeof(bool)])!.Invoke([inside,true]);
                    opening.RoutedEvent=FrameworkElement.ContextMenuOpeningEvent;inside.RaiseEvent(opening);await HiddenDesktop.Settle(50);
                    return Assert.IsType<ContextMenu>(row!.ContextMenu);
                }
                Assert.DoesNotContain((await RowMenu("Block")).Items.OfType<MenuItem>(),m=>Equals(m.Header,Strings.ExportFlatPatternDxf));
                string fromTree=System.IO.Path.Combine(folder,"from-tree.dxf");proxy.Path=fromTree;
                (await RowMenu("Tray")).Items.OfType<MenuItem>().Single(m=>Equals(m.Header,Strings.ExportFlatPatternDxf)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Until(()=>File.Exists(fromTree)&&main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"from-tree.dxf"),()=>main.StatusText);
                Assert.Equal(3,proxy.Asked);AssertTrayDxf(fromTree);
                // Cancelled: nothing is written.
                proxy.Path=null;item.Command.Execute(null);await HiddenDesktop.Settle(100);Assert.Equal(4,proxy.Asked);
            }
            finally{Directory.Delete(folder,true);}
        },services=>services.AddSingleton(provider=>{proxy.Inner=ActivatorUtilities.CreateInstance<CadFileDialogs>(provider);return files;}));
    }
}
