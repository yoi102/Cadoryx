using Cadoryx.Db;
using Cadoryx.Db.Features;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The red-line marks of a review (2026-12-04, after ODA Viewer's markups): rectangles, circles, clouds, free hand lines and
/// notes drawn on a sheet that faces the view they were made in. Here they are shown over the model and drawn with the mouse;
/// the document's markup keeps them.
/// </summary>
public sealed partial class OcctViewport
{
    private static readonly ViewerColor MarkupColor=ViewerColor.FromSrgb(0.95,0.16,0.16);
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> markupLines=[];
    private readonly List<ViewerTextLabel> markupTexts=[];
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> markupPreview=[];
    private ViewMarkupKind? markupTool;
    private ViewMarkupFrame? markupFrame;
    private readonly List<Point2d> markupStroke=[];
    private bool markupDrag;
    private (int X,int Y) markupLast;
    /// <summary>The font of the notes; it must have the characters of the interface language.</summary>
    public string MarkupFont {get;set;}="Microsoft YaHei";

    /// <summary>The tool the left button draws with now, or null.</summary>
    public ViewMarkupKind? MarkupTool=>markupTool;
    /// <summary>The lines of the marks shown, the notes shown, and the lines of the mark being drawn.</summary>
    public (int Lines,int Texts,int Preview) MarkupCounts=>(markupLines.Count,markupTexts.Count,markupPreview.Count);
    /// <summary>The number of characters the viewer holds for each note shown.</summary>
    public IReadOnlyList<int> MarkupTextLengths=>[..markupTexts.Select(text=>text.ShownLength)];
    /// <summary>A rectangle, circle, cloud or free hand line was drawn on the sheet.</summary>
    public event EventHandler<ViewMarkupShape>? MarkupDrawn;
    /// <summary>The text tool was clicked at a point of the sheet: the note's text is to be asked for.</summary>
    public event EventHandler<Point2d>? MarkupTextRequested;

    /// <summary>Shows the marks of a sheet over the model; an empty list, or no frame, removes them.</summary>
    public void SetMarkups(ViewMarkupFrame? frame,IReadOnlyList<ViewMarkupShape> shapes)
    {
        ObjectDisposedException.ThrowIf(disposed,this);ArgumentNullException.ThrowIfNull(shapes);
        foreach(var shape in shapes)shape.Validate();
        ClearMarkups(markupLines);ClearMarkupTexts();
        if(frame is not null)
            try
            {
                foreach(var shape in shapes)
                {
                    if(shape.Kind==ViewMarkupKind.Text)
                    {
                        var at=frame.ToWorld(shape.Points[0]);
                        markupTexts.Add(viewer.DisplayText(new(at.X,at.Y,at.Z),shape.Text,MarkupColor,18,MarkupFont));
                        continue;
                    }
                    foreach(var line in ViewMarkupGeometry.Outline(shape))AddMarkupLine(markupLines,frame,line);
                }
            }
            catch(Exception failure){PreserveGraphicsFailure(failure);ClearMarkups(markupLines);ClearMarkupTexts();throw;}
        viewer.Redraw();
    }

    /// <summary>
    /// Gives the left button a markup tool on a sheet, or takes it back (null). While a tool is on, a left drag draws with it
    /// (a click places a note with the text tool) instead of selecting; the other buttons navigate as always.
    /// </summary>
    public void SetMarkupTool(ViewMarkupKind? tool,ViewMarkupFrame? frame)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(tool is {} kind&&!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(tool));
        if(tool is not null&&frame is null)throw new ArgumentNullException(nameof(frame));
        if(markupDrag||pressedButtons!=0)CancelInput();
        markupTool=tool;markupFrame=tool is null?null:frame;
        if(tool is not null)viewer.ClearSelection();
    }

    private Point2d? MarkupPoint(int x,int y)
    {
        if(markupFrame is not {} frame)return null;
        var ray=viewer.GetPickRay(x,y);
        return frame.Meet(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
    }

    private bool TryStartMarkup(int x,int y)
    {
        if(markupTool is null||MarkupPoint(x,y) is not {} start)return false;
        markupDrag=true;markupStroke.Clear();markupStroke.Add(start);markupLast=(x,y);pressX=x;pressY=y;selectionClick=false;
        return true;
    }

    private void MoveMarkup(int x,int y)
    {
        if(!markupDrag||markupTool is not {} tool||markupFrame is not {} frame||MarkupPoint(x,y) is not {} point)return;
        if(tool==ViewMarkupKind.Text)return;
        if(tool==ViewMarkupKind.Freehand)
        {
            // A point every few pixels follows the hand without thousands of points for a slow stroke.
            if(Math.Abs(x-markupLast.X)<3&&Math.Abs(y-markupLast.Y)<3)return;
            if(markupStroke.Count<ViewMarkupShape.MaximumPoints)markupStroke.Add(point);
        }
        else if(markupStroke.Count==1)markupStroke.Add(point);
        else markupStroke[1]=point;
        markupLast=(x,y);
        ClearMarkups(markupPreview);
        if(ViewMarkupGeometry.FromDrag(tool,markupStroke) is {} shape)
            foreach(var line in ViewMarkupGeometry.Outline(shape))AddMarkupLine(markupPreview,frame,line);
        viewer.Redraw();
    }

    private void FinishMarkup(int x,int y)
    {
        if(!markupDrag)return;
        MoveMarkup(x,y);
        var tool=markupTool;var stroke=markupStroke.ToArray();
        markupDrag=false;markupStroke.Clear();
        if(ClearMarkups(markupPreview))viewer.Redraw();
        if(tool is not {} kind||stroke.Length==0)return;
        if(kind==ViewMarkupKind.Text)
        {
            // A note is placed by a click; a drag with the text tool places nothing.
            if(Math.Abs(x-pressX)<=4&&Math.Abs(y-pressY)<=4)MarkupTextRequested?.Invoke(this,stroke[0]);
            return;
        }
        if(Math.Abs(x-pressX)<=3&&Math.Abs(y-pressY)<=3)return;
        if(ViewMarkupGeometry.FromDrag(kind,stroke) is {} shape)MarkupDrawn?.Invoke(this,shape);
    }

    private void CancelMarkupDrag()
    {
        if(!markupDrag)return;
        markupDrag=false;markupStroke.Clear();
        if(!disposed&&ClearMarkups(markupPreview))viewer.Redraw();
    }

    private void AddMarkupLine(List<(Shape Shape,ViewerPresentation Presentation)> target,ViewMarkupFrame frame,IReadOnlyList<Point2d> line)
    {
        var points=new List<Vector3d>();
        foreach(var point in line){var world=frame.ToWorld(point);if(points.Count==0||(world-points[^1]).Length>1e-9)points.Add(world);}
        if(points.Count<2)return;
        Shape? shape=null;ViewerPresentation? presentation=null;
        try
        {
            using(var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon())
            {
                foreach(var point in points){using var native=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);polygon.Add(native);}
                shape=polygon.Wire();
            }
            presentation=viewer.Display(shape);presentation.SetDisplayMode(ViewerDisplayMode.Wireframe);
            presentation.SetColor(MarkupColor);presentation.SetOverlay(true);
            // A wire has no face: selecting faces only keeps the mark out of every pick.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            target.Add((shape,presentation));shape=null;presentation=null;
        }
        finally{presentation?.Dispose();shape?.Dispose();}
    }

    private bool ClearMarkups(List<(Shape Shape,ViewerPresentation Presentation)> target)
    {
        if(target.Count==0)return false;
        Exception? failure=null;
        foreach(var (shape,presentation) in target){DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        target.Clear();ThrowCleanupFailure(failure);
        return true;
    }

    private void ClearMarkupTexts()
    {
        Exception? failure=null;
        foreach(var text in markupTexts)DisposeOwnedResource(text,ref failure);
        markupTexts.Clear();ThrowCleanupFailure(failure);
    }
}
