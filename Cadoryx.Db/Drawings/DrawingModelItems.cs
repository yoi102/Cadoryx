using System.Collections.Immutable;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Drawings;

/// <summary>How a model item is drawn: a size along a direction, a radius, a diameter or an angle.</summary>
public enum DrawingModelItemKind { Linear=0,Radius=1,Diameter=2,Angle=3 }
/// <summary>
/// 2026-12-09: the feature dimensions a drawing takes from the model as model items, each where it can be drawn exactly: an
/// extrusion's depth (and the depth behind for two sides) where the extrusion direction lies in the view, a revolution's angle where
/// its axis is seen end-on, a hole's diameter where its axis is seen end-on and a blind hole's depth where its axis lies in the view.
/// </summary>
public enum DrawingFeatureDimension { ExtrusionDepth=0,ExtrusionBackDepth=1,RevolveAngle=2,HoleDiameter=3,HoleDepth=4 }
/// <summary>Which of the model's own dimensions the model items command brings into views.</summary>
[Flags] public enum DrawingModelItemSources { Sketch=1,Features=2,Both=Sketch|Features }

/// <summary>
/// 2026-12-09: a driving dimension of the model shown on a drawing view, as SOLIDWORKS's Model Items brings it: a dimensional
/// constraint of a sketch (<see cref="Sketch"/>, <see cref="Constraint"/>) or a value of a feature (<see cref="Feature"/>,
/// <see cref="Property"/>), drawn on the geometry that defines it (the sketch's points and lines, the extrusion's sketch and end
/// planes, the revolution's axis, the hole's axis) carried through the part's place in the occurrence <see cref="Path"/>. Its value is
/// the source's own, so it is exact by definition; value and place (<see cref="Kind"/>, <see cref="Value"/>, <see cref="Anchors"/>,
/// <see cref="Direction"/>, <see cref="Radius"/>, all in the view's coordinates) are worked out again whenever the model changes, and
/// a source that is gone or no longer seen as it must be marks the item stale. <see cref="TextOffset"/> (view millimetres) is where
/// the text stands from the item's reference point, so the text follows the geometry.
/// </summary>
public sealed record DrawingModelItem(Guid Id,Guid ViewId,OccurrencePath Path,SketchId? Sketch,SketchConstraintId? Constraint,
    FeatureId? Feature,DrawingFeatureDimension? Property,Point2d TextOffset)
{
    public uint Argb {get;init;}=0xFF202020;
    public DrawingModelItemKind Kind {get;init;}
    /// <summary>Millimetres, or degrees for an angle.</summary>
    public double Value {get;init;}
    /// <summary>Linear: the two measured points; radius and diameter: the centre; angle: the vertex and a point on each side.</summary>
    public ImmutableArray<Point2d> Anchors {get;init;}=[];
    /// <summary>Linear: the unit direction measured along.</summary>
    public Point2d Direction {get;init;}
    /// <summary>Radius and diameter: the drawn circle's radius.</summary>
    public double Radius {get;init;}
    public string? StaleReason {get;init;}
    public bool SameSource(DrawingModelItem other)=>ViewId==other.ViewId&&Path.Equals(other.Path)&&Sketch==other.Sketch&&
        Constraint==other.Constraint&&Feature==other.Feature&&Property==other.Property;
    /// <summary>The point the text is placed from: a linear size's middle, else its first anchor.</summary>
    public Point2d Reference=>Kind==DrawingModelItemKind.Linear?new((Anchors[0].X+Anchors[1].X)/2,(Anchors[0].Y+Anchors[1].Y)/2):Anchors[0];
    public Point2d Text=>new(Reference.X+TextOffset.X,Reference.Y+TextOffset.Y);
    public void Validate(DocumentId document)
    {
        static bool Finite(Point2d p)=>double.IsFinite(p.X)&&double.IsFinite(p.Y);
        int anchors=Kind switch{DrawingModelItemKind.Linear=>2,DrawingModelItemKind.Angle=>3,_=>1};
        if(Id==Guid.Empty||ViewId==Guid.Empty||Path is null||Path.DocumentId!=document||Path.Slots.Length is <1 or >128||
           (Sketch is null)!=(Constraint is null)||(Feature is null)!=(Property is null)||(Sketch is null)==(Feature is null)||
           Sketch is {} s&&s.Value==Guid.Empty||Constraint is {} c&&c.Value==Guid.Empty||Feature is {} f&&f.Value==Guid.Empty||
           Property is {} p&&!Enum.IsDefined(p)||!Enum.IsDefined(Kind)||!double.IsFinite(Value)||Value<0||!Finite(TextOffset)||
           Anchors.IsDefault||Anchors.Length!=anchors||!Anchors.All(Finite)||!Finite(Direction)||!double.IsFinite(Radius)||Radius<0||
           Kind==DrawingModelItemKind.Linear&&Math.Abs(Math.Sqrt(Direction.X*Direction.X+Direction.Y*Direction.Y)-1)>1e-6||
           StaleReason is {Length:>2048})
            throw CadMessage.Failure("Db.InvalidDrawingModelItem","Invalid drawing model item.");
    }
}

