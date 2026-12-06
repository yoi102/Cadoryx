using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// One drawing sheet as it is printed (Cadoryx.wpf/Controls/DrawingSheetCanvas.cs): the lines and labels of a <see cref="DrawingPageLayout"/>
/// on white paper, a millimetre being 96/25.4 device-independent pixels; a click on the paper is reported in sheet millimetres.
/// </summary>
public sealed class DrawingSheetCanvas : Control
{
    public const double PixelsPerMm=96d/25.4;
    private static readonly Typeface LabelFace=new("Segoe UI");
    public DrawingPageLayout? Page {get;set;}
    public event EventHandler<Point2d>? PaperClicked;
    public DrawingSheetCanvas(DrawingPageLayout page)
    {
        Page=page;Width=page.WidthMm*PixelsPerMm;Height=page.HeightMm*PixelsPerMm;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(e.InitialPressMouseButton!=MouseButton.Left)return;
        var point=e.GetPosition(this);
        PaperClicked?.Invoke(this,new(point.X/PixelsPerMm,point.Y/PixelsPerMm));
    }
    public override void Render(DrawingContext context)
    {
        if(Page is not {} page)return;
        var paper=new Rect(0,0,page.WidthMm*PixelsPerMm,page.HeightMm*PixelsPerMm);
        context.DrawRectangle(Brushes.White,null,paper);
        using var clip=context.PushClip(paper);
        foreach(var line in page.Lines)
        {
            // Hidden lines dashed, centre lines dash-dotted, as on the printed sheet; the thinnest line stays visible on screen.
            var pen=new Pen(Brushes.Black,Math.Max(.35,line.WidthMm*PixelsPerMm),line.Hidden?DashStyle.Dash:line.Centre?DashStyle.DashDot:null);
            context.DrawLine(pen,new(line.A.X*PixelsPerMm,line.A.Y*PixelsPerMm),new(line.B.X*PixelsPerMm,line.B.Y*PixelsPerMm));
        }
        foreach(var label in page.Labels)
        {
            var text=new FormattedText(label.Text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,LabelFace,label.SizeMm*PixelsPerMm,
                new SolidColorBrush(Color.FromArgb((byte)(label.Argb>>24),(byte)(label.Argb>>16),(byte)(label.Argb>>8),(byte)label.Argb)));
            // A label with a width of its own (a title block field) is made smaller until it fits.
            if(label.MaxWidthMm is {} maxWidth&&text.WidthIncludingTrailingWhitespace>maxWidth*PixelsPerMm)
                text.SetFontSize(label.SizeMm*PixelsPerMm*maxWidth*PixelsPerMm/text.WidthIncludingTrailingWhitespace);
            context.DrawText(text,new(label.Position.X*PixelsPerMm,label.Position.Y*PixelsPerMm-text.Baseline));
        }
    }
}
