using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Editor.Cam;

/// <summary>
/// The region on the left of closed line/arc loops, shrunk by a distance. Every piece of the result is a line or an arc lying exactly at the distance from the boundary:
/// all single offsets (and the arcs around convex corners) are cut at their crossings and a piece stays when its nearest boundary point is no closer than the distance.
/// Splitting, vanishing and merging need no special cases. Anything that does not close again is refused.
/// </summary>
public static class CamOffset
{
    /// <summary>How far a kept piece may come closer than the distance (mm), and how far loose ends may be apart.</summary>
    public const double Tolerance=1e-6,Snap=5e-6;
    public const int MaxPieces=20_000;

    public static ImmutableArray<ImmutableArray<CamSegment>> Inward(IReadOnlyList<ImmutableArray<CamSegment>> boundary,double distance,CancellationToken token=default)
    {
        CadGuard.Finite(distance);
        if(distance<0)throw CadMessage.Failure("Commands.OffsetDistanceNegative","An offset distance cannot be negative.");
        foreach(var loop in boundary)RequireClosed(loop);
        if(distance==0)return [..boundary];
        var source=boundary.SelectMany(l=>l).ToArray();
        if(source.Length>MaxPieces)throw CadMessage.Failure("Commands.BoundaryPiecesUseLarger",$"The boundary has more than {MaxPieces} pieces; use a larger chord tolerance.",MaxPieces);
        var raw=new List<CamSegment>();
        foreach(var loop in boundary)
            for(int i=0;i<loop.Length;i++)
            {
                if(Parallel(loop[i],distance) is {} shifted)raw.Add(shifted);
                if(Corner(loop[i],loop[(i+1)%loop.Length],distance) is {} corner)raw.Add(corner);
            }
        var index=new CamSegmentIndex(source,Math.Max(distance,1));
        var kept=new List<CamSegment>();
        foreach(var piece in Cut(raw,token))
        {
            token.ThrowIfCancellationRequested();
            if(piece.Length<1e-7||index.Nearest(piece.At(.5),distance)<distance-Tolerance)continue;
            kept.Add(piece);
        }
        RemoveCoincident(kept);
        var loops=Chain(kept);
        foreach(var piece in loops.SelectMany(l=>l))
            foreach(double t in new[]{0,.1,.3,.7,.9})
                if(index.Nearest(piece.At(t),distance)<distance-Snap*2)throw CadMessage.Failure("Commands.OffsetBoundaryCouldConfirmed","The offset of this boundary could not be confirmed (a piece comes too close to it).");
        return loops;
    }

    public static void RequireClosed(ImmutableArray<CamSegment> loop)
    {
        if(loop.IsDefaultOrEmpty)throw CadMessage.Failure("Commands.BoundaryLoopEmpty","A boundary loop is empty.");
        for(int i=0;i<loop.Length;i++)
            if(loop[i].Length<=1e-9||CamGeometry.Distance(loop[i].End,loop[(i+1)%loop.Length].Start)>1e-6)throw CadMessage.Failure("Commands.BoundaryLoopClosed","A boundary loop is not closed.");
    }
    public static ImmutableArray<CamSegment> Reversed(ImmutableArray<CamSegment> loop)=>[..loop.Reverse().Select(s=>s.Reversed())];
    public static double Length(IEnumerable<CamSegment> loop)=>loop.Sum(s=>s.Length);
    public static double Area(IEnumerable<ImmutableArray<CamSegment>> loops)=>loops.Sum(l=>CamGeometry.Area(l));

    /// <summary>The same loop beginning at its point nearest to the given one.</summary>
    public static ImmutableArray<CamSegment> StartNear(ImmutableArray<CamSegment> loop,Point2d point)
    {
        int best=0;double parameter=0,distance=double.PositiveInfinity;
        for(int i=0;i<loop.Length;i++)
        {
            var (t,d)=CamGeometry.Project(loop[i],point);
            if(d<distance-1e-12){best=i;parameter=t;distance=d;}
        }
        return StartAt(loop,best,parameter);
    }
    public static ImmutableArray<CamSegment> StartAt(ImmutableArray<CamSegment> loop,int index,double t)
    {
        double length=loop[index].Length;
        if(t*length<1e-6)return [..loop.Skip(index),..loop.Take(index)];
        if((1-t)*length<1e-6)return [..loop.Skip(index+1),..loop.Take(index+1)];
        return [loop[index].Part(t,1),..loop.Skip(index+1),..loop.Take(index),loop[index].Part(0,t)];
    }

