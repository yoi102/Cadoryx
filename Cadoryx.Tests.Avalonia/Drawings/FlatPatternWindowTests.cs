using System.Reflection;
using ACadSharp.Entities;
using ACadSharp.IO;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Services;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Drawings;
using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the flat pattern of a sheet-metal body in the real main window — the flat
/// DXF from the File menu and from the body's right-click menu in the view — and the flat-pattern view in the drawing window: chosen by
/// its kind and body, placed with a click, turned, flipped, given its overall size, a bend table and a size picked on two bend lines,
/// and stale with the reason when its feature is suppressed. Cadoryx.Tests.Window's DrawingFlatPatternWindowTests does the same in WPF.
/// </summary>
public sealed class FlatPatternWindowTests
{
    /// <summary>A 100 × 60 tray, 2 mm thick, inner radius 1, K 0.44, its far wall bent down, with a Ø10 hole at (20, 30).</summary>
    internal static SheetMetalRecipe Tray=>new([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.44,
        [..Enumerable.Range(0,4).Select(i=>new SheetMetalFlange(i,20,90,i==2?SheetMetalBendDirection.Down:SheetMetalBendDirection.Up))],
        RigidTransform3d.Identity){RoundCutouts=[new(new(20,30),5)]};
    internal static readonly double Allowance=Math.PI/2*(1+.44*2);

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

    private static (ServiceProvider Services,MainWindow Window,MainWindowViewModel Main,FlatDxfDialogs Files) OpenMain()
    {
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection,Path.Combine(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"recovery"));
        // Drawing views are projected in this process, as DrawingWindowTests says.
        collection.AddSingleton<IGeometryKernel>(_=>new OcctGeometryKernel(new Cadoryx.Kernel.Occt.Workers.IsolatedMetricThreadExecutor(AppComposition.WorkerExecutable),
            null,GuidedDocumentEvidencePolicy.PreferCurrentOccurrences));
        var files=DispatchProxy.Create<ICadFileDialogs,FlatDxfDialogs>();var proxy=(FlatDxfDialogs)(object)files;
        collection.AddSingleton(provider=>{proxy.Inner=ActivatorUtilities.CreateInstance<CadFileDialogs>(provider);return files;});
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return(services,window,(MainWindowViewModel)window.DataContext!,proxy);
    }
    private static async Task Until(Func<bool> done,Func<string>? state=null)
    {
        for(int i=0;i<1500&&!done();i++){Dispatcher.UIThread.RunJobs();await Task.Delay(20);}
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(),"The window did not get there in time: "+state?.Invoke());
    }
    private static async Task Until(Func<bool> done,TechnicalDrawingWindow drawing)
    {
        for(int i=0;i<1500&&!(done()&&!drawing.IsCalculating);i++){Dispatcher.UIThread.RunJobs();await Task.Delay(20);}
        Dispatcher.UIThread.RunJobs();
        Assert.True(done()&&!drawing.IsCalculating,"The drawing window did not get there in time: "+drawing.Status.Text);
    }
    private static void Press(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled,button.Name+" is not enabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    private static async Task<CadDocumentViewModel> NewDocument(MainWindowViewModel main,params (GeometryRecipe Recipe,string Name)[] bodies)
    {
        main.NewCommand.Execute(null);
        await Until(()=>main.ActiveDocument is not null);
        var document=main.ActiveDocument!;
        foreach(var (recipe,name) in bodies)await document.Session.ExecuteAsync(new AddBodyCommand(recipe,name));
        await Until(()=>document.Scene.Items.Length==bodies.Length);
        return document;
    }
    private static BodyId Body(CadDocumentViewModel document,string name)=>document.Session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id;
    private static void Select(CadDocumentViewModel document,BodyId body)
    {
        var item=document.Scene.Items.Single(i=>i.BodyId==body);
        document.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,item.Geometry.Revision)]);Dispatcher.UIThread.RunJobs();
    }
    /// <summary>The written DXF read back: its outline's size, its round hole and its up and down bend lines.</summary>
    private static void AssertTrayDxf(string path)
    {
        ACadSharp.CadDocument read;using(var stream=File.OpenRead(path))read=DxfReader.Read(stream);
        var entities=read.Entities.ToArray();
        var ends=entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer).SelectMany(l=>new[]{l.StartPoint,l.EndPoint}).ToArray();
        Assert.Equal(100+2*(20+Allowance),ends.Max(p=>p.X)-ends.Min(p=>p.X),9);Assert.Equal(60+2*(20+Allowance),ends.Max(p=>p.Y)-ends.Min(p=>p.Y),9);
        Assert.Equal(5,Assert.Single(entities.OfType<Circle>().Where(c=>c is not Arc)).Radius,9);
        Assert.Equal(3,entities.OfType<Line>().Count(l=>l.Layer.Name==SheetMetalFlatDxf.BendUpLayer));
        Assert.Single(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.BendDownLayer));
        Assert.Contains(entities.OfType<TextEntity>(),t=>t.Value=="UP 90° R1");
    }

    [AvaloniaFact]
    public async Task TheFlatDxfIsWrittenFromTheFileMenuAndFromTheBodysMenuInTheView()
    {
        using var data=new TestUserData();
        var (services,window,main,files)=OpenMain();
        try
        {
            var document=await NewDocument(main,(Tray,"Tray"),(new BoxRecipe(20,20,20,RigidTransform3d.Translate(200,0,0)),"Block"));
            var item=window.GetLogicalDescendants().OfType<MenuItem>().Single(m=>AutomationProperties.GetAutomationId(m)=="FileExportFlatPatternDxf");
            Assert.Same(main.ExportFlatPatternDxfCommand,item.Command);Assert.Equal(Strings.ExportFlatPatternDxf,item.Header);
            // Nothing selected: the document's one sheet-metal body is written, 1:1 in millimetres.
            string path=Path.Combine(data.Folder,"tray.dxf");files.Path=path;
            item.Command!.Execute(null);
            await Until(()=>main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"tray.dxf"),()=>main.StatusText);
            Assert.Equal(1,files.Asked);AssertTrayDxf(path);
            // The block selected: it is not sheet metal, so the view's menu does not offer it and the File menu says why.
            var pane=window.GetVisualDescendants().OfType<ViewportPane>().Single(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,document));
            MenuItem Row()=>pane.ReviewMenu.Items.OfType<MenuItem>().Single(row=>Equals(row.Tag,"FlatPatternDxf"));
            Select(document,Body(document,"Block"));pane.ArrangeReviewMenu(default);
            Assert.False(Row().IsVisible);
            item.Command.Execute(null);Dispatcher.UIThread.RunJobs();
            Assert.Equal(1,files.Asked);
            // The tray selected: its right-click menu writes it.
            Select(document,Body(document,"Tray"));pane.ArrangeReviewMenu(default);
            Assert.True(Row().IsVisible&&Row().IsEnabled);Assert.Equal("ViewportFlatPatternDxf",AutomationProperties.GetAutomationId(Row()));
            string again=Path.Combine(data.Folder,"from-menu.dxf");files.Path=again;
            Row().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(()=>File.Exists(again)&&main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"from-menu.dxf"),()=>main.StatusText);
            Assert.Equal(2,files.Asked);AssertTrayDxf(again);
            // The model tree's rows: only the tray's right-click menu offers its flat DXF.
            var tree=main.ModelTree;
            IEnumerable<Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel> Rows(IEnumerable<Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel> rows)
            {foreach(var row in rows){yield return row;foreach(var child in Rows(row.Children))yield return child;}}
            for(bool opened=true;opened;){opened=false;foreach(var row in Rows(tree.Items).ToList())if(!row.IsExpanded&&row.Children.Count>0){row.IsExpanded=true;opened=true;}}
            var bodyRows=Rows(tree.Items).Where(r=>r.Target is not null).ToArray();
            Assert.True(tree.IsSheetMetalRow(bodyRows.Single(r=>r.Name=="Tray")));Assert.False(tree.IsSheetMetalRow(bodyRows.Single(r=>r.Name=="Block")));
            // Their right-click menus: the tray's offers the flat DXF as well and writes it, the block's does not.
            var treeView=window.GetVisualDescendants().OfType<Cadoryx.Ava.Views.Toolboxes.ModelTreeToolboxView>().Single();
            MenuItem[] RowItems(string name){var menu=new ContextMenu();Assert.True(treeView.FillRowMenu(menu,bodyRows.Single(r=>r.Name==name)));return[..menu.Items.OfType<MenuItem>()];}
            Assert.DoesNotContain(RowItems("Block"),m=>Equals(m.Header,Strings.ExportFlatPatternDxf));
            string fromTree=Path.Combine(data.Folder,"from-tree.dxf");files.Path=fromTree;
            RowItems("Tray").Single(m=>Equals(m.Header,Strings.ExportFlatPatternDxf)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(()=>File.Exists(fromTree)&&main.StatusText==string.Format(Strings.FlatPatternDxfExportedFormat,"from-tree.dxf"),()=>main.StatusText);
            Assert.Equal(3,files.Asked);AssertTrayDxf(fromTree);
            // Cancelled: nothing is written.
            files.Path=null;item.Command.Execute(null);Dispatcher.UIThread.RunJobs();Assert.Equal(4,files.Asked);
        }
        finally{window.CloseAfterSmoke();Dispatcher.UIThread.RunJobs();await services.DisposeAsync();}
    }

    [AvaloniaFact]
    public async Task AFlatPatternViewIsPlacedTurnedSizedAndGivenABendTable()
    {
        using var data=new TestUserData();
        var (services,window,main,_)=OpenMain();
        TechnicalDrawingWindow? drawing=null;
        try
        {
            var document=await NewDocument(main,(Tray,"Tray"),(new BoxRecipe(20,20,20,RigidTransform3d.Translate(200,0,0)),"Block"));
            main.OpenTechnicalDrawingCommand.Execute(null);Dispatcher.UIThread.RunJobs();
            drawing=Assert.Single(window.OwnedWindows.OfType<TechnicalDrawingWindow>());
            TechnicalDrawingSheet Sheet()=>document.Session.Snapshot.DrawingSheets.Values.Single();
            Press(drawing.AddSheetButton);await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            Assert.False(drawing.FlatPatternOptions.IsVisible);
            // The kind "Flat pattern" shows its options; only the sheet-metal body is offered.
            drawing.KindChoice.SelectedItem=drawing.KindChoice.Items.OfType<ViewChoice>().Single(c=>c.Kind==DrawingViewKind.FlatPattern);Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.FlatPatternOptions.IsVisible);Assert.Equal(Strings.DrawingViewFlatPattern,drawing.FlatPatternOptions.Header);
            Assert.Equal(["Tray"],drawing.FlatBodyChoice.Items.OfType<DrawingFlatPatternUi.BodyItem>().Select(i=>i.Name));
            Assert.Equal("DrawingFlatBody",AutomationProperties.GetAutomationId(drawing.FlatBodyChoice));
            Assert.False(drawing.FlatTurnLeftButton.IsEnabled);Assert.False(drawing.CreateBendTableButton.IsEnabled);
            // Placed with a click; it is the sheet's only view.
            drawing.ViewScale.Text="1:2";
            Press(drawing.AddViewButton);await drawing.ClickPaperAsync(new(140,100));
            await Until(()=>Sheet().Views.Length==1,drawing);
            var view=Sheet().Views[0];
            Assert.Equal((DrawingViewKind.FlatPattern,.5,new Point2d(140,100)),(view.Kind,view.Scale,view.CenterMm));Assert.Null(view.StaleReason);
            Assert.Equal(3,view.Strokes.Count(s=>s.Kind==DrawingLineKind.BendUp));
            drawing.ViewList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.FlatTurnLeftButton.IsEnabled&&drawing.FlatFlipButton.IsEnabled&&drawing.FlatOverallSizeButton.IsEnabled&&drawing.CreateBendTableButton.IsEnabled);
            Assert.False(drawing.DeleteBendTableButton.IsEnabled);
            // Turned a quarter and flipped.
            Press(drawing.FlatTurnLeftButton);await Until(()=>Sheet().Views[0].FlatOrientation==new FlatPatternOrientation(1,false),drawing);
            Press(drawing.FlatFlipButton);await Until(()=>Sheet().Views[0].FlatOrientation==new FlatPatternOrientation(3,true),drawing);
            Assert.Equal(3,Sheet().Views[0].Strokes.Count(s=>s.Kind==DrawingLineKind.BendDown));
            // The overall size of the blank.
            Press(drawing.FlatOverallSizeButton);await Until(()=>Sheet().FlatSizes.Length==2,drawing);
            Assert.Equal(60+2*(20+Allowance),Sheet().FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.OverallWidth).Value,9);
            // The bend table: placed, moved by its field, deleted.
            drawing.BendTableName.Text="Bends";drawing.BendTableX.Text="25";drawing.BendTableY.Text="30";
            Press(drawing.CreateBendTableButton);await Until(()=>Sheet().BendTables.Length==1,drawing);
            Assert.Equal(("Bends",new Point2d(25,30)),(Sheet().BendTables[0].Name,Sheet().BendTables[0].PositionMm));
            Assert.True(drawing.DeleteBendTableButton.IsEnabled);Assert.False(drawing.CreateBendTableButton.IsEnabled);
            drawing.BendTableX.Text="40";await drawing.CommitAsync(drawing.BendTableX);
            await Until(()=>Sheet().BendTables[0].PositionMm.X==40,drawing);
            Press(drawing.DeleteBendTableButton);await Until(()=>Sheet().BendTables.IsEmpty,drawing);
            // A size picked on the sheet: the two long walls' bend lines, then the place of its text. They are the base plus BA apart.
            drawing.MeasureChoice.SelectedIndex=(int)DrawingMeasureKind.Length;Dispatcher.UIThread.RunJobs();
            view=Sheet().Views[0];var shown=SheetMetalFlatViews.Shown(view)!;var map=DrawingViewMap.Create(view)!;
            Point2d Middle(FlatPatternBend bend)=>map.ToPage(new((bend.Start.X+bend.End.X)/2,(bend.Start.Y+bend.End.Y)/2));
            Press(drawing.AddDimensionButton);
            await drawing.ClickPaperAsync(Middle(shown.Bends[0]));Dispatcher.UIThread.RunJobs();
            await drawing.ClickPaperAsync(Middle(shown.Bends[2]));Dispatcher.UIThread.RunJobs();
            await drawing.ClickPaperAsync(new(60,40));
            await Until(()=>Sheet().FlatSizes.Length==3,drawing);
            Assert.Equal(60+Allowance,Sheet().FlatSizes.Single(s=>s.Kind==DrawingFlatSizeKind.Length).Value,9);
            // Suppressed, the view keeps its last blank and the window says why, in the language of the interface.
            var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalRecipe).Id;
            await document.Session.ExecuteAsync(new SetFeatureSuppressionCommand(feature,true));
            await Until(()=>Sheet().Views[0].StaleReason is not null,drawing);
            Assert.Equal(DrawingStaleText.Of(Sheet().Views[0].StaleReason!),drawing.Status.Text);
            Assert.False(drawing.FlatOverallSizeButton.IsEnabled);
            await document.Session.ExecuteAsync(new SetFeatureSuppressionCommand(feature,false));
            await Until(()=>Sheet().Views[0].StaleReason is null,drawing);
            Assert.All(Sheet().FlatSizes,s=>Assert.Null(s.StaleReason));
        }
        finally
        {
            if(drawing?.IsVisible==true)drawing.Close();
            Dispatcher.UIThread.RunJobs();window.CloseAfterSmoke();Dispatcher.UIThread.RunJobs();await services.DisposeAsync();
        }
    }
}
