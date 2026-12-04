using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Rendering;

/// <summary>The red-line marks of a review (2026-12-04, after ODA Viewer's markups): rectangle, circle, cloud, free hand, text.</summary>
public enum ViewMarkupKind { Rectangle, Circle, Cloud, Freehand, Text }

/// <summary>
/// One mark on the markup sheet, in the sheet's own coordinates (mm). A rectangle and a cloud have two opposite corners; a
/// circle its centre and a point on it; a free hand line the points of its stroke; a text the point its first line starts at.
/// </summary>
public sealed record ViewMarkupShape(ViewMarkupKind Kind,ImmutableArray<Point2d> Points,string Text="")
{
    public const int MaximumPoints=4000,MaximumTextLength=400;
    public bool Equals(ViewMarkupShape? other)=>other is not null&&Kind==other.Kind&&Text==other.Text&&Points.AsSpan().SequenceEqual(other.Points.AsSpan());
    public override int GetHashCode()=>HashCode.Combine(Kind,Text,Points.IsDefault?0:Points.Length);
    public void Validate()
    {
        if(!Enum.IsDefined(Kind)||Points.IsDefault||Text is null)throw Invalid();
        int needed=Kind switch{ViewMarkupKind.Text=>1,ViewMarkupKind.Freehand=>-1,_=>2};
        if(needed>0?Points.Length!=needed:Points.Length is <2 or >MaximumPoints)throw Invalid();
        foreach(var point in Points)if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)||Math.Abs(point.X)>1e9||Math.Abs(point.Y)>1e9)throw Invalid();
        if(Kind==ViewMarkupKind.Text?string.IsNullOrWhiteSpace(Text)||Text.Length>MaximumTextLength:Text.Length!=0)throw Invalid();
        // A mark with no extent cannot be seen.
        if(Kind is ViewMarkupKind.Rectangle or ViewMarkupKind.Cloud&&(Points[0].X==Points[1].X||Points[0].Y==Points[1].Y))throw Invalid();
        if(Kind==ViewMarkupKind.Circle&&Points[0]==Points[1])throw Invalid();
    }
    private static CadValidationException Invalid()=>new("MarkupInvalid");
}

/// <summary>
/// The markup sheet's place in the model: a plane through <see cref="Origin"/> spanned by the unit vectors <see cref="Right"/>
/// and <see cref="Up"/>, which face the view the sheet was made in.
/// </summary>
public sealed record ViewMarkupFrame(Vector3d Origin,Vector3d Right,Vector3d Up)
{
    /// <summary>The sheet that faces a camera: through its target, across its line of sight.</summary>
    public static ViewMarkupFrame Facing(CadCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        var back=(camera.Eye-camera.Target).Normalized();var right=camera.Up.Cross(back).Normalized();
        return new(camera.Target,right,back.Cross(right).Normalized());
    }
    /// <summary>The direction towards the eye of the view the sheet faces.</summary>
    public Vector3d Normal=>Right.Cross(Up);
    public Vector3d ToWorld(Point2d point)=>Origin+Right*point.X+Up*point.Y;
    public Point2d ToSheet(Vector3d world){var offset=world-Origin;return new(offset.Dot(Right),offset.Dot(Up));}
    /// <summary>Where a line of sight meets the sheet, or null when it runs along the sheet.</summary>
    public Point2d? Meet(Vector3d rayOrigin,Vector3d rayDirection)
    {
        var normal=Normal;double along=normal.Dot(rayDirection);
        if(Math.Abs(along)<1e-9)return null;
        double distance=normal.Dot(Origin-rayOrigin)/along;
        return double.IsFinite(distance)?ToSheet(rayOrigin+rayDirection*distance):null;
    }
}

