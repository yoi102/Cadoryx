using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-09: model items drawn on the page: a linear size with its extension lines and a dimension line through its text, a radius
/// or diameter as a leader from the circle, an angle as an arc between its two sides that sweeps the angle shown.
/// </summary>
internal static class DrawingModelItemLayout
{
    private const double Arrow=2.5,Overshoot=1.5;
    internal static void Add(TechnicalDrawingSheet sheet,IReadOnlyDictionary<Guid,DrawingViewMap> maps,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        if(sheet.ModelItems.IsDefaultOrEmpty)return;
        string stale=DrawingCaptions.StaleTag(sheet);
        double conversion=sheet.Unit switch{LengthUnit.Centimeter=>.1,LengthUnit.Meter=>.001,LengthUnit.Inch=>1/25.4,_=>1};
        string unit=sheet.Unit switch{LengthUnit.Centimeter=>" cm",LengthUnit.Meter=>" m",LengthUnit.Inch=>" in",_=>" mm"};
        foreach(var item in sheet.ModelItems)
        {
            if(!maps.TryGetValue(item.ViewId,out var map))continue;
            void Line(Point2d a,Point2d b)=>lines.Add(new(a,b,false,.13){ModelItem=item.Id});
            void Head(Point2d tip,Point2d towards)
            {
                var d=Unit(new(towards.X-tip.X,towards.Y-tip.Y));if(d is not {} u)return;
                foreach(double turn in new[]{.35,-.35})
                {
                    double c=Math.Cos(turn),s=Math.Sin(turn);
                    Line(tip,new(tip.X+(u.X*c-u.Y*s)*Arrow,tip.Y+(u.X*s+u.Y*c)*Arrow));
                }
            }
            string Number(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
            string text=item.Kind switch
            {
                DrawingModelItemKind.Angle=>Number(item.Value)+"°",
                DrawingModelItemKind.Radius=>"R"+Number(item.Value*conversion)+unit,
                DrawingModelItemKind.Diameter=>"⌀"+Number(item.Value*conversion)+unit,
                _=>Number(item.Value*conversion)+unit
            }+(item.StaleReason is null?"":" "+stale);
            var t=map.ToPage(item.Text);
            switch(item.Kind)
            {
                case DrawingModelItemKind.Linear:
                {
                    var a=map.ToPage(item.Anchors[0]);var b=map.ToPage(item.Anchors[1]);
                    var along=map.ToPage(new(item.Anchors[0].X+item.Direction.X,item.Anchors[0].Y+item.Direction.Y));
                    if(Unit(new(along.X-a.X,along.Y-a.Y)) is not {} u)break;
                    var n=new Point2d(-u.Y,u.X);
                    double ha=(t.X-a.X)*n.X+(t.Y-a.Y)*n.Y,hb=(t.X-b.X)*n.X+(t.Y-b.Y)*n.Y;
                    var a2=new Point2d(a.X+n.X*ha,a.Y+n.Y*ha);var b2=new Point2d(b.X+n.X*hb,b.Y+n.Y*hb);
                    Line(a,new(a2.X+n.X*Overshoot*Math.Sign(ha),a2.Y+n.Y*Overshoot*Math.Sign(ha)));
                    Line(b,new(b2.X+n.X*Overshoot*Math.Sign(hb),b2.Y+n.Y*Overshoot*Math.Sign(hb)));
                    Line(a2,b2);Head(a2,b2);Head(b2,a2);
                    break;
                }
                case DrawingModelItemKind.Radius or DrawingModelItemKind.Diameter:
                {
                    var c=map.ToPage(item.Anchors[0]);var rim=map.ToPage(new(item.Anchors[0].X+item.Radius,item.Anchors[0].Y));double r=Math.Sqrt((rim.X-c.X)*(rim.X-c.X)+(rim.Y-c.Y)*(rim.Y-c.Y));
                    if(Unit(new(t.X-c.X,t.Y-c.Y)) is not {} d)break;
                    var on=new Point2d(c.X+d.X*r,c.Y+d.Y*r);
                    if(item.Kind==DrawingModelItemKind.Diameter){var across=new Point2d(c.X-d.X*r,c.Y-d.Y*r);Line(across,on);Head(across,on);}
                    else Line(c,on);
                    Line(on,t);Head(on,c);
                    break;
                }
                case DrawingModelItemKind.Angle:
                {
                    var v=map.ToPage(item.Anchors[0]);
                    var pa=map.ToPage(item.Anchors[1]);var pb=map.ToPage(item.Anchors[2]);
                    if(Unit(new(pa.X-v.X,pa.Y-v.Y)) is not {} da||Unit(new(pb.X-v.X,pb.Y-v.Y)) is not {} db)break;
                    double reach=Math.Max(Math.Sqrt((t.X-v.X)*(t.X-v.X)+(t.Y-v.Y)*(t.Y-v.Y)),Arrow*2),sweep=item.Value*Math.PI/180;
                    double start=Math.Atan2(da.Y,da.X);
                    // The arc turns from the first side by the angle shown, the way that lands on the second side.
                    double Miss(double sign){double e=start+sign*sweep;return Math.Abs(Math.Cos(e)-db.X)+Math.Abs(Math.Sin(e)-db.Y);}
                    double turn=Miss(1)<=Miss(-1)?1:-1;
                    Line(v,new(v.X+da.X*(reach+Overshoot),v.Y+da.Y*(reach+Overshoot)));
                    Line(v,new(v.X+db.X*(reach+Overshoot),v.Y+db.Y*(reach+Overshoot)));
                    int segments=Math.Max(4,(int)Math.Ceiling(sweep/(Math.PI/32)));
                    for(int i=0;i<segments;i++)
                    {
                        double e0=start+turn*sweep*i/segments,e1=start+turn*sweep*(i+1)/segments;
                        Line(new(v.X+Math.Cos(e0)*reach,v.Y+Math.Sin(e0)*reach),new(v.X+Math.Cos(e1)*reach,v.Y+Math.Sin(e1)*reach));
                    }
                    break;
                }
            }
            labels.Add(new(t,text,3,item.Argb){ModelItem=item.Id});
        }
    }
    private static Point2d? Unit(Point2d v){double l=Math.Sqrt(v.X*v.X+v.Y*v.Y);return l>1e-12?new(v.X/l,v.Y/l):null;}
}
