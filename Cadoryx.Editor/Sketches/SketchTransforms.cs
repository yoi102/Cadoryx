using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Editor.Sketches;

/// <summary>
/// A move, a turn about a point or a scale about a point of sketch geometry: a point p goes to
/// Base + Factor·Rotate(Angle)·(p − Base) + Shift. A similarity keeps circles circles, so arcs through three points, Beziers,
/// splines and freeform poles are carried by their points.
/// </summary>
public readonly record struct SketchSimilarity(Point2d Base,Point2d Shift,double Angle,double Factor)
{
    public const double FactorLimit=1e6;
    public static SketchSimilarity Translation(Point2d from,Point2d to)=>new(from,new(to.X-from.X,to.Y-from.Y),0,1);
    public static SketchSimilarity Rotation(Point2d center,double angle)=>new(center,default,angle,1);
    public static SketchSimilarity Scaling(Point2d center,double factor)=>new(center,default,0,factor);

    /// <summary>The turn about <paramref name="center"/> that takes the direction to <paramref name="from"/> to the direction to <paramref name="to"/>.</summary>
    public static SketchSimilarity Rotation(Point2d center,Point2d from,Point2d to)
    {
        double ax=from.X-center.X,ay=from.Y-center.Y,bx=to.X-center.X,by=to.Y-center.Y;
        if(double.Hypot(ax,ay)<=1e-7||double.Hypot(bx,by)<=1e-7)
            throw CadMessage.Failure("Commands.SketchRotateDirectionsAwayFromCentre","Pick the two direction points away from the centre.");
        return Rotation(center,Math.Atan2(ax*by-ay*bx,ax*bx+ay*by));
    }
    /// <summary>The scale about <paramref name="center"/> that takes <paramref name="from"/> as far out as <paramref name="to"/>.</summary>
    public static SketchSimilarity Scaling(Point2d center,Point2d from,Point2d to)
    {
        double reference=double.Hypot(from.X-center.X,from.Y-center.Y);
        if(reference<=1e-7)throw CadMessage.Failure("Commands.SketchScaleReferenceAwayFromBase","Pick the reference point away from the base point.");
        return Scaling(center,double.Hypot(to.X-center.X,to.Y-center.Y)/reference);
    }

    public Point2d Apply(Point2d p)
    {
        double x=p.X-Base.X,y=p.Y-Base.Y,c=Math.Cos(Angle)*Factor,s=Math.Sin(Angle)*Factor;
        return new(Base.X+x*c-y*s+Shift.X,Base.Y+x*s+y*c+Shift.Y);
    }
    public Point2d ApplyVector(Point2d v)
    {
        double c=Math.Cos(Angle)*Factor,s=Math.Sin(Angle)*Factor;
        return new(v.X*c-v.Y*s,v.X*s+v.Y*c);
    }
    /// <summary>How many quarter turns the turn is (0 to 3), or null when it is not a whole number of them.</summary>
    public int? QuarterTurns
    {
        get
        {
            double q=Angle/(Math.PI/2),r=Math.Round(q);
            return Math.Abs(q-r)<1e-9?(int)(((long)r%4+4)%4):null;
        }
    }
    public void Validate()
    {
        CadGuard.Finite(Base.X,Base.Y,Shift.X,Shift.Y,Angle,Factor);
        if(Factor<=1/FactorLimit||Factor>FactorLimit)
            throw CadMessage.Failure("Commands.SketchScaleFactorOutOfRange","The scale factor must lie between 0.000001 and 1000000.");
    }
}

/// <summary>
/// Moves, turns or scales the selected sketch geometry (2026-12-08; SOLIDWORKS's Move, Copy, Rotate and Scale Entities, FreeCAD's Move,
/// Rotate and Scale), or copies it so: the original stays and the copy is placed. Fixed points move with the geometry; dimensions
/// wholly inside the selection scale with it; horizontal, vertical and axis offset relations inside it follow a whole number of
/// quarter turns and are removed by any other turn (the count is returned). A copy takes the relations wholly inside the selection
/// along, except fixed points, so it is free to be placed.
/// </summary>
public static class SketchTransforms
{
    public static int Transform(this SketchDraft draft,IEnumerable<SketchEntityId> entities,SketchSimilarity map,bool copy)
    {
        map.Validate();var ids=entities.ToHashSet();int dropped=0;
        draft.Change(s=>
        {
            var (result,removed)=copy?Copy(s,ids,map):Move(s,ids,map);
            dropped=removed;return result;
        });
        return dropped;
    }

