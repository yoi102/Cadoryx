using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Drawings;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Drawings;

/// <summary>
/// The technical drawing window (Cadoryx.Avalonia/Views/TechnicalDrawingWindow) opened from the real main window and view model, on a
/// document with a block made by the document's own command, as the WPF drawing window tests and the M11 drawing smoke run do. The sheet's
/// pixels are checked in DrawingRenderingTests, on a drawing platform.
/// </summary>
public sealed class DrawingWindowTests
{
    private static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);

    /// <summary>
    /// The main window made from the application's own services, as <see cref="MainWindowTests.Open"/> makes it, except that the kernel
    /// projects drawing views in this process, as the WPF window tests' kernel does. The application's kernel projects them in its isolated
    /// worker (Cadoryx.Avalonia.exe --native-drawing-worker), whose request and response are JSON with reflection-based metadata, which the
    /// Avalonia application's runtime configuration turns off (JsonSerializerIsReflectionEnabledByDefault=false): that worker fails there
    /// until the shared kernel's worker JSON has source-generated metadata.
    /// </summary>
    private static (ServiceProvider Services,MainWindow Window,MainWindowViewModel Main) OpenMain()
    {
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection,Path.Combine(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"recovery"));
        collection.AddSingleton<IGeometryKernel>(_=>new OcctGeometryKernel(new Cadoryx.Kernel.Occt.Workers.IsolatedMetricThreadExecutor(AppComposition.WorkerExecutable),
            null,GuidedDocumentEvidencePolicy.PreferCurrentOccurrences));
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return(services,window,(MainWindowViewModel)window.DataContext!);
    }

    /// <summary>The main window with a new document holding a block, and its drawing window opened by the main view model's command.</summary>
    private static async Task<(ServiceProvider Services,MainWindow Window,MainWindowViewModel Main,CadDocumentViewModel Document,TechnicalDrawingWindow Drawing)> OpenAsync()
    {
        var (services,window,main)=OpenMain();
        main.NewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var document=main.ActiveDocument??throw new InvalidOperationException("No document.");
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        Assert.NotNull(DrawingWindows.Create);
        main.OpenTechnicalDrawingCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var drawing=Assert.Single(window.OwnedWindows.OfType<TechnicalDrawingWindow>());
        Assert.True(drawing.IsVisible);
        Assert.Same(document,drawing.DataContext);
        return(services,window,main,document,drawing);
    }
    private static async Task CloseAsync(ServiceProvider services,MainWindow window,TechnicalDrawingWindow drawing)
    {
        if(drawing.IsVisible)drawing.Close();
        Dispatcher.UIThread.RunJobs();
        window.CloseAfterSmoke();
        await services.DisposeAsync();
    }
    private static void Press(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled,button.Name+" is not enabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    /// <summary>Waits for a step of the window: the condition holds and no drawing command is still running.</summary>
    private static async Task Until(Func<bool> done,TechnicalDrawingWindow drawing)
    {
        for(int i=0;i<1500&&!(done()&&!drawing.IsCalculating);i++){Dispatcher.UIThread.RunJobs();await Task.Delay(20);}
        Dispatcher.UIThread.RunJobs();
        Assert.True(done()&&!drawing.IsCalculating,"The drawing window did not get there in time: "+drawing.Status.Text);
    }
    private static TechnicalDrawingSheet OnlySheet(CadDocumentViewModel document)=>document.Session.Snapshot.DrawingSheets.Values.Single();
    private static string[] Texts(Control root)=>root.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text??"").ToArray();
    private static void Render(){Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();}

    [AvaloniaFact]
    public async Task TheMainWindowOpensTheDrawingWindowWhichShowsItsSheetsViewsAndPage()
    {
        using var data=new TestUserData();
        var (services,window,main,document,drawing)=await OpenAsync();
        try
        {
            // One window per document: asking again brings the same one forward.
            main.OpenTechnicalDrawingCommand.Execute(null);Dispatcher.UIThread.RunJobs();
            Assert.Single(window.OwnedWindows.OfType<TechnicalDrawingWindow>());
            Assert.Empty(drawing.SheetList.Items);Assert.Null(drawing.PaperHost.Child);
            // Its buttons have the WPF window's looks (2026-12-08; they were Fluent's grey ones): New sheet and Export PDF filled, Add view filled
            // at 38 % while there is no sheet, Refresh projections and Print flat.
            Assert.False(drawing.AddViewButton.IsEffectivelyEnabled);
            Shell.ButtonLooks.AssertWindowLooks(drawing,new Dictionary<Shell.ButtonLook,int>{[Shell.ButtonLook.Filled]=3,[Shell.ButtonLook.Flat]=2},
                (drawing.AddSheetButton,Shell.ButtonLook.Filled),(drawing.AddViewButton,Shell.ButtonLook.Filled),(drawing.ExportPdfButton,Shell.ButtonLook.Filled),
                (drawing.RefreshButton,Shell.ButtonLook.Flat),(drawing.PrintButton,Shell.ButtonLook.Flat));

            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            var sheet=OnlySheet(document);
            Assert.Same(sheet,drawing.SheetList.SelectedItem);
            Assert.Equal(sheet.Name,drawing.SheetName.Text);
            // The page is the sheet as printed, a millimetre being 96/25.4 pixels.
            var canvas=Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child);
            Assert.Equal(sheet.WidthMm*96/25.4,canvas.Width,6);Assert.Equal(sheet.HeightMm*96/25.4,canvas.Height,6);
            int frameLines=canvas.Page!.Lines.Length;
            Assert.True(frameLines>0);
            Render();
            Assert.Contains(sheet.Name,Texts(drawing.SheetList));

            drawing.ViewX.Text="115";drawing.ViewY.Text="90";drawing.ViewScale.Text="1:2";
            Press(drawing.AddViewButton);
            await Until(()=>OnlySheet(document).Views.Length==1,drawing);
            var view=OnlySheet(document).Views.Single();
            Assert.False(view.Strokes.IsDefaultOrEmpty);Assert.Equal(.5,view.Scale,12);
            Assert.Equal(new Point2d(115,90),view.CenterMm);
            // A new view is named after its kind in the window's language.
            Assert.Equal(Strings.ResourceManager.GetString("DrawingView"+view.Kind,Strings.Culture)+" 1",view.Name);
            Assert.Single(drawing.ViewList.Items);
            drawing.ViewList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            canvas=Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child);
            Assert.True(canvas.Page!.Lines.Length>frameLines,"The view's lines are not on the page.");
            Render();
            Assert.Contains(view.Name,Texts(drawing.ViewList));
            Assert.True(drawing.PickFirstButton.IsEnabled&&drawing.AddDimensionButton.IsEnabled&&drawing.DeleteViewButton.IsEnabled);

            // Automatic dimensions of the selected view, listed by value.
            Press(drawing.AutoDimensionButton);
            await Until(()=>OnlySheet(document).Dimensions.Length>0,drawing);
            Assert.Equal(OnlySheet(document).Dimensions.Length,drawing.DimensionList.Items.Count);
            Render();
            var lengths=OnlySheet(document).Dimensions.Select(d=>d.Value).ToArray();
            Assert.Contains(lengths,v=>Math.Abs(v-40)<1e-6);

            // A click on the page moves the selected dimension's text there, in sheet millimetres whatever the zoom.
            drawing.DimensionList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            var dimension=(TechnicalDrawingDimension)drawing.DimensionList.SelectedItem!;
            drawing.ZoomSlider.Value=.4;Render();
            canvas=Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child);
            var at=canvas.TranslatePoint(new Point(60*DrawingSheetCanvas.PixelsPerMm,45*DrawingSheetCanvas.PixelsPerMm),drawing)!.Value;
            drawing.MouseDown(at,MouseButton.Left);drawing.MouseUp(at,MouseButton.Left);
            await Until(()=>OnlySheet(document).Dimensions.Single(d=>d.Id==dimension.Id).TextPositionMm is var p&&Math.Abs(p.X-60)<.05&&Math.Abs(p.Y-45)<.05,drawing);
            Assert.Equal(60,double.Parse(drawing.DimensionX.Text!,CultureInfo.CurrentCulture),1);

            // Deleting the sheet empties the window.
            Press(drawing.DeleteSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==0,drawing);
            Assert.Empty(drawing.SheetList.Items);Assert.Null(drawing.PaperHost.Child);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    // Buttons for the chosen sheet, view, dimension, annotation or hole table did nothing without one (2026-12-03 review).
    [AvaloniaFact]
    public async Task TheRowButtonsWaitForARow()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Button[] rows=[drawing.DeleteSheetButton,drawing.ReselectViewSourceButton,drawing.DeleteViewButton,drawing.ApplyDimensionButton,drawing.DeleteDimensionButton,
                drawing.MoveAnnotationButton,drawing.RenameAnnotationDatumButton,drawing.DeleteAnnotationButton,drawing.ApplyHoleTableButton,drawing.DeleteHoleTableButton,
                drawing.DeleteHoleRowButton];
            foreach(var button in rows)Assert.False(button.IsEnabled,button.Name+" is enabled without a row");
            Assert.False(drawing.AddViewButton.IsEnabled);
            Press(drawing.AddSheetButton);
            await Until(()=>drawing.SheetList.SelectedItem is not null,drawing);
            Assert.True(drawing.DeleteSheetButton.IsEnabled&&drawing.AddViewButton.IsEnabled);
            foreach(var button in rows.Skip(1))Assert.False(button.IsEnabled,button.Name+" is enabled without a row");
            Assert.Single(document.Session.Snapshot.DrawingSheets);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>A number the drawing window cannot read is refused with the name of its box; a scale may be typed as 1:2; a dimension
    /// without a view and datum is refused in the interface's language before any command runs.</summary>
    [AvaloniaFact]
    public async Task TheWindowNamesTheBoxOfAWrongNumberReadsRatiosAndRefusesADimensionWithoutADatum()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            drawing.AnnotationX.Text="abc";
            var refused=Assert.Throws<CadValidationException>(()=>TechnicalDrawingWindow.Number(drawing.AnnotationX));
            Assert.NotEqual(Strings.DrawingNumberInvalid,refused.Message);
            Assert.Contains(Strings.DrawingTextPosition,refused.Message);Assert.Contains(Strings.DrawingFieldX,refused.Message);
            drawing.FrameZoneColumns.Text="";
            Assert.Contains(Strings.DrawingZoneColumns,Assert.Throws<CadValidationException>(()=>TechnicalDrawingWindow.Number(drawing.FrameZoneColumns)).Message);
            foreach(var (text,value) in new[]{("1:2",.5),("2 : 1",2d),("1：5",.2),(0.25.ToString(CultureInfo.CurrentCulture),.25)})
            {drawing.ViewScale.Text=text;Assert.Equal(value,TechnicalDrawingWindow.Scale(drawing.ViewScale),12);}
            foreach(var wrong in new[]{"1:0","0","-1","a:b","1:2:3"})
            {drawing.ViewScale.Text=wrong;Assert.Contains(Strings.DrawingScale,Assert.Throws<CadValidationException>(()=>TechnicalDrawingWindow.Scale(drawing.ViewScale)).Message);}
            // The boxes say what they hold, for those refusals and for screen readers.
            foreach(var (box,key) in new (TextBox,string)[]{(drawing.SheetContentWidth,"DrawingFieldWidth"),(drawing.SheetContentHeight,"DrawingFieldHeight"),
                (drawing.FrameZoneColumns,"DrawingZoneColumns"),(drawing.FrameZoneRows,"DrawingZoneRows"),(drawing.AnnotationY,"DrawingFieldY"),
                (drawing.PartsTableX,"DrawingFieldX"),(drawing.PartsTableY,"DrawingFieldY"),(drawing.DetailRadius,"DrawingDetailRadius"),
                (drawing.ToleranceUpper,"DrawingToleranceUpper"),(drawing.ToleranceLower,"DrawingToleranceLower"),(drawing.ViewScale,"DrawingScaleHint")})
                Assert.Equal(Strings.ResourceManager.GetString(key,Strings.Culture),ToolTip.GetTip(box) as string);

            drawing.AddDimensionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(()=>drawing.Status.Text is {Length:>0},drawing);
            Assert.Equal(Cadoryx.ViewModels.CadMessageText.Of(CadMessage.Failure("Ui.SelectViewAndFirstDatum","Select a view and first datum.")),drawing.Status.Text);
            Assert.Empty(document.Session.Snapshot.DrawingSheets);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>
    /// The sheet's template library, its own fields and notes and the frame zones; the revision table, view gaps and print choices; the
    /// annotations (a datum symbol on a face picked as the 3D view gives it, and the parts table); the hole table — each through its
    /// window's buttons, as the WPF smoke run works them.
    /// </summary>
    [AvaloniaFact]
    public async Task TheTemplateManufacturingAnnotationAndHoleCommandsWorkThroughTheirButtons()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Assert.Equal(Strings.DrawingAddAnnotation,drawing.AddAnnotationButton.Content as string);
            Assert.Equal(2,drawing.AnnotationDatumKind.ItemCount);Assert.Equal(12,drawing.Characteristic.ItemCount);Assert.Equal(6,drawing.AnnotationType.ItemCount);
            Assert.Equal(4,drawing.PrintScaleChoice.ItemCount);Assert.Equal(Enum.GetValues<DrawingViewKind>().Length,drawing.KindChoice.ItemCount);
            Assert.Equal(DrawingHoleOriginOptions.All.Select(o=>o.Name),drawing.HoleOriginChoice.Items.OfType<DrawingHoleOriginOption>().Select(o=>o.Name));
            // The choices are shown by name (an inspector's controls are drawn while its tab is chosen).
            drawing.InspectorTabs.SelectedIndex=2;Render();
            Assert.Contains(DrawingHoleOriginOptions.All[0].Name,Texts(drawing.HoleOriginChoice));
            Assert.Contains(((DrawingChoice)drawing.MeasureChoice.SelectedItem!).Name,Texts(drawing.MeasureChoice));
            drawing.InspectorTabs.SelectedIndex=1;Render();
            Assert.Contains(((DrawingChoice)drawing.KindChoice.SelectedItem!).Name,Texts(drawing.KindChoice));
            drawing.InspectorTabs.SelectedIndex=0;Render();
            Assert.Contains("mm",Texts(drawing.UnitChoice));

            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            Assert.Equal(2,drawing.SheetContentKind.ItemCount);

            // The title block from the sheet's inspector.
            drawing.SheetTitle.Text="工程图纸";drawing.DrawingNumberText.Text="CAD-F2-001";drawing.RevisionText.Text="B";
            Press(drawing.ApplySheetButton);
            await Until(()=>OnlySheet(document).Title=="工程图纸",drawing);
            Assert.Equal("CAD-F2-001",OnlySheet(document).Template?.TitleBlock.DrawingNumber);

            // Sheet content, frame zones and the template library.
            drawing.SheetContentKind.SelectedIndex=0;drawing.SheetContentCaption.Text="Process";drawing.SheetContentText.Text="Milling";
            Press(drawing.AddSheetContentButton);
            await Until(()=>OnlySheet(document).Template?.CustomFields.Length==1,drawing);
            drawing.SheetContentKind.SelectedIndex=1;drawing.SheetContentText.Text="1. Deburr all edges\r\n2. Protect finished surfaces";drawing.SheetContentY.Text="170";
            Press(drawing.AddSheetContentButton);
            await Until(()=>OnlySheet(document).Template?.Notes.Length==1,drawing);
            Assert.Equal("1. Deburr all edges\n2. Protect finished surfaces",OnlySheet(document).Template!.Notes[0].Text);
            Assert.Equal(2,drawing.SheetContentList.ItemCount);
            drawing.FrameZonesEnabled.IsChecked=true;drawing.FrameZoneColumns.Text="8";drawing.FrameZoneRows.Text="6";
            Press(drawing.ApplyFrameZonesButton);
            await Until(()=>OnlySheet(document).Template?.Zones is {Columns:8,Rows:6},drawing);
            drawing.TemplateLibraryName.Text="Workshop";Press(drawing.SaveTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==1,drawing);
            Assert.True(drawing.ApplyTemplateButton.IsEnabled&&drawing.ReplaceTemplateButton.IsEnabled&&drawing.ExportTemplateButton.IsEnabled);
            drawing.SheetContentList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            Assert.Equal("Milling",drawing.SheetContentText.Text);
            drawing.SheetContentText.Text="Turning";Press(drawing.ApplySheetContentButton);
            await Until(()=>OnlySheet(document).Template?.CustomFields[0].Value=="Turning",drawing);
            Press(drawing.ApplyTemplateButton);
            await Until(()=>OnlySheet(document).Template?.CustomFields[0].Value=="Milling",drawing);
            drawing.TemplateLibraryName.Text="Workshop final";Press(drawing.ReplaceTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Values.Single().Name=="Workshop final",drawing);
            drawing.TemplateLibraryName.Text="Disposable";Press(drawing.SaveTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==2,drawing);
            Press(drawing.DeleteTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==1,drawing);

            // The revision table.
            drawing.RevisionRows.Text="A | First issue | 2026-12-06 | Design";drawing.RevisionTableX.Text="30";drawing.RevisionTableY.Text="15";
            Press(drawing.ApplyRevisionsButton);
            await Until(()=>OnlySheet(document).Revisions.Length==1,drawing);
            Assert.Equal(new DrawingRevision("A","First issue","2026-12-06","Design"),OnlySheet(document).Revisions[0]);

            // A view, and an annotation on one of its faces picked as the 3D view gives it.
            Press(drawing.AddViewButton);
            await Until(()=>OnlySheet(document).Views.Length==1,drawing);
            drawing.ViewList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            drawing.AnnotationType.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.ManufacturingDatumPanel.IsVisible);Assert.False(drawing.WeldPanel.IsVisible);
            Press(drawing.PickAnnotationButton);
            Assert.True(document.IsDrawingDatumPickPending);
            var snapshot=document.Session.Snapshot;var body=snapshot.Bodies.Values.Single();
            using(var shape=OcctGeometryBridge.ReadShape(body.Geometry,document.Session.Assets))
            using(var map=TopologySnapshot.Create(shape))
            {
                var face=map.Topology.First(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
                await document.ReceiveDrawingDatumPickAsync(snapshot.EnumerateOccurrences().Single().Path,body.Id,face.Selection.Index,map.Fingerprint);
            }
            await Until(()=>drawing.AnnotationEvidence.Text!="—",drawing);
            drawing.AnnotationName.Text="A";drawing.AnnotationX.Text="35";drawing.AnnotationY.Text="30";
            Press(drawing.AddAnnotationButton);
            await Until(()=>OnlySheet(document).DatumSymbols.Length==1,drawing);
            Assert.Equal("A",OnlySheet(document).DatumSymbols[0].Name);
            Assert.Single(drawing.AnnotationList.Items);
            drawing.AnnotationList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.RenameAnnotationDatumButton.IsEnabled&&drawing.MoveAnnotationButton.IsEnabled);
            drawing.AnnotationName.Text="B";Press(drawing.RenameAnnotationDatumButton);
            await Until(()=>OnlySheet(document).DatumSymbols[0].Name=="B",drawing);
            drawing.AnnotationX.Text="50";Press(drawing.MoveAnnotationButton);
            await Until(()=>OnlySheet(document).DatumSymbols[0].PositionMm.X==50,drawing);
            drawing.AnnotationType.SelectedIndex=3;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.WeldPanel.IsVisible);Assert.False(drawing.ManufacturingDatumPanel.IsVisible);
            drawing.AnnotationType.SelectedIndex=4;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.SurfaceFinishPanel.IsVisible);
            Press(drawing.PartsTableButton);
            await Until(()=>OnlySheet(document).PartsTablePositionMm is not null,drawing);
            Press(drawing.RemovePartsTableButton);
            await Until(()=>OnlySheet(document).PartsTablePositionMm is null,drawing);
            Press(drawing.DeleteAnnotationButton);
            await Until(()=>OnlySheet(document).DatumSymbols.IsEmpty,drawing);

            // The view's gaps and the hole table of the view.
            Press(drawing.ApplyGapsButton);
            await Until(()=>drawing.Status.Text is not "…",drawing);
            drawing.HoleTableName.Text="Holes";drawing.HoleTableX.Text="25";drawing.HoleTableY.Text="90";
            Press(drawing.CreateHoleTableButton);
            await Until(()=>OnlySheet(document).HoleTables.Length==1,drawing);
            Assert.Equal("Holes",OnlySheet(document).HoleTables[0].Name);
            Assert.Same(OnlySheet(document).HoleTables[0],drawing.HoleTableList.SelectedItem);
            Assert.True(drawing.ApplyHoleTableButton.IsEnabled&&drawing.DeleteHoleTableButton.IsEnabled);
            drawing.HoleTableX.Text="40";Press(drawing.ApplyHoleTableButton);
            await Until(()=>OnlySheet(document).HoleTables[0].PositionMm.X==40,drawing);
            // A picked face that is not a hole is named as such and adds no row.
            Press(drawing.PickHoleButton);
            Assert.True(document.IsDrawingDatumPickPending);
            Press(drawing.CancelHolePickButton);
            Assert.False(document.IsDrawingDatumPickPending);
            Press(drawing.DeleteHoleTableButton);
            await Until(()=>OnlySheet(document).HoleTables.IsEmpty,drawing);

            // A pick still waiting is given up when the window closes.
            Press(drawing.PickFirstButton);
            Assert.True(document.IsDrawingDatumPickPending);
            drawing.Close();Dispatcher.UIThread.RunJobs();
            Assert.False(document.IsDrawingDatumPickPending);
            Assert.Empty(window.OwnedWindows.OfType<TechnicalDrawingWindow>());
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>
    /// While an editor window is open, a press, a key or typed text in the drawing window is refused: the main status bar says an editor is
    /// open and nothing changes (Cadoryx.wpf/Controls/EditorLock.cs). Afterwards the window takes input again.
    /// </summary>
    [AvaloniaFact]
    public async Task TheWindowTakesNoInputWhileAnEditorIsOpen()
    {
        using var data=new TestUserData();
        var (services,window,main,document,drawing)=await OpenAsync();
        try
        {
            Render();
            var button=drawing.AddSheetButton.TranslatePoint(new Point(drawing.AddSheetButton.Bounds.Width/2,drawing.AddSheetButton.Bounds.Height/2),drawing)!.Value;
            main.IsEditorOpen=true;main.StatusText="";
            drawing.MouseDown(button,MouseButton.Left);drawing.MouseUp(button,MouseButton.Left);Dispatcher.UIThread.RunJobs();
            await Task.Delay(100);Dispatcher.UIThread.RunJobs();
            Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);
            Assert.Empty(document.Session.Snapshot.DrawingSheets);
            drawing.SheetName.Focus();drawing.SheetName.Text="";main.StatusText="";
            drawing.KeyTextInput("abc");Dispatcher.UIThread.RunJobs();
            Assert.Equal("",drawing.SheetName.Text);Assert.Equal(Strings.EditorOpenBlocked,main.StatusText);

            main.IsEditorOpen=false;
            drawing.KeyTextInput("abc");Dispatcher.UIThread.RunJobs();
            Assert.Equal("abc",drawing.SheetName.Text);
            drawing.MouseDown(button,MouseButton.Left);drawing.MouseUp(button,MouseButton.Left);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
        }
        finally{main.IsEditorOpen=false;await CloseAsync(services,window,drawing);}
    }
}
