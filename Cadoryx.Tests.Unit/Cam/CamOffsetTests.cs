using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Cam;
using Cadoryx.Kernel.Abstractions;
using Xunit;

namespace Cadoryx.Tests.Cam;

/// <summary>Offsets of line/arc regions against analytic values and against an independent point-by-point test.</summary>
public sealed class CamOffsetTests
{
    internal static ImmutableArray<CamSegment> Polygon(params (double X,double Y)[] p)=>[..p.Select((a,i)=>new CamSegment(new(a.X,a.Y),new(p[(i+1)%p.Length].X,p[(i+1)%p.Length].Y)))];
    internal static ImmutableArray<CamSegment> Rectangle(double x,double y,double w,double h)=>Polygon((x,y),(x+w,y),(x+w,y+h),(x,y+h));
    internal static ImmutableArray<CamSegment> Circle(double x,double y,double r,bool ccw=true)=>[new(new(x+r,y),new(x+r,y),new(x,y),ccw?Math.Tau:-Math.Tau)];
    /// <summary>A slot of length l between the centres and half width r, counterclockwise.</summary>
    internal static ImmutableArray<CamSegment> Slot(double l,double r)=>[new(new(0,-r),new(l,-r)),new(new(l,-r),new(l,r),new(l,0),Math.PI),new(new(l,r),new(0,r)),new(new(0,r),new(0,-r),new(0,0),Math.PI)];

    /// <summary>Winding number by summed angles; only used away from the boundary.</summary>
    private static bool Inside(IEnumerable<ImmutableArray<CamSegment>> loops,Point2d p)
    {
        double turn=0;
        foreach(var s in loops.SelectMany(l=>l))
        {
            int n=s.IsArc?64:1;
            for(int i=0;i<n;i++)
            {
                var a=s.At((double)i/n);var b=s.At((i+1d)/n);
                turn+=Math.Atan2((a.X-p.X)*(b.Y-p.Y)-(a.Y-p.Y)*(b.X-p.X),(a.X-p.X)*(b.X-p.X)+(a.Y-p.Y)*(b.Y-p.Y));
            }
        }
        return turn>Math.PI;
    }
    private static double Nearest(IEnumerable<ImmutableArray<CamSegment>> loops,Point2d p)=>loops.SelectMany(l=>l).Min(s=>CamGeometry.Project(s,p).Distance);
    /// <summary>A point belongs to the offset exactly when it is inside the region and at least the distance away from its boundary.</summary>
    private static void SamePoints(ImmutableArray<CamSegment>[] region,IReadOnlyList<ImmutableArray<CamSegment>> offset,double d,Random random,int count=400)
    {
        var boxes=region.SelectMany(l=>l).Select(CamGeometry.Bounds).ToArray();
        double x0=boxes.Min(b=>b.MinX),x1=boxes.Max(b=>b.MaxX),y0=boxes.Min(b=>b.MinY),y1=boxes.Max(b=>b.MaxY);
        for(int i=0;i<count;i++)
        {
            var p=new Point2d(x0+(x1-x0)*random.NextDouble(),y0+(y1-y0)*random.NextDouble());double near=Nearest(region,p);
            // The sampled arcs of the winding test are off by r(1-cos(pi/64)).
            if(Math.Abs(near-d)<.03||near<.03)continue;
            Assert.Equal(Inside(region,p)&&near>d,Inside(offset,p));
        }
    }

    [Fact]
    public void ARectangleShrinksExactlyAndVanishes()
    {
        var loops=CamOffset.Inward([Rectangle(0,0,40,30)],5);var loop=Assert.Single(loops);
        Assert.Equal(4,loop.Length);Assert.Equal(30*20,CamGeometry.Area(loop),9);Assert.Equal(100,CamOffset.Length(loop),9);
        Assert.Empty(CamOffset.Inward([Rectangle(0,0,40,30)],15.001));Assert.Empty(CamOffset.Inward([Rectangle(0,0,40,30)],50));
        // Exactly as wide as the tool: the offset is a line without area.
        Assert.Empty(CamOffset.Inward([Rectangle(0,0,40,30)],15));
    }

    [Fact]
    public void OutsideARectangleTheCornersAreArcs()
    {
        var loop=Assert.Single(CamOffset.Inward([CamOffset.Reversed(Rectangle(0,0,40,30))],5));
        Assert.Equal(8,loop.Length);Assert.Equal(2*70+Math.Tau*5,CamOffset.Length(loop),9);
        Assert.Equal(-(40*30+2*70*5+Math.PI*25),CamGeometry.Area(loop),8);
        Assert.All(loop.Where(s=>s.IsArc),s=>{Assert.Equal(5,s.Radius,12);Assert.Equal(-Math.PI/2,s.Sweep,12);});
    }

    [Fact]
    public void CirclesAndSlotsStayArcs()
    {
        var circle=Assert.Single(CamOffset.Inward([Circle(3,4,10)],4));Assert.Equal(6,Assert.Single(circle).Radius,12);Assert.Equal(Math.PI*36,CamGeometry.Area(circle),9);
        Assert.Empty(CamOffset.Inward([Circle(3,4,10)],10));Assert.Empty(CamOffset.Inward([Circle(3,4,10)],12));
        var outside=Assert.Single(CamOffset.Inward([Circle(3,4,10,false)],4));Assert.Equal(14,Assert.Single(outside).Radius,12);
        var slot=Assert.Single(CamOffset.Inward([Slot(30,8)],3));Assert.Equal(4,slot.Length);Assert.Equal(2*30*5+Math.PI*25,CamGeometry.Area(slot),9);Assert.Equal(60+Math.Tau*5,CamOffset.Length(slot),9);
        Assert.Empty(CamOffset.Inward([Slot(30,8)],8));
    }