    private sealed record Selected(ImmutableArray<SketchLine> Lines,ImmutableArray<SketchCircle> Circles,ImmutableArray<SketchArc> Arcs,
        ImmutableArray<SketchBezier> Beziers,ImmutableArray<SketchSpline> Splines,ImmutableArray<SketchEllipse> Ellipses,
        ImmutableArray<SketchFreeform> Freeforms,HashSet<SketchEntityId> Points,HashSet<SketchEntityId> Inside);

    private static Selected Select(CadSketch s,HashSet<SketchEntityId> ids)
    {
        if(s.Projections.Any(p=>ids.Contains(p.TargetEntity))||s.NativeProjections.Any(p=>ids.Contains(p.TargetEntity)))
            throw CadMessage.Failure("Commands.ProjectedGeometryCannotTransform","Projected geometry follows its source and cannot be moved; detach it first.");
        var lines=s.Lines.Where(l=>ids.Contains(l.Id)).ToImmutableArray();var circles=s.Circles.Where(c=>ids.Contains(c.Id)).ToImmutableArray();
        var arcs=s.Arcs.Where(a=>ids.Contains(a.Id)).ToImmutableArray();var beziers=s.Beziers.Where(b=>ids.Contains(b.Id)).ToImmutableArray();
        var splines=s.Splines.Where(b=>ids.Contains(b.Id)).ToImmutableArray();var ellipses=s.Ellipses.Where(e=>ids.Contains(e.Id)).ToImmutableArray();
        var freeforms=s.Freeforms.Where(f=>ids.Contains(f.Id)).ToImmutableArray();
        var points=s.Points.Where(p=>ids.Contains(p.Id)).Select(p=>p.Id).ToHashSet();
        foreach(var l in lines){points.Add(l.Start);points.Add(l.End);}
        foreach(var c in circles)points.Add(c.Center);
        foreach(var a in arcs){points.Add(a.Start);points.Add(a.Middle);points.Add(a.End);}
        foreach(var b in beziers){points.Add(b.Start);points.Add(b.Control);points.Add(b.End);}
        foreach(var b in splines)points.UnionWith(b.Controls);
        if(points.Count+ellipses.Length+freeforms.Length==0)
            throw CadMessage.Failure("Commands.SelectSketchGeometryToTransform","Select the sketch geometry to move, rotate or scale first.");
        var inside=points.ToHashSet();
        inside.UnionWith(lines.Select(x=>x.Id));inside.UnionWith(circles.Select(x=>x.Id));inside.UnionWith(arcs.Select(x=>x.Id));
        inside.UnionWith(beziers.Select(x=>x.Id));inside.UnionWith(splines.Select(x=>x.Id));inside.UnionWith(ellipses.Select(x=>x.Id));
        inside.UnionWith(freeforms.Select(x=>x.Id));
        return new(lines,circles,arcs,beziers,splines,ellipses,freeforms,points,inside);
    }

    private static SketchEllipseGeometry Map(SketchEllipseGeometry g,SketchSimilarity map)
    {
        var result=g with{Center=map.Apply(g.Center),Cosine=map.ApplyVector(g.Cosine),Sine=map.ApplyVector(g.Sine)};
        result.Validate();return result;
    }
    private static SketchFreeformGeometry Map(SketchFreeformGeometry g,SketchSimilarity map)
    {
        var result=g with{Poles=g.Poles.Select(map.Apply).ToImmutableArray()};
        result.Validate();return result;
    }

