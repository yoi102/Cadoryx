using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Editor.Sketches;

/// <summary>
/// The common sketch shapes of other CAD sketchers, built from lines and three-point arcs with the relations that keep
/// them their shape: centre and three-point rectangles, regular polygons, slots, centre-point and tangent arcs, and the
/// sketch-level mirror, pattern, split and concentric edits.
/// </summary>
public static class SketchShapes
{
    private static SketchPoint NewPoint(Point2d at)=>new(SketchEntityId.New(),at){Origin=SketchPointOrigin.CurveGenerated};
    private static SketchConstraintId C()=>SketchConstraintId.New();
    private static Point2d Add(Point2d a,double x,double y)=>new(a.X+x,a.Y+y);

    /// <summary>A rectangle from its centre to one corner, axis aligned like the corner rectangle.</summary>
    public static void AddCenterRectangle(this SketchDraft draft,Point2d center,Point2d corner,bool construction=false)
    {
        if(Math.Abs(corner.X-center.X)<1e-9||Math.Abs(corner.Y-center.Y)<1e-9)throw CadMessage.Failure("Commands.RectangleNeedsWidthHeight","A rectangle needs a width and a height.");
        draft.AddRectangle(new(2*center.X-corner.X,2*center.Y-corner.Y),corner,construction);
    }

    /// <summary>A rectangle at any angle: <paramref name="a"/>–<paramref name="b"/> is one side, <paramref name="c"/> sets the width.</summary>
    public static void AddThreePointRectangle(this SketchDraft draft,Point2d a,Point2d b,Point2d c,bool construction=false)=>draft.Change(s=>
    {
        double ux=b.X-a.X,uy=b.Y-a.Y,length=double.Hypot(ux,uy);
        if(length<1e-9)throw CadMessage.Failure("Commands.PickTwoDifferentPoints","Pick two different points for the first side.");
        double nx=-uy/length,ny=ux/length,width=(c.X-a.X)*nx+(c.Y-a.Y)*ny;
        if(Math.Abs(width)<1e-9)throw CadMessage.Failure("Commands.RectangleNeedsWidth","A rectangle needs a width.");
        var p=new[]{a,b,Add(b,nx*width,ny*width),Add(a,nx*width,ny*width)}.Select(NewPoint).ToImmutableArray();
        var l=Enumerable.Range(0,4).Select(i=>new SketchLine(SketchEntityId.New(),p[i].Id,p[(i+1)%4].Id,construction)).ToImmutableArray();
        return s with{Points=s.Points.AddRange(p),Lines=s.Lines.AddRange(l),Constraints=[..s.Constraints,
            new PerpendicularConstraint(C(),l[0].Id,l[1].Id),new ParallelConstraint(C(),l[0].Id,l[2].Id),new ParallelConstraint(C(),l[1].Id,l[3].Id)]};
    });

    /// <summary>A regular polygon with <paramref name="sides"/> equal sides; <paramref name="vertex"/> is one corner.</summary>
    public static void AddPolygon(this SketchDraft draft,Point2d center,Point2d vertex,int sides,bool construction=false)=>draft.Change(s=>
    {
        if(sides is <3 or >64)throw CadMessage.Failure("Commands.Polygon364Sides","A polygon has 3 to 64 sides.");
        double radius=double.Hypot(vertex.X-center.X,vertex.Y-center.Y);
        if(radius<1e-9)throw CadMessage.Failure("Commands.PickCornerAwayCentre","Pick a corner away from the centre.");
        double start=Math.Atan2(vertex.Y-center.Y,vertex.X-center.X);
        var p=Enumerable.Range(0,sides).Select(i=>NewPoint(new(center.X+radius*Math.Cos(start+2*Math.PI*i/sides),center.Y+radius*Math.Sin(start+2*Math.PI*i/sides)))).ToImmutableArray();
        var l=Enumerable.Range(0,sides).Select(i=>new SketchLine(SketchEntityId.New(),p[i].Id,p[(i+1)%sides].Id,construction)).ToImmutableArray();
        // n-1 equal sides and n-3 equal turns keep a closed polygon regular (the rest follow from closing it).
        var relations=Enumerable.Range(1,sides-1).Select(i=>(SketchConstraint)new EqualLengthConstraint(C(),l[0].Id,l[i].Id))
            .Concat(Enumerable.Range(1,sides-3).Select(i=>new AngleConstraint(C(),l[i-1].Id,l[i].Id,2*Math.PI/sides)));
        return s with{Points=s.Points.AddRange(p),Lines=s.Lines.AddRange(l),Constraints=s.Constraints.AddRange(relations)};
    });

