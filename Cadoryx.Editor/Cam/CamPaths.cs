using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;

namespace Cadoryx.Editor.Cam;

/// <summary>Rapids are G0; plunge covers vertical feeds and ramps (plunge feed); cut uses the cutting feed. Z is the tool tip.</summary>
public enum CamMoveKind { Rapid, Plunge, Cut }
public readonly record struct CamMove(CamMoveKind Kind,Vector3d From,Vector3d To,Point2d Center=default,double Sweep=0)
{
    public CamSegment Plan=>new(new(From.X,From.Y),new(To.X,To.Y),Center,Sweep);
    public bool IsVertical=>Sweep==0&&From.X==To.X&&From.Y==To.Y;
    public double LowestZ=>Math.Min(From.Z,To.Z);
    public double Length{get{double xy=Plan.Length,z=To.Z-From.Z;return Math.Sqrt(xy*xy+z*z);}}
}
/// <summary>Resolved heights of one operation in setup coordinates.</summary>
public sealed record CamHeights(double Safe,double Retract,double StockTop,double StockBottom,double Top,double Bottom);

public sealed record CamPath(ImmutableArray<CamMove> Moves)
{
    public double CutLength=>Moves.Where(m=>m.Kind!=CamMoveKind.Rapid).Sum(m=>m.Length);
    public double RapidLength=>Moves.Where(m=>m.Kind==CamMoveKind.Rapid).Sum(m=>m.Length);
    /// <summary>Length over programmed speed; acceleration and tool changes are not included.</summary>
    public double Seconds(CamTool tool,double rapidRate)=>60*Moves.Sum(m=>m.Length/(m.Kind switch{CamMoveKind.Rapid=>rapidRate,CamMoveKind.Plunge=>tool.PlungeFeed,_=>tool.Feed}));
}

/// <summary>Builds the moves of contours, pockets and drilling from finished offset loops.</summary>
public sealed class CamPathBuilder(CamOperation operation,CamHeights heights)
{
    public const int MaxMoves=400_000,MaxRampTurns=200;
    private readonly ImmutableArray<CamMove>.Builder moves=ImmutableArray.CreateBuilder<CamMove>();
    private Vector3d position;private bool started;

    public CamPath Build()=>moves.Count==0?throw CadMessage.Failure("Commands.OperationProducedMoves","The operation produced no moves."):new(moves.ToImmutable());

    /// <summary>Equal passes of the step down; the last one ends exactly at the bottom.</summary>
    public static ImmutableArray<double> Levels(double top,double bottom,double step)
    {
        if(!(top-bottom>1e-9))throw CadMessage.Failure("Commands.BottomOperationBelowTop","The bottom of the operation is not below its top.");
        double count=Math.Ceiling((top-bottom)/step-1e-9);
        if(count>5000)throw CadMessage.Failure("Commands.StepDownGives5000","The step down gives more than 5000 passes.");
        return [..Enumerable.Range(1,Math.Max(1,(int)count)).Select(k=>k>=count?bottom:top-k*step)];
    }

    /// <summary>The equal passes, and every one of these heights strictly between top and bottom as a pass of its own; from the top down.</summary>
    public static ImmutableArray<double> Levels(double top,double bottom,double step,IEnumerable<double> extra)
    {
        var levels=Levels(top,bottom,step).ToList();
        foreach(double z in extra)
        {
            CadGuard.Finite(z);
            if(z<top-1e-9&&z>bottom+1e-9&&levels.All(l=>Math.Abs(l-z)>1e-9))levels.Add(z);
            if(levels.Count>5000)throw CadMessage.Failure("Commands.StepDownGives5000","The step down gives more than 5000 passes.");
        }
        return [..levels.OrderByDescending(z=>z)];
    }

    /// <summary>Every loop is cut at every level; consecutive levels continue without retracting.</summary>
    public CamPathBuilder Contour(IEnumerable<ImmutableArray<CamSegment>> loops)
    {
        var levels=Levels(heights.Top,heights.Bottom,operation.StepDown);
        foreach(var source in loops)
        {
            // Starting in the middle of the longest straight keeps the entry away from the corners.
            var directed=operation.Climb?source:CamOffset.Reversed(source);
            int longest=Enumerable.Range(0,directed.Length).MaxBy(i=>directed[i].IsArc?directed[i].Length*1e-3:directed[i].Length);
            var loop=CamOffset.StartAt(directed,longest,directed.Length==1?0:.5);
            Approach(loop[0].Start);double z=heights.Top;
            foreach(double level in levels){loop=Enter(loop,z,level);CutLoop(loop,level);z=level;}
            Retract();
        }
        return this;
    }

