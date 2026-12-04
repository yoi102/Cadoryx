using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.Rendering;

public readonly record struct InstanceBodyKey(OccurrencePath Path,BodyId BodyId);
/// <summary>Transient visibility, separate from document/export visibility.</summary>
public sealed class ReviewVisibility
{
    private readonly HashSet<InstanceBodyKey> hidden=[];
    private HashSet<InstanceBodyKey>? isolated;
    public bool IsFiltered=>hidden.Count>0||isolated is not null;
    public ImmutableArray<ReviewInstance> CaptureHidden()=>[..hidden.Select(k=>new ReviewInstance(k.Path,k.BodyId))];
    public ImmutableArray<ReviewInstance>? CaptureIsolated()=>isolated is null?null:[..isolated.Select(k=>new ReviewInstance(k.Path,k.BodyId))];
    public void Restore(ReviewBookmark bookmark)
    {
        hidden.Clear();hidden.UnionWith(bookmark.Hidden.Select(k=>new InstanceBodyKey(k.Path,k.BodyId)));
        isolated=bookmark.Isolated is {} keys?keys.Select(k=>new InstanceBodyKey(k.Path,k.BodyId)).ToHashSet():null;
    }
    public void Hide(IEnumerable<InstanceBodyKey> keys)=>hidden.UnionWith(keys);
    public void Isolate(IEnumerable<InstanceBodyKey> keys)
    {
        var set=keys.ToHashSet();if(set.Count==0)return;isolated=set;hidden.ExceptWith(set);
    }
    public void Reset(){hidden.Clear();isolated=null;}
    /// <summary>The body is shown: not hidden, and one of the isolated ones when some are.</summary>
    public bool Shows(InstanceBodyKey key)=>!hidden.Contains(key)&&(isolated is null||isolated.Contains(key));
    /// <summary>Hides every body given (2026-12-04, FreeCAD's "Hide all objects").</summary>
    public void HideAll(IEnumerable<InstanceBodyKey> all){hidden.Clear();hidden.UnionWith(all);isolated=null;}
    /// <summary>Of the bodies given, hides those that are shown and shows those that are not (FreeCAD's "Toggle all objects").</summary>
    public void Invert(IEnumerable<InstanceBodyKey> all)
    {
        var shown=all.Where(Shows).ToHashSet();
        hidden.Clear();hidden.UnionWith(shown);isolated=null;
    }
    private readonly HashSet<InstanceBodyKey> seeThrough=[];
    /// <summary>The bodies drawn see-through while the view is shaded (FreeCAD's "Toggle transparency"); a matter of the view, as hiding is.</summary>
    public IReadOnlyCollection<InstanceBodyKey> SeeThrough=>seeThrough;
    /// <summary>Makes the bodies given see-through, or solid again when all of them are see-through already. True when something changed.</summary>
    public bool ToggleSeeThrough(IEnumerable<InstanceBodyKey> keys)
    {
        var set=keys.ToHashSet();if(set.Count==0)return false;
        if(set.IsSubsetOf(seeThrough))seeThrough.ExceptWith(set);else seeThrough.UnionWith(set);
        return true;
    }
    /// <summary>Makes every body solid again. True when one was see-through.</summary>
    public bool ClearSeeThrough(){bool any=seeThrough.Count>0;seeThrough.Clear();return any;}
    public CadScene Apply(CadScene scene)=>scene with{Items=scene.Items.Where(i=>
        !hidden.Contains(new(i.Path,i.BodyId))&&(isolated is null||isolated.Contains(new(i.Path,i.BodyId)))).ToImmutableArray()};
}

