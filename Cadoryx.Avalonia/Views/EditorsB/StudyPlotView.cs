using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.EditorsB;

/// <summary>
/// The picture of a static study: the body's mesh, one shape per face so that a click finds its face, coloured by value when there is a
/// result. The WPF interface draws it with WPF 3D (a Viewport3D with an orthographic camera, an ambient and a directional light;
/// Cadoryx.wpf/Views/StaticStudyWindow.xaml.cs); Avalonia has no 3D, so the triangles are projected here with the same camera and
/// rasterized into a bitmap (<see cref="Picture"/>) with a depth buffer. As in WPF 3D, the value is interpolated over each triangle from
/// its corners (WPF: a texture coordinate per node into the scale's gradient) and the light is worked out at the corners and interpolated
/// (Gouraud), with normals averaged over the triangles of a face that share a node (WPF's normals of a mesh without its own) and the back
/// lit as the front. The picture is drawn at the screen's pixels with 2×2 samples a pixel (one while turning or panning). Left drag turns,
/// right drag pans, the wheel zooms, a click without dragging chooses or releases a face.
/// </summary>
public sealed class StudyPlotView : Control
{
    /// <summary>The colour scale of the values, low to high (as the WPF window's).</summary>
    public static readonly Color[] Scale=[Color.FromRgb(0x30,0x3F,0x9F),Color.FromRgb(0x1E,0x88,0xE5),Color.FromRgb(0x26,0xC6,0xDA),Color.FromRgb(0x66,0xBB,0x6A),Color.FromRgb(0xFD,0xD8,0x35),Color.FromRgb(0xFB,0x8C,0x00),Color.FromRgb(0xE5,0x39,0x35)];
    private static readonly Color Plain=Color.FromRgb(0x94,0xB8,0xD8),Picked=Color.FromRgb(0xFF,0xB3,0x00);
    /// <summary>The background of the picture.</summary>
    public static readonly Color Background=Color.FromRgb(0x2B,0x30,0x38);
    /// <summary>The ambient and the directional light, each #8C8C8C (the WPF window's lights).</summary>
    private const double LightLevel=0x8C/255.0;
    /// <summary>The scale's colours at this many values, for the pixels.</summary>
    private const int ScaleSteps=1024;
    private static readonly Color[] ScaleTable=[..Enumerable.Range(0,ScaleSteps).Select(i=>Interpolate(i/(double)(ScaleSteps-1)))];
    private StaticStudyPlot? plot;
    private (double X,double Y,double Z)[] cornerNormals=[];
    private HashSet<int> chosen=[];
    private StaticStudyGlyph[] glyphs=[];
    private double yaw=-35,pitch=25,width=100;
    private (double X,double Y,double Z) target;
    private bool fitted;
    private Point pressed,last;
    private bool dragging,panning;
    private WriteableBitmap? bitmap;
    private uint[] samples=[],pixels=[];
    private float[] depths=[];

    /// <summary>The faces the picture has a shape for (WPF: the models of the group).</summary>
    public int FaceCount {get;private set;}
    /// <summary>A face chosen or released by a click.</summary>
    public event EventHandler<int>? FacePicked;
    /// <summary>A 3D point probed on the solved plot by a click.</summary>
    public event EventHandler<Cadoryx.Db.Vector3d>? PointProbed;

