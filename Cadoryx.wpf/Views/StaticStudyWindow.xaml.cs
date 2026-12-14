using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;
using Microsoft.Win32;

namespace Cadoryx.wpf.Views;

/// <summary>Defines and runs static studies; the picture is plain WPF 3D, not the modelling viewport.</summary>
public partial class StaticStudyWindow:MetroWindow
{
    private static readonly Color[] Scale=[Color.FromRgb(0x30,0x3F,0x9F),Color.FromRgb(0x1E,0x88,0xE5),Color.FromRgb(0x26,0xC6,0xDA),Color.FromRgb(0x66,0xBB,0x6A),Color.FromRgb(0xFD,0xD8,0x35),Color.FromRgb(0xFB,0x8C,0x00),Color.FromRgb(0xE5,0x39,0x35)];
    private readonly Dictionary<GeometryModel3D,int> faces=[];
    private Point pressed,last;
    private bool fitted;
    private double yaw=-35,pitch=25;
    private Point3D target;
    public StaticStudyViewModel Study {get;}
    public StaticStudyWindow(StaticStudyViewModel study)
    {
        Study=study;InitializeComponent();ClosePrompt.Attach(this,study);DataContext=study;Height=Math.Min(Height,SystemParameters.WorkArea.Height-32);
        LegendBar.Fill=ScaleBrush();Study.PlotChanged+=OnPlot;Study.CloseRequested+=OnClose;Closed+=OnClosed;Loaded+=OnLoaded;Draw();
    }
    private async void OnLoaded(object sender,RoutedEventArgs e)=>await Study.InitializeAsync();
    /// <summary>Whether the kind of the load ignores the value of this column (a typed value would be dropped without a word).</summary>
    internal static bool Ignores(StaticLoadViewModel load,string? column)=>column switch
    {
        nameof(StaticLoadViewModel.VectorX) or nameof(StaticLoadViewModel.VectorY) or nameof(StaticLoadViewModel.VectorZ)=>!load.HasVector,
        nameof(StaticLoadViewModel.Pressure)=>!load.HasPressure,_=>false
    };
    private void OnLoadCellEdit(object? sender,System.Windows.Controls.DataGridBeginningEditEventArgs e)
    {if(e.Row.Item is StaticLoadViewModel load&&Ignores(load,e.Column.SortMemberPath))e.Cancel=true;}
    private static LinearGradientBrush ScaleBrush()
    {
        var brush=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,0)};
        for(int i=0;i<Scale.Length;i++)brush.GradientStops.Add(new(Scale[i],i/(double)(Scale.Length-1)));
        brush.Freeze();return brush;
    }
    private void OnPlot(object? sender,EventArgs e)=>Draw();
    /// <summary>One model per face, so that a click finds its face; coloured by value when there is a result.</summary>
    private void Draw()
    {
        faces.Clear();var group=new Model3DGroup();
        if(Study.Plot is {} plot)
        {
            var chosen=Study.Faces.Where(f=>f.IsSelected).Select(f=>f.Face.Index).ToHashSet();
            var scale=new DiffuseMaterial(ScaleBrush());var plain=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x94,0xB8,0xD8)));var picked=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xFF,0xB3,0x00)));
            var pickedResult=new MaterialGroup{Children={scale,new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x70,0xFF,0xB3,0x00)))}};
            foreach(var face in Enumerable.Range(0,plot.TriangleFaces.Length).GroupBy(t=>plot.TriangleFaces[t]))
            {
                var mesh=new MeshGeometry3D();var index=new Dictionary<int,int>();
                foreach(int t in face)
                    for(int k=0;k<3;k++)
                    {
                        int node=plot.Triangles[3*t+k];
                        if(!index.TryGetValue(node,out int own))
                        {
                            own=index.Count;index.Add(node,own);var p=plot.Points[node];mesh.Positions.Add(new(p.X,p.Y,p.Z));
                            // Blue to red from the harmless to the critical end: for a safety factor the low values are red (2026-12-14).
                            double v=plot.Values is {} values?plot.ScaleFraction(values[node]):0;mesh.TextureCoordinates.Add(new(v,0));
                        }
                        mesh.TriangleIndices.Add(own);
                    }
                // The texture spans exactly 0 to 1 on every face only if both ends are present.
                if(plot.Values is not null){mesh.TextureCoordinates.Add(new(0,0));mesh.TextureCoordinates.Add(new(1,0));mesh.Positions.Add(mesh.Positions[0]);mesh.Positions.Add(mesh.Positions[0]);}
                // On a result a chosen face keeps its values, tinted, so that faces can be chosen again after solving (2026-12-14).
                mesh.Freeze();Material material=plot.Values is null?(chosen.Contains(face.Key)?picked:plain):chosen.Contains(face.Key)?pickedResult:scale;
                var model=new GeometryModel3D(mesh,material){BackMaterial=material};faces.Add(model,face.Key);group.Children.Add(model);
            }
            if(!Study.Glyphs.IsDefaultOrEmpty&&plot.Points.Length>0)
            {
                double minX=double.MaxValue,minY=double.MaxValue,minZ=double.MaxValue,maxX=double.MinValue,maxY=double.MinValue,maxZ=double.MinValue;
                foreach(var p in plot.Points){minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);minZ=Math.Min(minZ,p.Z);maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);maxZ=Math.Max(maxZ,p.Z);}
                double glyphLen=Math.Max(1.0,Math.Sqrt((maxX-minX)*(maxX-minX)+(maxY-minY)*(maxY-minY)+(maxZ-minZ)*(maxZ-minZ))*0.14);
                var fixMat=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x43,0xA0,0x47)));
                var loadMat=new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xF4,0x51,0x1E)));
                foreach(var glyph in Study.Glyphs)
                {
                    var gMesh=BuildConeMesh(glyph.Origin,glyph.Direction,glyphLen,glyphLen*0.32,glyph.IsFixture);
                    group.Children.Add(new GeometryModel3D(gMesh,glyph.IsFixture?fixMat:loadMat){BackMaterial=glyph.IsFixture?fixMat:loadMat});
                }
            }
        }
        PlotModel.Content=group;
        if(!fitted&&group.Children.Count>0)Fit();
    }
    private static MeshGeometry3D BuildConeMesh(Cadoryx.Db.Vector3d origin,Cadoryx.Db.Vector3d dir,double length,double radius,bool isFixture)
    {
        var d=dir.Length>1e-9?dir.Normalized():new Cadoryx.Db.Vector3d(0,0,1);
        var u=Math.Abs(d.X)<0.9?d.Cross(new(1,0,0)).Normalized():d.Cross(new(0,1,0)).Normalized();
        var v=d.Cross(u).Normalized();
        // Fixture: green pyramid apex touching face, base offset outward; Load: orange arrow tip touching face pointing along load.
        var tip=isFixture?origin:origin;
        var baseCenter=isFixture?origin+d*(length*0.65):origin-d*length;
        var mesh=new MeshGeometry3D();
        mesh.Positions.Add(new(tip.X,tip.Y,tip.Z));
        const int sides=6;
        for(int i=0;i<sides;i++)
        {
            double a=i*Math.Tau/sides;
            var p=baseCenter+(u*Math.Cos(a)+v*Math.Sin(a))*radius;
            mesh.Positions.Add(new(p.X,p.Y,p.Z));
        }
        for(int i=0;i<sides;i++){mesh.TriangleIndices.Add(0);mesh.TriangleIndices.Add(1+i);mesh.TriangleIndices.Add(1+(i+1)%sides);}
        mesh.Freeze();return mesh;
    }
    private void OnFit(object sender,RoutedEventArgs e)=>Fit();
    private void Fit()
    {
        var bounds=PlotModel.Content?.Bounds??Rect3D.Empty;if(bounds.IsEmpty)return;
        fitted=true;target=new(bounds.X+bounds.SizeX/2,bounds.Y+bounds.SizeY/2,bounds.Z+bounds.SizeZ/2);
        double size=Math.Sqrt(bounds.SizeX*bounds.SizeX+bounds.SizeY*bounds.SizeY+bounds.SizeZ*bounds.SizeZ);
        PlotCamera.Width=Math.Max(size*1.15,1e-6);Aim(size);
    }
    private void Aim(double? size=null)
    {
        double a=yaw*Math.PI/180,b=pitch*Math.PI/180;var away=new Vector3D(Math.Cos(b)*Math.Sin(a),-Math.Cos(b)*Math.Cos(a),Math.Sin(b));
        double distance=size is {} s?4*s:(PlotCamera.Position-target).Length;
        PlotCamera.Position=target+away*distance;PlotCamera.LookDirection=-away;PlotCamera.UpDirection=new(0,0,1);PlotCamera.NearPlaneDistance=0;PlotCamera.FarPlaneDistance=double.PositiveInfinity;PlotLight.Direction=-away;
    }
    private void OnPress(object sender,MouseButtonEventArgs e){pressed=last=e.GetPosition(PlotArea);PlotArea.CaptureMouse();}
    private void OnRelease(object sender,MouseButtonEventArgs e)
    {
        PlotArea.ReleaseMouseCapture();var at=e.GetPosition(PlotArea);
        if(e.ChangedButton==MouseButton.Left&&(at-pressed).Length<4)Pick(e.GetPosition(PlotView));
    }
    private void OnMove(object sender,MouseEventArgs e)
    {
        if(!PlotArea.IsMouseCaptured)return;
        var at=e.GetPosition(PlotArea);var d=at-last;last=at;
        if(e.RightButton==MouseButtonState.Pressed)
        {
            double scale=PlotCamera.Width/Math.Max(1,PlotView.ActualWidth);var look=PlotCamera.LookDirection;var right=Vector3D.CrossProduct(look,PlotCamera.UpDirection);right.Normalize();var up=Vector3D.CrossProduct(right,look);up.Normalize();
            var move=right*(-d.X*scale)+up*(d.Y*scale);target+=move;PlotCamera.Position+=move;
        }
        else if((at-pressed).Length>=4){yaw-=d.X*.5;pitch=Math.Clamp(pitch+d.Y*.5,-89,89);Aim();}
    }
    private void OnWheel(object sender,MouseWheelEventArgs e)=>PlotCamera.Width=Math.Clamp(PlotCamera.Width*Math.Pow(1.0015,-e.Delta),1e-9,1e12);
    /// <summary>Chooses or releases the face under a point of the picture and, on a result, reads the values there (<see cref="StaticStudyViewModel.Pick"/>).</summary>
    internal bool Pick(Point point)
    {
        if(VisualTreeHelper.HitTest(PlotView,point) is not RayMeshGeometry3DHitTestResult {ModelHit:GeometryModel3D model} hit||!faces.TryGetValue(model,out int face))return false;
        Study.Pick(face,new(hit.PointHit.X,hit.PointHit.Y,hit.PointHit.Z));
        return true;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Study.PlotChanged-=OnPlot;Study.CloseRequested-=OnClose;await Study.DisposeAsync();}
}
public sealed class StaticStudyHost:IStaticStudyHost
{
    public Task ShowAsync(StaticStudyViewModel study)
    =>EditorWindows.ShowAsync(new StaticStudyWindow(study));
    public string? ChooseResultFile(string name)
    {
        var safe=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));
        var dialog=new SaveFileDialog{FileName=safe,DefaultExt=".csv",Filter="CSV|*.csv|VTK|*.vtk",AddExtension=true};
        return dialog.ShowDialog(EditorWindows.Current??Application.Current.MainWindow)==true?dialog.FileName:null;
    }
}
