using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// One drawing sheet as it is printed (Cadoryx.wpf/Controls/DrawingSheetCanvas.cs): the lines and labels of a <see cref="DrawingPageLayout"/>
/// on white paper, a millimetre being 96/25.4 device-independent pixels; the pointer on the paper is reported in sheet millimetres.
/// </summary>
public sealed class DrawingSheetCanvas : Control
{
    public const double PixelsPerMm=96d/25.4;
    private static readonly Typeface LabelFace=new("Segoe UI");
    private static readonly IBrush OverlayBrush=new ImmutableSolidColorBrush(Color.FromRgb(0x1E,0x6F,0xD9));
    public DrawingPageLayout? Page {get;set;}
    /// <summary>2026-12-09: what a sheet tool draws over the page (a line being drawn, the lines picked for a size), in the accent colour.</summary>
    public ImmutableArray<DrawingPageLine> Overlay {get;set;}=[];
    /// <summary>The press ended (in millimetres on the paper); a click is a press and a release in one place.</summary>
    public event EventHandler<Point2d>? PaperClicked;
    /// <summary>2026-12-09: the left button went down on the paper, to drag a view or a size's text.</summary>
    public event EventHandler<Point2d>? PaperPressed;
    /// <summary>2026-12-09: the pointer moved over the paper, pressed or not.</summary>
    public event EventHandler<Point2d>? PaperMoved;
    /// <summary>2026-12-10: the left button went down a second time in a row (a double-click), to edit a sheet note in place.</summary>
    public event EventHandler<Point2d>? PaperDoubleClicked;
    /// <summary>Right-click on the drawing paper for sheet context menu.</summary>
    public event EventHandler<Point2d>? PaperRightClicked;
    public DrawingSheetCanvas(DrawingPageLayout page)
    {
        Page=page;Width=page.WidthMm*PixelsPerMm;Height=page.HeightMm*PixelsPerMm;
    }
    private static Point2d Millimetres(Point point)=>new(point.X/PixelsPerMm,point.Y/PixelsPerMm);
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
        e.Pointer.Capture(this);PaperPressed?.Invoke(this,Millimetres(e.GetPosition(this)));
        if(e.ClickCount==2)PaperDoubleClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        PaperMoved?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(e.InitialPressMouseButton==MouseButton.Right)
        {
            PaperRightClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
            return;
        }
        if(e.InitialPressMouseButton!=MouseButton.Left)return;
        if(e.Pointer.Captured==this)e.Pointer.Capture(null);
        PaperClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    /// <summary>Shows another state of the same page without replacing the control (a drag keeps its pointer).</summary>
    public void Show(DrawingPageLayout page,ImmutableArray<DrawingPageLine> overlay)
    {
        Page=page;Overlay=overlay;Width=page.WidthMm*PixelsPerMm;Height=page.HeightMm*PixelsPerMm;InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        if(Page is not {} page)return;
        var paper=new Rect(0,0,page.WidthMm*PixelsPerMm,page.HeightMm*PixelsPerMm);
        context.DrawRectangle(Brushes.White,null,paper);
        using var clip=context.PushClip(paper);
        foreach(var line in page.Lines)Draw(line,Brushes.Black);
        // 2026-12-10: the closed arrowheads and dots of sheet notes' leaders.
        foreach(var fill in page.Fills)
        {
            if(fill.Centre is {} centre){context.DrawEllipse(Brushes.Black,null,new Point(centre.X*PixelsPerMm,centre.Y*PixelsPerMm),fill.RadiusMm*PixelsPerMm,fill.RadiusMm*PixelsPerMm);continue;}
            var shape=new StreamGeometry();
            using(var outline=shape.Open())
            {
                outline.BeginFigure(new Point(fill.Points[0].X*PixelsPerMm,fill.Points[0].Y*PixelsPerMm),true);
                foreach(var p in fill.Points.Skip(1))outline.LineTo(new Point(p.X*PixelsPerMm,p.Y*PixelsPerMm));
                outline.EndFigure(true);
            }
            context.DrawGeometry(Brushes.Black,null,shape);
        }
        foreach(var label in page.Labels)
        {
            var text=new FormattedText(label.Text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,LabelFace,label.SizeMm*PixelsPerMm,
                new SolidColorBrush(Color.FromArgb((byte)(label.Argb>>24),(byte)(label.Argb>>16),(byte)(label.Argb>>8),(byte)label.Argb)));
            // A label with a width of its own (a title block field) is made smaller until it fits.
            if(label.MaxWidthMm is {} maxWidth&&text.WidthIncludingTrailingWhitespace>maxWidth*PixelsPerMm)
                text.SetFontSize(label.SizeMm*PixelsPerMm*maxWidth*PixelsPerMm/text.WidthIncludingTrailingWhitespace);
            // 2026-12-10: a centred or right-aligned text (parts list columns) starts half or all of its width before its point.
            double before=label.Alignment switch{DrawingTextAlignment.Center=>text.WidthIncludingTrailingWhitespace/2,DrawingTextAlignment.Right=>text.WidthIncludingTrailingWhitespace,_=>0};
            context.DrawText(text,new(label.Position.X*PixelsPerMm-before,label.Position.Y*PixelsPerMm-text.Baseline));
        }
        foreach(var line in Overlay)Draw(line,OverlayBrush);
        void Draw(DrawingPageLine line,IBrush brush)
        {
            // Hidden lines dashed, centre lines dash-dotted, as on the printed sheet; the thinnest line stays visible on screen.
            // 2026-12-10: the outline of a formed feature on a flat pattern is a phantom line (dash, dot, dot).
            var pen=new Pen(brush,Math.Max(.35,line.WidthMm*PixelsPerMm),line.Hidden?DashStyle.Dash:line.Centre?DashStyle.DashDot:line.Phantom?DashStyle.DashDotDot:null);
            context.DrawLine(pen,new(line.A.X*PixelsPerMm,line.A.Y*PixelsPerMm),new(line.B.X*PixelsPerMm,line.B.Y*PixelsPerMm));
        }
    }
}
