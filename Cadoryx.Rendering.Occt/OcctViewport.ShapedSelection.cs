using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Rendering.Occt;

// Selection with an outline other than the dragged rectangle (2026-12-05, as Blender's lasso and circle select).
// The lasso: the next left drag draws a free outline and, released, selects what lies wholly inside it; then it is over.
// The circle: a circle follows the mouse; dragging with the left button selects everything it touches, with Ctrl it
// takes that out of the selection; the wheel changes its size; it stays until it is ended.
public sealed partial class OcctViewport
{
    public const int MinSelectionCircleRadius=6,MaxSelectionCircleRadius=240;
    private CadSelectionShape selectionShape;
    private bool shapeDrag,shapeRemoves;
    private readonly List<(int X,int Y)> lasso=[];
    private int circleRadius=28;
    // What the circle has touched in this stroke, and what was selected when the stroke began.
    private readonly HashSet<(Cadoryx.Db.OccurrencePath,Cadoryx.Db.BodyId)> strokeHit=[];
    private HashSet<(Cadoryx.Db.OccurrencePath,Cadoryx.Db.BodyId)> strokeBase=[];

    /// <summary>The outline the next left drag selects with; None when the drag is the usual rectangle.</summary>
    public CadSelectionShape PendingSelectionShape=>selectionShape;
    /// <summary>The radius of the selection circle in pixels.</summary>
    public int SelectionCircleRadius=>circleRadius;
    /// <summary>A lasso was drawn and has selected: the gesture is over (the circle does not end by itself).</summary>
    public event EventHandler? ShapedSelectionCompleted;