    /// <summary>Shows <paramref name="value"/> with the faces in <paramref name="picked"/> highlighted and optional 3D load/fixture glyphs; the first picture is fitted.</summary>
    public void Show(StaticStudyPlot? value,IEnumerable<int> picked,IEnumerable<StaticStudyGlyph>? studyGlyphs=null)
    {
        if(!ReferenceEquals(plot,value))cornerNormals=value is null?[]:CornerNormals(value);
        plot=value;chosen=[..picked];glyphs=studyGlyphs is null?[]:[..studyGlyphs];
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
    private static (double X,double Y,double Z) Normal(StaticStudyPlot shown,int triangle)
    {
        var p0=shown.Points[shown.Triangles[3*triangle]];var p1=shown.Points[shown.Triangles[3*triangle+1]];var p2=shown.Points[shown.Triangles[3*triangle+2]];
        return Normalize(Cross((p1.X-p0.X,p1.Y-p0.Y,p1.Z-p0.Z),(p2.X-p0.X,p2.Y-p0.Y,p2.Z-p0.Z)));
    }
    /// <summary>The normal at each corner of each triangle: the mean of the normals of the triangles of its face that share the node.</summary>
    private static (double X,double Y,double Z)[] CornerNormals(StaticStudyPlot shown)
    {
        var sums=new Dictionary<long,(double X,double Y,double Z)>();
        long Key(int corner)=>((long)shown.TriangleFaces[corner/3]<<32)|(uint)shown.Triangles[corner];
        for(int t=0;t<shown.TriangleFaces.Length;t++)
        {
            var n=Normal(shown,t);
            for(int k=0;k<3;k++)
            {
                var sum=sums.GetValueOrDefault(Key(3*t+k));
                sums[Key(3*t+k)]=(sum.X+n.X,sum.Y+n.Y,sum.Z+n.Z);
            }
        }
        var normals=new (double X,double Y,double Z)[3*shown.TriangleFaces.Length];
        for(int corner=0;corner<normals.Length;corner++)normals[corner]=Normalize(sums[Key(corner)]);
        return normals;
    }

    private readonly record struct Projected(Point A,Point B,Point C,double DepthA,double DepthB,double DepthC,int Face,int Triangle)
    {
        public double Depth=>(DepthA+DepthB+DepthC)/3;
    }
    /// <summary>The triangles on the picture, far first; depth grows toward the camera.</summary>
    private List<Projected> Project()
    {
        var result=new List<Projected>();
        if(plot is not {} shown||Bounds.Width<=0||Bounds.Height<=0)return result;
        var camera=Camera();
        for(int t=0;t<shown.TriangleFaces.Length;t++)
        {
            var (a,da)=At(shown.Triangles[3*t],camera);var (b,db)=At(shown.Triangles[3*t+1],camera);var (c,dc)=At(shown.Triangles[3*t+2],camera);
            result.Add(new(a,b,c,da,db,dc,shown.TriangleFaces[t],t));
        }
        result.Sort((x,y)=>x.Depth.CompareTo(y.Depth));
        return result;
    }
    /// <summary>Where a node of the plot is on the picture (device-independent pixels) and its depth, which grows toward the camera.</summary>
    private (Point Point,double Depth) At(int node,((double X,double Y,double Z) Away,(double X,double Y,double Z) Right,(double X,double Y,double Z) Up) camera)
    {
        double scale=Bounds.Width/width;
        var p=plot!.Points[node];var d=(X:p.X-target.X,Y:p.Y-target.Y,Z:p.Z-target.Z);
        return(new(Bounds.Width/2+Dot(d,camera.Right)*scale,Bounds.Height/2-Dot(d,camera.Up)*scale),Dot(d,camera.Away));
    }
    /// <summary>Where node <paramref name="node"/> of the plot shown is on the picture, in device-independent pixels.</summary>
    internal Point PointOf(int node)=>At(node,Camera()).Point;

    public override void Render(DrawingContext context)
    {
        if(Bounds.Width<=0||Bounds.Height<=0)return;
        double scaling=TopLevel.GetTopLevel(this)?.RenderScaling??1;
        var (picture,w,h)=Picture(scaling);
        if(bitmap is null||bitmap.PixelSize.Width!=w||bitmap.PixelSize.Height!=h)
        {
            bitmap?.Dispose();
            bitmap=new WriteableBitmap(new PixelSize(w,h),new Vector(96*scaling,96*scaling),PixelFormat.Bgra8888,AlphaFormat.Premul);
        }
        using(var frame=bitmap.Lock())
        {
            bool rgba=frame.Format==PixelFormats.Rgba8888;
            for(int y=0;y<h;y++)
            {
                Span<uint> row;
                unsafe{row=new Span<uint>((void*)(frame.Address+y*frame.RowBytes),w);}
                picture.AsSpan(y*w,w).CopyTo(row);
                if(rgba)for(int x=0;x<w;x++){uint p=row[x];row[x]=p&0xFF00FF00|(p&0xFF)<<16|(p>>16)&0xFF;}
            }
        }
        context.DrawImage(bitmap,new Rect(0,0,w/scaling,h/scaling));
        if(glyphs.Length>0&&plot is not null)DrawGlyphs(context);
    }
    private void DrawGlyphs(DrawingContext context)
    {
        var camera=Camera();double scale=Bounds.Width/width;
        Point Project3D(Cadoryx.Db.Vector3d p)
        {
            var d=(X:p.X-target.X,Y:p.Y-target.Y,Z:p.Z-target.Z);
            return new(Bounds.Width/2+Dot(d,camera.Right)*scale,Bounds.Height/2-Dot(d,camera.Up)*scale);
        }
        double len=width*0.12;
        var fixPen=new Pen(new SolidColorBrush(Color.FromRgb(0x43,0xA0,0x47)),2);
        var fixBrush=new SolidColorBrush(Color.FromRgb(0x43,0xA0,0x47));
        var loadPen=new Pen(new SolidColorBrush(Color.FromRgb(0xF4,0x51,0x1E)),2);
        var loadBrush=new SolidColorBrush(Color.FromRgb(0xF4,0x51,0x1E));
        foreach(var g in glyphs)
        {
            var d=g.Direction.Length>1e-9?g.Direction.Normalized():new Cadoryx.Db.Vector3d(0,0,1);
            var tip=Project3D(g.Origin);
            if(g.IsFixture)
            {
                var tail=Project3D(g.Origin+d*(len*0.6));
                context.DrawLine(fixPen,tip,tail);
                context.DrawEllipse(fixBrush,null,tip,4,4);
            }
            else
            {
                var tail=Project3D(g.Origin-d*len);
                context.DrawLine(loadPen,tail,tip);
                var dv=new Vector(tip.X-tail.X,tip.Y-tail.Y);
                if(dv.Length>2)
                {
                    var u=dv/dv.Length;var n=new Vector(-u.Y,u.X);
                    var head=new StreamGeometry();
                    using(var c=head.Open()){c.BeginFigure(tip,true);c.LineTo(tip-u*9+n*4);c.LineTo(tip-u*9-n*4);c.EndFigure(true);}
                    context.DrawGeometry(loadBrush,null,head);
                }
            }
        }
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        bitmap?.Dispose();bitmap=null;
    }

    /// <summary>
    /// The picture at <paramref name="scaling"/> device pixels a device-independent pixel: <c>Width</c> by <c>Height</c> pixels, rows from
    /// the top, each 0xAARRGGBB (BGRA in memory). The array is the view's own and is drawn into again by the next picture.
    /// </summary>
    internal (uint[] Pixels,int Width,int Height) Picture(double scaling=1)
    {
        int w=Math.Max(1,(int)Math.Ceiling(Bounds.Width*scaling)),h=Math.Max(1,(int)Math.Ceiling(Bounds.Height*scaling));
        int s=dragging?1:2,sw=w*s,sh=h*s;
        if(samples.Length!=sw*sh){samples=new uint[sw*sh];depths=new float[sw*sh];}
        if(pixels.Length!=w*h)pixels=new uint[w*h];
        samples.AsSpan().Fill(Pack(Background,1));depths.AsSpan().Fill(float.NegativeInfinity);
        if(plot is {} shown&&Bounds.Width>0&&Bounds.Height>0)Rasterize(shown,sw,sh,scaling*s);
        // Each pixel is the mean of its samples.
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            uint r=0,g=0,b=0;
            for(int j=0;j<s;j++)for(int i=0;i<s;i++){uint p=samples[(y*s+j)*sw+x*s+i];r+=p>>16&0xFF;g+=p>>8&0xFF;b+=p&0xFF;}
            uint n=(uint)(s*s),half=n/2;
            pixels[y*w+x]=0xFF000000u|(r+half)/n<<16|(g+half)/n<<8|(b+half)/n;
        }
        return(pixels,w,h);
    }
    private static uint Pack(Color colour,double light)=>
        0xFF000000u|(uint)Math.Round(colour.R*light)<<16|(uint)Math.Round(colour.G*light)<<8|(uint)Math.Round(colour.B*light);

