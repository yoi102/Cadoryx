using System.Collections.Immutable;
using Cadoryx.Db.Features;
using System.Globalization;

namespace Cadoryx.Db.Drawings;

/// <summary>A stretch of a view left out of the drawing, along one projection axis, in projected model millimetres.</summary>
public sealed record DrawingViewGap(bool Vertical,double From,double To)
{
    /// <summary>The paper distance a gap is drawn with.</summary>
    public const double PageMm=4;
    public static void Validate(IReadOnlyList<DrawingViewGap> gaps,double scale)
    {
        if(gaps.Count>16)throw CadMessage.Failure("Db.ViewMost16Gaps","A view has at most 16 gaps.");
        foreach(var axis in gaps.GroupBy(g=>g.Vertical))
        {
            double end=double.NegativeInfinity;
            foreach(var g in axis.OrderBy(g=>g.From))
            {
                if(!double.IsFinite(g.From)||!double.IsFinite(g.To)||Math.Abs(g.From)>1e9||Math.Abs(g.To)>1e9||g.To-g.From<=PageMm/scale)
                    throw CadMessage.Failure("Db.GapLongerMmDrawn",$"A gap must be longer than the {PageMm:0} mm it is drawn with.",PageMm);
                if(g.From<=end)throw CadMessage.Failure("Db.GapsViewNotOverlapTouch","The gaps of a view must not overlap or touch.");
                end=g.To;
            }
        }
    }
    /// <summary>Reads "x 20..80; y 5..40": the axis across the page (x) or up it (y), with the projected coordinates left out.</summary>
    public static ImmutableArray<DrawingViewGap> Parse(string? text)
    {
        var result=ImmutableArray.CreateBuilder<DrawingViewGap>();
        foreach(var item in (text??"").Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            bool vertical=item.StartsWith("y",StringComparison.OrdinalIgnoreCase);var range=item[1..].Split("..",StringSplitOptions.TrimEntries);
            if(!vertical&&!item.StartsWith("x",StringComparison.OrdinalIgnoreCase)||range.Length!=2||
                !double.TryParse(range[0],NumberStyles.Float,CultureInfo.InvariantCulture,out double from)||!double.TryParse(range[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double to))
                throw CadMessage.Failure("Db.WriteGapsX2080","Write the gaps as x 20..80; y 5..40.");
            result.Add(new(vertical,Math.Min(from,to),Math.Max(from,to)));
        }
        return result.ToImmutable();
    }
    public static string Format(IEnumerable<DrawingViewGap> gaps)=>string.Join("; ",gaps.Select(g=>string.Create(CultureInfo.InvariantCulture,$"{(g.Vertical?"y":"x")} {g.From:R}..{g.To:R}")));
}

/// <summary>Where the projection of a drawn view lies on the page: scaled about its middle, with its gaps closed up.</summary>
public sealed class DrawingViewMap
{
    private readonly TechnicalDrawingView view;
    private readonly DrawingViewGap[] horizontal,vertical;
    private readonly Point2d origin;
    public Point2d Minimum {get;}
    public Point2d Maximum {get;}
    private DrawingViewMap(TechnicalDrawingView view)
    {
        this.view=view;horizontal=[..view.Gaps.Where(g=>!g.Vertical).OrderBy(g=>g.From)];vertical=[..view.Gaps.Where(g=>g.Vertical).OrderBy(g=>g.From)];
        var all=view.Strokes.SelectMany(s=>s.Points).ToArray();
        Minimum=new(all.Min(p=>p.X),all.Min(p=>p.Y));Maximum=new(all.Max(p=>p.X),all.Max(p=>p.Y));
        origin=view.Kind==DrawingViewKind.Detail?view.DetailCenter!.Value:
            new((Closed(horizontal,Minimum.X)+Closed(horizontal,Maximum.X))/2,(Closed(vertical,Minimum.Y)+Closed(vertical,Maximum.Y))/2);
    }
    /// <summary>Null when the view has nothing drawn.</summary>
    public static DrawingViewMap? Create(TechnicalDrawingView view)=>view.Strokes.IsDefaultOrEmpty||!(view.Scale>0)?null:new(view);

