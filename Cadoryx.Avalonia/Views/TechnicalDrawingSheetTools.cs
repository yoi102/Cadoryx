using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// 2026-12-09 (comparison D1–D5; Cadoryx.wpf/Views/TechnicalDrawingSheetTools.cs): the drawing window is worked on the sheet and its fields
/// take effect as they are changed. A box keeps its value with Enter (Ctrl+Enter in a box of several lines) or when it is left, Esc gives
/// the typed value up, and a choice or tick takes effect at once; each is one undo step, and nothing is kept that did not change. Views and
/// size texts are dragged on the sheet, the place and scale typed for them are shown before they are kept, and Esc stops a sheet tool.
/// The keys are taken on the way down (tunnel), before a box of several lines takes Enter as a new line.
/// </summary>
public partial class TechnicalDrawingWindow
{
    private readonly DrawingSheetInteraction sheetTool;
    /// <summary>Above zero while the window fills its fields from the document: those changes are not the user's and keep nothing.</summary>
    private int filling;
    /// <summary>The sheet as the value being typed would make it, shown until the value is kept or given up.</summary>
    private Func<TechnicalDrawingSheet,TechnicalDrawingSheet>? fieldPreview;
    private readonly Dictionary<Control,Func<Task>> commits=[];
    private readonly Dictionary<TextBox,string> typedFrom=[];
    private void InitializeSheetTools()
    {
        Commits(CommitSheet,SheetName,SheetTitle,SheetAuthor,UnitChoice,StandardChoice,PaperPresetChoice,LandscapeCheck,PaperWidth,PaperHeight,
            ProjectionChoice,CaptionLanguageChoice,MarginLeft,MarginTop,MarginRight,MarginBottom,DrawingNumberText,RevisionText,OrganizationText,
            TitleMaterialText,SurfaceFinishText,GeneralToleranceText,DrawnByText,CheckedByText,ApprovedByText,IssueDateText);
        Commits(CommitRevisions,RevisionRows,RevisionTableX,RevisionTableY);
        Commits(CommitLibraryTemplate,TemplateLibraryChoice);
        Commits(CommitSheetContent,SheetContentCaption,SheetContentText,SheetContentX,SheetContentY,SheetContentWidth,SheetContentHeight);
        Commits(CommitFrameZones,FrameZonesEnabled,FrameZoneColumns,FrameZoneRows,FrameZonesReverseColumns,FrameZonesReverseRows);
        Commits(CommitView,ViewX,ViewY,ViewScale);
        Commits(CommitViewCut,DetailX,DetailY,DetailRadius,BreakOutline,SectionOffset);
        Commits(CommitHatching,HatchEnabled,HatchAngle,HatchSpacing,HatchAlternate);
        Commits(CommitGaps,ViewGaps);
        Commits(CommitDimensionPlacement,DimensionX,DimensionY,DimensionColor);
        Commits(CommitTolerance,ToleranceUpper,ToleranceLower);
        Commits(CommitFit,DimensionFit);
        Commits(CommitAnnotationPosition,AnnotationX,AnnotationY);
        Commits(CommitAnnotationName,AnnotationName);
        Commits(CommitAnnotationFields,ManufacturingDatumType,PlanarSizeKind,WeldAllAround,WeldKindChoice,WeldSideChoice,WeldContourChoice,WeldField,WeldSize,
            WeldCount,WeldLength,WeldPitch,WeldTail,SurfaceRa,SurfaceMaterialRemoval,Characteristic,AnnotationTolerance,ToleranceTarget,DiameterZone,
            MaterialCondition,OrderedDatums);
        Commits(CommitPartsTable,PartsTableX,PartsTableY);
        Commits(CommitHoleTable,HoleTableName,HoleTableX,HoleTableY,HoleCoordinatePlaneChoice,HoleCoordinateOriginChoice,HoleCoordinateAxisChoice,
            HoleCoordinateReverseX,HoleOriginX,HoleOriginY,HoleOriginZ,HoleAxisX,HoleAxisY,HoleAxisZ);
        foreach(var box in new[]{ViewX,ViewY,ViewScale})box.TextChanged+=(_,_)=>PreviewViewFields();
        foreach(var box in new[]{DimensionX,DimensionY})box.TextChanged+=(_,_)=>PreviewDimensionFields();
        AnnotationType.SelectionChanged+=(_,_)=>{if(document is not null)UpdateActions();};
        AddHandler(KeyDownEvent,OnSheetKey,RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent,OnSectionLineKey,RoutingStrategies.Tunnel);
    }
    /// <summary>Makes <paramref name="fields"/> keep their values through <paramref name="commit"/> as described on the class.</summary>
    private void Commits(Func<Task> commit,params Control[] fields)
    {
        foreach(var field in fields)
        {
            commits[field]=commit;
            switch(field)
            {
                case TextBox box:
                    box.GotFocus+=(_,_)=>typedFrom[box]=box.Text??"";
                    box.AddHandler(KeyDownEvent,async (object? _,KeyEventArgs e)=>
                    {
                        if(e.Key==Key.Escape&&typedFrom.TryGetValue(box,out var before)&&before!=(box.Text??""))
                        {
                            filling++;try{box.Text=before;}finally{filling--;}
                            fieldPreview=null;ShowCurrentPage();e.Handled=true;
                        }
                        else if(e.Key==Key.Enter&&(!box.AcceptsReturn||e.KeyModifiers.HasFlag(KeyModifiers.Control))){e.Handled=true;await RunCommit(box);}
                    },RoutingStrategies.Tunnel);
                    box.LostFocus+=async (_,_)=>{if(typedFrom.TryGetValue(box,out var before)&&before!=(box.Text??""))await RunCommit(box);};
                    break;
                case ComboBox choice:choice.SelectionChanged+=async (_,_)=>await RunCommit(choice);break;
                case CheckBox check:check.IsCheckedChanged+=async (_,_)=>await RunCommit(check);break;
            }
        }
    }
    private async Task RunCommit(Control field)
    {
        if(filling>0||closed||!commits.TryGetValue(field,out var commit))return;
        if(field is TextBox box)typedFrom[box]=box.Text??"";
        fieldPreview=null;
        try{await commit();}
        catch(Exception error){if(!closed)Status.Text=CadMessageText.Of(error);}
        if(!closed)ShowCurrentPage();
    }
    /// <summary>Keeps what <paramref name="field"/> holds now, as Enter would (for tests and the self-check).</summary>
    internal Task CommitAsync(Control field)=>RunCommit(field);
    private void ShowCurrentPage(){if(shownPage is {} page)ShowPage(page.Sheet,page.Number,page.Count);}
    /// <summary>The lines picked so far by the size tool, as the evidence under the size kind.</summary>
    private void ShowToolEvidence()
    {
        if(sheetTool.Tool is not (DrawingSheetTool.Dimension or DrawingSheetTool.Continue))return;
        if(sheetTool.First is {} picked)first=picked;
        if(sheetTool.Second is {} other)second=other;
        FirstEvidence.Text=Evidence(sheetTool.First);SecondEvidence.Text=Evidence(sheetTool.Second);
    }
    /// <summary>A view's place or scale being typed is shown on the sheet before it is kept.</summary>
    private void PreviewViewFields()
    {
        if(filling>0||document is null||View is not {} view||!(ViewX.IsKeyboardFocusWithin||ViewY.IsKeyboardFocusWithin||ViewScale.IsKeyboardFocusWithin))return;
        Point2d at;double scale;
        try{at=new(Number(ViewX),Number(ViewY));scale=view.AlignedToParent?view.Scale:Scale(ViewScale);}
        catch(CadValidationException){return;}
        fieldPreview=sheet=>DrawingViewAlignment.Align(sheet with{Views=[..sheet.Views.Select(v=>v.Id==view.Id?v with{CenterMm=at,Scale=scale}:v)]});
        ShowCurrentPage();
    }
    private void PreviewDimensionFields()
    {
        if(filling>0||document is null||Dimension is not {} dimension||!(DimensionX.IsKeyboardFocusWithin||DimensionY.IsKeyboardFocusWithin))return;
        Point2d at;
        try{at=new(Number(DimensionX),Number(DimensionY));}
        catch(CadValidationException){return;}
        fieldPreview=sheet=>sheet with{Dimensions=[..sheet.Dimensions.Select(d=>d.Id==dimension.Id?d with{TextPositionMm=at}:d)]};
        ShowCurrentPage();
    }
    /// <summary>Esc stops a sheet tool, a drag or an outline being clicked, and leaves what was kept as it is.</summary>
    private void OnSheetKey(object? sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Escape||document is null)return;
        if(sheetTool.IsBusy){sheetTool.Cancel();Status.Text=Strings.CanceledStatus;ShowCurrentPage();e.Handled=true;}
        else if(outlineSketch is {IsClosed:false}){outlineSketch=null;Status.Text=Strings.CanceledStatus;ShowCurrentPage();e.Handled=true;}
    }
    private void OnPaperPressed(object? sender,Point2d at)
    {
        if(calculation is not null||outlineSketch is {IsClosed:false}||shownPage is not {} page||shownLayout is not {} layout)return;
        sheetTool.Press(page.Sheet,layout,at);
    }
    private DrawingStroke? lastHoverStroke;
    private void OnPaperMoved(object? sender,Point2d at)
    {
        sheetTool.Move(at);
        if(sheetTool.IsDragging||sheetTool.Tool is DrawingSheetTool.Line or DrawingSheetTool.Detail){ShowCurrentPage();return;}
        if(sheetTool.Tool is DrawingSheetTool.Dimension or DrawingSheetTool.Continue or DrawingSheetTool.PickTopology or DrawingSheetTool.Leader&&shownPage is {} page)
        {
            var hovered=DrawingSheetPicks.StrokeAt(page.Sheet,at)?.Stroke;
            if(!ReferenceEquals(hovered,lastHoverStroke)){lastHoverStroke=hovered;ShowCurrentPage();}
        }
        else lastHoverStroke=null;
    }
    /// <summary>A click with a tool is its next step; without one it chooses the view or size under it, and a drag moves it.</summary>
    private async Task ReleasePaperAsync(Point2d at)
    {
        if(shownPage is not {} page||calculation is not null)return;
        var sheet=page.Sheet;
        // 2026-12-10: a note's text being typed, the note tool and the release of a double-click come first (TechnicalDrawingNotes.cs).
        if(await NoteReleaseAsync(at))return;
        if(sheetTool.Tool!=DrawingSheetTool.None)
        {
            await ExecutePreparedAsync(token=>sheetTool.ClickAsync(sheet,at,token));
            if(!closed)ShowCurrentPage();
            return;
        }
        var (view,dimension,command)=sheetTool.Release(sheet,at);
        if(command is not null){await ExecuteAsync(command);return;}
        if(NoteChosen())return;
        if(dimension is {} size&&sheet.Dimensions.FirstOrDefault(d=>d.Id==size) is {} chosenSize){DimensionList.SelectedItem=chosenSize;InspectorTabs.SelectedIndex=2;}
        else if(view is {} id&&sheet.Views.FirstOrDefault(v=>v.Id==id) is {} chosenView){ViewList.SelectedItem=chosenView;InspectorTabs.SelectedIndex=1;}
        ShowCurrentPage();
    }
    /// <summary>The front view with the top and side views of the projection method, scaled to fit the sheet, in one step.</summary>
    private async void AddStandardViews(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        InspectorTabs.SelectedIndex=1;sheetTool.Cancel();
        await ExecuteAsync(DrawingViewWorkflow.AddStandardViews(sheet.Id,document.Selection.Occurrence));
    }
    /// <summary>Clicks beside the selected view add the views seen from those sides, until Esc.</summary>
    private void StartProjectedView(object? sender,RoutedEventArgs e)
    {
        if(View is not {} parent)return;
        InspectorTabs.SelectedIndex=1;
        try{sheetTool.StartProjected(parent);Status.Text=sheetTool.Hint??"";ShowCurrentPage();}
        catch(Exception error){Status.Text=CadMessageText.Of(error);}
    }
    /// <summary>The parts list of the assembly's bill of materials, placed with a click on the sheet.</summary>
    private void InsertPartsList(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet)return;
        sheetTool.StartPlace(at=>DrawingAnnotationCommands.InsertPartsList(sheet.Id,at));
        Status.Text=sheetTool.Hint??"";ShowCurrentPage();
    }
    /// <summary>Balloons for every part of the parts list seen in the selected view that has none there yet.</summary>
    private async void AutoBalloon(object? sender,RoutedEventArgs e)
    {
        if(Sheet is not {} sheet||View is not {} view)return;
        sheetTool.Cancel();
        await ExecuteAsync(DrawingAutoBalloons.AutoBalloon(sheet.Id,view.Id));
    }
    private async Task CommitPartsTable()
    {
        if(Sheet is not {PartsTablePositionMm:{} at} sheet)return;
        var position=new Point2d(Number(PartsTableX),Number(PartsTableY));
        if(position!=at)await ExecuteAsync(DrawingAnnotationCommands.SetPartsTable(sheet.Id,position));
    }
    private void ShowPartsTable(TechnicalDrawingSheet sheet)
    {
        if(sheet.PartsTablePositionMm is not {} at)return;
        PartsTableX.Text=at.X.ToString(CultureInfo.CurrentCulture);PartsTableY.Text=at.Y.ToString(CultureInfo.CurrentCulture);
    }
}