/// <summary>
/// 2026-12-09: which of the model's dimensions a view can show exactly, and where. A sketch's dimensions are shown only in a view
/// that sees the sketch plane face-on (from the front or the back), each on its own points and lines; nothing is matched with the
/// faces of the result, so nothing is guessed.
/// </summary>
public static class DrawingModelItems
{
    private const double Square=1e-9;
    /// <summary>The model items <paramref name="view"/> can show, new, in the order of the model's sketches and features.</summary>
    public static ImmutableArray<DrawingModelItem> Available(DocumentSnapshot document,TechnicalDrawingView view,DrawingModelItemSources sources)
    {
        if(view.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric or DrawingViewKind.FlatPattern||view.StaleReason is not null||view.SectionPath is {Kind:DrawingSectionPathKind.Aligned})return [];
        var found=ImmutableArray.CreateBuilder<DrawingModelItem>();
        foreach(var source in view.Sources.GroupBy(s=>s.Path).Select(g=>g.First()))
        {
            if(!document.Bodies.TryGetValue(source.Body,out var body))continue;
            var part=body.PartId;var features=document.Features.Values.Where(f=>f.PartId==part&&!f.IsSuppressed&&!f.IsStale).OrderBy(f=>f.Id.Value).ToArray();
            var candidates=new List<DrawingModelItem>();
            if(sources.HasFlag(DrawingModelItemSources.Sketch))
            {
                var used=features.Select(f=>f.SketchSource?.SketchId).OfType<SketchId>().ToHashSet();
                foreach(var sketch in document.Sketches.Values.Where(s=>s.PartId==part&&used.Contains(s.Id)).OrderBy(s=>s.Id.Value))
                    foreach(var constraint in sketch.Constraints.Where(c=>c.IsEnabled&&IsDimension(c)))
                        candidates.Add(new(Guid.NewGuid(),view.Id,source.Path,sketch.Id,constraint.Id,null,null,default));
            }
            if(sources.HasFlag(DrawingModelItemSources.Features))
                foreach(var feature in features)
                    foreach(var property in Properties(feature.Recipe))
                        candidates.Add(new(Guid.NewGuid(),view.Id,source.Path,null,null,feature.Id,property,default));
            foreach(var candidate in candidates)
                if(TryPlace(document,view,source,candidate,out var placed,out _))
                    found.Add(placed with{TextOffset=DefaultOffset(placed,view)});
        }
        return found.ToImmutable();
    }

    /// <summary>The item worked out again on the current model; one that cannot be keeps its last place and is marked stale.</summary>
    public static DrawingModelItem Refresh(DocumentSnapshot document,TechnicalDrawingView view,DrawingModelItem item)
    {
        if(view.StaleReason is not null)return item with{StaleReason="Drawing view is stale."};
        var source=view.Sources.FirstOrDefault(s=>s.Path.Equals(item.Path)&&document.Bodies.ContainsKey(s.Body));
        if(source is null)return item with{StaleReason="Model item is stale: its part is no longer drawn in the view."};
        return TryPlace(document,view,source,item,out var placed,out var problem)?placed:item with{StaleReason="Model item is stale: "+problem};
    }
    /// <summary>Whether <paramref name="item"/> holds the value and place its source gives it now.</summary>
    public static bool IsCurrent(DocumentSnapshot document,TechnicalDrawingSheet sheet,DrawingModelItem item)
    {
        var now=Refresh(document,sheet.Views.Single(v=>v.Id==item.ViewId),item);
        return now.StaleReason is null&&now.Kind==item.Kind&&now.Value==item.Value&&now.Anchors.SequenceEqual(item.Anchors)&&
            now.Direction==item.Direction&&now.Radius==item.Radius;
    }
    public static ImmutableArray<DrawingModelItem> Refresh(DocumentSnapshot document,TechnicalDrawingSheet sheet)=>
        sheet.ModelItems.IsDefaultOrEmpty?sheet.ModelItems:[..sheet.ModelItems.Select(i=>Refresh(document,sheet.Views.First(v=>v.Id==i.ViewId),i))];