    /// <summary>A straight slot between two arc centres, <paramref name="radius"/> wide on each side, with tangent ends.</summary>
    public static void AddSlot(this SketchDraft draft,Point2d first,Point2d second,double radius,bool construction=false)=>draft.Change(s=>
    {
        double ux=second.X-first.X,uy=second.Y-first.Y,length=double.Hypot(ux,uy);
        if(length<1e-9)throw CadMessage.Failure("Commands.PickTwoDifferentCentres","Pick two different centres for the slot.");
        if(!double.IsFinite(radius)||radius<=0)throw CadMessage.Failure("Commands.SlotNeedsPositiveWidth","The slot needs a positive width.");
        ux/=length;uy/=length;double nx=-uy*radius,ny=ux*radius;
        var p=new[]{Add(first,nx,ny),Add(second,nx,ny),Add(second,-nx,-ny),Add(first,-nx,-ny)}.Select(NewPoint).ToImmutableArray();
        var m=new[]{Add(second,ux*radius,uy*radius),Add(first,-ux*radius,-uy*radius)}.Select(NewPoint).ToImmutableArray();
        var top=new SketchLine(SketchEntityId.New(),p[0].Id,p[1].Id,construction);var bottom=new SketchLine(SketchEntityId.New(),p[2].Id,p[3].Id,construction);
        var right=new SketchArc(SketchEntityId.New(),p[1].Id,m[0].Id,p[2].Id,construction);var left=new SketchArc(SketchEntityId.New(),p[3].Id,m[1].Id,p[0].Id,construction);
        return s with{Points=s.Points.AddRange(p).AddRange(m),Lines=s.Lines.Add(top).Add(bottom),Arcs=s.Arcs.Add(right).Add(left),Constraints=[..s.Constraints,
            new ParallelConstraint(C(),top.Id,bottom.Id),new EqualLengthConstraint(C(),top.Id,bottom.Id),
            new EndpointTangentConstraint(C(),top.Id,right.Id,p[1].Id),new EndpointTangentConstraint(C(),right.Id,bottom.Id,p[2].Id),
            new EndpointTangentConstraint(C(),bottom.Id,left.Id,p[3].Id),new EndpointTangentConstraint(C(),left.Id,top.Id,p[0].Id)]};
    });

    /// <summary>
    /// An arc around <paramref name="center"/> from <paramref name="start"/> to the direction of <paramref name="end"/>,
    /// counter-clockwise, as the centre-point arc of other sketchers. The radius is the start's.
    /// </summary>
    public static void AddCenterArc(this SketchDraft draft,Point2d center,Point2d start,Point2d end,SketchEntityId? existingStart=null,bool construction=false)
    {
        double radius=double.Hypot(start.X-center.X,start.Y-center.Y);
        if(radius<1e-9)throw CadMessage.Failure("Commands.PickStartPointAway","Pick a start point away from the centre.");
        double a0=Math.Atan2(start.Y-center.Y,start.X-center.X),a1=Math.Atan2(end.Y-center.Y,end.X-center.X);
        double sweep=a1-a0;while(sweep<=1e-9)sweep+=2*Math.PI;
        if(sweep>=2*Math.PI-1e-6)throw CadMessage.Failure("Commands.PickEndPointDifferent","Pick an end point on a different direction from the start.");
        Point2d At(double angle)=>new(center.X+radius*Math.Cos(angle),center.Y+radius*Math.Sin(angle));
        draft.AddArc(start,At(a0+sweep/2),At(a0+sweep),existingStart,null,null,construction);
    }

