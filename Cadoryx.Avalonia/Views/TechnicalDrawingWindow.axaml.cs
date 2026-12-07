using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Ava.Views.Drawings;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.IO.Drawings;
using Cadoryx.ViewModels;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The drawing sheets of a document (Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml.cs and its partials TechnicalDrawingAnnotations,
/// TechnicalDrawingHoles, TechnicalDrawingManufacturing and TechnicalDrawingTemplates): sheets, views, dimensions, annotations, hole tables,
/// templates, PDF/DXF/DWG export and printing, every change made by a command of the document. Opened per document by the main window
/// (<see cref="DrawingWindows"/>), owned by it and modeless.
/// <para>
/// While an editor window is open, the window's content takes no input (Cadoryx.wpf/Controls/EditorLock.cs): a press says in the main
/// status bar that an editor is open and brings the editor to the front. The title bar is the system's and stays usable, so the window can
/// still be moved or closed.
/// </para>
/// </summary>
public partial class TechnicalDrawingWindow : Window
{
    private readonly CadDocumentViewModel document=null!;
    private readonly string dialogs="";
    private AssemblyDatumReference? first,second;
    private bool pickingFirst;
    private CancellationTokenSource? calculation;
    private bool closed;
    internal bool IsCalculating=>calculation is not null||annotationPreparing;

    /// <summary>For the designer only.</summary>
    public TechnicalDrawingWindow(){InitializeComponent();}
    public TechnicalDrawingWindow(CadDocumentViewModel document)
    {
        // The window is driven from its code; the document it works on is its data context.
        InitializeComponent();this.document=document;DataContext=document;
        PaperZoom.LayoutTransform=new ScaleTransform(ZoomSlider.Value,ZoomSlider.Value);
        // The questions before printing are asked over the window's own content (WPF asked with a message box).
        dialogs=EditorDialogs.Attach(this);
        AddHandler(PointerPressedEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        HoleTableName.Text=Strings.DrawingHoleTable;
        var strings=Strings.ResourceManager;
        KindChoice.ItemsSource=Enum.GetValues<DrawingViewKind>().Select(kind=>new ViewChoice(kind,
            strings.GetString("DrawingView"+kind,Strings.Culture)??kind.ToString())).ToArray();KindChoice.SelectedIndex=0;
        MeasureChoice.ItemsSource=Enum.GetValues<DrawingMeasureKind>().Select(kind=>new MeasureChoiceItem(kind,
            strings.GetString("DrawingMeasure"+kind,Strings.Culture)??kind.ToString())).ToArray();MeasureChoice.SelectedIndex=0;
        DatumKindChoice.ItemsSource=new[]{new DatumChoice(TopologyKind.Face,strings.GetString("DrawingDatumFace",Strings.Culture)??"Face"),
            new DatumChoice(TopologyKind.Edge,strings.GetString("DrawingDatumEdge",Strings.Culture)??"Edge")};DatumKindChoice.SelectedIndex=0;
        InitializeManufacturing();
        UnitChoice.ItemsSource=new[]{new UnitChoiceItem(LengthUnit.Millimeter,"mm"),
            new UnitChoiceItem(LengthUnit.Centimeter,"cm"),new UnitChoiceItem(LengthUnit.Meter,"m"),
            new UnitChoiceItem(LengthUnit.Inch,"in")};
        UnitChoice.SelectedIndex=0;
        StandardChoice.ItemsSource=Enum.GetValues<DrawingStandard>();StandardChoice.SelectedIndex=0;
        PaperPresetChoice.ItemsSource=new[]{new PaperChoiceItem(null,Strings.DrawingLegacyTemplate)}
            .Concat(Enum.GetValues<DrawingPaperFormat>().Select(p=>new PaperChoiceItem(p,
                p==DrawingPaperFormat.Custom?Strings.DrawingCustomPaper:p.ToString()))).ToArray();
        ProjectionChoice.ItemsSource=new[]{new ProjectionChoiceItem(DrawingProjectionMethod.FirstAngle,Strings.DrawingFirstAngle),
            new ProjectionChoiceItem(DrawingProjectionMethod.ThirdAngle,Strings.DrawingThirdAngle)};
        CaptionLanguageChoice.ItemsSource=new[]{new CaptionChoiceItem(DrawingCaptionLanguage.English,"English"),
            new CaptionChoiceItem(DrawingCaptionLanguage.Chinese,"中文"),new CaptionChoiceItem(DrawingCaptionLanguage.Japanese,"日本語")};
        ProjectionChoice.SelectedIndex=0;CaptionLanguageChoice.SelectedIndex=0;
        HoleOriginChoice.ItemsSource=DrawingHoleOriginOptions.All;HoleOriginChoice.SelectedIndex=0;
        InitializeAnnotations();
        InitializeHoles();
        document.Session.Changed+=OnDocumentChanged;
        document.Detaching+=OnDocumentDetaching;
        document.DrawingDatumPicked+=OnDatumPicked;
        document.DrawingDatumPickFailed+=OnDatumFailed;
        Closed+=(_,_)=>
        {
            closed=true;
            calculation?.Cancel();
            document.CancelDrawingDatumPick();
            document.Session.Changed-=OnDocumentChanged;
            document.Detaching-=OnDocumentDetaching;
            document.DrawingDatumPicked-=OnDatumPicked;
            document.DrawingDatumPickFailed-=OnDatumFailed;
        };
        RenderBook();
    }
    private TechnicalDrawingSheet? Sheet=>SheetList.SelectedItem as TechnicalDrawingSheet;
    private TechnicalDrawingView? View=>ViewList.SelectedItem as TechnicalDrawingView;
    private TechnicalDrawingDimension? Dimension=>DimensionList.SelectedItem as TechnicalDrawingDimension;
    /// <summary>The main window's view model: of the window that owns this one, else of the application's main window.</summary>
    private MainWindowViewModel? Main=>(Owner?.DataContext??MainWindows.Main?.DataContext) as MainWindowViewModel;
    /// <summary>While an editor window is open, a press, a key or typed text in the window is refused (Cadoryx.wpf/Controls/EditorLock.cs).</summary>
    private void OnInputWhileEditing(object? sender,RoutedEventArgs e)
    {
        if(e.Handled||Main is not {IsEditorOpen:true} main)return;
        e.Handled=true;main.RefuseWhileEditing();
    }
    private void OnDocumentDetaching(object? sender,EventArgs e)=>Close();
    private void OnDocumentChanged(object? sender,DocumentChangeSet change)=>Dispatcher.UIThread.Invoke(()=>{if(!closed)RenderBook();});
    private void RenderBook()
    {
        var hatchMaterial=(HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material;
        HatchMaterialChoice.ItemsSource=new[]{new HatchRuleChoice(null,Strings.DrawingHatchDefault)}.Concat(document.Session.Snapshot.Materials.Values
            .OrderBy(m=>m.Name).Select(m=>new HatchRuleChoice(m.Id,m.Name))).ToArray();
        HatchMaterialChoice.SelectedItem=HatchMaterialChoice.Items.OfType<HatchRuleChoice>()
            .FirstOrDefault(r=>r.Material==hatchMaterial)??HatchMaterialChoice.Items[0];
        var sheetId=Sheet?.Id;var viewId=View?.Id;var dimensionId=Dimension?.Id;
        var sheets=document.Session.Snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.CurrentCulture).ToArray();
        SheetList.ItemsSource=sheets;
        SheetList.SelectedItem=sheets.FirstOrDefault(s=>s.Id==sheetId)??sheets.FirstOrDefault();
        if(Sheet is {} sheet)
        {
            ShowRevisions(sheet);
            ViewList.ItemsSource=sheet.Views;
            ViewList.SelectedItem=sheet.Views.FirstOrDefault(v=>v.Id==viewId);
            DimensionList.ItemsSource=sheet.Dimensions;
            DimensionList.SelectedItem=sheet.Dimensions.FirstOrDefault(d=>d.Id==dimensionId);
            ShowPage(sheet,Array.FindIndex(sheets,s=>s.Id==sheet.Id)+1,sheets.Length);
            Status.Text=sheet.Views.FirstOrDefault(v=>v.StaleReason is not null)?.StaleReason??
                sheet.Dimensions.FirstOrDefault(d=>d.StaleReason is not null)?.StaleReason??
                sheet.DatumSymbols.FirstOrDefault(d=>d.StaleReason is not null)?.StaleReason??
                sheet.ControlFrames.FirstOrDefault(f=>f.StaleReason is not null)?.StaleReason??
                sheet.Balloons.FirstOrDefault(b=>b.StaleReason is not null)?.StaleReason??
                sheet.HoleTables.FirstOrDefault(t=>t.StaleReason is not null)?.StaleReason??
                sheet.HoleTables.SelectMany(t=>t.Rows).FirstOrDefault(r=>r.StaleReason is not null)?.StaleReason??string.Empty;
        }
        else{ViewList.ItemsSource=null;DimensionList.ItemsSource=null;PaperHost.Child=null;}
        RenderAnnotations();
        RenderTemplateLibrary();
        RenderHoles();
        UpdateActions();
    }
    private void UpdateActions()
    {
        AddViewButton.IsEnabled=Sheet is not null;
        ApplySheetButton.IsEnabled=Sheet is not null;
        PickFirstButton.IsEnabled=View is not null;
        PickSecondButton.IsEnabled=View is not null;
        AddDimensionButton.IsEnabled=View is not null;
        ApplyHatchButton.IsEnabled=View?.Kind==DrawingViewKind.Section;
        RemoveHatchRuleButton.IsEnabled=ApplyHatchButton.IsEnabled&&
            (HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material is not null;
        // Buttons for the chosen row do nothing without one (2026-12-03 review): off until a row is chosen.
        DeleteSheetButton.IsEnabled=Sheet is not null;
        ReselectViewSourceButton.IsEnabled=DeleteViewButton.IsEnabled=View is not null;
        ApplyDimensionButton.IsEnabled=DeleteDimensionButton.IsEnabled=Dimension is not null;
        var annotation=AnnotationList.SelectedItem as AnnotationRow;
        MoveAnnotationButton.IsEnabled=DeleteAnnotationButton.IsEnabled=annotation is not null;
        RenameAnnotationDatumButton.IsEnabled=annotation is {Kind:0};
        ApplyHoleTableButton.IsEnabled=DeleteHoleTableButton.IsEnabled=HoleTable is not null;
        DeleteHoleRowButton.IsEnabled=HoleRow is not null;
    }
    /// <summary>Whether the user is working in a list (rather than the window choosing its row): then its inspector is brought forward.</summary>
    private static bool IsUsed(Control list)=>list.IsKeyboardFocusWithin||list.IsPointerOver;
    private void SheetChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null)return;
        if(Sheet is not {} sheet){PaperHost.Child=null;return;}
        // An outline being clicked belongs to its view: choosing a sheet without that view drops it.
        if(outlineSketch is {} outlining&&outlining.ViewOn(sheet) is null)outlineSketch=null;
        if(IsUsed(SheetList))InspectorTabs.SelectedIndex=0;
        SheetName.Text=sheet.Name;SheetTitle.Text=sheet.Title;SheetAuthor.Text=sheet.Author??"";
        UnitChoice.SelectedItem=UnitChoice.Items.OfType<UnitChoiceItem>().First(item=>item.Unit==sheet.Unit);
        StandardChoice.SelectedItem=sheet.Standard;
        PaperPresetChoice.SelectedItem=PaperPresetChoice.Items.OfType<PaperChoiceItem>().Single(p=>p.Paper==sheet.Template?.Paper);
        LandscapeCheck.IsChecked=sheet.Template?.Landscape??sheet.WidthMm>=sheet.HeightMm;
        var template=sheet.Template;var margins=template?.Margins??new DrawingFrameMargins();
        ProjectionChoice.SelectedItem=ProjectionChoice.Items.OfType<ProjectionChoiceItem>().Single(p=>
            p.Method==(template?.Projection??(sheet.Standard==DrawingStandard.ASME?DrawingProjectionMethod.ThirdAngle:DrawingProjectionMethod.FirstAngle)));
        CaptionLanguageChoice.SelectedItem=CaptionLanguageChoice.Items.OfType<CaptionChoiceItem>().Single(p=>
            p.Language==(template?.Language??DrawingCaptionLanguage.English));
        MarginLeft.Text=margins.Left.ToString(CultureInfo.CurrentCulture);MarginTop.Text=margins.Top.ToString(CultureInfo.CurrentCulture);
        MarginRight.Text=margins.Right.ToString(CultureInfo.CurrentCulture);MarginBottom.Text=margins.Bottom.ToString(CultureInfo.CurrentCulture);
        var titleBlock=template?.TitleBlock??new DrawingTitleBlock();
        DrawingNumberText.Text=titleBlock.DrawingNumber;RevisionText.Text=titleBlock.Revision;OrganizationText.Text=titleBlock.Organization;
        TitleMaterialText.Text=titleBlock.Material;SurfaceFinishText.Text=titleBlock.SurfaceFinish;GeneralToleranceText.Text=titleBlock.GeneralTolerance;
        DrawnByText.Text=titleBlock.DrawnBy;CheckedByText.Text=titleBlock.CheckedBy;ApprovedByText.Text=titleBlock.ApprovedBy;IssueDateText.Text=titleBlock.IssueDate;
        PaperWidth.Text=sheet.WidthMm.ToString(CultureInfo.CurrentCulture);
        PaperHeight.Text=sheet.HeightMm.ToString(CultureInfo.CurrentCulture);
        ViewList.ItemsSource=sheet.Views;DimensionList.ItemsSource=sheet.Dimensions;
        if(sheet.Views.IsEmpty)
        {
            ViewX.Text=(sheet.WidthMm/2).ToString(CultureInfo.CurrentCulture);
            ViewY.Text=(sheet.HeightMm/2).ToString(CultureInfo.CurrentCulture);
            ViewScale.Text="1";
        }
        if(sheet.Dimensions.IsEmpty)
        {
            DimensionX.Text=(sheet.WidthMm/2).ToString(CultureInfo.CurrentCulture);
            DimensionY.Text=(sheet.HeightMm/2).ToString(CultureInfo.CurrentCulture);
        }
        var sheets=document.Session.Snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.CurrentCulture).ToArray();
        ShowPage(sheet,Math.Max(1,Array.FindIndex(sheets,s=>s.Id==sheet.Id)+1),sheets.Length);
        RenderTemplateLibrary();
        UpdateActions();
    }
    private void ViewChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null)return;
        // Choosing another view drops an outline being clicked on the previous one (a refresh briefly clears the selection: kept).
        if(outlineSketch is {} outlining&&View is {} chosen&&chosen.Id!=outlining.ViewId)outlineSketch=null;
        annotationGeneration++;
        RefreshHoleDatumChoices();
        if(View is not {} view)return;
        if(IsUsed(ViewList))InspectorTabs.SelectedIndex=1;
        ViewX.Text=view.CenterMm.X.ToString(CultureInfo.CurrentCulture);
        ViewY.Text=view.CenterMm.Y.ToString(CultureInfo.CurrentCulture);
        ViewScale.Text=view.Scale.ToString(CultureInfo.CurrentCulture);
        LoadHatchStyle();
        KindChoice.SelectedItem=KindChoice.Items.OfType<ViewChoice>().First(choice=>choice.Kind==view.Kind);
        if(view.DetailCenter is {} focus)
        {
            DetailX.Text=focus.X.ToString(CultureInfo.CurrentCulture);
            DetailY.Text=focus.Y.ToString(CultureInfo.CurrentCulture);
            DetailRadius.Text=view.DetailRadius.ToString(CultureInfo.CurrentCulture);
        }
        ViewGaps.Text=DrawingViewGap.Format(view.Gaps);
        BreakOutline.Text=string.Join("; ",view.BreakBoundary.Select(p=>FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###}")));
        UpdateActions();
    }
    private void KindChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(SectionOptions is null)return;
        // An auxiliary view takes the same direction inputs as a section, without its cut and hatching.
        var chosen=(KindChoice.SelectedItem as ViewChoice)?.Kind;
        // A broken-out section takes the direction and depth of a section and the circle of a detail (in projected millimetres).
        SectionOptions.IsVisible=chosen is DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.BrokenOut;
        HatchOptions.IsVisible=chosen is DrawingViewKind.Section or DrawingViewKind.BrokenOut;
        DetailOptions.IsVisible=chosen is DrawingViewKind.Detail or DrawingViewKind.BrokenOut;
        BreakOutlineOptions.IsVisible=chosen==DrawingViewKind.BrokenOut;
    }
    private void MeasureChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(PickSecondButton is null||SecondEvidence is null)return;
        var needsSecond=(MeasureChoice.SelectedItem as MeasureChoiceItem)?.Kind is
            DrawingMeasureKind.Length or DrawingMeasureKind.Angle or >=DrawingMeasureKind.Horizontal;
        PickSecondButton.IsVisible=needsSecond;
        SecondEvidence.IsVisible=needsSecond;
        if(!needsSecond){second=null;SecondEvidence.Text="—";}
    }
    private void DimensionChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null)return;
        UpdateActions();
        if(Dimension is not {} dimension)return;
        if(IsUsed(DimensionList))InspectorTabs.SelectedIndex=2;
        first=dimension.First;second=dimension.Second;
        FirstEvidence.Text=Evidence(first);SecondEvidence.Text=Evidence(second);
        DimensionX.Text=dimension.TextPositionMm.X.ToString(CultureInfo.CurrentCulture);
        DimensionY.Text=dimension.TextPositionMm.Y.ToString(CultureInfo.CurrentCulture);
        DimensionColor.Text=$"#{dimension.Argb:X8}";
        MeasureChoice.SelectedItem=MeasureChoice.Items.OfType<MeasureChoiceItem>().First(choice=>choice.Kind==dimension.Kind);
        ToleranceUpper.Text=dimension.UpperTolerance.ToString(CultureInfo.CurrentCulture);
        ToleranceLower.Text=dimension.LowerTolerance.ToString(CultureInfo.CurrentCulture);
        DimensionFit.Text=dimension.Fit??"";
    }
    private string Evidence(AssemblyDatumReference? datum)
    {
        if(datum is null)return "—";
        var instance=document.Session.Snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(datum.Path));
        return $"{instance?.Name??datum.Path.Slots[^1].Value.ToString("N")[..8]} · {datum.Geometry} · #{datum.FullTopologyIndex}";
    }
    /// <summary>The number in a box; a refusal that names the box when it holds none.</summary>
    internal static double Number(TextBox box)=>double.TryParse(box.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var n)?n:
        throw new CadValidationException(FieldName(box) is {Length:>0} name?string.Format(CultureInfo.CurrentCulture,Strings.DrawingNumberInvalidFormat,name):Strings.DrawingNumberInvalid);
    /// <summary>A scale as a number (0.5) or as a ratio of drawing to model (1:2).</summary>
    internal static double Scale(TextBox box)
    {
        var parts=(box.Text??"").Replace('：',':').Split(':',StringSplitOptions.TrimEntries);
        double value=parts.Length==2&&double.TryParse(parts[0],NumberStyles.Float,CultureInfo.CurrentCulture,out var drawing)&&
            double.TryParse(parts[1],NumberStyles.Float,CultureInfo.CurrentCulture,out var model)&&model!=0?drawing/model:
            parts.Length==1&&double.TryParse(parts[0],NumberStyles.Float,CultureInfo.CurrentCulture,out var plain)?plain:double.NaN;
        return double.IsFinite(value)&&value>0?value:throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,Strings.DrawingScaleInvalidFormat,FieldName(box)));
    }
    /// <summary>
    /// What a box holds, for a refusal that names it: the label above the box (or above its row of boxes) and the box's own name or tooltip.
    /// </summary>
    internal static string FieldName(TextBox box)
    {
        string? own=AutomationProperties.GetName(box) is {Length:>0} name?name:ToolTip.GetTip(box) as string;
        string? label=null;Control node=box;
        for(int up=0;up<2&&label is null&&node.Parent is Panel panel;up++,node=panel)
        {
            int at=panel.Children.IndexOf(node);
            if(at>0&&panel.Children[at-1] is TextBlock {Text.Length:>0} text)label=text.Text;
        }
        return label is null?own??"":own is null||label.Contains(own,StringComparison.CurrentCulture)?label:label+" · "+own;
    }
    private uint ColorValue()=>uint.TryParse((DimensionColor.Text??"").Trim().TrimStart('#'),NumberStyles.HexNumber,
        CultureInfo.InvariantCulture,out var value)?value:throw new CadValidationException(Strings.DrawingColorInvalid);
    private (TechnicalDrawingSheet Sheet,int Number,int Count)? shownPage;
    /// <summary>A broken-out outline being clicked corner by corner on the selected view (shown on the page while drawn).</summary>
    private DrawingBreakOutlineSketch? outlineSketch;
    private void ShowPage(TechnicalDrawingSheet sheet,int number,int count)
    {
        shownPage=(sheet,number,count);
        var layout=DrawingPageLayout.Create(sheet,number,count);
        if(outlineSketch?.PagePoints(sheet) is {Count:>0} outline)
        {
            var marks=outline.Zip(outline.Skip(1),(a,b)=>new DrawingPageLine(a,b,false,.35)).ToList();
            foreach(var corner in outline)marks.Add(new(new(corner.X-.8,corner.Y),new(corner.X+.8,corner.Y),false,.35));
            layout=layout with{Lines=layout.Lines.AddRange(marks)};
        }
        var canvas=new DrawingSheetCanvas(layout);
        canvas.PaperClicked+=OnPaperClicked;PaperHost.Child=canvas;
    }
    /// <summary>Starts clicking a broken-out outline on the selected drawn view (clicking the first corner again closes it); while
    /// an outline is being clicked, the button cancels it.</summary>
    private void DrawBreakOutline(object? sender,RoutedEventArgs e)
    {
        if(outlineSketch is {IsClosed:false})
        {
            outlineSketch=null;Status.Text=Strings.CanceledStatus;
            if(shownPage is {} shown)ShowPage(shown.Sheet,shown.Number,shown.Count);
            return;
        }
        if(View is not {Strokes.IsDefaultOrEmpty:false} view){Status.Text=Strings.DrawingBreakOutlineNeedsView;return;}
        outlineSketch=new(view.Id);BreakOutline.Text="";
        Status.Text=Strings.DrawingBreakOutlineDrawHint;
        if(shownPage is {} page)ShowPage(page.Sheet,page.Number,page.Count);
    }
    private async void OnPaperClicked(object? sender,Point2d point)
    {
        if(outlineSketch is {IsClosed:false} sketch&&shownPage is {} shownSheet&&sketch.ViewOn(shownSheet.Sheet) is not null)
        {
            var closedOutline=sketch.Click(shownSheet.Sheet,point);BreakOutline.Text=sketch.Text;
            if(closedOutline)Status.Text=Strings.DrawingBreakOutlineClosed;
            if(shownPage is {} page)ShowPage(page.Sheet,page.Number,page.Count);
            return;
        }
        DimensionX.Text=point.X.ToString("0.##",CultureInfo.CurrentCulture);
        DimensionY.Text=point.Y.ToString("0.##",CultureInfo.CurrentCulture);
        if(Sheet is {} sheet&&Dimension is {} dimension)
            await ExecuteAsync(TechnicalDrawingCommands.MoveDimension(sheet.Id,dimension.Id,point));
    }
    private Task ExecuteAsync(ICadDocumentCommand command)=>ExecutePreparedAsync(_=>Task.FromResult(command));
    private async Task ExecutePreparedAsync(Func<CancellationToken,Task<ICadDocumentCommand>> prepare)
    {
        if(closed||calculation is not null)return;
        using var cancel=new CancellationTokenSource();calculation=cancel;
        AuthorActions.IsEnabled=OutputActions.IsEnabled=DrawingWorkspace.IsEnabled=false;
        CancelCalculationButton.IsEnabled=true;CancelCalculationButton.IsVisible=true;
        try
        {
            Status.Text="…";
            var command=await prepare(cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            await document.Session.ExecuteAsync(command,cancel.Token);outlineSketch=null;
            if(!closed)RenderBook();
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested)
        {if(!closed)Status.Text=Strings.CanceledStatus;}
        catch(Exception error){if(!closed)Status.Text=CadMessageText.Of(error);}
        finally
        {
            calculation=null;
            if(!closed)
            {
                AuthorActions.IsEnabled=OutputActions.IsEnabled=DrawingWorkspace.IsEnabled=true;
                CancelCalculationButton.IsVisible=false;
                UpdateActions();
            }
        }
    }
    private void CancelCalculation(object? sender,RoutedEventArgs e)
    {
        if(calculation is null)return;
        CancelCalculationButton.IsEnabled=false;
        calculation.Cancel();
    }
    private async void AddSheet(object? sender,RoutedEventArgs e)
    {
        InspectorTabs.SelectedIndex=0;
        await ExecuteAsync(TechnicalDrawingCommands.AddSheet(
            DrawingSheetTemplate.Create(Strings.DrawingSheetTab+" "+(document.Session.Snapshot.DrawingSheets.Count+1),
                language:CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
                    {"zh"=>DrawingCaptionLanguage.Chinese,"ja"=>DrawingCaptionLanguage.Japanese,_=>DrawingCaptionLanguage.English})));
    }
    private async void DeleteSheet(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet)await ExecuteAsync(TechnicalDrawingCommands.DeleteSheet(sheet.Id));}
    private async void ApplySheet(object? sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet)await ExecuteAsync(TechnicalDrawingCommands.EditSheet(sheet.Id,SheetName.Text??"",
            Number(PaperWidth),Number(PaperHeight),((UnitChoiceItem)UnitChoice.SelectedItem!).Unit,SheetTitle.Text??"",SheetAuthor.Text??"",
            (DrawingStandard)StandardChoice.SelectedItem!,ReadTemplate(),
            useLegacyTemplate:(PaperPresetChoice.SelectedItem as PaperChoiceItem)?.Paper is null));}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private void PaperFormatChanged(object? sender,SelectionChangedEventArgs e)=>SetPresetPaperSize();
    private void PaperOrientationChanged(object? sender,RoutedEventArgs e)=>SetPresetPaperSize();
    private void SetPresetPaperSize()
    {
        if(PaperWidth is null||PaperPresetChoice?.SelectedItem is not PaperChoiceItem {Paper:{} paper}||paper==DrawingPaperFormat.Custom)return;
        var size=DrawingSheetTemplate.PaperSize(paper,LandscapeCheck.IsChecked==true);
        PaperWidth.Text=size.Width.ToString(CultureInfo.CurrentCulture);PaperHeight.Text=size.Height.ToString(CultureInfo.CurrentCulture);
    }
    private DrawingSheetTemplate? ReadTemplate()=>
        (PaperPresetChoice.SelectedItem as PaperChoiceItem)?.Paper is {} paper?
        new(paper,LandscapeCheck.IsChecked==true,((ProjectionChoiceItem)ProjectionChoice.SelectedItem!).Method,
            ((CaptionChoiceItem)CaptionLanguageChoice.SelectedItem!).Language,
            new(Number(MarginLeft),Number(MarginTop),Number(MarginRight),Number(MarginBottom)),
            new(DrawingNumberText.Text??"",RevisionText.Text??"",OrganizationText.Text??"",TitleMaterialText.Text??"",
                SurfaceFinishText.Text??"",GeneralToleranceText.Text??"",DrawnByText.Text??"",CheckedByText.Text??"",
                ApprovedByText.Text??"",IssueDateText.Text??""))
        {CustomFields=Sheet?.Template?.CustomFields??[],Notes=Sheet?.Template?.Notes??[],Zones=Sheet?.Template?.Zones}:null;
    private async void AddView(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        InspectorTabs.SelectedIndex=1;
        try
        {
            var choice=(ViewChoice)KindChoice.SelectedItem!;var kind=choice.Kind;
            var center=new Point2d(string.IsNullOrWhiteSpace(ViewX.Text)?sheet.WidthMm/2:Number(ViewX),
                string.IsNullOrWhiteSpace(ViewY.Text)?sheet.HeightMm/2:Number(ViewY));
            var scale=string.IsNullOrWhiteSpace(ViewScale.Text)?1:Scale(ViewScale);
            Guid? parent=kind==DrawingViewKind.Detail||LinkParentCheck.IsChecked==true?
                View?.Id??throw new CadValidationException(Strings.DrawingParentViewRequired):null;
            Vector3d? normal=kind is DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.BrokenOut?
                new Vector3d(Number(NormalX),Number(NormalY),Number(NormalZ)).Normalized():null;
            await ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),
                $"{choice.Name} {sheet.Views.Length+1}",kind,center,scale,document.Selection.Occurrence,
                parentView:parent,sectionNormal:normal,sectionOffsetMm:kind is DrawingViewKind.Section or DrawingViewKind.BrokenOut?Number(SectionOffset):0,
                detailCenter:kind is DrawingViewKind.Detail or DrawingViewKind.BrokenOut?new(Number(DetailX),Number(DetailY)):null,
                detailRadius:kind is DrawingViewKind.Detail or DrawingViewKind.BrokenOut?Number(DetailRadius):0,
                hatching:kind is DrawingViewKind.Section or DrawingViewKind.BrokenOut?ReadHatching():null,
                breakBoundary:kind==DrawingViewKind.BrokenOut?TechnicalDrawingView.ParseBreakOutline(BreakOutline.Text??""):null));
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    // Overall sizes and hole diameters of the selected view, added as ordinary dimensions.
    private async void AutoDimension(object? sender,RoutedEventArgs e)
    {
        try
        {
            if(Sheet is not {} sheet||View is not {} view)return;
            var (origin,references,problem)=DrawingHoleOriginOptions.Resolve(HoleOriginChoice.SelectedItem as DrawingHoleOriginOption,first,second);
            if(problem is not null){Status.Text=problem;return;}
            await ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,view.Id,origin,references));
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void EditView(object? sender,RoutedEventArgs e)
    {
        try
        {
            if(Sheet is not {} sheet||View is not {} view)return;
            await ExecuteAsync(TechnicalDrawingCommands.EditView(sheet.Id,view.Id,new(Number(ViewX),Number(ViewY)),Scale(ViewScale)));
            // A broken-out view also takes its break from the boxes: the outline when one is typed, else the circle.
            if(view.Kind==DrawingViewKind.BrokenOut)
            {
                await ExecuteAsync(TechnicalDrawingCommands.EditBreakOutline(sheet.Id,view.Id,TechnicalDrawingView.ParseBreakOutline(BreakOutline.Text??""),
                    new(Number(DetailX),Number(DetailY)),Number(DetailRadius)));
            }
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private void LoadHatchStyle()
    {
        if(HatchAngle is null||HatchMaterialChoice.SelectedItem is not HatchRuleChoice choice)return;
        var settings=View?.Hatching??DrawingSectionHatching.Automatic;
        var style=settings.Materials.FirstOrDefault(r=>r.Material==choice.Material)?.Style??settings.Default;
        HatchAngle.Text=style.AngleDegrees.ToString(CultureInfo.CurrentCulture);
        HatchSpacing.Text=style.SpacingMm.ToString(CultureInfo.CurrentCulture);
        HatchEnabled.IsChecked=style.Enabled;HatchAlternate.IsChecked=settings.AlternateSources;
        HatchAlternate.IsEnabled=choice.Material is null;
    }
    private void HatchMaterialChanged(object? sender,SelectionChangedEventArgs e)
    {LoadHatchStyle();if(document is not null)UpdateActions();}
    private DrawingSectionHatching ReadHatching()
    {
        var settings=View?.Hatching??DrawingSectionHatching.Automatic;
        var style=new DrawingHatchStyle(Number(HatchAngle),Number(HatchSpacing),HatchEnabled.IsChecked==true);
        style.Validate();
        return (HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material is {} material?
            settings with{Materials=[..settings.Materials.Where(r=>r.Material!=material),new(material,style)]}:
            settings with{Default=style,AlternateSources=HatchAlternate.IsChecked==true};
    }
    private async void ApplyHatching(object? sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&View is {} view)
            await ExecuteAsync(TechnicalDrawingCommands.SetSectionHatching(sheet.Id,view.Id,ReadHatching()));}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void RemoveHatchRule(object? sender,RoutedEventArgs e)
    {
        if(Sheet is {} sheet&&View is {} view&&
            (HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material is {} material)
        {
            var settings=view.Hatching??DrawingSectionHatching.Automatic;
            await ExecuteAsync(TechnicalDrawingCommands.SetSectionHatching(sheet.Id,view.Id,
                settings with{Materials=[..settings.Materials.Where(r=>r.Material!=material)]}));
        }
    }
    private async void ReselectView(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&View is {} view)await ExecuteAsync(TechnicalDrawingCommands.ReselectView(sheet.Id,view.Id,document.Selection.Occurrence));}
    private async void DeleteView(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&View is {} view)await ExecuteAsync(TechnicalDrawingCommands.DeleteView(sheet.Id,view.Id));}
    private async void RefreshViews(object? sender,RoutedEventArgs e)=>await ExecuteAsync(TechnicalDrawingCommands.Refresh());
    private void PickFirst(object? sender,RoutedEventArgs e)=>Pick(true);
    private void PickSecond(object? sender,RoutedEventArgs e)=>Pick(false);
    private void Pick(bool isFirst)
    {
        InspectorTabs.SelectedIndex=2;
        pickingFirst=isFirst;Status.Text=Strings.ResourceManager.GetString("DrawingStatusPick",Strings.Culture)??"Pick a face or edge.";
        document.RequestDrawingDatumPick(((DatumChoice)DatumKindChoice.SelectedItem!).Kind);
        Owner?.Activate();
    }
    private void OnDatumPicked(object? sender,AssemblyDatumReference datum)
    {
        if(pickingFirst){first=datum;FirstEvidence.Text=Evidence(datum);}
        else{second=datum;SecondEvidence.Text=Evidence(datum);}
        Status.Text=string.Empty;Activate();
    }
    private void OnDatumFailed(object? sender,string message){Status.Text=message;Activate();}
    private async Task StoreDimension(bool replace)
    {
        if(Sheet is not {} sheet||View is not {} view||first is null)throw CadMessage.Failure("Ui.SelectViewAndFirstDatum","Select a view and first datum.");
        var kind=((MeasureChoiceItem)MeasureChoice.SelectedItem!).Kind;
        var dimension=new TechnicalDrawingDimension(replace?Dimension?.Id??throw CadMessage.Failure("Ui.SelectDimension","Select a dimension."):Guid.NewGuid(),
            view.Id,kind,first,second,new(Number(DimensionX),Number(DimensionY)),0,ColorValue());
        await ExecuteAsync(replace?TechnicalDrawingCommands.ReselectDimension(sheet.Id,dimension):
            TechnicalDrawingCommands.AddDimension(sheet.Id,dimension));
    }
    private async void AddDimension(object? sender,RoutedEventArgs e)
    {InspectorTabs.SelectedIndex=2;try{await StoreDimension(false);}catch(Exception error){Status.Text=CadMessageText.Of(error);}}
    private async void ReselectDimension(object? sender,RoutedEventArgs e)
    {try{await StoreDimension(true);}catch(Exception error){Status.Text=CadMessageText.Of(error);}}
    private async void DeleteDimension(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&Dimension is {} dimension)await ExecuteAsync(TechnicalDrawingCommands.DeleteDimension(sheet.Id,dimension.Id));}
    private async void ApplyDimension(object? sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&Dimension is {} dimension)
            await ExecuteAsync(TechnicalDrawingCommands.MoveDimension(sheet.Id,dimension.Id,
                new(Number(DimensionX),Number(DimensionY)),ColorValue()));}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void ApplyTolerance(object? sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&Dimension is {} dimension)
            await ExecuteAsync(TechnicalDrawingCommands.SetDimensionTolerance(sheet.Id,dimension.Id,
                Number(ToleranceUpper),Number(ToleranceLower)));}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private static void EnsureCurrent(DocumentSnapshot snapshot)
    {
        if(snapshot.DrawingSheets.Values.SelectMany(s=>s.Views).Any(v=>v.StaleReason is not null)||
           snapshot.DrawingSheets.Values.SelectMany(s=>s.Dimensions).Any(d=>d.StaleReason is not null)||
           snapshot.DrawingSheets.Values.Any(s=>s.DatumSymbols.Any(d=>d.StaleReason is not null)||
               s.ControlFrames.Any(f=>f.StaleReason is not null)||s.WeldSymbols.Any(w=>w.StaleReason is not null)||s.SurfaceFinishSymbols.Any(f=>f.StaleReason is not null)||
               s.CentreMarks.Any(c=>c.StaleReason is not null)||s.Balloons.Any(b=>b.StaleReason is not null)||
               s.HoleTables.Any(t=>t.StaleReason is not null||t.Rows.Any(r=>r.StaleReason is not null))))
            throw CadMessage.Failure("Ui.RefreshStaleDrawingReferences","Refresh or reselect stale drawing references before delivery.");
    }
    private async void ExportPdf(object? sender,RoutedEventArgs e)
    {
        try
        {
            var snapshot=document.Session.Snapshot;EnsureCurrent(snapshot);
            var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName=CadFileDialogs.SafeName(document.DisplayName+".pdf"),DefaultExtension="pdf",
                FileTypeChoices=CadFileDialogs.Types("PDF|*.pdf|DXF|*.dxf|DWG|*.dwg"),ShowOverwritePrompt=true
            });
            if(file?.TryGetLocalPath() is not {} path)return;
            // The same sheets as vectors for other CAD programs (DXF), or for printing and review (PDF).
            if(Path.GetExtension(path).Equals(".dxf",StringComparison.OrdinalIgnoreCase))TechnicalDrawingDxf.Write(snapshot,path);
            else if(Path.GetExtension(path).Equals(".dwg",StringComparison.OrdinalIgnoreCase))Cadoryx.Dwg.TechnicalDrawingDwg.Write(snapshot,path);
            else TechnicalDrawingPdf.Write(snapshot,path);Status.Text=Path.GetFileName(path);
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    /// <summary>The sheets as printed pages, in the order they are printed.</summary>
    internal static DrawingPageLayout[] PrintedPages(DocumentSnapshot snapshot)
    {
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        return sheets.Select((sheet,index)=>DrawingPageLayout.Create(sheet,index+1,sheets.Length)).ToArray();
    }
    /// <summary>
    /// Prints the sheets through the system's print dialog (WPF: PrintDialog and XPS, a print ticket per page). The dialog starts lying as
    /// the first sheet does; each sheet is then printed on its own paper and lying as it lies, with the rest of the dialog's settings. Before
    /// printing, the printer is asked what it makes of each sheet, and the window asks when it does not have a sheet's paper at a chosen
    /// scale (the drawing scale may be wrong on paper) and when part of a sheet lies outside the printable area.
    /// </summary>
    private async void Print(object? sender,RoutedEventArgs e)
    {
        try
        {
            var snapshot=document.Session.Snapshot;EnsureCurrent(snapshot);
            var (percent,fit,offsetX,offsetY)=PrintChoice();
            var pages=PrintedPages(snapshot);
            if(pages.Length==0)return;
            using var job=Win32PrintJob.Begin(this,snapshot.Name,DrawingPrintDocument.PaperFor(pages[0]).Landscape);
            if(job is null)return;
            // Ask what the printer makes of each page before printing: paper it does not have comes out scaled or cut off.
            // At a chosen scale the sheet keeps its paper; fitting uses the paper chosen in the dialog.
            var plan=DrawingPrintDocument.Plan(pages,job.Settings,new DrawingPrintOptions(percent,fit,offsetX,offsetY),job.Prepare);
            var missing=plan.Where(p=>!p.HasPaper).Select(p=>p.Page).ToArray();
            if(missing.Length>0&&!await AskAsync(string.Format(CultureInfo.CurrentCulture,Text("DrawingPrintPaperMissing","{0} cannot print these sheets on their paper at full size: {1}. The drawing scale may be wrong on paper. Print anyway?"),job.PrinterName,
                string.Join(", ",missing.Select(p=>$"{p.WidthMm:0.#} × {p.HeightMm:0.#} mm").Distinct()))))return;
            if(plan.Any(p=>!p.FitsPrintableArea)&&!await AskAsync(Text("DrawingPrintCutOff","Part of the drawing lies outside the area this printer can print and will be cut off. Print anyway?")))return;
            DrawingPrintDocument.Print(job,plan);
            job.End();
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    /// <summary>A question before printing, over the window's content; true when the user prints anyway.</summary>
    private async Task<bool> AskAsync(string message)=>
        await DialogHosts.Require(dialogs).Show(new ConfirmationDialog(Title??"",message,Strings.DrawingPrint)) is string answer&&answer==ConfirmationDialogResult.Accept;
    private void ZoomChanged(object? sender,RangeBaseValueChangedEventArgs e)
    {
        if(PaperZoom is not null)PaperZoom.LayoutTransform=new ScaleTransform(e.NewValue,e.NewValue);
    }
}