    /// <summary>Offset loops by depth (the first entry is next to the wall), cut from the inside out, level by level.
    /// The way from a loop to the nearest point of the next one out never leaves the cleared region.</summary>
    public CamPathBuilder Pocket(IReadOnlyList<ImmutableArray<ImmutableArray<CamSegment>>> offsets,CancellationToken token=default)
        =>Pocket([..Levels(heights.Top,heights.Bottom,operation.StepDown).Select(l=>(l,offsets))],token);
    /// <summary>The same with the offset loops of each level (an island stands only at the levels below its top), from the top down.</summary>
    public CamPathBuilder Pocket(IReadOnlyList<(double Level,IReadOnlyList<ImmutableArray<ImmutableArray<CamSegment>>> Offsets)> passes,CancellationToken token=default)
    {
        if(passes.Count==0)throw CadMessage.Failure("Commands.OperationProducedMoves","The operation produced no moves.");
        for(int i=0;i<passes.Count;i++)
            if(!(passes[i].Level<(i==0?heights.Top:passes[i-1].Level))||passes[i].Level<heights.Bottom-1e-9||passes[i].Offsets.Count==0)throw new CadValidationException("Invalid pocket passes.");
        double above=heights.Top;var cache=new Dictionary<object,ImmutableArray<CamSegment>[][]>(ReferenceEqualityComparer.Instance);
        foreach(var (level,offsets) in passes)
        {
            if(!cache.TryGetValue(offsets,out var directed))cache[offsets]=directed=[..offsets.Select(o=>o.Select(l=>operation.Climb?l:CamOffset.Reversed(l)).ToArray())];
            var done=directed.Select(d=>new bool[d.Length]).ToArray();
            for(int depth=directed.Length-1;depth>=0;depth--)
                for(int i=0;i<directed[depth].Length;i++)
                {
                    token.ThrowIfCancellationRequested();
                    if(done[depth][i])continue;
                    var loop=directed[depth][i];Approach(loop[0].Start);loop=Enter(loop,above,level);
                    int d=depth,at=i;
                    while(true)
                    {
                        CutLoop(loop,level);done[d][at]=true;
                        if(d==0)break;
                        var here=loop[0].Start;
                        var (next,distance)=directed[d-1].Select((l,n)=>(n,l.Min(s=>CamGeometry.Project(s,here).Distance))).MinBy(x=>x.Item2);
                        if(double.IsInfinity(distance)||done[d-1][next])break;
                        d--;at=next;loop=CamOffset.StartNear(directed[d][next],here);
                        if(CamGeometry.Distance(here,loop[0].Start)>0)Add(CamMoveKind.Cut,new(loop[0].Start.X,loop[0].Start.Y,level));
                    }
                    Retract();
                }
            above=level;
        }
        return this;
    }

    /// <summary>
    /// One vertical stroke per hole, or pecks with a full retract; a peck returns at rapid to just above the drilled depth. The pecks are counted
    /// from the retract height, where every hole is plunged from, as a control counts the pecks of G83 from its R plane: the canned cycle of the
    /// program then drills as this path does (2026-12-14; before, the pecks were counted from the top of the hole and the program pecked at
    /// other depths than the backplot showed).
    /// </summary>
    public CamPathBuilder Drill(IEnumerable<CamDrillStroke> strokes,double topZ)
    {
        foreach(var s in strokes)
        {
            Approach(s.At,false);
            double top=Math.Min(topZ,heights.Retract);
            if(!(top-s.TipZ>1e-9))throw CadMessage.Failure("Commands.HoleEndsAboveTop","A hole ends above the top of the operation.");
            if(operation.StepDown<=0)Add(CamMoveKind.Plunge,new(s.At.X,s.At.Y,s.TipZ));
            else
            {
                double reached=double.NaN;
                foreach(double z in Levels(heights.Retract,s.TipZ,operation.StepDown))
                {
                    if(!double.IsNaN(reached))
                    {
                        Retract();
                        double back=reached+CamGCode.PeckClearance;
                        if(back<heights.Retract)Add(CamMoveKind.Rapid,new(s.At.X,s.At.Y,back));
                    }
                    Add(CamMoveKind.Plunge,new(s.At.X,s.At.Y,z));reached=z;
                }
            }
            Retract();
        }
        return this;
    }