    private static bool IsDimension(SketchConstraint c)=>c is DistanceConstraint or LengthConstraint or RadiusConstraint or AngleConstraint or
        OffsetXConstraint or OffsetYConstraint or PointLineDistanceConstraint;
    private static IEnumerable<DrawingFeatureDimension> Properties(GeometryRecipe recipe)
    {
        switch(recipe)
        {
            // An extrusion that starts from a surface does not run from its sketch plane: its depth is not drawn there.
            case ExtrudeRecipe e when (e.Options?.Termination??ExtrusionTermination.Distance)==ExtrusionTermination.Distance&&e.Options?.FromSurface is null:
                yield return DrawingFeatureDimension.ExtrusionDepth;
                if(e.Options is {Side:ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Distance,Backward:>0})
                    yield return DrawingFeatureDimension.ExtrusionBackDepth;
                break;
            // A revolution that turns the other way, both ways or up to a face or vertex (2026-12-09) has no one angle from its profile to draw.
            case RevolveRecipe drawnRevolution:if(Cadoryx.Db.Features.RevolveEnds.IsPlain(drawnRevolution))yield return DrawingFeatureDimension.RevolveAngle;break;
            case HoleRecipe h:
                // A slot (2026-12-09) has no diameter to show; its depth is drawn as a hole's.
                if(!h.IsSlot)yield return DrawingFeatureDimension.HoleDiameter;
                if(!h.Through)yield return DrawingFeatureDimension.HoleDepth;
                break;
        }
    }
    /// <summary>The text stands beside the geometry: a linear size's text off its outer side, a round one out past the circle, an angle's between its sides.</summary>
    private static Point2d DefaultOffset(DrawingModelItem item,TechnicalDrawingView view)
    {
        double gap=8/view.Scale;
        switch(item.Kind)
        {
            case DrawingModelItemKind.Linear:
            {
                var n=new Point2d(-item.Direction.Y,item.Direction.X);
                // Away from the middle of the view's drawing, so the size stands outside it.
                var all=view.Strokes.SelectMany(s=>s.Points).ToArray();
                var middle=all.Length==0?item.Reference:new((all.Min(p=>p.X)+all.Max(p=>p.X))/2,(all.Min(p=>p.Y)+all.Max(p=>p.Y))/2);
                double side=(item.Reference.X-middle.X)*n.X+(item.Reference.Y-middle.Y)*n.Y>=0?1:-1;
                return new(n.X*gap*side,n.Y*gap*side);
            }
            case DrawingModelItemKind.Angle:
            {
                var v=item.Anchors[0];var a=Unit(item.Anchors[1],v);var b=Unit(item.Anchors[2],v);
                double reach=Math.Max(Distance(item.Anchors[1],v),gap);var m=new Point2d(a.X+b.X,a.Y+b.Y);double l=Math.Sqrt(m.X*m.X+m.Y*m.Y);
                var at=l<1e-9?new Point2d(-a.Y,a.X):new(m.X/l,m.Y/l);
                if(item.Value>180)at=new(-at.X,-at.Y);
                return new(at.X*reach*.6,at.Y*reach*.6);
            }
            default:return new((item.Radius+gap)*.7071,(item.Radius+gap)*.7071);
        }
    }

    private static bool TryPlace(DocumentSnapshot document,TechnicalDrawingView view,DrawingSource source,DrawingModelItem item,
        out DrawingModelItem placed,out string problem)
    {
        try{placed=Place(document,view,source,item);problem="";return true;}
        catch(CadValidationException error){placed=item;problem=error.Message;return false;}
    }

