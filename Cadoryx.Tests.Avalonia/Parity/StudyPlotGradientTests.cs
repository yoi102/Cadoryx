using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Cadoryx.Ava.Views.EditorsB;
using Cadoryx.Db;
using Cadoryx.Tests.Ava.Dialogs;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// The static study's picture (Cadoryx.wpf/Views/StaticStudyWindow.xaml.cs: WPF 3D with the value as a texture coordinate into the scale):
/// the value runs smoothly over each triangle, the nearer face hides the farther one whatever order the triangles come in, chosen faces
/// are amber, and turning, panning, zooming and choosing a face still work. The pixels are those the view draws into its bitmap.
/// </summary>
public sealed class StudyPlotGradientTests
{
    /// <summary>
    /// A plate 100 × 50 in the XY plane (face 0) whose value grows from 0 at x = 0 to 1 at x = 100, and, listed before it, a square of
    /// face 1 lying 10 above part of it with the value 1.
    /// </summary>
    internal static StaticStudyPlot Plate(bool values=true)
    {
        Vector3d[] points=[new(60,10,10),new(80,10,10),new(80,30,10),new(60,30,10),new(0,0,0),new(100,0,0),new(100,50,0),new(0,50,0)];
        int[] triangles=[0,1,2,0,2,3,4,5,6,4,6,7];
        return new(points,triangles,[1,1,0,0],values?[1,1,1,1,0,1,1,0]:null,0,1,"MPa");
    }
    /// <summary>The light on a face whose normal is +Z from the window's first camera (pitch 25°): ambient and directional #8C8C8C.</summary>
    internal static readonly double FlatLight=Math.Min(1,0x8C/255.0*(1+Math.Sin(25*Math.PI/180)));
    internal static Color Lit(Color colour,double light=-1)
    {
        if(light<0)light=FlatLight;
        return Color.FromRgb((byte)Math.Round(colour.R*light),(byte)Math.Round(colour.G*light),(byte)Math.Round(colour.B*light));
    }

    private static (Window Window,StudyPlotView View) Shown(StaticStudyPlot plot,params int[] picked)
    {
        var view=new StudyPlotView();
        var window=new Window{Width=400,Height=300,Content=view};
        window.Show();Ui.Settle(window);
        view.Show(plot,picked);Ui.Settle(window);
        Assert.Equal(new Size(400,300),view.Bounds.Size);
        return(window,view);
    }
    /// <summary>Where a point (x, y, 0) of the plate is on the picture: the projection is parallel, so it is the corners' affine mix.</summary>
    private static Point OnPlate(StudyPlotView view,double x,double y)
    {
        Point p0=view.PointOf(4),p1=view.PointOf(5),p3=view.PointOf(7);
        return new(p0.X+(p1.X-p0.X)*x/100+(p3.X-p0.X)*y/50,p0.Y+(p1.Y-p0.Y)*x/100+(p3.Y-p0.Y)*y/50);
    }
    private static Point Centre(StudyPlotView view,int first)
    {
        double x=0,y=0;for(int i=first;i<first+4;i++){x+=view.PointOf(i).X;y+=view.PointOf(i).Y;}
        return new(x/4,y/4);
    }
    internal static Color Pixel((uint[] Pixels,int Width,int Height) picture,Point at)
    {
        uint p=picture.Pixels[(int)at.Y*picture.Width+(int)at.X];
        return Color.FromUInt32(p);
    }
    internal static void Near(Color expected,Color actual,int tolerance,string what)=>
        Assert.True(Math.Abs(expected.R-actual.R)<=tolerance&&Math.Abs(expected.G-actual.G)<=tolerance&&Math.Abs(expected.B-actual.B)<=tolerance,
            $"{what}: {actual} where {expected} was expected.");

