using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Sketching;

/// <summary>
/// Proofs that some relations cannot hold together, for systems that are not linear: line directions that contradict each other, and
/// lengths, radii and distances that contradict each other or the triangle inequality. Each proof names the relations it used, so
/// removing one of them removes that proof. Finding none proves nothing.
/// </summary>
internal static class SketchConflictProof
{
    internal static ImmutableArray<SketchConstraintId> Find(CadSketch sketch,double tolerance,CancellationToken token)
    {
        var enabled=sketch.Constraints.Where(c=>c.IsEnabled).ToArray();
        if(Directions(enabled,token) is {IsEmpty:false} directions)return directions;
        return Lengths(sketch,enabled,tolerance,token);
    }

    /// <summary>A forest of "known relation between two things" edges; asking for the path between two names the relations it rests on.</summary>
    private sealed class Forest<TNode,TValue>(Func<TValue,TValue,TValue> add,Func<TValue,TValue> negate,TValue zero) where TNode:notnull
    {
        private readonly Dictionary<TNode,List<(TNode To,TValue Value,ImmutableArray<SketchConstraintId> By)>> edges=[];
        internal IEnumerable<TNode> Nodes=>edges.Keys;
        internal void Link(TNode a,TNode b,TValue value,params SketchConstraintId[] by)
        {
            if(!edges.TryGetValue(a,out var from))edges[a]=from=[];if(!edges.TryGetValue(b,out var to))edges[b]=to=[];
            from.Add((b,value,[..by]));to.Add((a,negate(value),[..by]));
        }
        internal (TValue Value,ImmutableArray<SketchConstraintId> By)? Path(TNode a,TNode b)
        {
            if(!edges.ContainsKey(a)||!edges.ContainsKey(b))return null;
            // The fewest relations first, so the reported set is as small as this graph allows.
            var found=new Dictionary<TNode,(TValue Value,ImmutableArray<SketchConstraintId> By)>{[a]=(zero,[])};var queue=new Queue<TNode>([a]);
            while(queue.TryDequeue(out var at))
            {
                if(EqualityComparer<TNode>.Default.Equals(at,b))return found[at];
                foreach(var (to,value,by) in edges[at])
                    if(found.TryAdd(to,(add(found[at].Value,value),found[at].By.AddRange(by))))queue.Enqueue(to);
            }
            return null;
        }
    }

    // Directions modulo a half turn: parallel lines agree, perpendicular ones differ by a quarter turn (1).
    private static ImmutableArray<SketchConstraintId> Directions(SketchConstraint[] constraints,CancellationToken token)
    {
        // The default id stands for the horizontal direction.
        var forest=new Forest<SketchEntityId,int>((a,b)=>(a+b)%2,v=>v,0);var horizontal=default(SketchEntityId);
        foreach(var c in constraints)
        {
            token.ThrowIfCancellationRequested();
            (SketchEntityId A,SketchEntityId B,int Turn)? relation=c switch
            {
                HorizontalConstraint h=>(h.Line,horizontal,0),VerticalConstraint v=>(v.Line,horizontal,1),
                ParallelConstraint p=>(p.A,p.B,0),CollinearConstraint p=>(p.A,p.B,0),PerpendicularConstraint p=>(p.A,p.B,1),
                AngleConstraint a when Math.Abs(a.AngleRadians-Math.PI/2)<=1e-12=>(a.A,a.B,1),_=>null
            };
            if(relation is not {} r)continue;
            if(forest.Path(r.A,r.B) is {} known)
            {
                if(known.Value!=r.Turn)return Distinct(known.By.Add(c.Id));
            }
            else forest.Link(r.A,r.B,r.Turn,c.Id);
        }
        foreach(var angle in constraints.OfType<AngleConstraint>())
            if(forest.Path(angle.A,angle.B) is {} known&&Math.Abs(known.Value==0?Math.Sin(angle.AngleRadians):Math.Cos(angle.AngleRadians))>1e-6)
                return Distinct(known.By.Add(angle.Id));
        return [];
    }