    private void Approach(Point2d start,bool toTop=true)
    {
        if(!started){started=true;position=new(start.X,start.Y,heights.Safe);}
        else Add(CamMoveKind.Rapid,new(start.X,start.Y,position.Z));
        if(position.Z>heights.Retract)Add(CamMoveKind.Rapid,new(start.X,start.Y,heights.Retract));
        if(toTop&&position.Z>heights.Top)Add(CamMoveKind.Plunge,new(start.X,start.Y,heights.Top));
    }
    private void Retract()=>Add(CamMoveKind.Rapid,new(position.X,position.Y,heights.Retract));
    public CamPathBuilder Finish(){Add(CamMoveKind.Rapid,new(position.X,position.Y,heights.Safe));return this;}

    /// <summary>Goes down to the level at the start of the loop, or along it at the ramp angle; returns the loop starting where the ramp ended.</summary>
    private ImmutableArray<CamSegment> Enter(ImmutableArray<CamSegment> loop,double from,double level)
    {
        var start=loop[0].Start;
        if(position.Z>from)Add(CamMoveKind.Plunge,new(start.X,start.Y,from));
        if(operation.Entry==CamEntry.Plunge){Add(CamMoveKind.Plunge,new(start.X,start.Y,level));return loop;}
        double tangent=Math.Tan(operation.RampAngleDegrees*Math.PI/180),need=(from-level)/tangent,length=CamOffset.Length(loop);
        if(need/length>MaxRampTurns)throw CadMessage.Failure("Commands.RampWouldGoRound",$"The ramp would go round the entry loop more than {MaxRampTurns} times; use a larger ramp angle or a plunge entry.",MaxRampTurns);
        double done=0;int index=0;
        while(true)
        {
            var s=loop[index];double l=s.Length;
            if(done+l>=need-1e-9)
            {
                double t=Math.Clamp((need-done)/l,0,1);
                var part=t>1-1e-9?s:s.Part(0,t);Follow(CamMoveKind.Plunge,part,level);
                return t>1-1e-9?CamOffset.StartAt(loop,(index+1)%loop.Length,0):CamOffset.StartAt(loop,index,t);
            }
            done+=l;Follow(CamMoveKind.Plunge,s,from-done*tangent);index=(index+1)%loop.Length;
        }
    }
    private void CutLoop(ImmutableArray<CamSegment> loop,double z){foreach(var s in loop)Follow(CamMoveKind.Cut,s,z);}
    private void Follow(CamMoveKind kind,CamSegment s,double z)
    {
        if(CamGeometry.Distance(new(position.X,position.Y),s.Start)>1e-5)throw CadMessage.Failure("Commands.ToolPathContinuous","The tool path is not continuous.");
        Add(kind,new(s.End.X,s.End.Y,z),s.Center,s.Sweep);
    }
    private void Add(CamMoveKind kind,Vector3d to,Point2d center=default,double sweep=0)
    {
        to.Validate();
        if(to==position&&sweep==0)return;
        if(moves.Count>=MaxMoves)throw CadMessage.Failure("Commands.ToolPathMovesUse",$"The tool path has more than {MaxMoves} moves; use a larger step or chord tolerance.",MaxMoves);
        moves.Add(new(kind,position,to,center,sweep));position=to;
    }
}

/// <summary>Checks on the finished moves that need no geometry kernel, and the reduction of the cutting moves to what the kernel must look at.</summary>
public static class CamPathChecks
{
    /// <summary>The path is continuous, and a rapid move is either wholly above the stock, or straight up (the tool was just there), or straight down into
    /// a column the same operation has already cut to that depth.</summary>
    public static void Rapids(CamPath path,double stockTop)
    {
        var reached=new Dictionary<(long,long),double>();
        static (long,long) Key(Vector3d p)=>((long)Math.Round(p.X*1e6),(long)Math.Round(p.Y*1e6));
        for(int i=0;i<path.Moves.Length;i++)
        {
            var m=path.Moves[i];m.From.Validate();m.To.Validate();
            if(i>0&&m.From!=path.Moves[i-1].To)throw CadMessage.Failure("Commands.ToolPathContinuous","The tool path is not continuous.");
            if(m.Kind!=CamMoveKind.Rapid)
            {
                foreach(var p in new[]{m.From,m.To})reached[Key(p)]=Math.Min(p.Z,reached.GetValueOrDefault(Key(p),double.PositiveInfinity));
                continue;
            }
            if(m.Sweep!=0)throw CadMessage.Failure("Commands.RapidMoveArc","A rapid move cannot be an arc.");
            if(m.LowestZ>=stockTop+1e-9)continue;
            if(m.IsVertical&&(m.To.Z>m.From.Z||reached.GetValueOrDefault(Key(m.To),double.PositiveInfinity)<=m.To.Z))continue;
            throw CadMessage.Failure("Commands.RapidMoveWouldPass","A rapid move would pass through the stock.");
        }
    }