    [AvaloniaFact]
    public void TheValueRunsSmoothlyOverEachTriangleAsWpfsTextureDoes()
    {
        var (window,view)=Shown(Plate());
        try
        {
            var picture=view.Picture();
            Assert.Equal((400,300),(picture.Width,picture.Height));
            // Three points of one triangle (0, 2, 3 of the plate: y > x / 2): each has the scale's colour at its own value, lit as a face
            // turned to the camera. One colour a triangle would give them all the triangle's mean.
            var seen=new List<Color>();
            foreach(double x in new[]{10d,30d,50d})
            {
                var at=OnPlate(view,x,45);
                Assert.Equal(0,view.FaceAt(at));
                var colour=Pixel(picture,at);seen.Add(colour);
                Near(Lit(StudyPlotView.Interpolate(x/100)),colour,3,$"value {x/100}");
            }
            Assert.Equal(3,seen.Distinct().Count());
            // Along the plate the colour changes a little from one pixel to the next: no edges inside the face.
            var from=OnPlate(view,5,40);var to=OnPlate(view,55,40);
            int steps=(int)Math.Ceiling(Math.Abs(to.X-from.X));Color? previous=null;
            for(int i=0;i<=steps;i++)
            {
                var colour=Pixel(picture,new Point(from.X+(to.X-from.X)*i/steps,from.Y+(to.Y-from.Y)*i/steps));
                if(previous is {} p)Assert.True(Math.Abs(p.R-colour.R)+Math.Abs(p.G-colour.G)+Math.Abs(p.B-colour.B)<=24,$"A jump from {p} to {colour}.");
                previous=colour;
            }
            // The background round the body.
            Assert.Equal(StudyPlotView.Background,Pixel(picture,new Point(1,1)));
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void ASafetyFactorIsRedWhereItIsLowest()
    {
        // The plate's values as a safety factor: 0 at x = 0 is the weakest place, so the red end of the scale (2026-12-14: it was blue).
        var plate=Plate() with{LowIsCritical=true,Unit=""};
        var (window,view)=Shown(plate);
        try
        {
            var picture=view.Picture();
            Near(Lit(StudyPlotView.Interpolate(.9)),Pixel(picture,OnPlate(view,10,45)),3,"safety factor 0.1");
            Near(Lit(StudyPlotView.Interpolate(.3)),Pixel(picture,OnPlate(view,70,45)),3,"safety factor 0.7");
            Assert.Equal(1,plate.ScaleFraction(plate.Minimum));Assert.Equal(0,plate.ScaleFraction(plate.Maximum));
            Assert.Equal(plate.Maximum,plate.HarmlessEnd);Assert.Equal(plate.Minimum,plate.CriticalEnd);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void TheNearerFaceHidesTheFartherWhateverTheirOrderAndChosenFacesAreAmber()
    {
        var (window,view)=Shown(Plate());
        try
        {
            // The square above the plate is drawn first; the plate, drawn after it, stays behind it.
            var centre=Centre(view,0);
            Assert.Equal(1,view.FaceAt(centre));
            Near(Lit(StudyPlotView.Interpolate(1)),Pixel(view.Picture(),centre),2,"the square above the plate");
            // On a result a chosen face keeps its value, tinted amber (2026-12-14: it was solid amber, so faces were not chosen after solving);
            // the others keep their values.
            view.Show(Plate(),[1]);Ui.Settle(window);
            Near(Lit(StudyPlotView.Tint(StudyPlotView.Interpolate(1))),Pixel(view.Picture(),centre),2,"the chosen square");
            Near(Lit(StudyPlotView.Interpolate(.3)),Pixel(view.Picture(),OnPlate(view,30,45)),3,"the plate beside it");
            // Without a result the body is plain and a chosen face amber, lit as before.
            view.Show(Plate(values:false),[1]);Ui.Settle(window);
            Near(Lit(Color.FromRgb(0xFF,0xB3,0x00)),Pixel(view.Picture(),centre),2,"the chosen square without a result");
            Near(Lit(Color.FromRgb(0x94,0xB8,0xD8)),Pixel(view.Picture(),OnPlate(view,30,45)),1,"the plain plate");
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void TurningPanningZoomingAndChoosingAFaceStillWork()
    {
        var (window,view)=Shown(Plate());
        try
        {
            int? picked=null;view.FacePicked+=(_,face)=>picked=face;
            // A click without dragging chooses the face under it.
            var centre=Centre(view,0);
            window.MouseDown(centre,MouseButton.Left,RawInputModifiers.None);window.MouseUp(centre,MouseButton.Left,RawInputModifiers.None);Ui.Settle(window);
            Assert.Equal(1,picked);
            // The wheel zooms in about the middle: the plate grows.
            double Length()=>Math.Abs(view.PointOf(5).X-view.PointOf(4).X)+Math.Abs(view.PointOf(5).Y-view.PointOf(4).Y);
            double before=Length();
            window.MouseWheel(new Point(200,150),new Vector(0,1),RawInputModifiers.None);Ui.Settle(window);
            Assert.True(Length()>before*1.1,$"{Length()} after {before}.");
            // A right drag pans: the plate follows the pointer.
            var corner=view.PointOf(4);
            window.MouseDown(new Point(200,150),MouseButton.Right,RawInputModifiers.None);
            window.MouseMove(new Point(230,170),RawInputModifiers.RightMouseButton);
            window.MouseUp(new Point(230,170),MouseButton.Right,RawInputModifiers.RightMouseButton);Ui.Settle(window);
            Assert.Equal(corner.X+30,view.PointOf(4).X,3);Assert.Equal(corner.Y+20,view.PointOf(4).Y,3);
            // A left drag turns: the plate is seen from elsewhere, and the picture is drawn again.
            var first=view.Picture().Pixels.ToArray();var corners=(view.PointOf(4),view.PointOf(5));
            window.MouseDown(new Point(200,150),MouseButton.Left,RawInputModifiers.None);
            window.MouseMove(new Point(260,150),RawInputModifiers.LeftMouseButton);
            window.MouseUp(new Point(260,150),MouseButton.Left,RawInputModifiers.LeftMouseButton);Ui.Settle(window);
            Assert.NotEqual(corners,(view.PointOf(4),view.PointOf(5)));
            Assert.NotEqual(first,view.Picture().Pixels);
            Assert.Equal(1,picked);
        }
        finally{window.Close();}
    }
}