    /// <summary>
    /// A relation wholly inside the moved geometry, as it reads after the move; null when it no longer holds (a horizontal, a vertical
    /// or an axis offset after a turn that is not a whole number of quarter turns).
    /// </summary>
    private static SketchConstraint? Carry(SketchConstraint c,SketchSimilarity map)
    {
        double f=map.Factor;int? quarter=map.QuarterTurns;
        switch(c)
        {
            case LengthConstraint l:return l with{Length=l.Length*f};
            case RadiusConstraint r:return r with{Radius=r.Radius*f};
            case DistanceConstraint d:return d with{Distance=d.Distance*f};
            case PointLineDistanceConstraint d:return d with{Distance=d.Distance*f};
            case EllipseAxisConstraint e:return e with{Radius=e.Radius*f};
            case HorizontalConstraint h:
                return quarter switch{0 or 2=>h,1 or 3=>new VerticalConstraint(h.Id,h.Line,h.IsEnabled),_=>null};
            case VerticalConstraint v:
                return quarter switch{0 or 2=>v,1 or 3=>new HorizontalConstraint(v.Id,v.Line,v.IsEnabled),_=>null};
            case OffsetXConstraint x:
            {
                // A quarter turn takes (dx, dy) to (−dy, dx).
                double d=x.Offset*f;
                return quarter switch{0=>x with{Offset=d},1=>new OffsetYConstraint(x.Id,x.A,x.B,d,x.IsEnabled),2=>x with{Offset=-d},
                    3=>new OffsetYConstraint(x.Id,x.A,x.B,-d,x.IsEnabled),_=>null};
            }
            case OffsetYConstraint y:
            {
                double d=y.Offset*f;
                return quarter switch{0=>y with{Offset=d},1=>new OffsetXConstraint(y.Id,y.A,y.B,-d,y.IsEnabled),2=>y with{Offset=-d},
                    3=>new OffsetXConstraint(y.Id,y.A,y.B,d,y.IsEnabled),_=>null};
            }
            default:return c;
        }
    }
    private static bool Inside(SketchConstraint c,HashSet<SketchEntityId> inside)=>SketchConstraintEditing.Targets(c).All(inside.Contains);

    private static (CadSketch,int) Move(CadSketch s,HashSet<SketchEntityId> ids,SketchSimilarity map)
    {
        var selected=Select(s,ids);int dropped=0;
        var points=s.Points.Select(p=>selected.Points.Contains(p.Id)?p with{Position=map.Apply(p.Position)}:p).ToImmutableArray();
        var circles=s.Circles.Select(c=>selected.Circles.Contains(c)?c with{Radius=c.Radius*map.Factor}:c).ToImmutableArray();
        var ellipseIds=selected.Ellipses.Select(e=>e.Id).ToHashSet();var freeformIds=selected.Freeforms.Select(f=>f.Id).ToHashSet();
        var ellipses=s.Ellipses.Select(e=>ellipseIds.Contains(e.Id)?e with{Geometry=Map(e.Geometry,map)}:e).ToImmutableArray();
        var freeforms=s.Freeforms.Select(f=>freeformIds.Contains(f.Id)?f with{Geometry=Map(f.Geometry,map)}:f).ToImmutableArray();
        var constraints=ImmutableArray.CreateBuilder<SketchConstraint>();
        foreach(var c in s.Constraints)
        {
            if(c is FixPointConstraint fix&&selected.Points.Contains(fix.Point)){constraints.Add(fix with{Position=map.Apply(fix.Position)});continue;}
            if(c is FixPointConstraint||!Inside(c,selected.Inside)){constraints.Add(c);continue;}
            if(Carry(c,map) is {} carried)constraints.Add(carried);else dropped++;
        }
        var result=s with{Points=points,Circles=circles,Ellipses=ellipses,Freeforms=freeforms,Constraints=constraints.ToImmutable()};
        foreach(var id in ellipseIds.Concat(freeformIds))result=SketchFixedCurveEndpoints.Synchronize(result,id);
        return (result,dropped);
    }

