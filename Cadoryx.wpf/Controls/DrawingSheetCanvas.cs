using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.wpf.Controls;

public sealed class DrawingSheetCanvas : FrameworkElement
{
    public const double PixelsPerMm=96d/25.4;
    private static readonly Brush OverlayBrush=Freeze(new SolidColorBrush(Color.FromRgb(0x1E,0x6F,0xD9)));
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
    private static Brush Freeze(Brush brush){brush.Freeze();return brush;}
    private static Point2d Millimetres(Point point)=>new(point.X/PixelsPerMm,point.Y/PixelsPerMm);
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();PaperPressed?.Invoke(this,Millimetres(e.GetPosition(this)));
        if(e.ClickCount==2)PaperDoubleClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PaperMoved?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if(IsMouseCaptured)ReleaseMouseCapture();
        PaperClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        PaperRightClicked?.Invoke(this,Millimetres(e.GetPosition(this)));
    }
    /// <summary>Shows another state of the same page without replacing the control (a drag keeps its pointer).</summary>
    public void Show(DrawingPageLayout page,ImmutableArray<DrawingPageLine> overlay)
    {
        Page=page;Overlay=overlay;Width=page.WidthMm*PixelsPerMm;Height=page.HeightMm*PixelsPerMm;InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(Page is not {} page)return;
        dc.DrawRectangle(Brushes.White,null,new Rect(0,0,Width,Height));
        dc.PushClip(new RectangleGeometry(new Rect(0,0,Width,Height)));
        foreach(var line in page.Lines)Draw(line,Brushes.Black);
        // 2026-12-10: the closed arrowheads and dots of sheet notes' leaders.
        foreach(var fill in page.Fills)
        {
            if(fill.Centre is {} centre){dc.DrawEllipse(Brushes.Black,null,new(centre.X*PixelsPerMm,centre.Y*PixelsPerMm),fill.RadiusMm*PixelsPerMm,fill.RadiusMm*PixelsPerMm);continue;}
            var shape=new StreamGeometry();
            using(var outline=shape.Open())
            {
                outline.BeginFigure(new(fill.Points[0].X*PixelsPerMm,fill.Points[0].Y*PixelsPerMm),true,true);
                foreach(var p in fill.Points.Skip(1))outline.LineTo(new(p.X*PixelsPerMm,p.Y*PixelsPerMm),false,false);
            }
            shape.Freeze();dc.DrawGeometry(Brushes.Black,null,shape);
        }
        foreach(var label in page.Labels)
        {
            var text=new FormattedText(label.Text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),label.SizeMm*PixelsPerMm,
                new SolidColorBrush(Color.FromArgb((byte)(label.Argb>>24),(byte)(label.Argb>>16),
                    (byte)(label.Argb>>8),(byte)label.Argb)),1);
            if(label.MaxWidthMm is {} maxWidth&&text.WidthIncludingTrailingWhitespace>maxWidth*PixelsPerMm)
                text.SetFontSize(label.SizeMm*PixelsPerMm*maxWidth*PixelsPerMm/text.WidthIncludingTrailingWhitespace);
            // 2026-12-10: a centred or right-aligned text (parts list columns) starts half or all of its width before its point.
            double before=label.Alignment switch{DrawingTextAlignment.Center=>text.WidthIncludingTrailingWhitespace/2,DrawingTextAlignment.Right=>text.WidthIncludingTrailingWhitespace,_=>0};
            dc.DrawText(text,new(label.Position.X*PixelsPerMm-before,label.Position.Y*PixelsPerMm-text.Baseline));
        }
        foreach(var line in Overlay)Draw(line,OverlayBrush);
        dc.Pop();
        void Draw(DrawingPageLine line,Brush brush)
        {
            var pen=new Pen(brush,Math.Max(.35,line.WidthMm*PixelsPerMm));
            if(line.Hidden)pen.DashStyle=DashStyles.Dash;else if(line.Centre)pen.DashStyle=DashStyles.DashDot;
            // 2026-12-10: the outline of a formed feature on a flat pattern, a phantom line.
            else if(line.Phantom)pen.DashStyle=DashStyles.DashDotDot;
            pen.Freeze();
            dc.DrawLine(pen,new(line.A.X*PixelsPerMm,line.A.Y*PixelsPerMm),new(line.B.X*PixelsPerMm,line.B.Y*PixelsPerMm));
        }
    }
}