    private static DrawingModelItem Place(DocumentSnapshot document,TechnicalDrawingView view,DrawingSource source,DrawingModelItem item)
    {
        if(view.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric or DrawingViewKind.FlatPattern)
            throw CadMessage.Failure("Db.ModelItemFlatView","Model items are shown on a flat view (front, top, side, section or auxiliary).");
        // 2026-12-10: a model item has no single place on an aligned section, whose turned part is drawn away from the model.
        if(view.SectionPath is {Kind:DrawingSectionPathKind.Aligned})
            throw CadMessage.Failure("Db.ModelItemAlignedSection","Model items are not shown on an aligned section; show them in another view.");
        var axes=DrawingProjectionAxes.Of(view);var part=document.Bodies[source.Body].PartId;
        if(item.Sketch is {} sketchId)
        {
            if(!document.Sketches.TryGetValue(sketchId,out var sketch)||sketch.PartId!=part||
               sketch.Constraints.FirstOrDefault(c=>c.Id==item.Constraint) is not {} constraint||!(constraint.IsEnabled||constraint.IsReference)||!IsDimension(constraint))
                throw CadMessage.Failure("Db.ModelItemSourceMissing","The sketch dimension or feature this model item shows is gone.");
            var frame=source.WorldTransform*sketch.Plane;
            if(Math.Abs(Math.Abs(frame.Rotation.Rotate(Vector3d.UnitZ).Dot(axes.Direction))-1)>Square)
                throw CadMessage.Failure("Db.ModelItemSketchNotFaceOn","The sketch of this dimension is not seen face-on in this view.");
            return (item with{StaleReason=null}).Placed(SketchShape(sketch,constraint,frame,axes));
        }
        if(!document.Features.TryGetValue(item.Feature!.Value,out var feature)||feature.PartId!=part||feature.IsSuppressed||feature.IsStale||
           !Properties(feature.Recipe).Contains(item.Property!.Value))
            throw CadMessage.Failure("Db.ModelItemSourceMissing","The sketch dimension or feature this model item shows is gone.");
        return (item with{StaleReason=null}).Placed(FeatureShape(feature.Recipe,item.Property.Value,source.WorldTransform,axes));
    }

    private readonly record struct Shape(DrawingModelItemKind Kind,double Value,ImmutableArray<Point2d> Anchors,Point2d Direction,double Radius);
    private static DrawingModelItem Placed(this DrawingModelItem item,Shape shape)=>
        item with{Kind=shape.Kind,Value=shape.Value,Anchors=shape.Anchors,Direction=shape.Direction,Radius=shape.Radius};
    private static CadValidationException NotShown()=>
        CadMessage.Failure("Db.ModelItemNotShownExactly","This dimension cannot be drawn exactly in this view.");

