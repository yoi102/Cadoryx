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
using Cadoryx.ViewModels.Drawings;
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
/// TechnicalDrawingHoles, TechnicalDrawingManufacturing, TechnicalDrawingSheetTools and TechnicalDrawingTemplates): sheets, views, dimensions,
/// annotations, hole tables, templates, PDF/DXF/DWG export and printing, every change made by a command of the document. Opened per document
/// by the main window (<see cref="DrawingWindows"/>), owned by it and modeless.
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
    private CancellationTokenSource? calculation;
    private bool closed;
    internal bool IsCalculating=>calculation is not null||annotationPreparing;

    /// <summary>For the designer only.</summary>
    public TechnicalDrawingWindow(){InitializeComponent();sheetTool=null!;}
    public TechnicalDrawingWindow(CadDocumentViewModel document)
    {
        // The window is driven from its code; the document it works on is its data context.
        InitializeComponent();this.document=document;DataContext=document;sheetTool=new(document);
        ZoomFactor=DrawingZoomScale.DefaultZoom;ApplyZoom(ZoomFactor);
        DeferUpdatesCheck.IsChecked=document.Session.DeferDrawingUpdates;
        PaperScroll.AddHandler(PointerWheelChangedEvent,OnPaperWheel,RoutingStrategies.Tunnel);
        PaperScroll.AddHandler(PointerPressedEvent,OnPaperMiddleDown,RoutingStrategies.Tunnel);
        PaperScroll.AddHandler(PointerMovedEvent,OnPaperMiddleMove,RoutingStrategies.Tunnel);
        PaperScroll.AddHandler(PointerReleasedEvent,OnPaperMiddleUp,RoutingStrategies.Tunnel);
        // The questions before printing are asked over the window's own content (WPF asked with a message box).
        dialogs=EditorDialogs.Attach(this);
        AddHandler(PointerPressedEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent,OnInputWhileEditing,RoutingStrategies.Tunnel);
        HoleTableName.Text=Strings.DrawingHoleTable;
        KindChoice.ItemsSource=DrawingWindowChoiceLists.ViewChoices();KindChoice.SelectedIndex=0;
        AddSectionPathChoices();
        MeasureChoice.ItemsSource=DrawingWindowChoiceLists.MeasureChoices();
        MeasureChoice.SelectedIndex=0;
        InitializeManufacturing();
        UnitChoice.ItemsSource=DrawingWindowChoiceLists.UnitChoices();
        UnitChoice.SelectedIndex=0;
        StandardChoice.ItemsSource=Enum.GetValues<DrawingStandard>();StandardChoice.SelectedIndex=0;
        PaperPresetChoice.ItemsSource=DrawingWindowChoiceLists.PaperChoices();
        ProjectionChoice.ItemsSource=DrawingWindowChoiceLists.ProjectionChoices();
        CaptionLanguageChoice.ItemsSource=DrawingWindowChoiceLists.CaptionLanguageChoices();
        ProjectionChoice.SelectedIndex=0;CaptionLanguageChoice.SelectedIndex=0;
        HoleOriginChoice.ItemsSource=DrawingHoleOriginOptions.All;HoleOriginChoice.SelectedIndex=0;
        ModelItemSourceChoice.ItemsSource=DrawingModelItemSourceOptions.All;ModelItemSourceChoice.SelectedIndex=0;
        InitializeAnnotations();
        InitializeHoles();
        InitializeFlatPattern();
        InitializeSheetTools();
        InitializeNotes();
        InitializePartsListColumns();
        document.Session.Changed+=OnDocumentChanged;
        document.Detaching+=OnDocumentDetaching;
        document.DrawingDatumPickFailed+=OnDatumFailed;
        Closed+=(_,_)=>
        {
            closed=true;
            calculation?.Cancel();
            document.CancelDrawingDatumPick();
            document.Session.Changed-=OnDocumentChanged;
            document.Detaching-=OnDocumentDetaching;
            document.DrawingDatumPickFailed-=OnDatumFailed;
            // 2026-12-14: "Defer 3D updates" ends with this window; the views it put off are projected now.
            _=document.EndDrawingUpdateDeferralAsync();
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
        filling++;
        try{RenderBookFields();}
        finally{filling--;}
    }
    private void RenderBookFields()
    {
        var hatchMaterial=(HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material;
        HatchMaterialChoice.ItemsSource=DrawingWindowChoiceLists.HatchRuleChoices(document.Session.Snapshot);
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
            Status.Text=Cadoryx.ViewModels.DrawingStaleText.Of(DrawingWindowChoiceLists.FirstStaleReason(sheet));
        }
        else{ViewList.ItemsSource=null;DimensionList.ItemsSource=null;PaperHost.Child=null;}
        RenderAnnotations();
        RenderTemplateLibrary();
        RenderHoles();
        RenderNotes();
        RenderPartsListColumns();
        RenderFlatPattern();
        UpdateActions();
    }
    private void UpdateActions()
    {
        AddViewButton.IsEnabled=StandardViewsButton.IsEnabled=Sheet is not null;
        ProjectedViewButton.IsEnabled=View is {} parent&&DrawingProjectionAxes.IsOrthographic(parent.Kind);
        AddDimensionButton.IsEnabled=Sheet is {Views.IsEmpty:false};
        RemoveHatchRuleButton.IsEnabled=View?.Kind==DrawingViewKind.Section&&
            (HatchMaterialChoice.SelectedItem as HatchRuleChoice)?.Material is not null;
        // Buttons for the chosen row do nothing without one (2026-12-03 review): off until a row is chosen.
        DeleteSheetButton.IsEnabled=Sheet is not null;
        ReselectViewSourceButton.IsEnabled=DeleteViewButton.IsEnabled=View is not null;
        RedrawSectionLineButton.IsEnabled=View is {Kind:DrawingViewKind.Section,ParentView:not null};
        ReselectDimensionButton.IsEnabled=DeleteDimensionButton.IsEnabled=Dimension is not null;
        ContinueSetButton.IsEnabled=Dimension is {} member&&DrawingLinearDimensions.IsDirectional(member.Kind);
        var annotation=AnnotationList.SelectedItem as AnnotationRow;
        DeleteAnnotationButton.IsEnabled=annotation is not null;
        AutoBalloonButton.IsEnabled=View is not null&&Sheet is {PartsList.IsEmpty:false};
        DeleteHoleTableButton.IsEnabled=HoleTable is not null;
        DeleteHoleRowButton.IsEnabled=HoleRow is not null;
        // 2026-12-09: a balloon takes its number from the parts list when the sheet has one; no number is typed then.
        AnnotationNamePanel.IsVisible=AnnotationType.SelectedIndex==0||AnnotationType.SelectedIndex==2&&Sheet is not {PartsList.IsEmpty:false};
        UpdateFlatFields();
    }
    /// <summary>Whether the user is working in a list (rather than the window choosing its row): then its inspector is brought forward.</summary>
    private static bool IsUsed(Control list)=>list.IsKeyboardFocusWithin||list.IsPointerOver;
    private void SheetChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null)return;
        filling++;
        try{ShowSheetFields();}
        finally{filling--;}
    }
    private void ShowSheetFields()
    {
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
        ShowPartsTable(sheet);
        RenderPartsListColumns();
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
        filling++;
        try{ShowViewFields();}
        finally{filling--;}
    }
    private void ShowViewFields()
    {
        // Choosing another view drops an outline being clicked on the previous one (a refresh briefly clears the selection: kept).
        if(outlineSketch is {} outlining&&View is {} chosen&&chosen.Id!=outlining.ViewId)outlineSketch=null;
        annotationGeneration++;
        RefreshHoleDatumChoices();
        if(View is not {} view){UpdateKindFields();UpdateActions();return;}
        if(IsUsed(ViewList))InspectorTabs.SelectedIndex=1;
        ViewX.Text=view.CenterMm.X.ToString(CultureInfo.CurrentCulture);
        ViewY.Text=view.CenterMm.Y.ToString(CultureInfo.CurrentCulture);
        ViewScale.Text=view.Scale.ToString(CultureInfo.CurrentCulture);
        SectionOffset.Text=view.SectionOffsetMm.ToString(CultureInfo.CurrentCulture);
        LoadHatchStyle();
        KindChoice.SelectedItem=KindChoice.Items.OfType<ViewChoice>().First(choice=>choice.Kind==view.Kind&&choice.Path==view.SectionPath?.Kind);
        if(view.DetailCenter is {} focus)
        {
            DetailX.Text=focus.X.ToString(CultureInfo.CurrentCulture);
            DetailY.Text=focus.Y.ToString(CultureInfo.CurrentCulture);
            DetailRadius.Text=view.DetailRadius.ToString(CultureInfo.CurrentCulture);
        }
        ViewGaps.Text=DrawingViewGap.Format(view.Gaps);
        BreakOutline.Text=string.Join("; ",view.BreakBoundary.Select(p=>FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###}")));
        UpdateKindFields();UpdateActions();
        ShowCurrentPage();
    }
    private void KindChanged(object? sender,SelectionChangedEventArgs e)=>UpdateKindFields();
    /// <summary>
    /// 2026-12-09: only the fields the chosen kind (or the selected view) uses are shown. A section or auxiliary view is made by
    /// drawing its line on the selected view, so neither takes a typed direction; a section keeps its depth, and a broken-out view
    /// looks along the selected view with its depth and break circle or outline. An aligned view has its parent's scale.
    /// </summary>
    private void UpdateKindFields()
    {
        if(SectionOptions is null||KindChoice is null)return;
        var chosen=(KindChoice.SelectedItem as ViewChoice)?.Kind;var view=View;
        SectionOptions.IsVisible=chosen==DrawingViewKind.BrokenOut||chosen==DrawingViewKind.Section&&view is {Kind:DrawingViewKind.Section,SectionPath:null};
        HatchOptions.IsVisible=chosen is DrawingViewKind.Section or DrawingViewKind.BrokenOut;
        DetailOptions.IsVisible=chosen==DrawingViewKind.BrokenOut||chosen==DrawingViewKind.Detail&&view?.Kind==DrawingViewKind.Detail;
        BreakOutlineOptions.IsVisible=chosen==DrawingViewKind.BrokenOut;
        LinkParentCheck.IsVisible=chosen is not (DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.Detail or DrawingViewKind.BrokenOut);
        ViewScale.IsVisible=view is not {AlignedToParent:true};
        ShowFlatFields();
    }
    private void MeasureChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(SecondEvidence is null)return;
        var needsSecond=DrawingSheetInteraction.NeedsSecond((MeasureChoice.SelectedItem as MeasureChoiceItem)?.Kind??DrawingMeasureKind.Length);
        SecondEvidence.IsVisible=needsSecond;
        if(!needsSecond){second=null;SecondEvidence.Text="—";}
        // A size tool already started measures the newly chosen kind from its next pick.
        if(filling==0&&sheetTool is {Tool:DrawingSheetTool.Dimension}&&MeasureChoice.SelectedItem is MeasureChoiceItem item)
        {sheetTool.StartDimension(item.Kind,DimensionArgb(),chamferSize:item.Chamfer);Status.Text=sheetTool.Hint??"";}
    }
    private void DimensionChanged(object? sender,SelectionChangedEventArgs e)
    {
        if(document is null)return;
        filling++;
        try{ShowDimensionFields();}
        finally{filling--;}
    }
    private void ShowDimensionFields()
    {
        UpdateActions();
        if(Dimension is not {} dimension)return;
        if(IsUsed(DimensionList))InspectorTabs.SelectedIndex=2;
        first=dimension.First;second=dimension.Second;
        FirstEvidence.Text=Evidence(first);SecondEvidence.Text=Evidence(second);
        DimensionX.Text=dimension.TextPositionMm.X.ToString(CultureInfo.CurrentCulture);
        DimensionY.Text=dimension.TextPositionMm.Y.ToString(CultureInfo.CurrentCulture);
        DimensionColor.Text=$"#{dimension.Argb:X8}";
        MeasureChoice.SelectedItem=MeasureChoice.Items.OfType<MeasureChoiceItem>().First(choice=>choice.Kind==dimension.Kind&&choice.Chamfer==dimension.Chamfer);
        ToleranceUpper.Text=dimension.UpperTolerance.ToString(CultureInfo.CurrentCulture);
        ToleranceLower.Text=dimension.LowerTolerance.ToString(CultureInfo.CurrentCulture);
        DimensionFit.Text=dimension.Fit??"";
    }
    private string Evidence(AssemblyDatumReference? datum)
    {
        if(datum is null)return "—";
        var instance=document.Session.Snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(datum.Path));
        return $"{instance?.Name??datum.Path.Slots[^1].Value.ToString("N")[..8]} · {AssemblyConstraintsViewModel.GeometryName(datum.Geometry)} · #{datum.FullTopologyIndex}";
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
    private DrawingPageLayout? shownLayout;
    private void ShowPage(TechnicalDrawingSheet sheet,int number,int count)
    {
        shownPage=(sheet,number,count);
        // 2026-12-09: a view or size text being dragged, or a value being typed, is shown where it would go before it is kept.
        var shown=sheetTool.Shown(fieldPreview?.Invoke(sheet)??sheet);
        var layout=DrawingPageLayout.Create(document.Session.Snapshot,shown,number,count,document.FileStem);shownLayout=layout;
        var overlay=sheetTool.Preview(shown).ToBuilder();
        if(outlineSketch?.PagePoints(sheet) is {Count:>0} outline)
        {
            overlay.AddRange(outline.Zip(outline.Skip(1),(a,b)=>new DrawingPageLine(a,b,false,.35)));
            foreach(var corner in outline)overlay.Add(new(new(corner.X-.8,corner.Y),new(corner.X+.8,corner.Y),false,.35));
        }
        // The chosen view is framed, so a click on the sheet shows what it chose.
        if(View is {} chosen&&shown.Views.FirstOrDefault(v=>v.Id==chosen.Id) is {} framed&&DrawingViewMap.Create(framed) is {} map&&framed.Kind!=DrawingViewKind.Detail)
        {
            var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
            double left=Math.Min(a.X,b.X)-2,right=Math.Max(a.X,b.X)+2,top=Math.Min(a.Y,b.Y)-2,bottom=Math.Max(a.Y,b.Y)+2;
            overlay.Add(new(new(left,top),new(right,top),true,.18));overlay.Add(new(new(right,top),new(right,bottom),true,.18));
            overlay.Add(new(new(right,bottom),new(left,bottom),true,.18));overlay.Add(new(new(left,bottom),new(left,top),true,.18));
        }
        if(PaperHost.Child is DrawingSheetCanvas existing&&existing.Page?.WidthMm==layout.WidthMm&&existing.Page?.HeightMm==layout.HeightMm)
        {existing.Show(layout,overlay.ToImmutable());return;}
        var canvas=new DrawingSheetCanvas(layout){Overlay=overlay.ToImmutable()};
        canvas.PaperClicked+=OnPaperClicked;canvas.PaperPressed+=OnPaperPressed;canvas.PaperMoved+=OnPaperMoved;canvas.PaperDoubleClicked+=OnPaperDoubleClicked;canvas.PaperRightClicked+=OnPaperRightClicked;PaperHost.Child=canvas;
    }
    /// <summary>Starts clicking a broken-out outline on the selected drawn view (clicking the first corner again closes it); while
    /// an outline is being clicked, the button cancels it.</summary>
    private void DrawBreakOutline(object? sender,RoutedEventArgs e)
    {
        if(outlineSketch is {IsClosed:false})
        {
            outlineSketch=null;Status.Text=Strings.CanceledStatus;
            ShowCurrentPage();
            return;
        }
        if(View is not {Strokes.IsDefaultOrEmpty:false} view){Status.Text=Strings.DrawingBreakOutlineNeedsView;return;}
        outlineSketch=new(view.Id);BreakOutline.Text="";
        Status.Text=Strings.DrawingBreakOutlineDrawHint;
        ShowCurrentPage();
    }
    private async void OnPaperClicked(object? sender,Point2d point)=>await PaperReleasedAsync(point);
    private async Task PaperReleasedAsync(Point2d point)
    {
        if(outlineSketch is {IsClosed:false} sketch&&shownPage is {} shownSheet&&sketch.ViewOn(shownSheet.Sheet) is not null)
        {
            var closedOutline=sketch.Click(shownSheet.Sheet,point);BreakOutline.Text=sketch.Text;
            if(closedOutline)Status.Text=Strings.DrawingBreakOutlineClosed;
            ShowCurrentPage();
            return;
        }
        await ReleasePaperAsync(point);
    }
    /// <summary>A press and release at <paramref name="at"/> on the shown sheet, as the pointer makes them (for tests and the self-check).</summary>
    internal Task ClickPaperAsync(Point2d at){OnPaperPressed(null,at);return PaperReleasedAsync(at);}
    /// <summary>A press at <paramref name="from"/> dragged to <paramref name="to"/> and released there.</summary>
    internal Task DragPaperAsync(Point2d from,Point2d to){OnPaperPressed(null,from);OnPaperMoved(null,to);return PaperReleasedAsync(to);}
    private Task ExecuteAsync(ICadDocumentCommand command)=>ExecutePreparedAsync(_=>Task.FromResult<ICadDocumentCommand?>(command));
    /// <summary>Runs a command made by <paramref name="prepare"/>; a step of a sheet tool that makes none only shows its next hint.</summary>
    private async Task ExecutePreparedAsync(Func<CancellationToken,Task<ICadDocumentCommand?>> prepare)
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
            if(command is null){if(!closed){Status.Text=sheetTool.Hint??"";ShowToolEvidence();}return;}
            await document.Session.ExecuteAsync(command,cancel.Token);outlineSketch=null;
            if(!closed){RenderBook();if(sheetTool.Hint is {} hint)Status.Text=hint;}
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
    /// <summary>2026-12-09: the sheet's fields take effect as they are changed (Enter or leaving a box), one undo step each.</summary>
    private async Task CommitSheet()
    {
        if(Sheet is not {} sheet)return;
        var template=ReadTemplate();var unit=((UnitChoiceItem)UnitChoice.SelectedItem!).Unit;var standard=(DrawingStandard)StandardChoice.SelectedItem!;
        double width=Number(PaperWidth),height=Number(PaperHeight);bool legacy=(PaperPresetChoice.SelectedItem as PaperChoiceItem)?.Paper is null;
        string name=SheetName.Text??"",title=SheetTitle.Text??"",author=SheetAuthor.Text??"";
        if(sheet.Name==name&&sheet.Title==title&&(sheet.Author??"")==author&&sheet.Unit==unit&&sheet.Standard==standard&&
           sheet.WidthMm==width&&sheet.HeightMm==height&&(legacy?sheet.Template is null:Equals(template,sheet.Template)))return;
        await ExecuteAsync(TechnicalDrawingCommands.EditSheet(sheet.Id,name,width,height,unit,title,author,standard,template,useLegacyTemplate:legacy));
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
    /// <summary>
    /// 2026-12-09: a view is added on the sheet itself: a view of the model is placed with a click; a section or auxiliary view is
    /// drawn as a line on the selected view and placed on the side it is seen from; a detail is its centre and radius clicked on the
    /// selected view and then placed; a broken-out view looks along the selected view.
    /// </summary>
    private void AddView(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        InspectorTabs.SelectedIndex=1;
        try
        {
            var choice=(ViewChoice)KindChoice.SelectedItem!;var kind=choice.Kind;
            var scale=string.IsNullOrWhiteSpace(ViewScale.Text)?1:Scale(ViewScale);
            var selected=View;
            if(kind==DrawingViewKind.FlatPattern){AddFlatView(sheet,$"{choice.Name} {sheet.Views.Length+1}",scale);return;}
            if(kind is DrawingViewKind.Section or DrawingViewKind.Auxiliary)
                sheetTool.StartLine(selected??throw CadMessage.Failure("Ui.DrawingSelectParentView","Select the view to work from first."),kind,choice.Path);
            else if(kind==DrawingViewKind.Detail)
            {
                var parent=selected??throw CadMessage.Failure("Ui.DrawingSelectParentView","Select the view to work from first.");
                sheetTool.StartDetail(parent,(centre,radius,at)=>TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),$"{choice.Name} {sheet.Views.Length+1}",kind,at,
                    scale,parentView:parent.Id,detailCenter:centre,detailRadius:radius));
            }
            else
            {
                Guid? parent=LinkParentCheck.IsChecked==true&&kind!=DrawingViewKind.BrokenOut?selected?.Id??throw new CadValidationException(Strings.DrawingParentViewRequired):null;
                Vector3d? normal=null;double depth=0;Point2d? focus=null;double reach=0;DrawingSectionHatching? hatching=null;IReadOnlyList<Point2d>? outline=null;
                if(kind==DrawingViewKind.BrokenOut)
                {
                    // A broken-out view looks along the selected view, with its up (a bottom view, upside down to it, and a detail have none of their own).
                    if(selected is null||selected.Kind is DrawingViewKind.Detail or DrawingViewKind.Bottom)
                        throw CadMessage.Failure("Ui.DrawingBrokenOutParent","A broken-out view looks along the selected view: select a front, top, side, back, pictorial, section or auxiliary view.");
                    normal=DrawingProjectionAxes.Of(selected).Direction;depth=Number(SectionOffset);
                    focus=new(Number(DetailX),Number(DetailY));reach=Number(DetailRadius);hatching=ReadHatching();
                    outline=TechnicalDrawingView.ParseBreakOutline(BreakOutline.Text??"");
                }
                var source=document.Selection.Occurrence;
                sheetTool.StartPlace(at=>TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),$"{choice.Name} {sheet.Views.Length+1}",kind,at,scale,source,
                    parentView:parent,sectionNormal:normal,sectionOffsetMm:depth,detailCenter:focus,detailRadius:reach,hatching:hatching,breakBoundary:outline));
            }
            Status.Text=sheetTool.Hint??"";ShowCurrentPage();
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
    /// <summary>2026-12-09: the model's own dimensions chosen in the list, brought into the selected view or into every view.</summary>
    private async void InsertModelItems(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        bool all=ModelItemsAllViews.IsChecked==true;
        if(!all&&View is null){Status.Text=Strings.DrawingModelItemsSelectView;return;}
        var sources=(ModelItemSourceChoice.SelectedItem as DrawingModelItemSourceOption)?.Sources??DrawingModelItemSources.Both;
        await ExecuteAsync(DrawingModelItemCommands.Insert(sheet.Id,all?null:View!.Id,sources));
    }
    private async void RemoveModelItems(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        bool all=ModelItemsAllViews.IsChecked==true;
        if(!all&&View is null){Status.Text=Strings.DrawingModelItemsSelectView;return;}
        await ExecuteAsync(DrawingModelItemCommands.Remove(sheet.Id,all?null:View!.Id));
    }
    /// <summary>2026-12-09: the selected view's place and scale take effect as typed (Enter or leaving the box); dragging it on the sheet does the same.</summary>
    private async Task CommitView()
    {
        if(Sheet is not {} sheet||View is not {} view)return;
        var center=new Point2d(Number(ViewX),Number(ViewY));var scale=view.AlignedToParent?view.Scale:Scale(ViewScale);
        if(center==view.CenterMm&&scale==view.Scale)return;
        await ExecuteAsync(TechnicalDrawingCommands.EditView(sheet.Id,view.Id,center,scale));
    }
    /// <summary>A detail's crop circle, a broken-out view's break (its outline when one is typed, else its circle) and a section's depth.</summary>
    private async Task CommitViewCut()
    {
        if(Sheet is not {} sheet||View is not {} view)return;
        if(view.Kind==DrawingViewKind.BrokenOut)
        {
            await ExecuteAsync(TechnicalDrawingCommands.EditBreakOutline(sheet.Id,view.Id,TechnicalDrawingView.ParseBreakOutline(BreakOutline.Text??""),
                new(Number(DetailX),Number(DetailY)),Number(DetailRadius)));
            if(Sheet?.Views.FirstOrDefault(v=>v.Id==view.Id) is {} current&&Number(SectionOffset)!=current.SectionOffsetMm)
                await ExecuteAsync(TechnicalDrawingCommands.EditViewAuthor(sheet.Id,view.Id,current.Name,current.CenterMm,current.Scale,current.SectionNormal,
                    Number(SectionOffset),current.DetailCenter,current.DetailRadius,current.Hatching));
        }
        else if(view.Kind==DrawingViewKind.Detail)
        {
            var focus=new Point2d(Number(DetailX),Number(DetailY));double radius=Number(DetailRadius);
            if(focus!=view.DetailCenter||radius!=view.DetailRadius)
                await ExecuteAsync(TechnicalDrawingCommands.EditViewAuthor(sheet.Id,view.Id,view.Name,view.CenterMm,view.Scale,null,0,focus,radius,null));
        }
        else if(view.Kind==DrawingViewKind.Section&&Number(SectionOffset)!=view.SectionOffsetMm)
            await ExecuteAsync(TechnicalDrawingCommands.EditViewAuthor(sheet.Id,view.Id,view.Name,view.CenterMm,view.Scale,view.SectionNormal,
                Number(SectionOffset),null,0,view.Hatching));
    }
    private void LoadHatchStyle()
    {
        filling++;
        try{ShowHatchStyle();}
        finally{filling--;}
    }
    private void ShowHatchStyle()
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
    /// <summary>2026-12-09: a section's hatching takes effect as its fields change.</summary>
    private async Task CommitHatching()
    {
        if(Sheet is {} sheet&&View is {Kind:DrawingViewKind.Section} view&&ReadHatching() is var hatching&&hatching!=(view.Hatching??DrawingSectionHatching.Automatic))
            await ExecuteAsync(TechnicalDrawingCommands.SetSectionHatching(sheet.Id,view.Id,hatching));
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
    private void OnDatumFailed(object? sender,string message){Status.Text=message;Activate();}
    /// <summary>2026-12-09: a size is added by clicking the lines it measures on the sheet and then where its text goes (Esc stops).</summary>
    private void AddDimension(object? sender,RoutedEventArgs e)
    {
        InspectorTabs.SelectedIndex=2;
        try{var item=(MeasureChoiceItem)MeasureChoice.SelectedItem!;sheetTool.StartDimension(item.Kind,DimensionArgb(),chamferSize:item.Chamfer);Status.Text=sheetTool.Hint??"";ShowCurrentPage();}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    /// <summary>The selected size measures the lines clicked next, in place of its own.</summary>
    private void ReselectDimension(object? sender,RoutedEventArgs e)
    {
        if(Dimension is not {} dimension)return;
        try{sheetTool.StartDimension(dimension.Kind,dimension.Argb,dimension);Status.Text=sheetTool.Hint??"";ShowCurrentPage();}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    private async void DeleteDimension(object? sender,RoutedEventArgs e)
    {if(Sheet is {} sheet&&Dimension is {} dimension)await ExecuteAsync(TechnicalDrawingCommands.DeleteDimension(sheet.Id,dimension.Id));}
    private uint DimensionArgb(){try{return ColorValue();}catch(CadValidationException){return 0xFF202020;}}
    /// <summary>2026-12-09: the selected size's text place and colour take effect as typed; dragging its text on the sheet does the same.</summary>
    private async Task CommitDimensionPlacement()
    {
        if(Sheet is not {} sheet||Dimension is not {} dimension)return;
        var at=new Point2d(Number(DimensionX),Number(DimensionY));var argb=ColorValue();
        if(at!=dimension.TextPositionMm||argb!=dimension.Argb)await ExecuteAsync(TechnicalDrawingCommands.MoveDimension(sheet.Id,dimension.Id,at,argb));
    }
    private async Task CommitTolerance()
    {
        if(Sheet is not {} sheet||Dimension is not {} dimension)return;
        double upper=Number(ToleranceUpper),lower=Number(ToleranceLower);
        if(upper!=dimension.UpperTolerance||lower!=dimension.LowerTolerance)
            await ExecuteAsync(TechnicalDrawingCommands.SetDimensionTolerance(sheet.Id,dimension.Id,upper,lower));
    }
    private static void EnsureCurrent(DocumentSnapshot snapshot)
    {
        if(snapshot.DrawingSheets.Values.Any(DrawingStaleness.IsStale))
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
            if(Path.GetExtension(path).Equals(".dxf",StringComparison.OrdinalIgnoreCase))TechnicalDrawingDxf.Write(snapshot,path,document.FileStem);
            else if(Path.GetExtension(path).Equals(".dwg",StringComparison.OrdinalIgnoreCase))Cadoryx.Dwg.TechnicalDrawingDwg.Write(snapshot,path,document.FileStem);
            else TechnicalDrawingPdf.Write(snapshot,path,document.FileStem);Status.Text=Path.GetFileName(path);
        }
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    /// <summary>The sheets as printed pages, in the order they are printed.</summary>
    internal static DrawingPageLayout[] PrintedPages(DocumentSnapshot snapshot,string? fileName=null)
    {
        var sheets=snapshot.DrawingSheets.Values.OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        return sheets.Select((sheet,index)=>DrawingPageLayout.Create(snapshot,sheet,index+1,sheets.Length,fileName)).ToArray();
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
            var pages=PrintedPages(snapshot,document.FileStem);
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
    internal double ZoomFactor
    {
        get=>DrawingZoomScale.FromSlider(ZoomSlider.Value);
        set=>ZoomSlider.Value=DrawingZoomScale.ToSlider(value);
    }
    private void ApplyZoom(double zoom)
    {
        if(PaperZoom is not null)PaperZoom.LayoutTransform=new ScaleTransform(zoom,zoom);
        if(ZoomPercentButton is not null)ZoomPercentButton.Content=$"{Math.Round(zoom*100):0}%";
    }
    private void ZoomChanged(object? sender,RangeBaseValueChangedEventArgs e)=>ApplyZoom(DrawingZoomScale.FromSlider(e.NewValue));
    private void ResetZoom(object? sender,RoutedEventArgs e)=>ZoomFactor=1.0;
    private void FitSheet(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet||PaperScroll is null)return;
        double vw=Math.Max(100,PaperScroll.Viewport.Width-48),vh=Math.Max(100,PaperScroll.Viewport.Height-48);
        double fit=Math.Min(vw/(sheet.WidthMm*DrawingSheetCanvas.PixelsPerMm),vh/(sheet.HeightMm*DrawingSheetCanvas.PixelsPerMm));
        ZoomFactor=fit;
        PaperScroll.Offset=new Avalonia.Vector(0,0);
    }
    private void DeferUpdatesChanged(object? sender,RoutedEventArgs e)
    {
        if(document is not null)document.Session.DeferDrawingUpdates=DeferUpdatesCheck.IsChecked==true;
    }
    private Avalonia.Point? panStart;
    private Avalonia.Vector panStartOffset;
    private void OnPaperWheel(object? sender,PointerWheelEventArgs e)
    {
        if(PaperScroll is null||Math.Abs(e.Delta.Y)<1e-6)return;
        double oldZoom=ZoomFactor;
        double factor=e.Delta.Y>0?1.15:1d/1.15;
        double nextZoom=Math.Clamp(oldZoom*factor,DrawingZoomScale.MinZoom,DrawingZoomScale.MaxZoom);
        if(Math.Abs(nextZoom-oldZoom)<1e-6)return;
        // 2026-12-14: the point of the paper under the pointer stays there; where the paper starts in the scroll viewer (its margin and
        // centring) is measured before and after, not scaled with the paper.
        var pos=e.GetPosition(PaperScroll);var before=Avalonia.VisualExtensions.TranslatePoint(PaperZoom,default,PaperScroll)??default;
        ZoomFactor=nextZoom;
        PaperScroll.UpdateLayout();
        double ratio=nextZoom/oldZoom;var after=Avalonia.VisualExtensions.TranslatePoint(PaperZoom,default,PaperScroll)??default;
        PaperScroll.Offset=new Avalonia.Vector(DrawingSheetInteraction.ZoomScrollOffset(PaperScroll.Offset.X,after.X,before.X,pos.X,ratio),
            DrawingSheetInteraction.ZoomScrollOffset(PaperScroll.Offset.Y,after.Y,before.Y,pos.Y,ratio));
        e.Handled=true;
    }
    private void OnPaperMiddleDown(object? sender,PointerPressedEventArgs e)
    {
        if(PaperScroll is null||!e.GetCurrentPoint(PaperScroll).Properties.IsMiddleButtonPressed)return;
        panStart=e.GetPosition(PaperScroll);panStartOffset=PaperScroll.Offset;
        e.Pointer.Capture(PaperScroll);e.Handled=true;
    }
    private void OnPaperMiddleMove(object? sender,PointerEventArgs e)
    {
        if(panStart is not {} start||PaperScroll is null)return;
        var pos=e.GetPosition(PaperScroll);
        PaperScroll.Offset=new Avalonia.Vector(Math.Max(0,panStartOffset.X-(pos.X-start.X)),Math.Max(0,panStartOffset.Y-(pos.Y-start.Y)));
    }
    private void OnPaperMiddleUp(object? sender,PointerReleasedEventArgs e)
    {
        if(e.InitialPressMouseButton!=MouseButton.Middle||panStart is null)return;
        panStart=null;if(e.Pointer.Captured==PaperScroll)e.Pointer.Capture(null);e.Handled=true;
    }
    private void OnPaperRightClicked(object? sender,Point2d at)
    {
        var menu=new ContextMenu();
        var fit=new MenuItem{Header=Strings.DrawingFitSheet};fit.Click+=(_,_)=>FitSheet(null,new RoutedEventArgs());menu.Items.Add(fit);
        if(Math.Abs(ZoomFactor-1)>1e-3)
        {
            var actual=new MenuItem{Header=Strings.DrawingZoomActualSize};actual.Click+=(_,_)=>ZoomFactor=1.0;menu.Items.Add(actual);
        }
        if(sheetTool.IsBusy)
        {
            var cancel=new MenuItem{Header=Strings.Cancel};cancel.Click+=(_,_)=>{sheetTool.Cancel();Status.Text=Strings.CanceledStatus;ShowCurrentPage();};
            menu.Items.Add(new Separator());menu.Items.Add(cancel);
        }
        // 2026-12-14: the size or view under the pointer is deleted, not the one chosen in the lists; over empty paper there is no such row.
        if(shownPage is {} page&&shownLayout is {} layout&&DrawingSheetInteraction.DeleteAt(page.Sheet,layout,at) is {} delete)
        {
            menu.Items.Add(new Separator());
            var del=new MenuItem{Header=delete.Header};del.Click+=async (_,_)=>await ExecuteAsync(delete.Command);
            menu.Items.Add(del);
        }
        menu.Open(PaperHost);
    }
}