    /// <summary>
    /// An arc leaving the end <paramref name="from"/> of <paramref name="curve"/> along its direction and ending at
    /// <paramref name="end"/>, with an endpoint tangency so it stays smooth.
    /// </summary>
    public static void AddTangentArc(this SketchDraft draft,SketchEntityId curve,SketchEntityId from,Point2d end,bool construction=false)
    {
        var s=draft.Value;
        var line=s.Lines.SingleOrDefault(l=>l.Id==curve&&(l.Start==from||l.End==from))??throw CadMessage.Failure("Commands.StartTangentArcEnd","Start a tangent arc at the end of a line.");
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        var start=P(from);var other=P(line.Start==from?line.End:line.Start);
        double tx=start.X-other.X,ty=start.Y-other.Y,tl=double.Hypot(tx,ty);tx/=tl;ty/=tl;
        // Centre on the normal at the start, equally far from start and end.
        double nx=-ty,ny=tx,dx=end.X-start.X,dy=end.Y-start.Y,denominator=2*(dx*nx+dy*ny);
        if(Math.Abs(denominator)<1e-9)throw CadMessage.Failure("Commands.EndOnLineDirection","The end lies on the line's direction; use a line instead.");
        double k=(dx*dx+dy*dy)/denominator;var center=new Point2d(start.X+nx*k,start.Y+ny*k);
        double radius=Math.Abs(k),a0=Math.Atan2(start.Y-center.Y,start.X-center.X),a1=Math.Atan2(end.Y-center.Y,end.X-center.X);
        // Turn the way the tangent points: counter-clockwise when the centre is on the left.
        bool ccw=k>0;double sweep=ccw?a1-a0:a0-a1;while(sweep<=1e-9)sweep+=2*Math.PI;
        double mid=a0+(ccw?sweep:-sweep)/2;var middle=new Point2d(center.X+radius*Math.Cos(mid),center.Y+radius*Math.Sin(mid));
        draft.AddArc(start,middle,end,from,null,null,construction);
        var arc=draft.Value.Arcs[^1];
        draft.Change(x=>x with{Constraints=x.Constraints.Add(new EndpointTangentConstraint(C(),curve,arc.Id,from))});
    }

    /// <summary>Mirror copies of the selected lines, circles and arcs across <paramref name="axis"/>, kept symmetric.</summary>
    public static void Mirror(this SketchDraft draft,IEnumerable<SketchEntityId> entities,SketchEntityId axis)=>draft.Change(s=>
    {
        var mirror=s.Lines.SingleOrDefault(l=>l.Id==axis)??throw CadMessage.Failure("Commands.PickLineMirrorAcross","Pick a line to mirror across.");
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        var a=P(mirror.Start);var b=P(mirror.End);double ux=b.X-a.X,uy=b.Y-a.Y,l2=ux*ux+uy*uy;
        Point2d Reflect(Point2d q){double t=((q.X-a.X)*ux+(q.Y-a.Y)*uy)/l2;var f=new Point2d(a.X+ux*t,a.Y+uy*t);return new(2*f.X-q.X,2*f.Y-q.Y);}
        var copies=new Dictionary<SketchEntityId,SketchEntityId>();var points=s.Points;var constraints=s.Constraints;
        SketchEntityId Copy(SketchEntityId point)
        {
            if(point==mirror.Start||point==mirror.End)return point;
            if(copies.TryGetValue(point,out var copy))return copy;
            var created=NewPoint(Reflect(P(point)));points=points.Add(created);copies[point]=created.Id;
            constraints=constraints.Add(new SymmetryConstraint(C(),point,created.Id,axis));
            return created.Id;
        }
        var ids=entities.Where(id=>id!=axis).ToHashSet();
        var lines=s.Lines.Where(l=>ids.Contains(l.Id)).Select(l=>new SketchLine(SketchEntityId.New(),Copy(l.End),Copy(l.Start),l.IsConstruction)).ToArray();
        var circles=s.Circles.Where(c=>ids.Contains(c.Id)).Select(c=>(c,copy:new SketchCircle(SketchEntityId.New(),Copy(c.Center),c.Radius,c.IsConstruction))).ToArray();
        var arcs=s.Arcs.Where(c=>ids.Contains(c.Id)).Select(c=>new SketchArc(SketchEntityId.New(),Copy(c.End),Copy(c.Middle),Copy(c.Start),c.IsConstruction)).ToArray();
        if(lines.Length+circles.Length+arcs.Length==0)throw CadMessage.Failure("Commands.SelectLinesCirclesArcs","Select the lines, circles or arcs to mirror, then the mirror line.");
        constraints=constraints.AddRange(circles.Select(x=>(SketchConstraint)new EqualRadiusConstraint(C(),x.c.Id,x.copy.Id)));
        return s with{Points=points,Lines=s.Lines.AddRange(lines),Circles=s.Circles.AddRange(circles.Select(x=>x.copy)),Arcs=s.Arcs.AddRange(arcs),Constraints=constraints};
    });