public enum SectionAxis { X,Y,Z }
/// <summary>
/// A visual half-space or slab in world coordinates; does not alter BRep/export. The plane is n·p = OffsetMm, where n is
/// <see cref="Normal"/> or, when that is null, the <see cref="Axis"/> the plane was added on. Since 2026-12-04 the plane can be turned with
/// its gizmo, so the normal need not be an axis; Axis still names the plane ("X", "Y", "Z") and is where it started.
/// </summary>
public sealed record SectionView(bool Enabled=false,SectionAxis Axis=SectionAxis.Z,double OffsetMm=0,bool Reverse=false,double? SlabThicknessMm=null,
    SectionCapAppearance? Cap=null,Vector3d? Normal=null)
{
    public void Validate()
    {
        if(!Enum.IsDefined(Axis)||!double.IsFinite(OffsetMm)||Math.Abs(OffsetMm)>1e9||
            SlabThicknessMm is {} t&&(!double.IsFinite(t)||t<=0||t>1e9)||
            Normal is {} n&&(!double.IsFinite(n.X)||!double.IsFinite(n.Y)||!double.IsFinite(n.Z)||n.Length is <1e-9 or >1e9))
            throw CadMessage.Failure("Ui.InvalidSectionPlaneOrSlab","Invalid section plane or slab thickness.");
        Cap?.Validate();
    }
    /// <summary>The plane's unit normal.</summary>
    public Vector3d UnitNormal=>Normal is {} n?n.Normalized():SectionPlaneGeometry.BaseNormal(Axis);
    public IReadOnlyList<(Vector3d Normal,double D)> Planes()
    {
        Validate();if(!Enabled)return [];
        var n=UnitNormal;
        if(SlabThicknessMm is {} thickness)return [(n,-OffsetMm+thickness/2),(n*-1,OffsetMm+thickness/2)];
        double sign=Reverse?-1:1;return [(n*sign,-OffsetMm*sign)];
    }
}

/// <summary>The geometry of a section plane n·p = d: its in-plane axes, its range over a box, its center, and turning it.</summary>
public static class SectionPlaneGeometry
{
    public static Vector3d BaseNormal(SectionAxis axis)=>axis switch{SectionAxis.X=>new Vector3d(1,0,0),SectionAxis.Y=>new(0,1,0),_=>Vector3d.UnitZ};
    // In-plane axes of an untilted plane, chosen so (U, V, N) is right-handed.
    private static (Vector3d U,Vector3d V) BaseAxes(SectionAxis axis)=>axis switch
    {SectionAxis.X=>(new(0,1,0),new(0,0,1)),SectionAxis.Y=>(new(0,0,1),new(1,0,0)),_=>(new(1,0,0),new(0,1,0))};

    /// <summary>
    /// The plane's right-handed frame (U, V, N): the axes of the untilted plane turned by the shortest rotation that takes the axis to the
    /// normal. The gizmo only turns a plane about U and V, so the shortest rotation keeps the frame continuous while it is turned.
    /// </summary>
    public static (Vector3d U,Vector3d V,Vector3d N) Frame(SectionAxis axis,Vector3d normal)
    {
        var n=normal.Normalized();var b=BaseNormal(axis);var (u,v)=BaseAxes(axis);
        double cos=Math.Clamp(b.Dot(n),-1,1);var cross=b.Cross(n);
        Quaterniond turn=cross.Length<1e-12?cos>0?Quaterniond.Identity:Quaterniond.FromAxisAngle(u,Math.PI):
            Quaterniond.FromAxisAngle(cross.Normalized(),Math.Acos(cos));
        u=turn.Rotate(u);v=turn.Rotate(v);
        // Remove rounding so the frame stays orthonormal and right-handed.
        u=(u-n*n.Dot(u)).Normalized();return (u,n.Cross(u),n);
    }

    /// <summary>The smallest and largest n·p over the corners of the box.</summary>
    public static (double Min,double Max) Range(Bounds3d bounds,Vector3d normal)
    {
        var n=normal.Normalized();double min=double.PositiveInfinity,max=double.NegativeInfinity;
        foreach(var x in new[]{bounds.Min.X,bounds.Max.X})foreach(var y in new[]{bounds.Min.Y,bounds.Max.Y})foreach(var z in new[]{bounds.Min.Z,bounds.Max.Z})
        {double d=n.Dot(new(x,y,z));min=Math.Min(min,d);max=Math.Max(max,d);}
        return (min,max);
    }

    /// <summary>The point of the plane nearest to the center of the box: where its sheet and gizmo are drawn and about which it turns.</summary>
    public static Vector3d Center(Bounds3d bounds,Vector3d normal,double offset)
    {
        var n=normal.Normalized();var c=(bounds.Min+bounds.Max)/2;return c-n*(n.Dot(c)-offset);
    }

    /// <summary>The plane turned by <paramref name="angle"/> radians about <paramref name="axis"/> through <paramref name="pivot"/>.</summary>
    public static (Vector3d Normal,double Offset) Turn(Vector3d normal,Vector3d pivot,Vector3d axis,double angle)
    {
        var n=Quaterniond.FromAxisAngle(axis.Normalized(),angle).Rotate(normal.Normalized()).Normalized();
        return (n,n.Dot(pivot));
    }
}