    private double Closed(DrawingViewGap[] gaps,double value)
    {
        double removed=0,kept=DrawingViewGap.PageMm/view.Scale;
        foreach(var g in gaps)
        {
            if(value<=g.From)break;
            double length=g.To-g.From;
            // A point inside a gap lies between its two break lines.
            if(value<g.To){removed+=(value-g.From)*(1-kept/length);break;}
            removed+=length-kept;
        }
        return value-removed;
    }
    private double Opened(DrawingViewGap[] gaps,double value)
    {
        double kept=DrawingViewGap.PageMm/view.Scale;
        foreach(var g in gaps)
        {
            if(value<=g.From)break;
            double length=g.To-g.From;
            if(value<g.From+kept)return g.From+(value-g.From)*length/kept;
            value+=length-kept;
        }
        return value;
    }
    public Point2d ToPage(Point2d p)=>new(view.CenterMm.X+(Closed(horizontal,p.X)-origin.X)*view.Scale,view.CenterMm.Y-(Closed(vertical,p.Y)-origin.Y)*view.Scale);
    public Point2d ToView(Point2d page)=>new(Opened(horizontal,origin.X+(page.X-view.CenterMm.X)/view.Scale),Opened(vertical,origin.Y-(page.Y-view.CenterMm.Y)/view.Scale));
    /// <summary>The drawn height of the whole view, on paper.</summary>
    public double HeightMm=>view.Kind==DrawingViewKind.Detail?view.DetailRadius*2*view.Scale:(Closed(vertical,Maximum.Y)-Closed(vertical,Minimum.Y))*view.Scale;

    /// <summary>The parts of a projection segment outside every gap.</summary>
    public IEnumerable<(Point2d A,Point2d B)> Keep(Point2d a,Point2d b)
    {
        if(horizontal.Length==0&&vertical.Length==0){yield return(a,b);yield break;}
        var cuts=new List<(double From,double To)>();
        void Cut(double from,double to,DrawingViewGap g)
        {
            if(from==to){if(from>g.From&&from<g.To)cuts.Add((0,1));return;}
            double s=(g.From-from)/(to-from),t=(g.To-from)/(to-from);if(s>t)(s,t)=(t,s);
            if(t>0&&s<1)cuts.Add((Math.Max(0,s),Math.Min(1,t)));
        }
        foreach(var g in horizontal)Cut(a.X,b.X,g);
        foreach(var g in vertical)Cut(a.Y,b.Y,g);
        cuts.Sort();
        Point2d At(double t)=>t<=0?a:t>=1?b:new(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
        double at=0;
        foreach(var (from,to) in cuts){if(from>at)yield return(At(at),At(from));at=Math.Max(at,to);}
        if(at<1)yield return(At(at),At(1));
    }
    /// <summary>Page polylines of the break lines: a thin line with a zigzag on each side of every gap.</summary>
    public IEnumerable<ImmutableArray<Point2d>> BreakLines()
    {
        foreach(var g in view.Gaps)
            foreach(var at in new[]{g.From,g.To})
            {
                var a=ToPage(g.Vertical?new(Minimum.X,at):new(at,Minimum.Y));var b=ToPage(g.Vertical?new(Maximum.X,at):new(at,Maximum.Y));
                double dx=b.X-a.X,dy=b.Y-a.Y,length=double.Hypot(dx,dy);
                if(length<1e-6)continue;
                dx/=length;dy/=length;double over=Math.Min(3,length),middle=length/2,step=Math.Min(1,length/8);
                Point2d P(double along,double aside)=>new(a.X+dx*along-dy*aside,a.Y+dy*along+dx*aside);
                yield return[P(-over,0),P(middle-step,0),P(middle-step/3,step),P(middle+step/3,-step),P(middle+step,0),P(length+over,0)];
            }
    }
}