    private static Shape SketchShape(CadSketch sketch,SketchConstraint constraint,RigidTransform3d frame,DrawingProjectionAxes axes)
    {
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        Point2d View(Point2d p)=>axes.Project(frame.Apply(new(p.X,p.Y,0)));
        Point2d Along(Vector3d local){var v=axes.Project(frame.Rotation.Rotate(local));return Unit(v,default);}
        Point2d P(SketchEntityId id)=>points.TryGetValue(id,out var p)?p:throw Missing();
        SketchLine L(SketchEntityId id)=>sketch.Lines.FirstOrDefault(l=>l.Id==id)??throw Missing();
        Shape Linear(Point2d a,Point2d b,Point2d direction,double value)=>new(DrawingModelItemKind.Linear,value,[View(a),View(b)],direction,0);
        Shape Aligned(Point2d a,Point2d b,double value)
        {
            var va=View(a);var vb=View(b);if(Distance(va,vb)<=1e-9)throw NotShown();
            return new(DrawingModelItemKind.Linear,value,[va,vb],Unit(vb,va),0);
        }
        switch(constraint)
        {
            case DistanceConstraint d:return Aligned(P(d.A),P(d.B),d.Distance);
            case LengthConstraint l:{var line=L(l.Line);return Aligned(P(line.Start),P(line.End),l.Length);}
            case OffsetXConstraint x:return Linear(P(x.A),P(x.B),Along(new(1,0,0)),Math.Abs(x.Offset));
            case OffsetYConstraint y:return Linear(P(y.A),P(y.B),Along(new(0,1,0)),Math.Abs(y.Offset));
            case PointLineDistanceConstraint d:
            {
                var line=L(d.Line);var p=P(d.Point);var s=P(line.Start);var e=P(line.End);
                double dx=e.X-s.X,dy=e.Y-s.Y,t=((p.X-s.X)*dx+(p.Y-s.Y)*dy)/(dx*dx+dy*dy);
                return Aligned(p,new(s.X+dx*t,s.Y+dy*t),d.Distance);
            }
            case RadiusConstraint r:
            {
                if(sketch.Circles.FirstOrDefault(c=>c.Id==r.Circle) is {} circle)
                    return new(DrawingModelItemKind.Diameter,2*r.Radius,[View(P(circle.Center))],default,circle.Radius);
                var arc=sketch.Arcs.FirstOrDefault(a=>a.Id==r.Circle)??throw Missing();
                var (centre,radius)=Circumcircle(P(arc.Start),P(arc.Middle),P(arc.End));
                return new(DrawingModelItemKind.Radius,r.Radius,[View(centre)],default,radius);
            }
            case AngleConstraint a:
            {
                var la=L(a.A);var lb=L(a.B);
                Point2d sa=P(la.Start),ea=P(la.End),sb=P(lb.Start),eb=P(lb.End);
                double ux=ea.X-sa.X,uy=ea.Y-sa.Y,wx=eb.X-sb.X,wy=eb.Y-sb.Y,cross=ux*wy-uy*wx;
                if(Math.Abs(cross)<=1e-12*Math.Sqrt((ux*ux+uy*uy)*(wx*wx+wy*wy)))
                    throw NotShown();
                double t=((sb.X-sa.X)*wy-(sb.Y-sa.Y)*wx)/cross;var vertex=new Point2d(sa.X+ux*t,sa.Y+uy*t);
                // The sides run along the two lines' directions, which make the constraint's angle (cos θ = u·w), turned together
                // to the side of the first line where it is drawn.
                var ma=new Point2d((sa.X+ea.X)/2,(sa.Y+ea.Y)/2);double sign=(ma.X-vertex.X)*ux+(ma.Y-vertex.Y)*uy>=0?1:-1;
                double angle=Math.Acos(Math.Clamp(Math.Cos(a.AngleRadians),-1,1))*180/Math.PI;
                return new(DrawingModelItemKind.Angle,angle,[View(vertex),View(new(vertex.X+ux*sign,vertex.Y+uy*sign)),View(new(vertex.X+wx*sign,vertex.Y+wy*sign))],default,0);
            }
            default:throw Missing();
        }
    }