    private static (CadSketch,int) Copy(CadSketch s,HashSet<SketchEntityId> ids,SketchSimilarity map)
    {
        var selected=Select(s,ids);int dropped=0;
        var copies=new Dictionary<SketchEntityId,SketchEntityId>();var points=s.Points;
        foreach(var p in s.Points.Where(p=>selected.Points.Contains(p.Id)))
        {
            var created=p with{Id=SketchEntityId.New(),Position=map.Apply(p.Position)};
            points=points.Add(created);copies[p.Id]=created.Id;
        }
        SketchEntityId Curve(SketchEntityId old){var id=SketchEntityId.New();copies[old]=id;return id;}
        var lines=s.Lines.AddRange(selected.Lines.Select(l=>new SketchLine(Curve(l.Id),copies[l.Start],copies[l.End],l.IsConstruction)));
        var circles=s.Circles.AddRange(selected.Circles.Select(c=>new SketchCircle(Curve(c.Id),copies[c.Center],c.Radius*map.Factor,c.IsConstruction)));
        var arcs=s.Arcs.AddRange(selected.Arcs.Select(a=>new SketchArc(Curve(a.Id),copies[a.Start],copies[a.Middle],copies[a.End],a.IsConstruction)));
        var beziers=s.Beziers.AddRange(selected.Beziers.Select(b=>new SketchBezier(Curve(b.Id),copies[b.Start],copies[b.Control],copies[b.End],b.IsConstruction)));
        var splines=s.Splines.AddRange(selected.Splines.Select(b=>b with{Id=Curve(b.Id),Controls=b.Controls.Select(c=>copies[c]).ToImmutableArray()}));
        var ellipses=s.Ellipses.AddRange(selected.Ellipses.Select(e=>new SketchEllipse(Curve(e.Id),Map(e.Geometry,map),e.IsConstruction)));
        var freeforms=s.Freeforms.AddRange(selected.Freeforms.Select(f=>new SketchFreeform(Curve(f.Id),Map(f.Geometry,map),f.IsConstruction)));
        // The copies of the ends of exact curves are free points of their own; relations to them are not carried.
        var exactEnds=SketchFixedCurveEndpoints.All(s).SelectMany(e=>new[]{e.Ends.Start,e.Ends.End}).ToHashSet();
        SketchEntityId R(SketchEntityId id)=>copies[id];
        var constraints=s.Constraints;
        foreach(var c in s.Constraints)
        {
            if(c is FixPointConstraint||!Inside(c,selected.Inside))continue;
            if(SketchConstraintEditing.Targets(c).Any(exactEnds.Contains)){dropped++;continue;}
            SketchConstraint? remapped=c switch
            {
                CoincidentConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                HorizontalConstraint x=>x with{Id=SketchConstraintId.New(),Line=R(x.Line)},
                VerticalConstraint x=>x with{Id=SketchConstraintId.New(),Line=R(x.Line)},
                DistanceConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                OffsetXConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                OffsetYConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                LengthConstraint x=>x with{Id=SketchConstraintId.New(),Line=R(x.Line)},
                ParallelConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                PerpendicularConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                EqualLengthConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                RadiusConstraint x=>x with{Id=SketchConstraintId.New(),Circle=R(x.Circle)},
                EqualRadiusConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                TangentConstraint x=>x with{Id=SketchConstraintId.New(),Line=R(x.Line),Circle=R(x.Circle)},
                AngleConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                MidpointConstraint x=>x with{Id=SketchConstraintId.New(),Point=R(x.Point),Line=R(x.Line)},
                PointOnCurveConstraint x=>x with{Id=SketchConstraintId.New(),Point=R(x.Point),Curve=R(x.Curve)},
                PointLineDistanceConstraint x=>x with{Id=SketchConstraintId.New(),Point=R(x.Point),Line=R(x.Line)},
                ConcentricConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                CollinearConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                EqualArcLengthConstraint x=>x with{Id=SketchConstraintId.New(),A=R(x.A),B=R(x.B)},
                EllipseAxisConstraint x=>x with{Id=SketchConstraintId.New(),Ellipse=R(x.Ellipse)},
                _=>null
            };
            if(remapped is not null&&Carry(remapped,map) is {} carried)constraints=constraints.Add(carried);else dropped++;
        }
        return (s with{Points=points,Lines=lines,Circles=circles,Arcs=arcs,Beziers=beziers,Splines=splines,Ellipses=ellipses,Freeforms=freeforms,Constraints=constraints},dropped);
    }
}