/// <summary>The marks of a review and the camera of the view they were made in; the sheet faces that view.</summary>
public sealed record ViewMarkupSheet(CadCamera Camera,ImmutableArray<ViewMarkupShape> Shapes)
{
    public const int MaximumShapes=500;
    public ViewMarkupFrame Frame=>ViewMarkupFrame.Facing(Camera);
    public bool Equals(ViewMarkupSheet? other)=>other is not null&&Camera==other.Camera&&Shapes.AsSpan().SequenceEqual(other.Shapes.AsSpan());
    public override int GetHashCode()=>HashCode.Combine(Camera,Shapes.IsDefault?0:Shapes.Length);
    public void Validate()
    {
        if(Camera is null||Shapes.IsDefault||Shapes.Length>MaximumShapes)throw new CadValidationException("MarkupInvalid");
        foreach(var value in new[]{Camera.Eye.X,Camera.Eye.Y,Camera.Eye.Z,Camera.Target.X,Camera.Target.Y,Camera.Target.Z,Camera.Up.X,Camera.Up.Y,Camera.Up.Z,
            Camera.Aspect,Camera.Scale,Camera.FieldOfViewY,Camera.NearPlane,Camera.FarPlane})
            if(!double.IsFinite(value))throw new CadValidationException("MarkupInvalid");
        if((Camera.Eye-Camera.Target).Length<1e-9||Camera.Up.Cross(Camera.Eye-Camera.Target).Length<1e-9||Camera.Scale<=0||Camera.Aspect<=0)
            throw new CadValidationException("MarkupInvalid");
        foreach(var shape in Shapes)shape.Validate();
    }
}

public static class ViewMarkupGeometry
{
    /// <summary>
    /// The lines that draw a mark, each a run of sheet points: a closed rectangle, a circle of 72 chords, a cloud's outward
    /// arcs round its rectangle, the stroke itself. A text has no lines; it is drawn as text at its point.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Point2d>> Outline(ViewMarkupShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);shape.Validate();
        switch(shape.Kind)
        {
            case ViewMarkupKind.Rectangle:
            {
                var (a,b)=(shape.Points[0],shape.Points[1]);
                return [[a,new(b.X,a.Y),b,new(a.X,b.Y),a]];
            }
            case ViewMarkupKind.Circle:
            {
                var center=shape.Points[0];double radius=Distance(center,shape.Points[1]);
                var points=new Point2d[73];
                for(int i=0;i<=72;i++){double angle=i*Math.PI/36;points[i]=new(center.X+radius*Math.Cos(angle),center.Y+radius*Math.Sin(angle));}
                points[72]=points[0];
                return [points];
            }
            case ViewMarkupKind.Cloud:return [Cloud(shape.Points[0],shape.Points[1])];
            case ViewMarkupKind.Freehand:return [shape.Points];
            default:return [];
        }
    }

    // A revision cloud: half circles that bulge outward along the rectangle, about a sixth of its shorter side across and
    // at least two on every side, so that a small and a large cloud both read as one.
    private static IReadOnlyList<Point2d> Cloud(Point2d first,Point2d second)
    {
        double left=Math.Min(first.X,second.X),right=Math.Max(first.X,second.X),bottom=Math.Min(first.Y,second.Y),top=Math.Max(first.Y,second.Y);
        double bump=Math.Min(right-left,top-bottom)/3;
        // Counter-clockwise, so the outside is to the right of each side's direction.
        Point2d[] corners=[new(left,bottom),new(right,bottom),new(right,top),new(left,top)];
        var points=new List<Point2d>();
        for(int side=0;side<4;side++)
        {
            var from=corners[side];var to=corners[(side+1)%4];double length=Distance(from,to);
            int count=Math.Max(2,(int)Math.Round(length/bump));double chord=length/count;
            double dx=(to.X-from.X)/length,dy=(to.Y-from.Y)/length;
            // The outward normal of a counter-clockwise outline.
            double nx=dy,ny=-dx;
            for(int arc=0;arc<count;arc++)
            {
                double start=arc*chord,radius=chord/2;
                for(int step=arc==0&&side==0?0:1;step<=8;step++)
                {
                    double angle=Math.PI*step/8,along=start+radius-radius*Math.Cos(angle),out_=radius*Math.Sin(angle);
                    points.Add(new(from.X+dx*along+nx*out_,from.Y+dy*along+ny*out_));
                }
            }
        }
        points[^1]=points[0];
        return points;
    }

    private static double Distance(Point2d a,Point2d b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));

    /// <summary>
    /// The mark a drag of a tool makes from the points it passed, or null when it is too small to be one (a click). A free hand
    /// stroke keeps every point; the other tools keep where the drag began and where it is.
    /// </summary>
    public static ViewMarkupShape? FromDrag(ViewMarkupKind kind,IReadOnlyList<Point2d> stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        if(kind==ViewMarkupKind.Text||stroke.Count<2)return null;
        var shape=kind==ViewMarkupKind.Freehand
            ?new ViewMarkupShape(kind,[..stroke.Take(ViewMarkupShape.MaximumPoints)])
            :new ViewMarkupShape(kind,[stroke[0],stroke[^1]]);
        try{shape.Validate();return shape;}catch(CadValidationException){return null;}
    }
}