    private static Shape FeatureShape(GeometryRecipe recipe,DrawingFeatureDimension property,RigidTransform3d world,DrawingProjectionAxes axes)
    {
        Point2d View(Vector3d p)=>axes.Project(world.Apply(p));
        switch(recipe,property)
        {
            case (ExtrudeRecipe e,DrawingFeatureDimension.ExtrusionDepth or DrawingFeatureDimension.ExtrusionBackDepth):
            {
                var direction=e.Placement.Rotation.Rotate(Vector3d.UnitZ);
                if(Math.Abs(world.Rotation.Rotate(direction).Dot(axes.Direction))>Square)throw NotShown();
                var side=e.Options?.Side??ExtrusionSide.Positive;double d=e.Distance;
                var (from,to)=property==DrawingFeatureDimension.ExtrusionBackDepth?(-e.Options!.Backward,0.0):side switch
                {ExtrusionSide.Negative=>(-d,0.0),ExtrusionSide.Symmetric=>(-d/2,d/2),_=>(0.0,d)};
                double value=property==DrawingFeatureDimension.ExtrusionBackDepth?e.Options!.Backward:d;
                var along=Unit(axes.Project(world.Rotation.Rotate(direction)),default);var across=new Point2d(-along.Y,along.X);
                // At the profile's extent: the profile point standing furthest out across the extrusion in this view.
                var outline=e.Profile.Points.Select(p=>new Vector3d(p.X,p.Y,0)).ToList();
                if(e.Profile.Circle is {} circle)
                {
                    var c=new Vector3d(circle.Center.X,circle.Center.Y,0);
                    var lateral=e.Placement.Inverse().Rotation.Rotate(world.Inverse().Rotation.Rotate(axes.Unproject(across)));
                    var flat=new Vector3d(lateral.X,lateral.Y,0);
                    outline.Add(flat.Length<1e-12?c:c+flat.Normalized()*circle.Radius);
                }
                if(outline.Count==0)outline.Add(Vector3d.Zero);
                var corner=outline.Select(p=>e.Placement.Apply(p)).MaxBy(p=>{var v=View(p);return v.X*across.X+v.Y*across.Y;});
                return new(DrawingModelItemKind.Linear,value,[View(corner+direction*from),View(corner+direction*to)],along,0);
            }
            case (RevolveRecipe r,DrawingFeatureDimension.RevolveAngle):
            {
                if(!Cadoryx.Db.Features.RevolveEnds.IsPlain(r))throw NotShown();
                var (point,direction)=r.Axis?.InMeridian(r.Placement)??(Vector3d.Zero,Vector3d.UnitZ);
                if(Math.Abs(Math.Abs(world.Rotation.Rotate(r.Placement.Rotation.Rotate(direction)).Dot(axes.Direction))-1)>Square)throw NotShown();
                if(r.AngleRadians>=Math.Tau-1e-9)throw NotShown();
                // The profile lies in the placement's XZ meridian plane; its point furthest from the axis is turned by the angle.
                var profile=r.Profile.Points.Select(p=>new Vector3d(p.X,0,p.Y)).ToList();
                if(r.Profile.Circle is {} circle)profile.Add(new(circle.Center.X+circle.Radius,0,circle.Center.Y));
                Vector3d Radial(Vector3d p){var q=p-point;return q-direction*q.Dot(direction);}
                var far=profile.MaxBy(p=>Radial(p).Length);
                if(Radial(far).Length<=1e-9)throw NotShown();
                var turned=point+Quaterniond.FromAxisAngle(direction,r.AngleRadians).Rotate(far-point);
                var foot=point+direction*(far-point).Dot(direction);
                return new(DrawingModelItemKind.Angle,r.AngleRadians*180/Math.PI,
                    [View(r.Placement.Apply(foot)),View(r.Placement.Apply(far)),View(r.Placement.Apply(turned))],default,0);
            }
            case (HoleRecipe h,DrawingFeatureDimension.HoleDiameter or DrawingFeatureDimension.HoleDepth):
            {
                var entry=h.Frame.Apply(new(h.Position.X,h.Position.Y,0));var drill=h.Frame.Rotation.Rotate(new Vector3d(0,0,-1));
                double along=world.Rotation.Rotate(drill).Dot(axes.Direction);
                if(property==DrawingFeatureDimension.HoleDiameter)
                {
                    if(Math.Abs(Math.Abs(along)-1)>Square)throw NotShown();
                    return new(DrawingModelItemKind.Diameter,h.Diameter,[View(entry)],default,h.Diameter/2);
                }
                if(h.Through||Math.Abs(along)>Square)throw NotShown();
                // Beside the hole: from its wall at the entry plane down the depth.
                var wall=world.Inverse().Rotation.Rotate(axes.Direction).Cross(drill).Normalized()*(h.Diameter/2);
                return new(DrawingModelItemKind.Linear,h.Depth,[View(entry+wall),View(entry+wall+drill*h.Depth)],
                    Unit(axes.Project(world.Rotation.Rotate(drill)),default),0);
            }
            default:throw NotShown();
        }
    }

    private static CadValidationException Missing()=>
        CadMessage.Failure("Db.ModelItemSourceMissing","The sketch dimension or feature this model item shows is gone.");
    private static double Distance(Point2d a,Point2d b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private static Point2d Unit(Point2d to,Point2d from)
    {
        double x=to.X-from.X,y=to.Y-from.Y,l=Math.Sqrt(x*x+y*y);
        if(!(l>1e-12))throw NotShown();
        return new(x/l,y/l);
    }
    private static (Point2d Centre,double Radius) Circumcircle(Point2d a,Point2d b,Point2d c)
    {
        double d=2*(a.X*(b.Y-c.Y)+b.X*(c.Y-a.Y)+c.X*(a.Y-b.Y));
        if(Math.Abs(d)<=1e-12)throw Missing();
        double a2=a.X*a.X+a.Y*a.Y,b2=b.X*b.X+b.Y*b.Y,c2=c.X*c.X+c.Y*c.Y;
        var centre=new Point2d((a2*(b.Y-c.Y)+b2*(c.Y-a.Y)+c2*(a.Y-b.Y))/d,(a2*(c.X-b.X)+b2*(a.X-c.X)+c2*(b.X-a.X))/d);
        return(centre,Distance(centre,a));
    }
}