    private static CamSegment? Parallel(CamSegment s,double d)
    {
        var a=s.Tangent(0);var b=s.Tangent(1);
        if(s.IsArc)
        {
            // The centre of a counterclockwise arc is on the left: the radius shrinks, and nothing is left beyond the centre.
            double r=s.Radius-Math.Sign(s.Sweep)*d;
            if(r<=Tolerance)return null;
        }
        return s with{Start=new(s.Start.X-a.Y*d,s.Start.Y+a.X*d),End=new(s.End.X-b.Y*d,s.End.Y+b.X*d)};
    }
    private static CamSegment? Corner(CamSegment first,CamSegment second,double d)
    {
        var a=first.Tangent(1);var b=second.Tangent(0);double cross=a.X*b.Y-a.Y*b.X,dot=a.X*b.X+a.Y*b.Y,angle=Math.Atan2(Math.Abs(cross),dot);
        if(Math.PI-angle<1e-5)throw CadMessage.Failure("Commands.BoundaryTurnsBackItself","The boundary turns back on itself at a point; such cusps cannot be offset.");
        if(cross>=0||angle*d<1e-9)return null;
        var v=second.Start;
        return new(new(v.X-a.Y*d,v.Y+a.X*d),new(v.X-b.Y*d,v.Y+b.X*d),v,-angle);
    }

    private static IEnumerable<CamSegment> Cut(List<CamSegment> raw,CancellationToken token)
    {
        var bounds=raw.Select(CamGeometry.Bounds).ToArray();var order=Enumerable.Range(0,raw.Count).OrderBy(i=>bounds[i].MinX).ToArray();
        var cuts=new List<double>[raw.Count];for(int i=0;i<raw.Count;i++)cuts[i]=[];
        var active=new List<int>();
        foreach(int i in order)
        {
            token.ThrowIfCancellationRequested();
            active.RemoveAll(k=>bounds[k].MaxX<bounds[i].MinX-Tolerance);
            foreach(int k in active)
            {
                if(bounds[k].MinY>bounds[i].MaxY+Tolerance||bounds[k].MaxY<bounds[i].MinY-Tolerance)continue;
                foreach(var (a,b) in CamGeometry.Intersections(raw[i],raw[k],Tolerance)){cuts[i].Add(a);cuts[k].Add(b);}
            }
            active.Add(i);
        }
        for(int i=0;i<raw.Count;i++)
        {
            double length=raw[i].Length,last=0;
            foreach(double t in cuts[i].Order())
            {
                if((t-last)*length<1e-7||(1-t)*length<1e-7)continue;
                yield return raw[i].Part(last,t);last=t;
            }
            yield return last==0?raw[i]:raw[i].Part(last,1);
        }
    }

    /// <summary>Two opposite pieces on the same place enclose nothing; of two equal pieces one is enough.</summary>
    private static void RemoveCoincident(List<CamSegment> pieces)
    {
        var dead=new bool[pieces.Count];
        var byMiddle=new Dictionary<(long,long),List<int>>();
        static (long,long) Key(Point2d p)=>((long)Math.Round(p.X/1e-4),(long)Math.Round(p.Y/1e-4));
        for(int i=0;i<pieces.Count;i++)
        {
            var m=pieces[i].At(.5);var key=Key(m);
            for(int x=-1;x<=1&&!dead[i];x++)for(int y=-1;y<=1&&!dead[i];y++)
                if(byMiddle.TryGetValue((key.Item1+x,key.Item2+y),out var near))
                    foreach(int k in near)
                    {
                        if(dead[k]||CamGeometry.Distance(pieces[k].At(.5),m)>Snap)continue;
                        if(CamGeometry.Distance(pieces[k].Start,pieces[i].End)<Snap&&CamGeometry.Distance(pieces[k].End,pieces[i].Start)<Snap){dead[i]=dead[k]=true;break;}
                        if(CamGeometry.Distance(pieces[k].Start,pieces[i].Start)<Snap&&CamGeometry.Distance(pieces[k].End,pieces[i].End)<Snap){dead[i]=true;break;}
                    }
            if(dead[i])continue;
            if(!byMiddle.TryGetValue(key,out var list))byMiddle[key]=list=[];
            list.Add(i);
        }
        for(int i=pieces.Count-1;i>=0;i--)if(dead[i])pieces.RemoveAt(i);
    }