    private static ImmutableArray<SketchConstraintId> Lengths(CadSketch sketch,SketchConstraint[] constraints,double tolerance,CancellationToken token)
    {
        // Everything that must be equally long, by the thing it is the length of.
        var equal=new Forest<object,int>((_,_)=>0,v=>v,0);var values=new List<(object Of,double Value,SketchConstraintId By)>();
        object Pair(SketchEntityId a,SketchEntityId b)=>a.Value.CompareTo(b.Value)<0?(a,b):(b,a);
        var lines=sketch.Lines.ToDictionary(l=>l.Id);object Line(SketchEntityId id)=>Pair(lines[id].Start,lines[id].End);
        void Equal(object a,object b,SketchConstraintId by){if(!a.Equals(b)&&equal.Path(a,b) is null)equal.Link(a,b,0,by);}
        foreach(var c in constraints)
            switch(c)
            {
                case LengthConstraint l:values.Add((Line(l.Line),l.Length,l.Id));break;
                case DistanceConstraint d:values.Add((Pair(d.A,d.B),d.Distance,d.Id));break;
                case RadiusConstraint r:values.Add((r.Circle,r.Radius,r.Id));break;
                case EqualLengthConstraint e:Equal(Line(e.A),Line(e.B),e.Id);break;
                case EqualRadiusConstraint e:Equal(e.A,e.B,e.Id);break;
                case CurveSymmetryConstraint s when lines.ContainsKey(s.A)&&lines.ContainsKey(s.B):Equal(Line(s.A),Line(s.B),s.Id);break;
                case CurveSymmetryConstraint s when !sketch.Beziers.Any(b=>b.Id==s.A)&&!sketch.Splines.Any(b=>b.Id==s.A):Equal(s.A,s.B,s.Id);break;
                // A point on a circle is its radius away from the centre.
                case PointOnCurveConstraint p when sketch.Circles.SingleOrDefault(x=>x.Id==p.Curve) is {} circle:Equal(Pair(circle.Center,p.Point),circle.Id,p.Id);break;
            }
        for(int i=0;i<values.Count;i++)for(int j=i+1;j<values.Count;j++)
        {
            token.ThrowIfCancellationRequested();
            if(Math.Abs(values[i].Value-values[j].Value)<=Margin(values[i].Value,2))continue;
            if(values[i].Of.Equals(values[j].Of))return [values[i].By,values[j].By];
            if(equal.Path(values[i].Of,values[j].Of) is {} tie)return Distinct([values[i].By,values[j].By,..tie.By]);
        }

        // The triangle inequality: no two points can be further apart than any chain of known distances between them.
        var points=sketch.Points.Select(p=>p.Id).ToArray();int n=points.Length;if(n>160)return [];
        var index=points.Select((id,i)=>(id,i)).ToDictionary(p=>p.id,p=>p.i);
        var far=new double[n,n];var by=new ImmutableArray<SketchConstraintId>[n,n];var via=new int[n,n];
        for(int i=0;i<n;i++)for(int j=0;j<n;j++){far[i,j]=i==j?0:double.PositiveInfinity;by[i,j]=[];via[i,j]=-1;}
        var near=new List<(int A,int B,double Value,ImmutableArray<SketchConstraintId> By)>();
        void Upper(SketchEntityId a,SketchEntityId b,double value,ImmutableArray<SketchConstraintId> set)
        {
            int i=index[a],j=index[b];if(i==j||value>=far[i,j])return;
            far[i,j]=far[j,i]=value;by[i,j]=by[j,i]=set;
        }
        void Lower(SketchEntityId a,SketchEntityId b,double value,ImmutableArray<SketchConstraintId> set){if(index[a]!=index[b])near.Add((index[a],index[b],value,set));}
        void Known(SketchEntityId a,SketchEntityId b,double value,ImmutableArray<SketchConstraintId> set){Upper(a,b,value,set);Lower(a,b,value,set);}
        foreach(var pair in values.Where(v=>v.Of is ValueTuple<SketchEntityId,SketchEntityId>).Select(v=>v.Of).Concat(equal.Nodes.Where(o=>o is ValueTuple<SketchEntityId,SketchEntityId>)).Distinct())
        {
            var (a,b)=(ValueTuple<SketchEntityId,SketchEntityId>)pair;
            foreach(var (of,value,id) in values)
                if(of.Equals(pair))Known(a,b,value,[id]);
                else if(equal.Path(pair,of) is {} tie)Known(a,b,value,Distinct([id,..tie.By]));
        }
        foreach(var c in constraints.OfType<CoincidentConstraint>())Upper(c.A,c.B,0,[c.Id]);
        var fixes=constraints.OfType<FixPointConstraint>().GroupBy(f=>f.Point).Select(g=>g.First()).ToArray();
        for(int i=0;i<fixes.Length;i++)for(int j=i+1;j<fixes.Length;j++)
            Known(fixes[i].Point,fixes[j].Point,double.Hypot(fixes[i].Position.X-fixes[j].Position.X,fixes[i].Position.Y-fixes[j].Position.Y),[fixes[i].Id,fixes[j].Id]);
        foreach(var x in constraints.OfType<OffsetXConstraint>())Lower(x.A,x.B,Math.Abs(x.Offset),[x.Id]);
        foreach(var y in constraints.OfType<OffsetYConstraint>())Lower(y.A,y.B,Math.Abs(y.Offset),[y.Id]);
        for(int k=0;k<n;k++)
        {
            token.ThrowIfCancellationRequested();
            for(int i=0;i<n;i++)
            {
                double first=far[i,k];if(double.IsInfinity(first))continue;
                for(int j=0;j<n;j++)if(first+far[k,j]<far[i,j]){far[i,j]=first+far[k,j];via[i,j]=k;}
            }
        }
        ImmutableArray<SketchConstraintId> Chain(int i,int j,int depth)=>i==j?[]:via[i,j]<0||depth>n?by[i,j]:[..Chain(i,via[i,j],depth+1),..Chain(via[i,j],j,depth+1)];
        (double Excess,ImmutableArray<SketchConstraintId> Set)? worst=null;
        foreach(var (i,j,value,set) in near)
        {
            if(double.IsInfinity(far[i,j]))continue;
            var chain=Chain(i,j,0);double excess=value-far[i,j];
            if(excess<=Margin(value,chain.Length+2))continue;
            var conflict=Distinct([..set,..chain]);
            if(worst is not {} best||conflict.Length<best.Set.Length||conflict.Length==best.Set.Length&&excess>best.Excess)worst=(excess,conflict);
        }
        return worst?.Set??[];

        // Each relation may be off by the solver's tolerance.
        double Margin(double value,int relations)=>2*relations*tolerance+1e-12*Math.Abs(value);
    }
    private static ImmutableArray<SketchConstraintId> Distinct(IEnumerable<SketchConstraintId> ids)=>ids.Distinct().ToImmutableArray();
}
