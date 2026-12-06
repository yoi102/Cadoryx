using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.EditorsB;

/// <summary>
/// The picture of a static study: the body's mesh, one shape per face so that a click finds its face, coloured by value when there is a
/// result. The WPF interface draws it with WPF 3D (a Viewport3D with an orthographic camera, an ambient and a directional light;
/// Cadoryx.wpf/Views/StaticStudyWindow.xaml.cs); Avalonia has no 3D, so the triangles are projected here with the same camera, sorted far
/// to near and filled with the same lighting. The value is interpolated over each triangle in WPF; here each triangle takes the value of
/// its corners' mean, which on a study mesh is close. Left drag turns, right drag pans, the wheel zooms, a click without dragging chooses
/// or releases a face.
/// </summary>
public sealed class StudyPlotView : Control
{
    /// <summary>The colour scale of the values, low to high (as the WPF window's).</summary>
    public static readonly Color[] Scale=[Color.FromRgb(0x30,0x3F,0x9F),Color.FromRgb(0x1E,0x88,0xE5),Color.FromRgb(0x26,0xC6,0xDA),Color.FromRgb(0x66,0xBB,0x6A),Color.FromRgb(0xFD,0xD8,0x35),Color.FromRgb(0xFB,0x8C,0x00),Color.FromRgb(0xE5,0x39,0x35)];
    private static readonly Color Plain=Color.FromRgb(0x94,0xB8,0xD8),Picked=Color.FromRgb(0xFF,0xB3,0x00);
    private static readonly IBrush Background=new ImmutableSolidColorBrush(Color.FromRgb(0x2B,0x30,0x38));
    private readonly Dictionary<uint,ImmutableSolidColorBrush> brushes=[];
    private StaticStudyPlot? plot;
    private HashSet<int> chosen=[];
    private double yaw=-35,pitch=25,width=100;
    private (double X,double Y,double Z) target;
    private bool fitted;
    private Point pressed,last;
    private bool dragging,panning;

    /// <summary>The faces the picture has a shape for (WPF: the models of the group).</summary>
    public int FaceCount {get;private set;}
    /// <summary>A face chosen or released by a click.</summary>
    public event EventHandler<int>? FacePicked;

    /// <summary>Shows <paramref name="value"/> with the faces in <paramref name="picked"/> highlighted; the first picture is fitted.</summary>
    public void Show(StaticStudyPlot? value,IEnumerable<int> picked)
    {
        plot=value;chosen=[..picked];
        FaceCount=plot is null?0:plot.TriangleFaces.Distinct().Count();
        if(!fitted&&FaceCount>0)Fit();
        InvalidateVisual();
    }