    /// <summary>Cutting places the kernel checks one by one; more than this is refused.</summary>
    public const int MaxCuts=20_000;
    /// <summary>The distinct places the tool axis cuts at, each at its lowest height. The shadow of the body above a height only grows downwards,
    /// so a place checked at its lowest height needs no check higher up.</summary>
    public static ImmutableArray<CamCut> Cuts(CamPath path,CancellationToken token=default)
    {
        var lowest=new Dictionary<(long,long,long,long,long),(CamSegment Segment,double Z)>();
        static long R(double v)=>(long)Math.Round(v*1e7);
        foreach(var m in path.Moves.Where(m=>m.Kind!=CamMoveKind.Rapid&&!m.IsVertical))
        {
            var s=m.Plan;var key=(R(s.Start.X),R(s.Start.Y),R(s.End.X),R(s.End.Y),R(s.Sweep));
            if(!lowest.TryGetValue(key,out var old)||m.LowestZ<old.Z)lowest[key]=(s,m.LowestZ);
        }
        var kept=new List<(CamSegment Segment,double Z,(double MinX,double MinY,double MaxX,double MaxY) Box)>();
        foreach(var (s,z) in lowest.Values.OrderBy(v=>v.Z).ThenByDescending(v=>v.Segment.Length))
        {
            token.ThrowIfCancellationRequested();
            var box=CamGeometry.Bounds(s);
            if(Covered(s,kept.Where(k=>k.Z<=z&&k.Box.MinX<=box.MaxX+1e-6&&k.Box.MaxX>=box.MinX-1e-6&&k.Box.MinY<=box.MaxY+1e-6&&k.Box.MaxY>=box.MinY-1e-6).Select(k=>k.Segment)))continue;
            kept.Add((s,z,box));
            if(kept.Count>MaxCuts)throw CadMessage.Failure("Commands.PathDifferentCuttingPieces",$"The path has more than {MaxCuts} different cutting pieces and cannot be verified; use a larger step over or chord tolerance.",MaxCuts);
        }
        foreach(var m in path.Moves.Where(m=>m.Kind!=CamMoveKind.Rapid&&m.IsVertical))
        {
            var p=new Point2d(m.To.X,m.To.Y);
            if(!kept.Any(k=>k.Z<=m.LowestZ+1e-9&&CamGeometry.Project(k.Segment,p).Distance<=1e-5))throw CadMessage.Failure("Commands.PlungeCuttingPath","A plunge is not on the cutting path.");
        }
        return [..kept.GroupBy(k=>k.Z).OrderBy(g=>g.Key).Select(g=>new CamCut(g.Key,[..g.Select(k=>k.Segment)]))];
    }
    /// <summary>Whether pieces of the same line or circle cover the whole segment.</summary>
    private static bool Covered(CamSegment s,IEnumerable<CamSegment> others)
    {
        double length=s.Length,slack=Math.Min(.25,2e-7/Math.Max(length,1e-9));var spans=new List<(double From,double To)>();
        foreach(var k in others)
        {
            if(k.IsArc!=s.IsArc)continue;
            if(!s.IsArc)
            {
                var d=s.Tangent(0);double Along(Point2d p)=>((p.X-s.Start.X)*d.X+(p.Y-s.Start.Y)*d.Y)/length;double Off(Point2d p)=>Math.Abs((p.X-s.Start.X)*d.Y-(p.Y-s.Start.Y)*d.X);
                if(Off(k.Start)>1e-7||Off(k.End)>1e-7)continue;
                double a=Along(k.Start),b=Along(k.End);spans.Add((Math.Min(a,b),Math.Max(a,b)));
            }
            else
            {
                if(CamGeometry.Distance(k.Center,s.Center)>1e-7||Math.Abs(k.Radius-s.Radius)>1e-7)continue;
                var same=Math.Sign(k.Sweep)==Math.Sign(s.Sweep)?k:k.Reversed();double span=Math.Abs(s.Sweep),from=(same.StartAngle-s.StartAngle)*Math.Sign(s.Sweep);
                from-=Math.Floor(from/Math.Tau)*Math.Tau;double to=from+Math.Abs(same.Sweep);
                spans.Add((from/span,to/span));spans.Add(((from-Math.Tau)/span,(to-Math.Tau)/span));
            }
        }
        double reached=0;
        foreach(var (from,to) in spans.OrderBy(x=>x.From))
        {
            if(from>reached+slack)break;
            reached=Math.Max(reached,to);
        }
        return reached>=1-slack;
    }
}