    private static ImmutableArray<ImmutableArray<CamSegment>> Chain(List<CamSegment> pieces)
    {
        var starts=new Dictionary<(long,long),List<int>>();
        static (long,long) Key(Point2d p)=>((long)Math.Floor(p.X/1e-4),(long)Math.Floor(p.Y/1e-4));
        for(int i=0;i<pieces.Count;i++)
        {
            if(!starts.TryGetValue(Key(pieces[i].Start),out var list))starts[Key(pieces[i].Start)]=list=[];
            list.Add(i);
        }
        var used=new bool[pieces.Count];var result=ImmutableArray.CreateBuilder<ImmutableArray<CamSegment>>();
        for(int first=0;first<pieces.Count;first++)
        {
            if(used[first])continue;
            var loop=new List<CamSegment>();int current=first;
            while(true)
            {
                used[current]=true;loop.Add(pieces[current]);
                var end=pieces[current].End;var key=Key(end);int next=-1;double turn=double.NegativeInfinity;var travel=pieces[current].Tangent(1);
                for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    if(starts.TryGetValue((key.Item1+x,key.Item2+y),out var near))
                        foreach(int k in near)
                        {
                            if(used[k]&&k!=first||CamGeometry.Distance(pieces[k].Start,end)>Snap)continue;
                            // At a pinch the sharpest left turn keeps the parts apart.
                            var t=pieces[k].Tangent(0);double angle=Math.Atan2(travel.X*t.Y-travel.Y*t.X,travel.X*t.X+travel.Y*t.Y);
                            if(angle>turn){turn=angle;next=k;}
                        }
                if(next<0)throw CadMessage.Failure("Commands.OffsetBoundaryCloseMachined","The offset of this boundary does not close; it cannot be machined with this tool size.");
                if(next==first)break;
                current=next;
            }
            var merged=Merge(loop);double length=Length(merged);
            if(length>1e-4&&Math.Abs(CamGeometry.Area(merged))>Snap*length)result.Add(merged);
        }
        return result.ToImmutable();
    }

    /// <summary>Joins pieces that were only cut for the comparison, and closes the rounding gaps between neighbours.</summary>
    private static ImmutableArray<CamSegment> Merge(List<CamSegment> loop)
    {
        static bool Join(CamSegment a,CamSegment b,out CamSegment joined)
        {
            joined=default;
            if(a.IsArc!=b.IsArc)return false;
            if(a.IsArc)
            {
                if(Math.Sign(a.Sweep)!=Math.Sign(b.Sweep)||CamGeometry.Distance(a.Center,b.Center)>1e-9||Math.Abs(a.Radius-b.Radius)>1e-7||Math.Abs(a.Sweep+b.Sweep)>Math.Tau+1e-9)return false;
                joined=new(a.Start,b.End,a.Center,a.Sweep+b.Sweep);return true;
            }
            var s=a.Tangent(0);var t=b.Tangent(0);
            if(Math.Abs(s.X*t.Y-s.Y*t.X)*Math.Min(a.Length,b.Length)>1e-9||s.X*t.X+s.Y*t.Y<=0)return false;
            joined=new(a.Start,b.End);return true;
        }
        var result=new List<CamSegment>();
        foreach(var piece in loop)
            if(result.Count>0&&Join(result[^1],piece,out var joined))result[^1]=joined;else result.Add(piece);
        if(result.Count>1&&Join(result[^1],result[0],out var around)){result[0]=around;result.RemoveAt(result.Count-1);}
        for(int i=0;i<result.Count;i++)
        {
            var next=result[(i+1)%result.Count];
            if(result.Count>1&&next.Start!=result[i].End)result[i]=result[i] with{End=next.Start};
        }
        if(result.Count==1&&result[0].Start!=result[0].End)result[0]=result[0] with{End=result[0].Start};
        return [..result];
    }
}

/// <summary>Uniform grid over segments for nearest-distance queries up to a limit.</summary>
internal sealed class CamSegmentIndex
{
    private readonly CamSegment[] segments;private readonly double cell;private readonly Dictionary<(int,int),List<int>> cells=[];
    public CamSegmentIndex(CamSegment[] segments,double reach)
    {
        this.segments=segments;var all=segments.Select(CamGeometry.Bounds).ToArray();
        double size=all.Length==0?0:Math.Max(all.Max(b=>b.MaxX)-all.Min(b=>b.MinX),all.Max(b=>b.MaxY)-all.Min(b=>b.MinY));cell=Math.Max(reach,Math.Max(size/256,1e-3));
        for(int i=0;i<segments.Length;i++)
        {
            var b=all[i];
            for(int x=Index(b.MinX);x<=Index(b.MaxX);x++)for(int y=Index(b.MinY);y<=Index(b.MaxY);y++)
            {
                if(!cells.TryGetValue((x,y),out var list))cells[(x,y)]=list=[];
                list.Add(i);
            }
        }
    }
    private int Index(double v)=>(int)Math.Clamp(Math.Floor(v/cell),int.MinValue/2,int.MaxValue/2);
    /// <summary>The distance to the nearest segment; at least the limit when nothing is nearer.</summary>
    public double Nearest(Point2d p,double limit)
    {
        double best=double.PositiveInfinity;
        int x0=Index(p.X-limit),x1=Index(p.X+limit),y0=Index(p.Y-limit),y1=Index(p.Y+limit);
        for(int x=x0;x<=x1;x++)for(int y=y0;y<=y1;y++)
            if(cells.TryGetValue((x,y),out var list))foreach(int i in list)best=Math.Min(best,CamGeometry.Project(segments[i],p).Distance);
        return best;
    }
}