    /// <summary>
    /// Arms the lasso or the circle. Navigation and the view cube work meanwhile; <see cref="CancelShapedSelection"/> ends it.
    /// </summary>
    public void BeginShapedSelection(CadSelectionShape shape)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(shape==CadSelectionShape.None){CancelShapedSelection();return;}
        if(pressedButtons!=0)CancelInput();
        CancelZoomWindow();
        selectionShape=shape;shapeDrag=false;lasso.Clear();strokeHit.Clear();
        if(ClearSelectionRectangle())viewer.Redraw();
    }

    /// <summary>Ends an armed lasso or circle without selecting more. True when one was armed.</summary>
    public bool CancelShapedSelection()
    {
        bool armed=selectionShape!=CadSelectionShape.None;
        selectionShape=CadSelectionShape.None;shapeDrag=false;lasso.Clear();strokeHit.Clear();
        if(armed&&!disposed&&ClearSelectionRectangle())viewer.Redraw();
        return armed;
    }

    /// <summary>One notch of the wheel makes the selection circle larger (positive) or smaller by a fifth.</summary>
    public void ResizeSelectionCircle(int notches)
    {
        if(notches==0)return;
        double radius=circleRadius*Math.Pow(1.2,notches);
        circleRadius=(int)Math.Clamp(Math.Round(radius)==circleRadius?circleRadius+Math.Sign(notches):Math.Round(radius),MinSelectionCircleRadius,MaxSelectionCircleRadius);
        if(selectionShape==CadSelectionShape.Circle)ShowScreenOutline(CircleOutline(lastX,lastY,circleRadius),CircleColor);
    }

    private static readonly ViewerColor LassoColor=new(.05,.65,.95),CircleColor=new(.95,.6,.1);

    /// <summary>The circle about a pixel as an outline that does not cross itself, counted the way the lasso is drawn.</summary>
    internal static (int X,int Y)[] CircleOutline(int x,int y,int radius)
    {
        int count=Math.Clamp(radius,12,48);
        var points=new List<(int X,int Y)>(count);
        for(int index=0;index<count;index++)
        {
            double angle=2*Math.PI*index/count;
            var point=((int)Math.Round(x+radius*Math.Cos(angle)),(int)Math.Round(y+radius*Math.Sin(angle)));
            if(points.Count==0||points[^1]!=point)points.Add(point);
        }
        return [..points];
    }

    /// <summary>
    /// The lasso as drawn, thinned to points at least <paramref name="spacing"/> pixels apart; null when it surrounds nothing
    /// (a click, or a stroke without width or height).
    /// </summary>
    internal static (int X,int Y)[]? LassoOutline(IReadOnlyList<(int X,int Y)> drawn,int spacing=4)
    {
        var points=new List<(int X,int Y)>();
        foreach(var point in drawn)
            if(points.Count==0||Math.Abs(point.X-points[^1].X)>=spacing||Math.Abs(point.Y-points[^1].Y)>=spacing)points.Add(point);
        if(points.Count>1&&points[0]==points[^1])points.RemoveAt(points.Count-1);
        if(points.Count<3)return null;
        int width=points.Max(p=>p.X)-points.Min(p=>p.X),height=points.Max(p=>p.Y)-points.Min(p=>p.Y);
        if(width<=4||height<=4)return null;
        // Twice the area by the shoelace sum: points on one line surround nothing.
        long area=0;
        for(int index=0;index<points.Count;index++){var a=points[index];var b=points[(index+1)%points.Count];area+=(long)a.X*b.Y-(long)b.X*a.Y;}
        return area==0?null:[..points];
    }

    // The left button went down with the lasso or the circle armed.
    private void StartShapedSelection(int x,int y,int modifiers)
    {
        shapeDrag=true;shapeRemoves=(modifiers&2)!=0;pressX=x;pressY=y;selectionClick=false;
        lasso.Clear();lasso.Add((x,y));strokeHit.Clear();strokeBase=[..highlighted];
        if(selectionShape==CadSelectionShape.Circle)BrushSelection(x,y);
    }

    private void MoveShapedSelection(int x,int y)
    {
        if(selectionShape==CadSelectionShape.Circle){BrushSelection(x,y);return;}
        // A point is kept when the mouse has gone three pixels from the last one: a long stroke stays light to draw.
        if(lasso.Count>0&&Math.Abs(x-lasso[^1].X)<3&&Math.Abs(y-lasso[^1].Y)<3)return;
        lasso.Add((x,y));
        if(lasso.Count>=2)ShowScreenOutline(lasso,LassoColor);
    }

    /// <summary>
    /// The circle about a pixel as rows of rectangles, each as wide as the circle is in the middle of the row. What the circle
    /// touches is picked with these: the viewer picks what a rectangle crosses, and (measured 2026-12-05) does not reliably pick
    /// what a small outline crosses without holding one of its corners.
    /// </summary>
    internal static (int Left,int Top,int Right,int Bottom)[] CircleRows(int x,int y,int radius)
    {
        int rows=Math.Clamp(radius/4,3,9);
        var result=new (int Left,int Top,int Right,int Bottom)[rows];
        for(int row=0;row<rows;row++)
        {
            int top=y-radius+2*radius*row/rows,bottom=y-radius+2*radius*(row+1)/rows;
            double middle=(top+bottom)/2.0-y;
            int half=Math.Max(1,(int)Math.Round(Math.Sqrt(Math.Max(0,(double)radius*radius-middle*middle))));
            result[row]=(x-half,top,x+half,Math.Max(bottom,top+1));
        }
        return result;
    }

    // One position of the circle while the left button is down: what it touches joins (or, with Ctrl, leaves) the selection at once.
    private void BrushSelection(int x,int y)
    {
        ShowScreenOutline(CircleOutline(x,y,circleRadius),CircleColor);
        var rows=CircleRows(x,y,circleRadius);
        // Faces and edges are the viewer's own selection: the stroke adds to it or takes from it, and they are counted when it ends.
        if(reviewSelectionLevel!=CadSelectionLevel.Entity)
        {
            // From right to left: also what the rectangle crosses.
            foreach(var row in rows)viewer.SelectRectangle(row.Right,row.Top,row.Left,row.Bottom,shapeRemoves?ViewerSelectionMode.Remove:ViewerSelectionMode.Add);
            return;
        }
        int before=strokeHit.Count;
        foreach(var row in rows)
        {
            var touched=viewer.SelectRectangle(row.Right,row.Top,row.Left,row.Bottom);
            if(touched.Count==0)continue;
            foreach(var entry in entries)if(touched.Contains(entry.Value.Presentation))strokeHit.Add(entry.Key);
        }
        // The bodies are shown selected by the document's selection, not by the viewer's own.
        viewer.ClearSelection();
        if(strokeHit.Count==before)return;
        var keys=new HashSet<(Cadoryx.Db.OccurrencePath,Cadoryx.Db.BodyId)>(strokeBase);
        if(shapeRemoves)keys.ExceptWith(strokeHit);else keys.UnionWith(strokeHit);
        SelectionChanged?.Invoke(this,entries.Where(e=>keys.Contains(e.Key)).Select(e=>e.Value.Item).ToArray());
    }

    /// <summary>
    /// The left button came up after a lasso or a circle stroke. Gives what the outline selects and how it joins the selection
    /// (the modifier keys the usual selection understands); null when nothing is to be reported.
    /// </summary>
    private IReadOnlyList<ViewerPresentation>? FinishShapedSelection(int x,int y,ref int modifiers)
    {
        shapeDrag=false;
        if(selectionShape==CadSelectionShape.Circle)
        {
            // The circle stays, where the mouse is. Bodies were reported while it moved; faces and edges are counted now.
            ShowScreenOutline(CircleOutline(x,y,circleRadius),CircleColor);
            strokeHit.Clear();
            if(reviewSelectionLevel==CadSelectionLevel.Entity)return null;
            modifiers=0;return [];
        }
        if(lasso.Count==0||lasso[^1]!=(x,y))lasso.Add((x,y));
        var outline=LassoOutline(lasso);lasso.Clear();
        // A click or a sliver surrounds nothing: the lasso stays armed for the next drag.
        if(outline is null)return null;
        selectionShape=CadSelectionShape.None;
        var selected=viewer.SelectPolygon(outline);
        ShapedSelectionCompleted?.Invoke(this,EventArgs.Empty);
        return selected;
    }

    /// <summary>Draws a closed outline through client pixels over the scene, in one colour, in place of the selection rectangle.</summary>
    private void ShowScreenOutline(IReadOnlyList<(int X,int Y)> outline,ViewerColor color)
    {
        if(outline.Count<2)return;
        var camera=CaptureCamera();
        var points=outline.Select(p=>PointOnTargetPlane(camera,p.X+1,p.Y-1)).ToArray();
        var edges=new List<Shape>();Shape? shape=null;ViewerPresentation? presentation=null;
        try
        {
            using var compound=new global::OCCT.TopoDS_Compound();
            using var builder=new global::OCCT.TopoDS_Builder();
            builder.MakeCompound(compound);
            using var alias=new global::OCCT.TopoDS_Shape(compound);
            int count=outline.Count==2?1:points.Length;
            for(int index=0;index<count;index++)
            {
                var a=points[index];var b=points[(index+1)%points.Length];
                if((a-b).Length<1e-9)continue;
                using var edgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(new global::OCCT.gp_Pnt(a.X,a.Y,a.Z),new global::OCCT.gp_Pnt(b.X,b.Y,b.Z));
                var edge=edgeMaker.Edge();edges.Add(edge);builder.Add(alias,edge);
            }
            if(edges.Count==0)return;
            shape=new global::OCCT.TopoDS_Shape(compound);
            presentation=viewer.Display(shape);
            presentation.SetDisplayMode(ViewerDisplayMode.Wireframe);
            presentation.SetColor(color);
            presentation.SetOverlay(true);
            // Edges only, selectable as faces: the outline itself is never picked.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            ClearSelectionRectangle();selectionRectangleShape=shape;selectionRectangle=presentation;
            shape=null;presentation=null;viewer.Redraw();
        }
        finally{presentation?.Dispose();shape?.Dispose();foreach(var edge in edges)edge?.Dispose();}
    }
}
