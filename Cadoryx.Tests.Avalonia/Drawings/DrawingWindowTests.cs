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
using Cadoryx.ViewModels.Drawings;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Tests.Ava.Dialogs;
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
public sealed partial class DrawingWindowTests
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

            // 2026-12-09: a view is placed with a click on the sheet.
            drawing.ViewScale.Text="1:2";
            Press(drawing.AddViewButton);
            Assert.Equal(Strings.DrawingPlaceViewHint,drawing.Status.Text);Assert.Empty(OnlySheet(document).Views);
            await drawing.ClickPaperAsync(new(115,90));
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
            Assert.True(drawing.AddDimensionButton.IsEnabled&&drawing.ProjectedViewButton.IsEnabled&&drawing.DeleteViewButton.IsEnabled);

            // Automatic dimensions of the selected view, listed by value.
            Press(drawing.AutoDimensionButton);
            await Until(()=>OnlySheet(document).Dimensions.Length>0,drawing);
            Assert.Equal(OnlySheet(document).Dimensions.Length,drawing.DimensionList.Items.Count);
            Render();
            var lengths=OnlySheet(document).Dimensions.Select(d=>d.Value).ToArray();
            Assert.Contains(lengths,v=>Math.Abs(v-40)<1e-6);

            // 2026-12-09: a size's text is dragged to its place with the mouse, in sheet millimetres whatever the zoom.
            drawing.DimensionList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            var dimension=(TechnicalDrawingDimension)drawing.DimensionList.SelectedItem!;var before=dimension.TextPositionMm;
            drawing.ZoomFactor=.4;Render();
            Assert.Equal("40%",drawing.ZoomPercentButton.Content);
            // Clicking the zoom percentage button resets zoom to 100%, then restore 40% for the drag test.
            Press(drawing.ZoomPercentButton);Render();
            Assert.Equal(1.0,drawing.ZoomFactor,6);Assert.Equal("100%",drawing.ZoomPercentButton.Content);
            drawing.ZoomFactor=.4;Render();
            canvas=Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child);
            var label=canvas.Page!.Labels.First(l=>l.Dimension==dimension.Id);
            var grab=new Point2d(label.Position.X+.3,label.Position.Y-label.SizeMm/2);var drop=new Point2d(grab.X+12,grab.Y+6);
            Point OnScreen(Point2d mm)=>canvas.TranslatePoint(new Point(mm.X*DrawingSheetCanvas.PixelsPerMm,mm.Y*DrawingSheetCanvas.PixelsPerMm),drawing)!.Value;
            drawing.MouseMove(OnScreen(grab),RawInputModifiers.None);drawing.MouseDown(OnScreen(grab),MouseButton.Left);
            drawing.MouseMove(OnScreen(drop),RawInputModifiers.LeftMouseButton);Dispatcher.UIThread.RunJobs();
            // While it is dragged the same canvas, which holds the pointer, shows the text where it would go; nothing is kept yet.
            Assert.Same(canvas,drawing.PaperHost.Child);
            Assert.Contains(canvas.Page!.Labels,l=>l.Dimension==dimension.Id&&Math.Abs(l.Position.X-label.Position.X-12)<.05&&Math.Abs(l.Position.Y-label.Position.Y-6)<.05);
            Assert.Equal(before,OnlySheet(document).Dimensions.Single(d=>d.Id==dimension.Id).TextPositionMm);
            drawing.MouseUp(OnScreen(drop),MouseButton.Left);
            await Until(()=>OnlySheet(document).Dimensions.Single(d=>d.Id==dimension.Id).TextPositionMm is var p&&Math.Abs(p.X-before.X-12)<.05&&Math.Abs(p.Y-before.Y-6)<.05,drawing);
            Assert.Equal(before.X+12,double.Parse(drawing.DimensionX.Text!,CultureInfo.CurrentCulture),1);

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
            // 2026-12-09: the projected view and automatic balloons start from the chosen view, and the set continues from the chosen size.
            Button[] rows=[drawing.DeleteSheetButton,drawing.ReselectViewSourceButton,drawing.DeleteViewButton,drawing.ReselectDimensionButton,drawing.DeleteDimensionButton,
                drawing.ContinueSetButton,drawing.ProjectedViewButton,drawing.AutoBalloonButton,drawing.DeleteAnnotationButton,drawing.DeleteHoleTableButton,
                drawing.DeleteHoleRowButton];
            foreach(var button in rows)Assert.False(button.IsEnabled,button.Name+" is enabled without a row");
            Assert.False(drawing.AddViewButton.IsEnabled);Assert.False(drawing.StandardViewsButton.IsEnabled);
            Press(drawing.AddSheetButton);
            await Until(()=>drawing.SheetList.SelectedItem is not null,drawing);
            Assert.True(drawing.DeleteSheetButton.IsEnabled&&drawing.AddViewButton.IsEnabled&&drawing.StandardViewsButton.IsEnabled);
            // A size is picked on a view: none can be added to a sheet without one.
            Assert.False(drawing.AddDimensionButton.IsEnabled);
            foreach(var button in rows.Skip(1))Assert.False(button.IsEnabled,button.Name+" is enabled without a row");
            Assert.Single(document.Session.Snapshot.DrawingSheets);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>A number the drawing window cannot read is refused with the name of its box; a scale may be typed as 1:2; a section
    /// without a view to draw it on is refused in the interface's language before any command runs.</summary>
    [AvaloniaFact]
    public async Task TheWindowNamesTheBoxOfAWrongNumberReadsRatiosAndRefusesASectionWithoutAView()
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

            // 2026-12-09: a section is drawn on a view; without one chosen it is refused and no tool starts.
            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            drawing.KindChoice.SelectedItem=drawing.KindChoice.Items.OfType<ViewChoice>().Single(c=>c.Kind==DrawingViewKind.Section&&c.Path is null);Dispatcher.UIThread.RunJobs();
            Press(drawing.AddViewButton);
            await Until(()=>drawing.Status.Text is {Length:>0},drawing);
            Assert.Equal(Cadoryx.ViewModels.CadMessageText.Of(CadMessage.Failure("Ui.DrawingSelectParentView","Select the view to work from first.")),drawing.Status.Text);
            await drawing.ClickPaperAsync(new(100,100));
            Assert.Empty(OnlySheet(document).Views);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>2026-12-16: the line of the inspector's chosen tab lies between its header and the tab's lower edge; it lay on the feet of the letters.</summary>
    [AvaloniaFact]
    public async Task TheLineOfTheInspectorsChosenTabLiesBelowItsHeader()
    {
        using var data=new TestUserData();
        var (services,window,_,_,drawing)=await OpenAsync();
        try
        {
            Assert.Equal(5,drawing.InspectorTabs.ItemCount);
            for(int i=0;i<drawing.InspectorTabs.ItemCount;i++)
            {
                drawing.InspectorTabs.SelectedIndex=i;Render();
                var tab=(TabItem)drawing.InspectorTabs.ContainerFromIndex(i)!;
                Rect In(Visual v)=>new Rect(v.Bounds.Size).TransformToAABB(v.TransformToVisual(tab)!.Value);
                var pipe=tab.GetVisualDescendants().OfType<Border>().Single(b=>b.Name=="PART_SelectedPipe");
                Rect header=In(tab.GetVisualDescendants().OfType<TextBlock>().Single()),line=In(pipe);
                Assert.True(pipe.IsEffectivelyVisible&&line.Width>header.Width/2&&line.Height>=1);
                Assert.True(line.Top>=header.Bottom&&line.Bottom<=tab.Bounds.Height,$"Tab {i+1}: the line is at {line.Top:0.#} to {line.Bottom:0.#}, the header ends at {header.Bottom:0.#}, the tab at {tab.Bounds.Height:0.#}.");
            }
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>
    /// The sheet's template library, its own fields and notes and the frame zones; the revision table, view gaps and print choices; the
    /// annotations (a datum symbol on a face picked as the 3D view gives it, and the parts list); the hole table — each through its
    /// window's buttons and fields, as the WPF smoke run works them. 2026-12-09: there is no Apply button: a field takes effect when
    /// Enter keeps it or it is left, and a choice or tick at once.
    /// </summary>
    [AvaloniaFact]
    public async Task TheTemplateManufacturingAnnotationAndHoleCommandsWorkThroughTheirButtonsAndFields()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Assert.Equal(Strings.DrawingAddAnnotation,drawing.AddAnnotationButton.Content as string);
            Assert.Equal(2,drawing.AnnotationDatumKind.ItemCount);Assert.Equal(12,drawing.Characteristic.ItemCount);Assert.Equal(6,drawing.AnnotationType.ItemCount);
            Assert.Equal(4,drawing.PrintScaleChoice.ItemCount);Assert.Equal(Enum.GetValues<DrawingViewKind>().Length+2,drawing.KindChoice.ItemCount);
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
            await drawing.CommitAsync(drawing.SheetTitle);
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
            // The tick takes effect at once, with the counts in the boxes.
            drawing.FrameZoneColumns.Text="8";drawing.FrameZoneRows.Text="6";drawing.FrameZonesEnabled.IsChecked=true;
            await Until(()=>OnlySheet(document).Template?.Zones is {Columns:8,Rows:6},drawing);
            drawing.TemplateLibraryName.Text="Workshop";Press(drawing.SaveTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==1,drawing);
            // Saving chooses the new template without putting it back on the sheet.
            Assert.True(drawing.ReplaceTemplateButton.IsEnabled&&drawing.ExportTemplateButton.IsEnabled);
            int steps=document.Session.UndoNames.Count;
            drawing.SheetContentList.SelectedIndex=0;Dispatcher.UIThread.RunJobs();
            Assert.Equal("Milling",drawing.SheetContentText.Text);Assert.Equal(steps,document.Session.UndoNames.Count);
            drawing.SheetContentText.Text="Turning";await drawing.CommitAsync(drawing.SheetContentText);
            await Until(()=>OnlySheet(document).Template?.CustomFields[0].Value=="Turning",drawing);
            // Choosing a template of the library puts it on the sheet at once.
            drawing.TemplateLibraryChoice.SelectedIndex=-1;Dispatcher.UIThread.RunJobs();
            drawing.TemplateLibraryChoice.SelectedIndex=0;
            await Until(()=>OnlySheet(document).Template?.CustomFields[0].Value=="Milling",drawing);
            drawing.TemplateLibraryName.Text="Workshop final";Press(drawing.ReplaceTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Values.Single().Name=="Workshop final",drawing);
            drawing.TemplateLibraryName.Text="Disposable";Press(drawing.SaveTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==2,drawing);
            Press(drawing.DeleteTemplateButton);
            await Until(()=>document.Session.Snapshot.DrawingTemplates.Count==1,drawing);

            // The revision table.
            drawing.RevisionRows.Text="A | First issue | 2026-12-06 | Design";drawing.RevisionTableX.Text="30";drawing.RevisionTableY.Text="15";
            await drawing.CommitAsync(drawing.RevisionRows);
            await Until(()=>OnlySheet(document).Revisions.Length==1,drawing);
            Assert.Equal(new DrawingRevision("A","First issue","2026-12-06","Design"),OnlySheet(document).Revisions[0]);
            // Keeping what did not change keeps nothing.
            steps=document.Session.UndoNames.Count;
            await drawing.CommitAsync(drawing.RevisionTableX);Assert.Equal(steps,document.Session.UndoNames.Count);

            // A view, and an annotation on one of its faces picked as the 3D view gives it.
            Press(drawing.AddViewButton);await drawing.ClickPaperAsync(new(140,100));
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
            // The added annotation is the chosen one: its letter and place take effect as they are kept.
            Assert.Single(drawing.AnnotationList.Items);Assert.IsType<AnnotationRow>(drawing.AnnotationList.SelectedItem);
            Assert.True(drawing.AnnotationNamePanel.IsVisible&&drawing.DeleteAnnotationButton.IsEnabled);
            drawing.AnnotationName.Text="B";await drawing.CommitAsync(drawing.AnnotationName);
            await Until(()=>OnlySheet(document).DatumSymbols[0].Name=="B",drawing);
            drawing.AnnotationX.Text="50";await drawing.CommitAsync(drawing.AnnotationX);
            await Until(()=>OnlySheet(document).DatumSymbols[0].PositionMm.X==50,drawing);
            drawing.AnnotationType.SelectedIndex=3;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.WeldPanel.IsVisible);Assert.False(drawing.ManufacturingDatumPanel.IsVisible);Assert.False(drawing.AnnotationNamePanel.IsVisible);
            drawing.AnnotationType.SelectedIndex=4;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.SurfaceFinishPanel.IsVisible);
            // The parts list of the bill of materials, placed with a click on the sheet.
            Press(drawing.PartsTableButton);await drawing.ClickPaperAsync(new(30,140));
            await Until(()=>OnlySheet(document).PartsTablePositionMm is not null,drawing);
            Assert.Equal(new Point2d(30,140),OnlySheet(document).PartsTablePositionMm);Assert.Single(OnlySheet(document).PartsList);
            Press(drawing.RemovePartsTableButton);
            await Until(()=>OnlySheet(document).PartsTablePositionMm is null,drawing);
            Press(drawing.DeleteAnnotationButton);
            await Until(()=>OnlySheet(document).DatumSymbols.IsEmpty,drawing);

            // The view's gaps and the hole table of the view.
            drawing.ViewGaps.Text="x 10..30";await drawing.CommitAsync(drawing.ViewGaps);
            await Until(()=>OnlySheet(document).Views[0].Gaps.Length==1,drawing);
            drawing.HoleTableName.Text="Holes";drawing.HoleTableX.Text="25";drawing.HoleTableY.Text="90";
            Press(drawing.CreateHoleTableButton);
            await Until(()=>OnlySheet(document).HoleTables.Length==1,drawing);
            Assert.Equal("Holes",OnlySheet(document).HoleTables[0].Name);
            Assert.Same(OnlySheet(document).HoleTables[0],drawing.HoleTableList.SelectedItem);
            Assert.True(drawing.DeleteHoleTableButton.IsEnabled);
            drawing.HoleTableX.Text="40";await drawing.CommitAsync(drawing.HoleTableX);
            await Until(()=>OnlySheet(document).HoleTables[0].PositionMm.X==40,drawing);
            // A picked face that is not a hole is named as such and adds no row.
            Press(drawing.PickHoleButton);
            Assert.True(document.IsDrawingDatumPickPending);
            Press(drawing.CancelHolePickButton);
            Assert.False(document.IsDrawingDatumPickPending);
            Press(drawing.DeleteHoleTableButton);
            await Until(()=>OnlySheet(document).HoleTables.IsEmpty,drawing);

            // A pick still waiting is given up when the window closes.
            Press(drawing.PickAnnotationButton);
            Assert.True(document.IsDrawingDatumPickPending);
            drawing.Close();Dispatcher.UIThread.RunJobs();
            Assert.False(document.IsDrawingDatumPickPending);
            Assert.Empty(window.OwnedWindows.OfType<TechnicalDrawingWindow>());
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    private static bool Near(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<1e-6;
    /// <summary>Where a view is drawn on the page: its top left and bottom right corners and the height of its middle.</summary>
    private static (Point2d TopLeft,Point2d BottomRight,double Middle) Box(TechnicalDrawingView view)
    {
        var map=DrawingViewMap.Create(view)!;var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
        return(new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y)),new(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)),(a.Y+b.Y)/2);
    }

    /// <summary>
    /// 2026-12-09 (comparison D1–D5): the sheet is worked with the pointer and its fields take effect at once. The three standard views
    /// come in one step, lined up; a click chooses a view and a drag moves it with the views lined up with it, an aligned view only along
    /// its column; a place typed for a view is shown before Enter keeps it, Esc gives it up and Undo goes back; a projected view is a
    /// click beside its parent, until Esc; a section is a line drawn across a view and a click on the side it is seen from; a size is the
    /// two lines it measures clicked on the sheet and then the place of its text; the parts list comes from the bill of materials and the
    /// automatic balloons take their numbers from it.
    /// </summary>
    [AvaloniaFact]
    public async Task TheSheetIsWorkedWithThePointerAndItsFieldsTakeEffectAtOnce()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            Assert.False(drawing.ProjectedViewButton.IsEffectivelyEnabled);

            // The three standard views in one step: the front view with the top and side views of the sheet's projection lined up with it.
            Press(drawing.StandardViewsButton);
            await Until(()=>OnlySheet(document).Views.Length==3,drawing);
            var sheet=OnlySheet(document);bool third=DrawingViewAlignment.Method(sheet)==DrawingProjectionMethod.ThirdAngle;
            Assert.Equal(new[]{DrawingViewKind.Front,DrawingViewKind.Top,third?DrawingViewKind.Right:DrawingViewKind.Left},sheet.Views.Select(v=>v.Kind));
            var front=sheet.Views[0];var top=sheet.Views[1];var side=sheet.Views[2];
            Assert.True(top.AlignedToParent&&side.AlignedToParent&&top.ParentView==front.Id&&side.ParentView==front.Id);
            Assert.Equal(front.CenterMm.X,top.CenterMm.X,9);Assert.Equal(front.CenterMm.Y,side.CenterMm.Y,9);
            Assert.True(third?top.CenterMm.Y<front.CenterMm.Y:top.CenterMm.Y>front.CenterMm.Y);
            Assert.Contains(front.Scale,DrawingViewWorkflow.StandardScales);Assert.True(top.Scale==front.Scale&&side.Scale==front.Scale);
            Assert.All(sheet.Views,v=>Assert.False(v.Strokes.IsDefaultOrEmpty));

            // A click chooses the view under it; a drag moves it with the views lined up with it.
            await drawing.ClickPaperAsync(front.CenterMm);
            Assert.Equal(front.Id,(drawing.ViewList.SelectedItem as TechnicalDrawingView)?.Id);Assert.Equal(1,drawing.InspectorTabs.SelectedIndex);
            await drawing.DragPaperAsync(front.CenterMm,new(front.CenterMm.X+10,front.CenterMm.Y+5));
            await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,new(front.CenterMm.X+10,front.CenterMm.Y+5)),drawing);
            sheet=OnlySheet(document);
            Assert.True(Near(sheet.Views[1].CenterMm,new(top.CenterMm.X+10,top.CenterMm.Y+5))&&Near(sheet.Views[2].CenterMm,new(side.CenterMm.X+10,side.CenterMm.Y+5)));
            // A view lined up with its parent moves only along its column.
            top=sheet.Views[1];double down=third?-6:6;
            await drawing.DragPaperAsync(top.CenterMm,new(top.CenterMm.X+25,top.CenterMm.Y+down));
            await Until(()=>Math.Abs(OnlySheet(document).Views[1].CenterMm.Y-top.CenterMm.Y-down)<1e-6,drawing);
            Assert.Equal(OnlySheet(document).Views[0].CenterMm.X,OnlySheet(document).Views[1].CenterMm.X,9);

            // A place typed for the chosen view is shown before it is kept: Esc gives it up, Enter keeps it, Undo goes back.
            front=OnlySheet(document).Views[0];
            drawing.ViewList.SelectedItem=front;drawing.InspectorTabs.SelectedIndex=1;Render();
            drawing.ViewX.Focus();Dispatcher.UIThread.RunJobs();
            string typedBefore=drawing.ViewX.Text!;var kept=DrawingPageLayout.Create(OnlySheet(document),1,1).Lines;
            drawing.ViewX.Text=(front.CenterMm.X+30).ToString(CultureInfo.CurrentCulture);Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child).Page!.Lines.SequenceEqual(kept),"The typed place is not shown.");
            Assert.Equal(front.CenterMm,OnlySheet(document).Views[0].CenterMm);
            Ui.Key(drawing.ViewX,Key.Escape);
            Assert.Equal(typedBefore,drawing.ViewX.Text);Assert.Equal(front.CenterMm,OnlySheet(document).Views[0].CenterMm);
            Assert.True(Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child).Page!.Lines.SequenceEqual(kept));
            drawing.ViewX.Text=(front.CenterMm.X+30).ToString(CultureInfo.CurrentCulture);Ui.Key(drawing.ViewX,Key.Enter);
            await Until(()=>Math.Abs(OnlySheet(document).Views[0].CenterMm.X-front.CenterMm.X-30)<1e-6,drawing);
            Assert.Equal(OnlySheet(document).Views[0].CenterMm.X,OnlySheet(document).Views[1].CenterMm.X,9);
            await document.Session.UndoAsync();
            await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,front.CenterMm),drawing);

            // A projected view: a click above the front view adds the view seen from that side, lined up with the front, until Esc.
            front=OnlySheet(document).Views[0];drawing.ViewList.SelectedItem=front;Dispatcher.UIThread.RunJobs();
            Press(drawing.ProjectedViewButton);Assert.Equal(Strings.DrawingProjectedViewHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(front.CenterMm.X+1,Box(front).TopLeft.Y-25));
            await Until(()=>OnlySheet(document).Views.Length==4,drawing);
            var projected=OnlySheet(document).Views[3];
            Assert.Equal(third?DrawingViewKind.Top:DrawingViewKind.Bottom,projected.Kind);
            Assert.True(projected.AlignedToParent);Assert.Equal(front.Id,projected.ParentView);
            Assert.Equal(front.CenterMm.X,projected.CenterMm.X,9);Assert.Equal(front.Scale,projected.Scale);Assert.False(projected.Strokes.IsDefaultOrEmpty);
            Assert.Equal(Strings.DrawingProjectedViewHint,drawing.Status.Text);
            Ui.Key(drawing.ViewList,Key.Escape);
            Assert.Equal(Strings.CanceledStatus,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(front.CenterMm.X+1,Box(front).TopLeft.Y-60));
            Assert.Equal(4,OnlySheet(document).Views.Length);

            // A section: a line drawn across the front view, then a click on the side it is seen from.
            front=OnlySheet(document).Views[0];drawing.ViewList.SelectedItem=front;
            drawing.KindChoice.SelectedItem=drawing.KindChoice.Items.OfType<ViewChoice>().Single(c=>c.Kind==DrawingViewKind.Section&&c.Path is null);Dispatcher.UIThread.RunJobs();
            Press(drawing.AddViewButton);Assert.Equal(Strings.DrawingLineStartHint,drawing.Status.Text);
            var box=Box(front);
            await drawing.ClickPaperAsync(new(box.TopLeft.X-5,box.Middle));Assert.Equal(Strings.DrawingLineEndHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(box.BottomRight.X+5,box.Middle+.1));Assert.Equal(Strings.DrawingCutViewPlaceHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(Math.Max(25,box.TopLeft.X-50),box.Middle-30));
            await Until(()=>OnlySheet(document).Views.Any(v=>v.Kind==DrawingViewKind.Section),drawing);
            var section=OnlySheet(document).Views.Single(v=>v.Kind==DrawingViewKind.Section);
            Assert.Equal("A-A",section.Name);Assert.Equal(front.Id,section.ParentView);Assert.Null(section.StaleReason);Assert.False(section.Strokes.IsDefaultOrEmpty);
            // The line was drawn square to the page, so the cut is square to the front view's up.
            Assert.Equal(1,Math.Abs(section.SectionNormal!.Value.Dot(DrawingProjectionAxes.Of(front).Up)),9);

            // A size: the two lines it measures clicked on the front view, then the place of its text.
            drawing.MeasureChoice.SelectedItem=drawing.MeasureChoice.Items.OfType<MeasureChoiceItem>().Single(c=>c.Kind==DrawingMeasureKind.Length);
            Press(drawing.AddDimensionButton);Assert.Equal(Strings.DrawingPickFirstLineHint,drawing.Status.Text);
            front=OnlySheet(document).Views[0];box=Box(front);var frontMap=DrawingViewMap.Create(front)!;
            await drawing.ClickPaperAsync(new(box.TopLeft.X,box.Middle));
            await Until(()=>drawing.Status.Text==Strings.DrawingPickSecondLineHint,drawing);
            Assert.NotEqual("—",drawing.FirstEvidence.Text);
            await drawing.ClickPaperAsync(new(box.BottomRight.X,box.Middle));
            await Until(()=>drawing.Status.Text==Strings.DrawingPlaceDimensionTextHint,drawing);
            Assert.Empty(OnlySheet(document).Dimensions);
            await drawing.ClickPaperAsync(new((box.TopLeft.X+box.BottomRight.X)/2,box.BottomRight.Y+12));
            await Until(()=>OnlySheet(document).Dimensions.Length==1,drawing);
            var size=OnlySheet(document).Dimensions[0];
            Assert.Equal(DrawingMeasureKind.Length,size.Kind);Assert.Equal(front.Id,size.ViewId);Assert.Null(size.StaleReason);
            Assert.Equal(frontMap.Maximum.X-frontMap.Minimum.X,size.Value,6);
            // 2026-12-09 (item 6): an arc length takes one arc, and a straight line is refused; the chamfer choice asks for the face
            // beside the chamfer first.
            drawing.MeasureChoice.SelectedItem=drawing.MeasureChoice.Items.OfType<MeasureChoiceItem>().Single(c=>c.Kind==DrawingMeasureKind.ArcLength);
            Dispatcher.UIThread.RunJobs();Assert.False(drawing.SecondEvidence.IsVisible);
            Assert.Equal(Strings.DrawingMeasureArcLength,((MeasureChoiceItem)drawing.MeasureChoice.SelectedItem!).Name);
            Press(drawing.AddDimensionButton);Assert.Equal(Strings.DrawingPickFirstLineHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(box.TopLeft.X,box.Middle));
            await Until(()=>drawing.Status.Text==CadMessageText.Of(CadMessage.Failure("Commands.SheetPickArcNeedsEdge","")),drawing);
            Assert.Single(OnlySheet(document).Dimensions);
            var chamferChoice=drawing.MeasureChoice.Items.OfType<MeasureChoiceItem>().Single(c=>c.Chamfer);
            Assert.Equal((DrawingMeasureKind.Angle,Strings.DrawingMeasureChamfer),(chamferChoice.Kind,chamferChoice.Name));
            drawing.MeasureChoice.SelectedItem=chamferChoice;Dispatcher.UIThread.RunJobs();
            Assert.True(drawing.SecondEvidence.IsVisible);Assert.Equal(Strings.DrawingPickChamferNeighbourHint,drawing.Status.Text);
            Ui.Key(drawing.ViewList,Key.Escape);Assert.Equal(Strings.CanceledStatus,drawing.Status.Text);

            // The parts list comes from the bill of materials; automatic balloons take their numbers from it, and none is typed.
            Assert.False(drawing.AutoBalloonButton.IsEffectivelyEnabled);
            Press(drawing.PartsTableButton);Assert.Equal(Strings.DrawingPlaceViewHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(40,40));
            await Until(()=>OnlySheet(document).PartsList.Length==1,drawing);
            sheet=OnlySheet(document);
            Assert.Equal(new Point2d(40,40),sheet.PartsTablePositionMm);Assert.Equal(1,sheet.PartsList[0].ItemNumber);Assert.Equal(1,sheet.PartsList[0].Quantity);
            drawing.AnnotationType.SelectedIndex=2;Dispatcher.UIThread.RunJobs();Assert.False(drawing.AnnotationNamePanel.IsVisible);
            drawing.ViewList.SelectedItem=sheet.Views[0];Dispatcher.UIThread.RunJobs();
            Press(drawing.AutoBalloonButton);
            await Until(()=>OnlySheet(document).Balloons.Length==1,drawing);
            var balloon=OnlySheet(document).Balloons[0];
            Assert.Equal(1,balloon.ItemNumber);Assert.Equal(sheet.Views[0].Id,balloon.ViewId);Assert.Null(balloon.StaleReason);
            // Each is one undo step.
            await document.Session.UndoAsync();await Until(()=>OnlySheet(document).Balloons.IsEmpty,drawing);
            await document.Session.UndoAsync();await Until(()=>OnlySheet(document).PartsList.IsEmpty,drawing);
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

    /// <summary>
    /// 2026-12-09 (model items, as the WPF window's TheModelItemsCommandBringsTheModelsOwnDimensionsIntoTheChosenViews): the dimension tab's
    /// model items command brings the model's own dimensions into the chosen view or into every view, with the choice of sketch dimensions,
    /// feature dimensions or both; it asks for a view, gives the translated reason when there is nothing to show or nothing new, and takes
    /// them off again.
    /// </summary>
    [AvaloniaFact]
    public async Task TheModelItemsCommandBringsTheModelsOwnDimensionsIntoTheChosenViews()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            var body=document.Session.Snapshot.Bodies.Values.Single();
            await document.Session.ExecuteAsync(new Cadoryx.Commands.Features.AddHoleCommand(body.Id,
                new(body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),4,false,6),"Hole"));
            Assert.Equal(("DrawingModelItemSources","DrawingModelItemsAllViews","DrawingInsertModelItems","DrawingRemoveModelItems"),
                (Avalonia.Automation.AutomationProperties.GetAutomationId(drawing.ModelItemSourceChoice),Avalonia.Automation.AutomationProperties.GetAutomationId(drawing.ModelItemsAllViews),
                 Avalonia.Automation.AutomationProperties.GetAutomationId(drawing.ModelItemsButton),Avalonia.Automation.AutomationProperties.GetAutomationId(drawing.RemoveModelItemsButton)));
            Assert.Equal(new[]{Strings.DrawingModelItemSourceBoth,Strings.DrawingModelItemSourceSketch,Strings.DrawingModelItemSourceFeatures},
                drawing.ModelItemSourceChoice.Items.Cast<DrawingModelItemSourceOption>().Select(o=>o.Name));
            Assert.Equal(DrawingModelItemSources.Both,Assert.IsType<DrawingModelItemSourceOption>(drawing.ModelItemSourceChoice.SelectedItem).Sources);
            Press(drawing.AddSheetButton);await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            // No view chosen: the command asks for one.
            Press(drawing.ModelItemsButton);Assert.Equal(Strings.DrawingModelItemsSelectView,drawing.Status.Text);
            Press(drawing.StandardViewsButton);await Until(()=>OnlySheet(document).Views.Length==3,drawing);
            var top=OnlySheet(document).Views[1];
            TechnicalDrawingView Listed(Guid id)=>drawing.ViewList.Items.Cast<TechnicalDrawingView>().Single(v=>v.Id==id);

            // The block has no sketch: sketch dimensions are refused with the translated reason, and nothing is added.
            drawing.ViewList.SelectedItem=Listed(top.Id);Dispatcher.UIThread.RunJobs();
            drawing.ModelItemSourceChoice.SelectedIndex=1;Press(drawing.ModelItemsButton);
            await Until(()=>drawing.Status.Text==CadMessageText.Of(CadMessage.Failure("Commands.ModelItemsNone","")),drawing);
            Assert.Empty(OnlySheet(document).ModelItems);
            // Feature dimensions in the top view: the hole's diameter; asked again, there is nothing new.
            drawing.ModelItemSourceChoice.SelectedIndex=2;Press(drawing.ModelItemsButton);
            await Until(()=>OnlySheet(document).ModelItems.Length==1,drawing);
            var diameter=OnlySheet(document).ModelItems[0];
            Assert.Equal((top.Id,DrawingFeatureDimension.HoleDiameter,4.0),(diameter.ViewId,diameter.Property!.Value,diameter.Value));
            Press(drawing.ModelItemsButton);
            await Until(()=>drawing.Status.Text==CadMessageText.Of(CadMessage.Failure("Commands.ModelItemsAlreadyShown","")),drawing);
            // Both kinds in every view: the blind hole's depth in the front and side views as well.
            drawing.ModelItemsAllViews.IsChecked=true;drawing.ModelItemSourceChoice.SelectedIndex=0;Press(drawing.ModelItemsButton);
            await Until(()=>OnlySheet(document).ModelItems.Length==3,drawing);
            Assert.All(OnlySheet(document).ModelItems.Where(i=>i.ViewId!=top.Id),i=>Assert.Equal((DrawingFeatureDimension.HoleDepth,6.0),(i.Property!.Value,i.Value)));
            // Taken off the chosen view, then off every view.
            drawing.ModelItemsAllViews.IsChecked=false;drawing.ViewList.SelectedItem=Listed(top.Id);Dispatcher.UIThread.RunJobs();Press(drawing.RemoveModelItemsButton);
            await Until(()=>OnlySheet(document).ModelItems.Length==2&&OnlySheet(document).ModelItems.All(i=>i.ViewId!=top.Id),drawing);
            drawing.ModelItemsAllViews.IsChecked=true;Press(drawing.RemoveModelItemsButton);
            await Until(()=>OnlySheet(document).ModelItems.IsEmpty,drawing);
        }
        finally{await CloseAsync(services,window,drawing);}
    }

    /// <summary>
    /// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: EditorWindowTests.ThePartsListSettingsOfTheDrawingWindowSetTheSheetsColumns):
    /// the parts list settings. The sheet draws the older three columns until a column is added; a header is kept with Enter, a width
    /// that is not a number is refused and says why, a kind or alignment takes effect when chosen, a column moves and is removed with
    /// its buttons, and Default columns gives the sheet's own columns up again. Every change is one undo step and the sheet shows it.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePartsListSettingsSetTheSheetsColumns()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            var sheetId=OnlySheet(document).Id;var part=document.Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Single().Id;
            await document.Session.ExecuteAsync(CustomPropertyCommands.Add(part,new("Part number",CustomPropertyType.Text,"BR-100")));
            await document.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheetId,Guid.NewGuid(),"Front",DrawingViewKind.Front,new(170,110),1));
            await document.Session.ExecuteAsync(DrawingAnnotationCommands.InsertPartsList(sheetId,new(30,30)));
            drawing.InspectorTabs.SelectedIndex=3;drawing.PartsListColumnsOptions.IsExpanded=true;Render();
            var list=drawing.PartsListColumnList;
            await Until(()=>OnlySheet(document).PartsList.Length==1&&list.ItemCount==3,drawing);
            Assert.Empty(OnlySheet(document).PartsListColumns);
            Assert.Contains("Part number",(IEnumerable<string>)drawing.PartsListColumnProperty.ItemsSource!);
            DrawingSheetCanvas Canvas()=>Assert.IsType<DrawingSheetCanvas>(drawing.PaperHost.Child);

            // Added: a column for the part number, chosen; the sheet shows it.
            Press(drawing.AddPartsListColumnButton);
            await Until(()=>OnlySheet(document).PartsListColumns.Length==4&&list.SelectedIndex==3,drawing);
            Assert.Equal(DrawingPartsListColumnKind.Property,((DrawingPartsListColumnKindChoice)drawing.PartsListColumnKind.SelectedItem!).Kind);
            Assert.True(drawing.PartsListColumnPropertyPanel.IsVisible);Assert.Equal("Part number",drawing.PartsListColumnProperty.Text);
            await Until(()=>Canvas().Page!.Labels.Any(l=>l.Text=="BR-100"),drawing);
            // The header with Enter; a width that is no number is refused.
            drawing.PartsListColumnHeader.Focus();Dispatcher.UIThread.RunJobs();
            drawing.PartsListColumnHeader.Text="Number";Ui.Key(drawing.PartsListColumnHeader,Key.Enter);
            await Until(()=>OnlySheet(document).PartsListColumns[3].Header=="Number",drawing);
            drawing.PartsListColumnWidth.Focus();Dispatcher.UIThread.RunJobs();
            drawing.PartsListColumnWidth.Text="wide";Ui.Key(drawing.PartsListColumnWidth,Key.Enter);
            Assert.Contains(Strings.DrawingPartsListWidth,drawing.Status.Text);Assert.Equal(30,OnlySheet(document).PartsListColumns[3].WidthMm);
            drawing.PartsListColumnWidth.Text="24";Ui.Key(drawing.PartsListColumnWidth,Key.Enter);
            await Until(()=>OnlySheet(document).PartsListColumns[3].WidthMm==24,drawing);
            drawing.PartsListColumnAlignment.SelectedIndex=2;
            await Until(()=>OnlySheet(document).PartsListColumns[3].Alignment==DrawingTextAlignment.Right,drawing);
            Assert.Equal(3,list.SelectedIndex);
            // Moved up: the column stays chosen; the first column shows the quantity instead and its header follows.
            Press(drawing.MoveUpPartsListColumnButton);
            await Until(()=>OnlySheet(document).PartsListColumns[2].Header=="Number"&&list.SelectedIndex==2,drawing);
            list.SelectedIndex=0;Dispatcher.UIThread.RunJobs();Assert.False(drawing.MoveUpPartsListColumnButton.IsEnabled);
            drawing.PartsListColumnKind.SelectedItem=drawing.PartsListColumnKind.Items.OfType<DrawingPartsListColumnKindChoice>().Single(k=>k.Kind==DrawingPartsListColumnKind.Quantity);
            await Until(()=>OnlySheet(document).PartsListColumns[0].Kind==DrawingPartsListColumnKind.Quantity,drawing);
            Assert.Equal(DrawingPartsListColumns.Caption(DrawingPartsListColumnKind.Quantity,OnlySheet(document).Template?.Language),OnlySheet(document).PartsListColumns[0].Header);
            Assert.False(drawing.PartsListColumnPropertyPanel.IsVisible);
            // Removed; undo brings it back; the default columns again.
            Press(drawing.RemovePartsListColumnButton);
            await Until(()=>OnlySheet(document).PartsListColumns.Length==3,drawing);
            await document.Session.UndoAsync();await Until(()=>list.ItemCount==4,drawing);
            Press(drawing.DefaultPartsListColumnsButton);
            await Until(()=>OnlySheet(document).PartsListColumns.IsEmpty&&list.ItemCount==3,drawing);
            await Until(()=>!Canvas().Page!.Labels.Any(l=>l.Text=="BR-100"),drawing);
        }
        finally{await CloseAsync(services,window,drawing);}
    }
}