    [Fact]
    public void ANarrowPlaceSplitsTheRegionAndIslandsJoinTheWall()
    {
        // Two 20 x 20 rooms joined by a corridor 6 wide: a distance of 4 splits it, 2 does not.
        var dumbbell=Polygon((0,0),(20,0),(20,7),(40,7),(40,0),(60,0),(60,20),(40,20),(40,13),(20,13),(20,20),(0,20));
        Assert.Single(CamOffset.Inward([dumbbell],2));
        var rooms=CamOffset.Inward([dumbbell],4);Assert.Equal(2,rooms.Length);
        // The corner of a room next to the corridor is rounded off by the reflex corners: 12 x 12 without the arcs' bites is analytic by the point test below.
        SamePoints([dumbbell],rooms,4,new(1));
        // A round island: the region is a ring, until the distance reaches half the gap.
        var region=new[]{Rectangle(0,0,40,40),Circle(20,20,8,false)};
        var ring=CamOffset.Inward(region,3);Assert.Equal(2,ring.Length);Assert.Equal(34*34-Math.PI*121,CamOffset.Area(ring),8);
        var corners=CamOffset.Inward(region,7);Assert.Equal(4,corners.Length);SamePoints(region,corners,7,new(2));
        Assert.Empty(CamOffset.Inward(region,13));
    }

    [Fact]
    public void RandomPolygonsAgreeWithTheDefinition()
    {
        var random=new Random(20261125);int vanished=0,split=0;
        for(int round=0;round<120;round++)
        {
            // Star-shaped polygons with strong concave corners, some with a round island.
            int n=random.Next(3,14);var angles=Enumerable.Range(0,n).Select(i=>(i+.8*random.NextDouble())*Math.Tau/n).ToArray();
            var loop=Polygon([..angles.Select(a=>{double r=15+35*random.NextDouble();return(r*Math.Cos(a),r*Math.Sin(a));})]);
            var region=round%3==0&&Nearest([loop],new(0,0))>7?new[]{loop,Circle(0,0,5,false)}:[loop];
            double d=.5+22*random.NextDouble();
            var offset=CamOffset.Inward(region,d);
            if(offset.IsEmpty)vanished++;else if(offset.Length>region.Length)split++;
            SamePoints(region,offset,d,random,150);
            Assert.All(offset.SelectMany(l=>l),s=>{foreach(double t in new[]{.0,.3,.6})Assert.Equal(d,Nearest(region,s.At(t)),5);});
        }
        Assert.True(vanished>0&&split>0,$"{vanished} {split}");
    }

    [Fact]
    public void RoundedPolygonsAgreeWithTheDefinition()
    {
        // Lines joined tangentially by arcs of both directions: a U-shaped band 10 wide.
        ImmutableArray<CamSegment> band=[new(new(0,0),new(30,0)),new(new(30,0),new(30,30),new(30,15),Math.PI),new(new(30,30),new(0,30)),new(new(0,30),new(0,20)),new(new(0,20),new(30,20)),
            new(new(30,20),new(30,10),new(30,15),-Math.PI),new(new(30,10),new(0,10)),new(new(0,10),new(0,0))];
        foreach(double d in new[]{1,2,3.5,4.5,4.9})
        {
            var offset=CamOffset.Inward([band],d);Assert.NotEmpty(offset);SamePoints([band],offset,d,new(3));
        }
        Assert.Empty(CamOffset.Inward([band],5.2));
    }

    [Fact]
    public void BadInputIsRefused()
    {
        Assert.Throws<CadValidationException>(()=>CamOffset.Inward([Rectangle(0,0,10,10)],double.NaN));
        Assert.Throws<CadValidationException>(()=>CamOffset.Inward([Rectangle(0,0,10,10)],-1));
        Assert.Throws<CadValidationException>(()=>CamOffset.Inward([[new(new(0,0),new(1,0)),new(new(1,0),new(1,1))]],.1));
        // A line out and back has no inside.
        Assert.Throws<CadValidationException>(()=>CamOffset.Inward([Polygon((0,0),(10,0),(10,10),(10,0.0000001))],1));
    }

    [Fact]
    public void SegmentDistancesAreClosedForm()
    {
        var line=new CamSegment(new(0,0),new(10,0));var arc=new CamSegment(new(5,3),new(5,13),new(5,8),Math.PI);
        Assert.Equal(3,CamGeometry.Distance(line,arc),12);Assert.Equal(0,CamGeometry.Distance(line,new CamSegment(new(3,-1),new(3,1))),12);
        Assert.Equal(4,CamGeometry.Distance(new CamSegment(new(-1,0),new(1,0),new(0,0),-Math.PI),new CamSegment(new(5,-5),new(5,5))),12);
        var random=new Random(7);
        for(int i=0;i<300;i++)
        {
            CamSegment Make()
            {
                Point2d P()=>new(random.NextDouble()*20-10,random.NextDouble()*20-10);
                if(random.Next(2)==0)return new(P(),P());
                var c=P();double r=1+random.NextDouble()*8,a=random.NextDouble()*7,w=(random.NextDouble()*2-1)*6;Point2d Q(double t)=>new(c.X+r*Math.Cos(t),c.Y+r*Math.Sin(t));
                return new(Q(a),Q(a+w),c,w);
            }
            var s=Make();var t=Make();double sampled=double.PositiveInfinity;
            for(int k=0;k<=2000;k++)sampled=Math.Min(sampled,CamGeometry.Project(t,s.At(k/2000d)).Distance);
            double exact=CamGeometry.Distance(s,t);Assert.True(exact<=sampled+1e-9&&exact>=sampled-s.Length/2000,$"{exact} {sampled}");
        }
    }
}
