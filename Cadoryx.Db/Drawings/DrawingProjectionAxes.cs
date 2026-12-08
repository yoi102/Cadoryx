using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// The axes a drawn view is projected along, as the kernel projects it (2026-12-09, gathered from the switches that each held a
/// copy): <see cref="Direction"/> points from the model towards the viewer, <see cref="Up"/> runs up the page and <see cref="Right"/>
/// across it. A projected point's coordinates are its components along <see cref="Right"/> and <see cref="Up"/>. A bottom view keeps
/// the front at its top (up is -Y), so it lines up with the front view as a top view does; section, auxiliary and broken-out views
/// look along their own direction with Z up, or Y up when they look nearly straight down or up.
/// </summary>
public readonly record struct DrawingProjectionAxes(Vector3d Direction,Vector3d Up,Vector3d Right)
{
    public static DrawingProjectionAxes Of(TechnicalDrawingView view)=>Of(view.Kind,view.SectionNormal);
    public static DrawingProjectionAxes Of(DrawingViewKind kind,Vector3d? normal)
    {
        var direction=kind switch
        {
            DrawingViewKind.Front=>new Vector3d(0,-1,0),
            DrawingViewKind.Top=>Vector3d.UnitZ,
            DrawingViewKind.Right=>new Vector3d(1,0,0),
            DrawingViewKind.Left=>new Vector3d(-1,0,0),
            DrawingViewKind.Bottom=>new Vector3d(0,0,-1),
            DrawingViewKind.Back=>new Vector3d(0,1,0),
            DrawingViewKind.Isometric=>new Vector3d(1,-1,1).Normalized(),
            DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.BrokenOut=>normal!.Value,
            _=>Vector3d.UnitZ
        };
        var up=kind switch
        {
            DrawingViewKind.Top=>new Vector3d(0,1,0),
            DrawingViewKind.Bottom=>new Vector3d(0,-1,0),
            DrawingViewKind.Section or DrawingViewKind.Auxiliary or DrawingViewKind.BrokenOut=>Math.Abs(direction.Z)>=.9?new Vector3d(0,1,0):Vector3d.UnitZ,
            DrawingViewKind.Front or DrawingViewKind.Right or DrawingViewKind.Left or DrawingViewKind.Back or DrawingViewKind.Isometric=>Vector3d.UnitZ,
            _=>new Vector3d(0,1,0)
        };
        var right=up.Cross(direction).Normalized();
        return new(direction,direction.Cross(right).Normalized(),right);
    }
    public Point2d Project(Vector3d point)=>new(point.Dot(Right),point.Dot(Up));
    /// <summary>The model vector of a projected one, in the plane of the page.</summary>
    public Vector3d Unproject(Point2d point)=>Right*point.X+Up*point.Y;
    /// <summary>The six views of a box, which line up with each other along their rows and columns.</summary>
    public static bool IsOrthographic(DrawingViewKind kind)=>kind is DrawingViewKind.Front or DrawingViewKind.Top or DrawingViewKind.Right or
        DrawingViewKind.Left or DrawingViewKind.Bottom or DrawingViewKind.Back;
    /// <summary>The view of a box looking from <paramref name="direction"/> (a unit axis), or null for any other direction.</summary>
    public static DrawingViewKind? Orthographic(Vector3d direction)
    {
        foreach(var kind in new[]{DrawingViewKind.Front,DrawingViewKind.Top,DrawingViewKind.Right,DrawingViewKind.Left,DrawingViewKind.Bottom,DrawingViewKind.Back})
            if(Of(kind,null).Direction.Dot(direction)>1-1e-9)return kind;
        return null;
    }
}