    /// <summary>The triangles into the samples (<paramref name="sw"/> by <paramref name="sh"/>, <paramref name="scale"/> a device-independent pixel), nearest kept.</summary>
    private void Rasterize(StaticStudyPlot shown,int sw,int sh,double scale)
    {
        var camera=Camera();var away=camera.Away;
        bool values=shown.Values is not null;
        Span<double> x=stackalloc double[3],y=stackalloc double[3],z=stackalloc double[3],u=stackalloc double[3],light=stackalloc double[3];
        for(int t=0;t<shown.TriangleFaces.Length;t++)
        {
            for(int k=0;k<3;k++)
            {
                int node=shown.Triangles[3*t+k];var (point,depth)=At(node,camera);
                x[k]=point.X*scale;y[k]=point.Y*scale;z[k]=depth;
                // Blue to red from the harmless to the critical end: for a safety factor the low values are red (2026-12-14).
                u[k]=values?shown.ScaleFraction(shown.Values![node]):0;
            }
            double area=(x[1]-x[0])*(y[2]-y[0])-(x[2]-x[0])*(y[1]-y[0]);
            if(Math.Abs(area)<1e-12)continue;
            // The side the camera sees is lit; WPF lights the back material with the normal turned round.
            double facing=Dot(Normal(shown,t),away)>=0?1:-1;
            for(int k=0;k<3;k++)light[k]=Math.Min(1,LightLevel*(1+Math.Max(0,facing*Dot(cornerNormals[3*t+k],away))));
            int face=shown.TriangleFaces[t];
            // On a result a chosen face keeps its values, tinted, so that faces can be chosen again after solving (WPF: an emissive amber).
            bool tinted=values&&chosen.Contains(face);
            Color? solid=values?null:chosen.Contains(face)?Picked:Plain;
            int x0=Math.Max(0,(int)Math.Floor(Math.Min(x[0],Math.Min(x[1],x[2])))),x1=Math.Min(sw-1,(int)Math.Ceiling(Math.Max(x[0],Math.Max(x[1],x[2]))));
            int y0=Math.Max(0,(int)Math.Floor(Math.Min(y[0],Math.Min(y[1],y[2])))),y1=Math.Min(sh-1,(int)Math.Ceiling(Math.Max(y[0],Math.Max(y[1],y[2]))));
            for(int py=y0;py<=y1;py++)
            {
                double cy=py+.5;
                for(int px=x0;px<=x1;px++)
                {
                    double cx=px+.5;
                    double w0=((x[1]-cx)*(y[2]-cy)-(x[2]-cx)*(y[1]-cy))/area,w1=((x[2]-cx)*(y[0]-cy)-(x[0]-cx)*(y[2]-cy))/area,w2=1-w0-w1;
                    if(w0<-1e-7||w1<-1e-7||w2<-1e-7)continue;
                    int at=py*sw+px;float depth=(float)(w0*z[0]+w1*z[1]+w2*z[2]);
                    if(depth<=depths[at])continue;
                    depths[at]=depth;
                    var colour=solid??ScaleTable[(int)Math.Round(Math.Clamp(w0*u[0]+w1*u[1]+w2*u[2],0,1)*(ScaleSteps-1))];
                    if(tinted)colour=Tint(colour);
                    samples[at]=Pack(colour,w0*light[0]+w1*light[1]+w2*light[2]);
                }
            }
        }
    }
    /// <summary>The colour of the scale at <paramref name="value"/> (0 to 1).</summary>
    public static Color Interpolate(double value)
    {
        double at=value*(Scale.Length-1);int i=Math.Min((int)at,Scale.Length-2);double f=at-i;
        var a=Scale[i];var b=Scale[i+1];
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*f),(byte)Math.Round(a.G+(b.G-a.G)*f),(byte)Math.Round(a.B+(b.B-a.B)*f));
    }
    /// <summary>A colour of the scale on a chosen face of a result: brightened towards amber (WPF: an amber emissive material, #70 alpha, added).</summary>
    public static Color Tint(Color colour)
    {
        const double a=0x70/255.0;
        static byte Add(byte c,byte t)=>(byte)Math.Min(255,Math.Round(c+t*a));
        return Color.FromRgb(Add(colour.R,Picked.R),Add(colour.G,Picked.G),Add(colour.B,Picked.B));
    }
    /// <summary>A gradient of the scale from left to right, for the legend.</summary>
    public static IBrush ScaleBrush()
    {
        var brush=new LinearGradientBrush{StartPoint=new RelativePoint(0,0,RelativeUnit.Relative),EndPoint=new RelativePoint(1,0,RelativeUnit.Relative)};
        for(int i=0;i<Scale.Length;i++)brush.GradientStops.Add(new GradientStop(Scale[i],i/(double)(Scale.Length-1)));
        return brush;
    }

    /// <summary>The face under <paramref name="point"/> (in this control), the nearest one where several overlap; null on the background.</summary>
    public int? FaceAt(Point point)=>HitAt(point)?.Face;

    /// <summary>The face and interpolated 3D world point under <paramref name="point"/>; null on the background.</summary>
    public (int Face,Cadoryx.Db.Vector3d World)? HitAt(Point point)
    {
        if(plot is not {} shown)return null;
        (int Face,Cadoryx.Db.Vector3d World)? found=null;double best=double.NegativeInfinity;
        foreach(var t in Project())
        {
            double d=(t.B.Y-t.C.Y)*(t.A.X-t.C.X)+(t.C.X-t.B.X)*(t.A.Y-t.C.Y);
            if(Math.Abs(d)<1e-12)continue;
            double w0=((t.B.Y-t.C.Y)*(point.X-t.C.X)+(t.C.X-t.B.X)*(point.Y-t.C.Y))/d;
            double w1=((t.C.Y-t.A.Y)*(point.X-t.C.X)+(t.A.X-t.C.X)*(point.Y-t.C.Y))/d;
            double w2=1-w0-w1;
            if(w0<-1e-9||w1<-1e-9||w2<-1e-9)continue;
            double depth=w0*t.DepthA+w1*t.DepthB+w2*t.DepthC;
            if(depth>best)
            {
                best=depth;
                var p0=shown.Points[shown.Triangles[3*t.Triangle]];
                var p1=shown.Points[shown.Triangles[3*t.Triangle+1]];
                var p2=shown.Points[shown.Triangles[3*t.Triangle+2]];
                found=(t.Face,p0*w0+p1*w1+p2*w2);
            }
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
        if(e.InitialPressMouseButton==MouseButton.Left&&Distance(at,pressed)<4&&HitAt(at) is {} hit)
        {
            FacePicked?.Invoke(this,hit.Face);
            PointProbed?.Invoke(this,hit.World);
        }
        // The picture drawn while dragging had a sample a pixel; the still one has four again.
        InvalidateVisual();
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