    /// <summary>Shows the whole body, from the camera's direction.</summary>
    public void Fit()
    {
        if(plot is not {Points.Length:>0} shown)return;
        double minX=double.MaxValue,minY=double.MaxValue,minZ=double.MaxValue,maxX=double.MinValue,maxY=double.MinValue,maxZ=double.MinValue;
        foreach(var p in shown.Points){minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);minZ=Math.Min(minZ,p.Z);maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);maxZ=Math.Max(maxZ,p.Z);}
        fitted=true;target=((minX+maxX)/2,(minY+maxY)/2,(minZ+maxZ)/2);
        double size=Math.Sqrt((maxX-minX)*(maxX-minX)+(maxY-minY)*(maxY-minY)+(maxZ-minZ)*(maxZ-minZ));
        width=Math.Max(size*1.15,1e-6);
        InvalidateVisual();
    }

    // The camera of the WPF window: it looks from "away" at the target, Z up; right and up span the picture.
    private ((double X,double Y,double Z) Away,(double X,double Y,double Z) Right,(double X,double Y,double Z) Up) Camera()
    {
        double a=yaw*Math.PI/180,b=pitch*Math.PI/180;
        var away=(X:Math.Cos(b)*Math.Sin(a),Y:-Math.Cos(b)*Math.Cos(a),Z:Math.Sin(b));
        var look=(X:-away.X,Y:-away.Y,Z:-away.Z);
        var right=Normalize(Cross(look,(0,0,1)));
        var up=Normalize(Cross(right,look));
        return(away,right,up);
    }
    private static (double X,double Y,double Z) Cross((double X,double Y,double Z) a,(double X,double Y,double Z) b)=>(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
    private static double Dot((double X,double Y,double Z) a,(double X,double Y,double Z) b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    private static (double X,double Y,double Z) Normalize((double X,double Y,double Z) v){double l=Math.Sqrt(Dot(v,v));return l<1e-12?(0,0,0):(v.X/l,v.Y/l,v.Z/l);}

    private readonly record struct Projected(Point A,Point B,Point C,double DepthA,double DepthB,double DepthC,int Face,int Triangle)
    {
        public double Depth=>(DepthA+DepthB+DepthC)/3;
    }
    /// <summary>The triangles on the picture, far first; depth grows toward the camera.</summary>
    private List<Projected> Project()
    {
        var result=new List<Projected>();
        if(plot is not {} shown||Bounds.Width<=0||Bounds.Height<=0)return result;
        var (away,right,up)=Camera();double scale=Bounds.Width/width;var centre=new Point(Bounds.Width/2,Bounds.Height/2);
        (Point Point,double Depth) At(int node)
        {
            var p=shown.Points[node];var d=(X:p.X-target.X,Y:p.Y-target.Y,Z:p.Z-target.Z);
            return(new(centre.X+Dot(d,right)*scale,centre.Y-Dot(d,up)*scale),Dot(d,away));
        }
        for(int t=0;t<shown.TriangleFaces.Length;t++)
        {
            var (a,da)=At(shown.Triangles[3*t]);var (b,db)=At(shown.Triangles[3*t+1]);var (c,dc)=At(shown.Triangles[3*t+2]);
            result.Add(new(a,b,c,da,db,dc,shown.TriangleFaces[t],t));
        }
        result.Sort((x,y)=>x.Depth.CompareTo(y.Depth));
        return result;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Background,new Rect(Bounds.Size));
        if(plot is not {} shown)return;
        var (away,_,_)=Camera();
        using(context.PushClip(new Rect(Bounds.Size)))
            foreach(var triangle in Project())
            {
                var colour=Colour(shown,triangle,away);
                if(!brushes.TryGetValue(colour.ToUInt32(),out var brush))brushes[colour.ToUInt32()]=brush=new ImmutableSolidColorBrush(colour);
                var geometry=new StreamGeometry();
                using(var g=geometry.Open()){g.BeginFigure(triangle.A,true);g.LineTo(triangle.B);g.LineTo(triangle.C);g.EndFigure(true);}
                // A hairline of the same colour closes the seams between neighbouring triangles.
                context.DrawGeometry(brush,new ImmutablePen(brush,0.6),geometry);
            }
    }
    /// <summary>The colour of a triangle: chosen faces amber, plain without a result, else the scale; lit as WPF lights it.</summary>
    private Color Colour(StaticStudyPlot shown,Projected triangle,(double X,double Y,double Z) away)
    {
        Color basis;
        if(chosen.Contains(triangle.Face))basis=Picked;
        else if(shown.Values is not {} values||shown.Maximum<=shown.Minimum)basis=Plain;
        else
        {
            double v=0;for(int k=0;k<3;k++)v+=values[shown.Triangles[3*triangle.Triangle+k]];
            basis=Interpolate(Math.Clamp((v/3-shown.Minimum)/(shown.Maximum-shown.Minimum),0,1));
        }
        var p0=shown.Points[shown.Triangles[3*triangle.Triangle]];var p1=shown.Points[shown.Triangles[3*triangle.Triangle+1]];var p2=shown.Points[shown.Triangles[3*triangle.Triangle+2]];
        var normal=Normalize(Cross((p1.X-p0.X,p1.Y-p0.Y,p1.Z-p0.Z),(p2.X-p0.X,p2.Y-p0.Y,p2.Z-p0.Z)));
        // Ambient #8C8C8C and a directional #8C8C8C from the camera; the back material is lit too.
        double light=Math.Min(1,0x8C/255.0*(1+Math.Abs(Dot(normal,away))));
        return Color.FromRgb((byte)Math.Round(basis.R*light),(byte)Math.Round(basis.G*light),(byte)Math.Round(basis.B*light));
    }
    /// <summary>The colour of the scale at <paramref name="value"/> (0 to 1).</summary>
    public static Color Interpolate(double value)
    {
        double at=value*(Scale.Length-1);int i=Math.Min((int)at,Scale.Length-2);double f=at-i;
        var a=Scale[i];var b=Scale[i+1];
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*f),(byte)Math.Round(a.G+(b.G-a.G)*f),(byte)Math.Round(a.B+(b.B-a.B)*f));
    }
    /// <summary>A gradient of the scale from left to right, for the legend.</summary>
    public static IBrush ScaleBrush()
    {
        var brush=new LinearGradientBrush{StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),EndPoint=new RelativePoint(1,0,RelativeUnit.Relative)};
        for(int i=0;i<Scale.Length;i++)brush.GradientStops.Add(new GradientStop(Scale[i],i/(double)(Scale.Length-1)));
        return brush;
    }

    /// <summary>The face under <paramref name="point"/> (in this control), the nearest one where several overlap; null on the background.</summary>
    public int? FaceAt(Point point)
    {
        int? found=null;double best=double.NegativeInfinity;
        foreach(var t in Project())
        {
            double d=(t.B.Y-t.C.Y)*(t.A.X-t.C.X)+(t.C.X-t.B.X)*(t.A.Y-t.C.Y);
            if(Math.Abs(d)<1e-12)continue;
            double w0=((t.B.Y-t.C.Y)*(point.X-t.C.X)+(t.C.X-t.B.X)*(point.Y-t.C.Y))/d;
            double w1=((t.C.Y-t.A.Y)*(point.X-t.C.X)+(t.A.X-t.C.X)*(point.Y-t.C.Y))/d;
            double w2=1-w0-w1;
            if(w0<-1e-9||w1<-1e-9||w2<-1e-9)continue;
            double depth=w0*t.DepthA+w1*t.DepthB+w2*t.DepthC;
            if(depth>best){best=depth;found=t.Face;}
        }
        return found;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var properties=e.GetCurrentPoint(this).Properties;
        if(!properties.IsLeftButtonPressed&&!properties.IsRightButtonPressed)return;
        pressed=last=e.GetPosition(this);dragging=true;panning=properties.IsRightButtonPressed;
        e.Pointer.Capture(this);e.Handled=true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(!dragging)return;
        dragging=false;e.Pointer.Capture(null);
        var at=e.GetPosition(this);
        if(e.InitialPressMouseButton==MouseButton.Left&&Distance(at,pressed)<4&&FaceAt(at) is {} face)FacePicked?.Invoke(this,face);
        e.Handled=true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if(!dragging)return;
        var at=e.GetPosition(this);double dx=at.X-last.X,dy=at.Y-last.Y;last=at;
        if(panning)
        {
            var (_,right,up)=Camera();double scale=width/Math.Max(1,Bounds.Width);
            target=(target.X-right.X*dx*scale+up.X*dy*scale,target.Y-right.Y*dx*scale+up.Y*dy*scale,target.Z-right.Z*dx*scale+up.Z*dy*scale);
        }
        else if(Distance(at,pressed)>=4){yaw-=dx*.5;pitch=Math.Clamp(pitch+dy*.5,-89,89);}
        else return;
        InvalidateVisual();
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // WPF's wheel gives 120 a notch.
        width=Math.Clamp(width*Math.Pow(1.0015,-e.Delta.Y*120),1e-9,1e12);InvalidateVisual();e.Handled=true;
    }
    private static double Distance(Point a,Point b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
}