    /// <summary>
    /// Copies of the selected lines, circles and arcs: <paramref name="count"/> in all (the original included), either
    /// in a row (<paramref name="step"/> apart) or around <paramref name="center"/> (<paramref name="angle"/> apart).
    /// </summary>
    public static void Pattern(this SketchDraft draft,IEnumerable<SketchEntityId> entities,int count,Point2d? step,Point2d? center,double angle)=>draft.Change(s=>
    {
        if(count is <2 or >256)throw CadMessage.Failure("Commands.SketchPattern2256","A sketch pattern has 2 to 256 copies.");
        if(step is null==center is null)throw CadMessage.Failure("Commands.ChooseLinearStepCircular","Choose a linear step or a circular centre.");
        var ids=entities.ToHashSet();
        var lines=s.Lines.Where(l=>ids.Contains(l.Id)).ToArray();var circles=s.Circles.Where(c=>ids.Contains(c.Id)).ToArray();var arcs=s.Arcs.Where(a=>ids.Contains(a.Id)).ToArray();
        if(lines.Length+circles.Length+arcs.Length==0)throw CadMessage.Failure("Commands.SelectLinesCirclesArcsPattern","Select the lines, circles or arcs to pattern.");
        var points=s.Points;var newLines=s.Lines;var newCircles=s.Circles;var newArcs=s.Arcs;var constraints=s.Constraints;
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        for(int i=1;i<count;i++)
        {
            Point2d Move(Point2d q)
            {
                if(step is {} d)return new(q.X+d.X*i,q.Y+d.Y*i);
                var c=center!.Value;double t=angle*i,x=q.X-c.X,y=q.Y-c.Y;
                return new(c.X+x*Math.Cos(t)-y*Math.Sin(t),c.Y+x*Math.Sin(t)+y*Math.Cos(t));
            }
            var copies=new Dictionary<SketchEntityId,SketchEntityId>();
            SketchEntityId Copy(SketchEntityId point)
            {
                if(copies.TryGetValue(point,out var copy))return copy;
                var created=NewPoint(Move(P(point)));points=points.Add(created);return copies[point]=created.Id;
            }
            foreach(var l in lines)
            {
                var copy=new SketchLine(SketchEntityId.New(),Copy(l.Start),Copy(l.End),l.IsConstruction);newLines=newLines.Add(copy);
                constraints=constraints.Add(new EqualLengthConstraint(C(),l.Id,copy.Id));
            }
            foreach(var c in circles)
            {
                var copy=new SketchCircle(SketchEntityId.New(),Copy(c.Center),c.Radius,c.IsConstruction);newCircles=newCircles.Add(copy);
                constraints=constraints.Add(new EqualRadiusConstraint(C(),c.Id,copy.Id));
            }
            foreach(var a in arcs)newArcs=newArcs.Add(new SketchArc(SketchEntityId.New(),Copy(a.Start),Copy(a.Middle),Copy(a.End),a.IsConstruction));
        }
        return s with{Points=points,Lines=newLines,Circles=newCircles,Arcs=newArcs,Constraints=constraints};
    });

    /// <summary>Splits a line at the point nearest <paramref name="at"/> into two lines that share the new point.</summary>
    public static void SplitLine(this SketchDraft draft,SketchEntityId id,Point2d at)=>draft.Change(s=>
    {
        var line=s.Lines.SingleOrDefault(l=>l.Id==id)??throw CadMessage.Failure("Commands.PickLineSplit","Pick a line to split.");
        if(s.Constraints.Any(c=>SketchConstraintEditing.Targets(c).Contains(id)))
            throw CadMessage.Failure("Commands.RemoveLineRelationsBeforeSplit","Remove the line's own relations and dimensions before splitting it.");
        Point2d P(SketchEntityId p)=>s.Points.Single(x=>x.Id==p).Position;
        var a=P(line.Start);var b=P(line.End);double ux=b.X-a.X,uy=b.Y-a.Y;
        double t=((at.X-a.X)*ux+(at.Y-a.Y)*uy)/(ux*ux+uy*uy);
        if(t is <=1e-6 or >=1-1e-6)throw CadMessage.Failure("Commands.PickPointInsideLine","Pick a point inside the line to split it.");
        var middle=NewPoint(new(a.X+ux*t,a.Y+uy*t));
        var first=line with{End=middle.Id};var second=new SketchLine(SketchEntityId.New(),middle.Id,line.End,line.IsConstruction);
        return s with{Points=s.Points.Add(middle),Lines=s.Lines.Replace(line,first).Add(second),
            Constraints=s.Constraints.Add(new ParallelConstraint(C(),first.Id,second.Id))};
    });

