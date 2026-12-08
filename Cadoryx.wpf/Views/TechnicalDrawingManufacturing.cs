using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>Fits, baseline and ordinate sets, interrupted views, centre lines, the revision table, weld fields and print scale.</summary>
public partial class TechnicalDrawingWindow
{
    private sealed record WeldChoice<T>(T Kind,string Name);
    private sealed record PrintScaleItem(double? Percent,string Name);
    private static string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private static string CentreLineLabel=>Text("DrawingCentreLine","Centre line");
    private void InitializeManufacturing()
    {
        PrintScaleChoice.ItemsSource=new[]{new PrintScaleItem(100,"100%"),new PrintScaleItem(null,Text("DrawingPrintFit","Fit to paper")),new PrintScaleItem(50,"50%"),new PrintScaleItem(200,"200%")};PrintScaleChoice.SelectedIndex=0;
        WeldKindChoice.ItemsSource=Enum.GetValues<DrawingWeldKind>().Select(k=>new WeldChoice<DrawingWeldKind>(k,Text("DrawingWeld"+k,k.ToString()))).ToArray();WeldKindChoice.SelectedIndex=0;
        WeldSideChoice.ItemsSource=Enum.GetValues<DrawingWeldSide>().Select(k=>new WeldChoice<DrawingWeldSide>(k,Text("DrawingWeldSide"+k,k.ToString()))).ToArray();WeldSideChoice.SelectedIndex=0;
        WeldContourChoice.ItemsSource=Enum.GetValues<DrawingWeldContour>().Select(k=>new WeldChoice<DrawingWeldContour>(k,Text("DrawingWeldContour"+k,k.ToString()))).ToArray();WeldContourChoice.SelectedIndex=0;
        AnnotationType.SelectionChanged+=(_,_)=>WeldPanel.Visibility=AnnotationType.SelectedIndex==3?Visibility.Visible:Visibility.Collapsed;
    }
    private static double? Optional(TextBox box)=>string.IsNullOrWhiteSpace(box.Text)?null:Number(box);
    /// <summary>The weld fields; null for a plain arrow-side fillet, which needs none.</summary>
    private DrawingWeldDetail? ReadWeld()
    {
        var detail=new DrawingWeldDetail(((WeldChoice<DrawingWeldKind>)WeldKindChoice.SelectedItem).Kind,((WeldChoice<DrawingWeldSide>)WeldSideChoice.SelectedItem).Kind,
            Optional(WeldCount) is {} n?n==Math.Floor(n)&&n is >=1 and <=9999?(int)n:throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,Strings.DrawingNumberInvalidFormat,FieldName(WeldCount))):null,Optional(WeldLength),Optional(WeldPitch),
            WeldField.IsChecked==true,((WeldChoice<DrawingWeldContour>)WeldContourChoice.SelectedItem).Kind,WeldTail.Text.Trim());
        return detail==new DrawingWeldDetail()?null:detail;
    }
    private void ShowWeld(DrawingWeldSymbol weld)
    {
        var d=weld.Detail??new();string Show(double? v)=>v?.ToString(CultureInfo.CurrentCulture)??"";
        WeldKindChoice.SelectedIndex=(int)d.Kind;WeldSideChoice.SelectedIndex=(int)d.Side;WeldContourChoice.SelectedIndex=(int)d.Contour;
        WeldField.IsChecked=d.FieldWeld;WeldSize.Text=Show(weld.LegMm);WeldCount.Text=Show(d.Count);WeldLength.Text=Show(d.LengthMm);WeldPitch.Text=Show(d.PitchMm);WeldTail.Text=d.Tail;
    }
    private void ShowRevisions(TechnicalDrawingSheet sheet)
    {
        if(RevisionRows.IsKeyboardFocusWithin)return;
        RevisionRows.Text=DrawingRevision.Format(sheet.Revisions);
        if(sheet.RevisionTablePositionMm is {} p){RevisionTableX.Text=p.X.ToString(CultureInfo.CurrentCulture);RevisionTableY.Text=p.Y.ToString(CultureInfo.CurrentCulture);}
    }
    /// <summary>2026-12-09: the revision rows and the table's place take effect as they are changed.</summary>
    private async Task CommitRevisions()
    {
        if(Sheet is not {} sheet)return;
        var rows=DrawingRevision.Parse(RevisionRows.Text);Point2d? at=rows.IsEmpty?null:new Point2d(Number(RevisionTableX),Number(RevisionTableY));
        if(rows.SequenceEqual(sheet.Revisions)&&at==(sheet.Revisions.IsEmpty?null:sheet.RevisionTablePositionMm))return;
        await ExecuteAsync(DrawingAnnotationCommands.SetRevisions(sheet.Id,rows,at));
    }
    private async Task CommitGaps()
    {
        if(Sheet is {} sheet&&View is {} view&&DrawingViewGap.Parse(ViewGaps.Text) is var gaps&&!gaps.SequenceEqual(view.Gaps))
            await ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(sheet.Id,view.Id,gaps));
    }
    private async Task CommitFit()
    {
        if(Sheet is {} sheet&&Dimension is {} dimension&&(dimension.Fit??"")!=DimensionFit.Text.Trim())
            await ExecuteAsync(TechnicalDrawingCommands.SetDimensionFit(sheet.Id,dimension.Id,DimensionFit.Text));
    }
    /// <summary>2026-12-09: each line clicked on the sheet next adds the selected size's set member measured to it, until Esc.</summary>
    private void ContinueSet(object sender,RoutedEventArgs e)
    {
        if(Dimension is not {} member)return;
        try{sheetTool.StartContinue(member);Status.Text=sheetTool.Hint??"";ShowCurrentPage();}
        catch(Exception error){Status.Text=Cadoryx.ViewModels.CadMessageText.Of(error);}
    }
    private async void AutoCentreLines(object sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&View is {} view)await ExecuteAsync(DrawingAutoCentreLines.AddAll(sheet.Id,view.Id));}
        catch(Exception error){Status.Text=Cadoryx.ViewModels.CadMessageText.Of(error);}
    }
    private DrawingPrintOptions PrintOptions(PrintDialog dialog)
    {
        var parts=PrintOffset.Text.Split(';',StringSplitOptions.TrimEntries);
        if(parts.Length!=2||!double.TryParse(parts[0],NumberStyles.Float,CultureInfo.CurrentCulture,out double x)||!double.TryParse(parts[1],NumberStyles.Float,CultureInfo.CurrentCulture,out double y))
            throw new CadValidationException(string.Format(CultureInfo.CurrentCulture,Strings.DrawingNumberInvalidFormat,FieldName(PrintOffset)));
        var chosen=(PrintScaleItem)PrintScaleChoice.SelectedItem;var area=dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket).PageImageableArea;
        double mm=DrawingSheetCanvas.PixelsPerMm;
        return new(chosen.Percent??100,chosen.Percent is null,x,y,dialog.PrintableAreaWidth/mm,dialog.PrintableAreaHeight/mm,
            area is null?null:new Rect(area.OriginWidth/mm,area.OriginHeight/mm,area.ExtentWidth/mm,area.ExtentHeight/mm));
    }
}