public static class SceneEnvelope
{
    public static Bounds3d? PresentationBounds(SceneItem item)
        =>item.Geometry.PresentationBounds is {} display?display.FinitePart:item.Geometry.Bounds;
    public static Bounds3d? Measure(IEnumerable<SceneItem> items)
    {
        var points=new List<Vector3d>();
        foreach(var item in items)
        {
            if(PresentationBounds(item) is not {} b)continue;
            foreach(var x in new[]{b.Min.X,b.Max.X})foreach(var y in new[]{b.Min.Y,b.Max.Y})foreach(var z in new[]{b.Min.Z,b.Max.Z})
                points.Add(item.WorldTransform.Apply(new(x,y,z)));
        }
        return points.Count==0?null:new(new(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z)),
            new(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z)));
    }
    public static CadCamera Fit(CadCamera camera,Bounds3d bounds)
    {
        bounds.Validate();double radius=Math.Max((bounds.Max-bounds.Min).Length/2,0.001);
        double scale=radius*2.3/Math.Min(Math.Max(camera.Aspect,0.01),1);
        double distance=Math.Max((camera.Eye-camera.Target).Length,scale);
        if(camera.Perspective)distance=Math.Max(distance,scale/2/Math.Tan(camera.FieldOfViewY*Math.PI/360));
        var center=(bounds.Min+bounds.Max)/2;var direction=(camera.Eye-camera.Target).Normalized();
        return camera with{Target=center,Eye=center+direction*distance,Scale=scale,AutoFitDepth=true};
    }
    /// <summary>Frames the entire scene before any native presentation exists, including its depth.</summary>
    public static CadCamera FitVisible(CadCamera camera,Bounds3d bounds)
        =>FitVisible(camera,bounds,Corners(bounds));
    /// <summary>Uses each placed body corner, avoiding a second inflation from the scene's world AABB.</summary>
    public static CadCamera FitVisible(CadCamera camera,IReadOnlyCollection<SceneItem> items)
    {
        if(Measure(items) is not {} bounds)throw new CadMessage("Ui.SceneHasNoVisibleBodies","The scene has no visible bodies.").On(new ArgumentException("The scene has no visible bodies.",nameof(items)));
        return FitVisible(camera,bounds,items.SelectMany(item=>PresentationBounds(item) is {} b
            ?Corners(b).Select(item.WorldTransform.Apply):Enumerable.Empty<Vector3d>()));
    }
    private static IEnumerable<Vector3d> Corners(Bounds3d bounds)
    {
        foreach(double x in new[]{bounds.Min.X,bounds.Max.X})
        foreach(double y in new[]{bounds.Min.Y,bounds.Max.Y})
        foreach(double z in new[]{bounds.Min.Z,bounds.Max.Z})yield return new(x,y,z);
    }
    private static CadCamera FitVisible(CadCamera camera,Bounds3d bounds,IEnumerable<Vector3d> points)
    {
        bounds.Validate();
        var center=(bounds.Min+bounds.Max)/2;
        var back=(camera.Eye-camera.Target).Normalized();
        var right=camera.Up.Cross(back).Normalized();
        var up=back.Cross(right).Normalized();
        double aspect=Math.Max(camera.Aspect,0.01),halfHeight=0,maxDepth=0;
        double tanHalfFov=Math.Tan(camera.FieldOfViewY*Math.PI/360);
        foreach(var point in points)
        {
            var offset=point-center;
            double span=Math.Max(Math.Abs(offset.Dot(up)),Math.Abs(offset.Dot(right))/aspect);
            halfHeight=Math.Max(halfHeight,span);
            if(camera.Perspective&&tanHalfFov>0)
                maxDepth=Math.Max(maxDepth,offset.Dot(back)+span*1.15/tanHalfFov);
        }
        double scale=Math.Max(halfHeight*2*1.15,0.01);
        double distance=camera.Perspective&&tanHalfFov>0
            ?Math.Max(maxDepth+(bounds.Max-bounds.Min).Length*0.01,0.01)
            :Math.Max((camera.Eye-camera.Target).Length,scale);
        return camera with{Target=center,Eye=center+back*distance,Up=up,Scale=scale,AutoFitDepth=true};
    }
}
