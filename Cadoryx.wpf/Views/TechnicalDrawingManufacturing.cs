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
    private async void ApplyRevisions(object sender,RoutedEventArgs e)
    {
        try
        {
            if(Sheet is not {} sheet)return;
            var rows=DrawingRevision.Parse(RevisionRows.Text);
            await ExecuteAsync(DrawingAnnotationCommands.SetRevisions(sheet.Id,rows,rows.IsEmpty?null:new Point2d(Number(RevisionTableX),Number(RevisionTableY))));
        }
        catch(Exception error){Status.Text=Cadoryx.ViewModels.CadMessageText.Of(error);}
    }
    private async void ApplyGaps(object sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&View is {} view)await ExecuteAsync(TechnicalDrawingCommands.SetViewGaps(sheet.Id,view.Id,DrawingViewGap.Parse(ViewGaps.Text)));}
        catch(Exception error){Status.Text=Cadoryx.ViewModels.CadMessageText.Of(error);}
    }
    private async void ApplyFit(object sender,RoutedEventArgs e)
    {
        try{if(Sheet is {} sheet&&Dimension is {} dimension)await ExecuteAsync(TechnicalDrawingCommands.SetDimensionFit(sheet.Id,dimension.Id,DimensionFit.Text));}
        catch(Exception error){Status.Text=Cadoryx.ViewModels.CadMessageText.Of(error);}
    }
    private async void ContinueSet(object sender,RoutedEventArgs e)
    {
        try
        {
            if(Sheet is not {} sheet||Dimension is not {} member||second is null||second==member.Second)
                throw new CadValidationException(Text("DrawingContinueSetHint","Select a horizontal, vertical or ordinate dimension and pick another second datum."));
            await ExecuteAsync(TechnicalDrawingCommands.AddDimension(sheet.Id,TechnicalDrawingCommands.NextInSet(sheet,member,second,
                DrawingLinearDimensions.IsAlongX(member.Kind)?Number(DimensionX):Number(DimensionY))));
        }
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