    /// <summary>Concentric: two circles share one centre (the second's centre moves onto the first's).</summary>
    public static void MakeConcentric(this SketchDraft draft,SketchEntityId first,SketchEntityId second)=>draft.Change(s=>
    {
        var a=s.Circles.SingleOrDefault(c=>c.Id==first);var b=s.Circles.SingleOrDefault(c=>c.Id==second);
        if(a is null||b is null||a.Id==b.Id)throw CadMessage.Failure("Commands.ConcentricNeedsTwoCircles","Concentric needs two circles.");
        return s with{Constraints=s.Constraints.Add(new CoincidentConstraint(C(),a.Center,b.Center))};
    });

    /// <summary>The centre and radius of the circle through three points; refused for points that coincide or lie on one line.</summary>
    public static (Point2d Center,double Radius) CircleThrough(Point2d a,Point2d b,Point2d c)
    {
        CadGuard.Finite(a.X,a.Y,b.X,b.Y,c.X,c.Y);
        double bx=b.X-a.X,by=b.Y-a.Y,cx=c.X-a.X,cy=c.Y-a.Y,d=2*(bx*cy-by*cx);
        double size=Math.Max(double.Hypot(bx,by),double.Hypot(cx,cy));
        if(size<=1e-7||Math.Abs(d)<=1e-9*size*size)
            throw CadMessage.Failure("Commands.ThreePointCircleNeedsDistinct","A circle through three points needs three different points that are not on one line.");
        double ux=((bx*bx+by*by)*cy-(cx*cx+cy*cy)*by)/d,uy=((cx*cx+cy*cy)*bx-(bx*bx+by*by)*cx)/d;
        return (new(a.X+ux,a.Y+uy),double.Hypot(ux,uy));
    }

    /// <summary>
    /// A circle through three clicked points (the 3-point circle of other sketchers, 2026-12-08). A click that landed on an existing
    /// point (<paramref name="snapped"/>) keeps that point on the circle.
    /// </summary>
    public static void AddThreePointCircle(this SketchDraft draft,Point2d a,Point2d b,Point2d c,IReadOnlyList<SketchEntityId?>? snapped=null,bool construction=false)
    {
        var (center,radius)=CircleThrough(a,b,c);
        draft.Change(s=>
        {
            var centre=NewPoint(center);var circle=SketchEntityId.New();
            var constraints=s.Constraints.Add(new RadiusConstraint(C(),circle,radius));
            foreach(var point in (snapped??[]).OfType<SketchEntityId>().Distinct().Where(p=>s.Points.Any(x=>x.Id==p)))
                constraints=constraints.Add(new PointOnCurveConstraint(C(),point,circle));
            return s with{Points=s.Points.Add(centre),Circles=s.Circles.Add(new(circle,centre.Id,radius,construction)),Constraints=constraints};
        });
    }

    /// <summary>
    /// The ellipse with its centre at <paramref name="center"/>, one axis ending at <paramref name="axisEnd"/> and the other reaching
    /// as far as <paramref name="side"/> lies from the first axis (the centre ellipse of other sketchers).
    /// </summary>
    public static SketchEllipseGeometry CenterEllipse(Point2d center,Point2d axisEnd,Point2d side)
    {
        CadGuard.Finite(center.X,center.Y,axisEnd.X,axisEnd.Y,side.X,side.Y);
        double ux=axisEnd.X-center.X,uy=axisEnd.Y-center.Y,a=double.Hypot(ux,uy);
        if(a<=1e-7)throw CadMessage.Failure("Commands.EllipseAxisAwayFromCentre","Pick the end of the first axis away from the centre.");
        double nx=-uy/a,ny=ux/a,b=Math.Abs((side.X-center.X)*nx+(side.Y-center.Y)*ny);
        if(b<=1e-7)throw CadMessage.Failure("Commands.EllipseSideOffAxis","Pick the third point beside the first axis, not on it.");
        var geometry=new SketchEllipseGeometry(center,new(ux,uy),new(nx*b,ny*b),0,Math.Tau);geometry.Validate();
        return geometry;
    }
    /// <summary>A whole ellipse drawn by its centre, the end of one axis and a point the other axis reaches.</summary>
    public static void AddCenterEllipse(this SketchDraft draft,Point2d center,Point2d axisEnd,Point2d side,bool construction=false)=>
        draft.AddEllipse(CenterEllipse(center,axisEnd,side),construction);
}
