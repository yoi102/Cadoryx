using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// Control points of a face shown as markers drawn over the model (the chosen one in orange, with the control net between them) and picked by
/// clicking near one: a click within <see cref="ControlPointPickPixels"/> of a marker picks that point instead of the model.
/// </summary>
public sealed partial class OcctViewport
{
    public const int ControlPointPickPixels=10;
    /// <summary>More markers than this are not drawn; the number is then typed.</summary>
    public const int MaxControlPointMarkers=4096;
    private Vector3d[] controlPoints=[];
    private int controlPointColumns;
    private int? chosenControlPoint;
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> controlPointOverlays=[];
    /// <summary>A control point picked by clicking its marker: its number, row by row.</summary>
    public event EventHandler<int>? ControlPointSelected;
    public int ControlPointMarkerCount=>controlPoints.Length;
    public int? ChosenControlPoint=>chosenControlPoint;
    /// <summary>Shows <paramref name="points"/> (row by row, <paramref name="columns"/> to a row) as pickable markers; an empty list removes them.</summary>
    public void SetControlPoints(IReadOnlyList<Vector3d> points,int columns,int? chosen)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        ArgumentNullException.ThrowIfNull(points);
        if(points.Count>MaxControlPointMarkers)throw new ArgumentOutOfRangeException(nameof(points));
        foreach(var point in points)point.Validate();
        if(points.Count>0&&(columns<1||points.Count%columns!=0))throw new ArgumentOutOfRangeException(nameof(columns));
        controlPoints=[..points];controlPointColumns=columns;chosenControlPoint=chosen is {} c&&c>=0&&c<controlPoints.Length?c:null;
        RebuildControlPointOverlays();viewer.Redraw();
    }
    /// <summary>The control point whose marker is nearest to a pixel, within <see cref="ControlPointPickPixels"/>.</summary>
    public int? HitControlPoint(int x,int y)
    {
        int? best=null;double nearest=ControlPointPickPixels*ControlPointPickPixels+1e-9;
        for(int i=0;i<controlPoints.Length;i++)
        {
            var pixel=WorldToScreen(controlPoints[i]);double distance=Math.Pow(pixel.X-x,2)+Math.Pow(pixel.Y-y,2);
            if(distance<nearest){nearest=distance;best=i;}
        }
        return best;
    }
    private void ClearControlPointOverlays()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in controlPointOverlays){DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        controlPointOverlays.Clear();ThrowCleanupFailure(failure);
    }
    private void RebuildControlPointOverlays()
    {
        ClearControlPointOverlays();
        if(controlPoints.Length==0)return;
        try
        {
            var plain=new List<Shape>();
            try
            {
                for(int i=0;i<controlPoints.Length;i++)
                {
                    if(i==chosenControlPoint)continue;
                    plain.Add(Marker(controlPoints[i],5));
                }
                if(plain.Count>0)Add(Compound(plain),new(0.15,0.55,1),true);
            }
            finally{foreach(var shape in plain)shape.Dispose();}
            if(chosenControlPoint is {} chosen)
            {
                using var marker=Marker(controlPoints[chosen],7);Add(Compound([marker]),new(1,.55,0),true);
            }
            // The control net: each point joined to the next in its row and in its column.
            var lines=new List<Shape>();
            try
            {
                for(int i=0;i<controlPoints.Length;i++)
                {
                    if((i+1)%controlPointColumns!=0)Line(controlPoints[i],controlPoints[i+1]);
                    if(i+controlPointColumns<controlPoints.Length)Line(controlPoints[i],controlPoints[i+controlPointColumns]);
                }
                if(lines.Count>0)Add(Compound(lines),new(0.35,0.6,0.9),false);
            }
            finally{foreach(var shape in lines)shape.Dispose();}
            void Line(Vector3d a,Vector3d b)
            {
                if((b-a).Length<1e-9)return;
                using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(new global::OCCT.gp_Pnt(a.X,a.Y,a.Z),new global::OCCT.gp_Pnt(b.X,b.Y,b.Z));lines.Add(maker.Edge());
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearControlPointOverlays,ref failure);
            throw;
        }
        Shape Marker(Vector3d point,double pixels)
        {
            using var sphereMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(pixels/PixelsPerMillimeter(point),.01,100));using var sphere=sphereMaker.Shape();
            using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(point.X,point.Y,point.Z));return sphere.Transformed(transform);
        }
        static Shape Compound(IReadOnlyList<Shape> shapes)
        {
            using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();builder.MakeCompound(compound);
            foreach(var shape in shapes)builder.Add(compound,shape);return compound;
        }
        void Add(Shape shape,ViewerColor color,bool balls)
        {
            ViewerPresentation? presentation=null;
            try
            {
                presentation=viewer.Display(shape);presentation.SetColor(color);presentation.SetOverlay(true);
                // Balls are shaded; the wireframe default would draw only each sphere's seam.
                if(balls)presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
                // Markers are never model picks: a click near one is matched to its point on the screen.
                presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID);
                controlPointOverlays.Add((shape,presentation));
            }
            catch(Exception error)
            {
                Exception? failure=error;
                RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
                DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);
                throw;
            }
        }
    }
    /// <summary>A click that picks a control point: the marker wins over the model under it.</summary>
    private bool TryPickControlPoint(int x,int y)
    {
        if(controlPoints.Length==0||HitControlPoint(x,y) is not {} index)return false;
        viewer.ClearSelection();ControlPointSelected?.Invoke(this,index);return true;
    }
}
