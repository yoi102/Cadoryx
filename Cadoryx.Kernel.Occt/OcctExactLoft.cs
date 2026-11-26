using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Loft surfaces written down from the section curves themselves: a cubic through the sections with given end tangents (the same at every point of a
/// section), or the Coons patch between two sections and their guides. Section curves become B-splines by the native exact conversion; nothing is fitted.
/// </summary>
internal static class OcctExactLoft
{
    /// <summary>A B-spline from 0 to 1 in homogeneous coordinates over a full knot sequence.</summary>
    private sealed record Spline(int Degree,double[] Knots,double[][] Poles)
    {
        public bool IsRational=>Poles.Any(p=>Math.Abs(p[3]-1)>1e-14);
        public double[] At(double t){var basis=Basis(Degree,Knots,Poles.Length,t);var r=new double[4];for(int i=0;i<Poles.Length;i++)if(basis[i]!=0)for(int k=0;k<4;k++)r[k]+=basis[i]*Poles[i][k];return r;}
        public Vector3d Point(double t){var h=At(t);return new(h[0]/h[3],h[1]/h[3],h[2]/h[3]);}
        private Vector3d Pole(int i)=>new(Poles[i][0]/Poles[i][3],Poles[i][1]/Poles[i][3],Poles[i][2]/Poles[i][3]);
        /// <summary>The first derivative at the start or the end, from the end poles of the clamped spline.</summary>
        public Vector3d Derivative(bool end)
        {
            int n=Poles.Length;
            return end?(Pole(n-1)-Pole(n-2))*(Degree/(1-Knots[n-1])*Poles[n-2][3]/Poles[n-1][3]):(Pole(1)-Pole(0))*(Degree/Knots[Degree+1]*Poles[1][3]/Poles[0][3]);
        }
    }
    private static double Angle(Vector3d a,Vector3d b)=>Math.Atan2(a.Cross(b).Length,a.Dot(b));
    private static double[] Basis(int degree,double[] knots,int count,double t)
    {
        t=Math.Clamp(t,knots[degree],knots[count]);int span=degree;while(span<count-1&&t>=knots[span+1])span++;
        var values=new double[count];var n=new double[degree+1];n[0]=1;
        for(int j=1;j<=degree;j++)
        {
            double saved=0;
            for(int r=0;r<j;r++)
            {
                double right=knots[span+r+1]-t,left=t-knots[span+1-j+r],d=right+left,x=d==0?0:n[r]/d;
                n[r]=saved+right*x;saved=left*x;
            }
            n[j]=saved;
        }
        for(int i=0;i<=degree;i++)values[span-degree+i]=n[i];return values;
    }
    /// <summary>The spline of a higher degree and more knots that is the same curve: found by matching it at as many points as it has poles.</summary>
    private static double[][] Match(int degree,double[] knots,Func<double,double[]> value)
    {
        int n=knots.Length-degree-1;var matrix=new double[n][];var right=new double[n][];
        for(int i=0;i<n;i++){double t=0;for(int k=1;k<=degree;k++)t+=knots[i+k];t/=degree;matrix[i]=Basis(degree,knots,n,t);right[i]=(double[])value(t).Clone();}
        for(int c=0;c<n;c++)
        {
            int pivot=c;for(int r=c+1;r<n;r++)if(Math.Abs(matrix[r][c])>Math.Abs(matrix[pivot][c]))pivot=r;
            if(Math.Abs(matrix[pivot][c])<1e-12)throw CadMessage.Failure("Kernel.LoftCurvesNoCommonKnots","The loft curves cannot be written on common knots.");
            (matrix[c],matrix[pivot])=(matrix[pivot],matrix[c]);(right[c],right[pivot])=(right[pivot],right[c]);
            for(int r=0;r<n;r++)
            {
                if(r==c||matrix[r][c]==0)continue;double f=matrix[r][c]/matrix[c][c];
                for(int k=c;k<n;k++)matrix[r][k]-=f*matrix[c][k];for(int k=0;k<right[r].Length;k++)right[r][k]-=f*right[c][k];
            }
        }
        return right.Select((row,i)=>row.Select(x=>x/matrix[i][i]).ToArray()).ToArray();
    }
    private static Spline Raise(Spline s,int degree,double[] knots)=>s.Degree==degree&&s.Knots.AsSpan().SequenceEqual(knots)?s:new(degree,knots,Match(degree,knots,s.At));
    private static List<(double Knot,int Multiplicity)> Inner(Spline s)=>
        s.Knots.Skip(s.Degree+1).Take(s.Poles.Length-s.Degree-1).GroupBy(k=>k).Select(g=>(g.Key,g.Count())).ToList();
    /// <summary>The knots of a degree that can hold all splines after raising each by its own number of degrees; equal up to rounding are one knot.</summary>
    private static double[] Knots(int degree,IEnumerable<(Spline Spline,int Extra)> splines)
    {
        var inner=new List<(double Knot,int Multiplicity)>();
        foreach(var (spline,extra) in splines)foreach(var (knot,multiplicity) in Inner(spline))
        {
            int at=inner.FindIndex(k=>Math.Abs(k.Knot-knot)<1e-9);int needed=Math.Min(degree,multiplicity+extra);
            if(at<0)inner.Add((knot,needed));else if(inner[at].Multiplicity<needed)inner[at]=(inner[at].Knot,needed);
        }
        return [..Enumerable.Repeat(0d,degree+1),..inner.OrderBy(k=>k.Knot).SelectMany(k=>Enumerable.Repeat(k.Knot,k.Multiplicity)),..Enumerable.Repeat(1d,degree+1)];
    }
    /// <summary>The same splines with knots that differ only by rounding made equal, so that they can share one knot sequence.</summary>
    private static Spline[] Compatible(Spline[] splines)
    {
        int degree=splines.Max(s=>s.Degree);var all=splines.SelectMany(Inner).Select(k=>k.Knot).ToArray();
        double Snap(double k)=>k is 0 or 1?k:all.First(x=>Math.Abs(x-k)<1e-9);
        splines=splines.Select(s=>s with{Knots=s.Knots.Select(Snap).ToArray()}).ToArray();
        var knots=Knots(degree,splines.Select(s=>(s,degree-s.Degree)));return splines.Select(s=>Raise(s,degree,knots)).ToArray();
    }
    private static Spline FromEdge(global::OCCT.TopoDS_Edge edge,bool reversed)
    {
        double first=0,last=0;using var curve=global::OCCT.BRep_Tool.Curve(edge,ref first,ref last);
        if(curve.IsNull())throw CadMessage.Failure("Kernel.LoftSectionEdgeNoCurve","A section edge has no curve.");
        var result=FromCurve(curve,first,last,reversed);
        // The conversion is exact: check it against the edge itself.
        using var adaptor=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
        foreach(var t in new[]{first,last})
        {
            using var p=adaptor.Value(t);var q=result.Point((t==first)!=reversed?0:1);
            if((new Vector3d(p.X(),p.Y(),p.Z())-q).Length>1e-7)throw CadMessage.Failure("Kernel.LoftSectionEdgeChangedAsBSpline","A section edge changed when written as a B-spline.");
        }
        return result;
    }
    /// <summary>The piece of a curve between two parameters as a B-spline from 0 to 1 (the native conversion is exact for the curves allowed here).</summary>
    private static Spline FromCurve(global::OCCT.Handle_Geom_Curve curve,double first,double last,bool reversed)
    {
        using var trimmed=global::OCCT.Handle_Geom_TrimmedCurve.Create(curve,first,last);using var general=trimmed.AsGeom_Curve();
        using var spline=global::OCCT.GeomConvert.CurveToBSplineCurve(general);
        if(spline.IsNull())throw CadMessage.Failure("Kernel.LoftSectionEdgeNotBSpline","A section edge cannot be written as a B-spline.");
        if(spline.IsPeriodic())spline.SetNotPeriodic();if(reversed)spline.Reverse();
        int count=spline.NbPoles(),degree=spline.Degree();var poles=new double[count][];
        for(int i=0;i<count;i++){using var p=spline.Pole(i+1);double w=spline.Weight(i+1);poles[i]=[p.X()*w,p.Y()*w,p.Z()*w,w];}
        double scale=poles[0][3];foreach(var p in poles)for(int k=0;k<4;k++)p[k]/=scale;
        var knots=new List<double>();double a=spline.Knot(1),b=spline.Knot(spline.NbKnots());
        for(int i=1;i<=spline.NbKnots();i++)
            knots.AddRange(Enumerable.Repeat(i==1?0:i==spline.NbKnots()?1:(spline.Knot(i)-a)/(b-a),i==1||i==spline.NbKnots()?degree+1:spline.Multiplicity(i)));
        if(knots.Count!=count+degree+1||spline.Multiplicity(1)!=degree+1)throw CadMessage.Failure("Kernel.LoftSectionEdgeUnclamped","A section edge has an unclamped B-spline.");
        var result=new Spline(degree,knots.ToArray(),poles);
        foreach(var t in new[]{first,last})
        {
            using var p=curve.Value(t);var q=result.Point((t==first)!=reversed?0:1);
            if((new Vector3d(p.X(),p.Y(),p.Z())-q).Length>1e-7)throw CadMessage.Failure("Kernel.LoftCurveChangedAsBSpline","A loft curve changed when written as a B-spline.");
        }
        return result;
    }
    /// <summary>The edges of a section wire in order, each directed forward.</summary>
    private static Spline[] Edges(Shape section)
    {
        using var wire=global::OCCT.TopoDSFunctions.Wire(section);var result=new List<Spline>();
        using(var explorer=new global::OCCT.BRepTools_WireExplorer(wire))for(;explorer.More();explorer.Next())
        {
            using var edge=explorer.Current();result.Add(FromEdge(edge,edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED));
        }
        for(int i=0;i<result.Count;i++)
            if((result[i].Point(1)-result[(i+1)%result.Count].Point(0)).Length>1e-6)throw CadMessage.Failure("Kernel.LoftSectionNotClosedChain","A loft section is not one closed chain.");
        return result.ToArray();
    }
    /// <summary>One loft channel through its section wires; the guides are wires in space.</summary>
    public static Shape Build(LoftRecipe recipe,IReadOnlyList<Shape> sections,IReadOnlyList<Shape> guides,CancellationToken token)
    {
        var options=recipe.Options!;var edges=sections.Select(Edges).ToArray();int count=edges[0].Length;
        if(edges.Any(e=>e.Length!=count))throw CadMessage.Failure("Kernel.LoftSectionsEdgeCountDiffer","The sections of this loft need the same number of edges.");
        for(int i=0;i<edges.Length;i++)edges[i]=Forward(edges[i],recipe.Stations[i]);
        for(int i=1;i<edges.Length;i++)edges[i]=Aligned(edges[i],edges[i-1],recipe.Stations[i],recipe.Stations[i-1]);
        var patches=new List<FreeformSurfaceDefinition>();
        // With guides the surface is written piece by piece between neighbouring sections; an end tangent becomes the slope of the first or last piece.
        var t=Parameters(recipe,options.Spacing);
        Vector3d? start=options.StartTangent is {} a?recipe.Stations[0].Rotation.Rotate(a)*(t[1]-t[0]):null,end=options.EndTangent is {} b?recipe.Stations[^1].Rotation.Rotate(b)*(t[^1]-t[^2]):null;
        var rails=guides.Count==0?null:Rails(edges,guides,start,end,token);
        for(int j=0;j<count;j++)
        {
            token.ThrowIfCancellationRequested();
            var curves=Compatible(edges.Select(e=>e[j]).ToArray());
            for(int k=0;k<curves[0].Poles.Length;k++)if(curves.Any(c=>Math.Abs(c.Poles[k][3]-curves[0].Poles[k][3])>1e-10))
                throw CadMessage.Failure("Kernel.LoftMatchingEdgesArcShape","Matching section edges need the same shape of arc (equal sweep angles), so that they can be joined exactly.");
            if(rails is null){patches.Add(Through(curves,recipe,options));continue;}
            for(int k=0;k+1<curves.Length;k++)
                patches.Add(Guided(curves[k],curves[k+1],rails[k][j],rails[k][(j+1)%count],k==0?start:null,k+2==curves.Length?end:null));
        }
        return Join(patches,edges,recipe.Output,token);
    }
    /// <summary>The edges counter-clockwise around the section normal.</summary>
    private static Spline[] Forward(Spline[] edges,RigidTransform3d station)
    {
        var inverse=station.Inverse();var points=edges.SelectMany(e=>new[]{0,.25,.5,.75}.Select(t=>inverse.Apply(e.Point(t)))).ToArray();double area=0;
        for(int i=0;i<points.Length;i++){var p=points[i];var q=points[(i+1)%points.Length];area+=p.X*q.Y-p.Y*q.X;}
        return area>=0?edges:edges.Reverse().Select(e=>new Spline(e.Degree,e.Knots.Reverse().Select(k=>1-k).ToArray(),e.Poles.Reverse().ToArray())).ToArray();
    }
    /// <summary>A section starts at the corner that lies like the first corner of the section before: the turn that moves the corners least, in the section frames.</summary>
    private static Spline[] Aligned(Spline[] edges,Spline[] before,RigidTransform3d station,RigidTransform3d earlier)
    {
        var mine=edges.Select(e=>station.Inverse().Apply(e.Point(0))).ToArray();var other=before.Select(e=>earlier.Inverse().Apply(e.Point(0))).ToArray();
        int n=edges.Length,best=0;double least=double.PositiveInfinity;
        for(int s=0;s<n;s++)
        {
            double sum=0;for(int k=0;k<n;k++){var d=mine[(k+s)%n]-other[k];sum+=d.Dot(d);}
            if(sum<least-1e-9){least=sum;best=s;}
        }
        return Enumerable.Range(0,n).Select(k=>edges[(k+best)%n]).ToArray();
    }
    /// <summary>
    /// For every piece between neighbouring sections and every corner: the piece of its guide, split where the guide passes the corners of the sections, or
    /// else the line between the corners (with an end tangent the quadratic or cubic that leaves the corner along it).
    /// </summary>
    private static Spline[][] Rails(Spline[][] sections,IReadOnlyList<Shape> guides,Vector3d? start,Vector3d? end,CancellationToken token)
    {
        int corners=sections[0].Length,pieces=sections.Length-1;var rails=new Spline?[pieces][];for(int k=0;k<pieces;k++)rails[k]=new Spline?[corners];
        var guided=new bool[corners];
        foreach(var shape in guides)
        {
            token.ThrowIfCancellationRequested();
            using var wire=global::OCCT.TopoDSFunctions.Wire(shape);using var explorer=new global::OCCT.BRepTools_WireExplorer(wire);using var edge=explorer.Current();
            bool reversed=edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED;double first=0,last=0;
            using var curve=global::OCCT.BRep_Tool.Curve(edge,ref first,ref last);if(curve.IsNull())throw CadMessage.Failure("Kernel.LoftGuideNoCurve","A loft guide has no curve.");
            Vector3d At(double s){using var p=curve.Value(s);return new(p.X(),p.Y(),p.Z());}
            var from=At(reversed?last:first);
            int corner=Enumerable.Range(0,corners).Where(i=>(sections[0][i].Point(0)-from).Length<=1e-7).DefaultIfEmpty(-1).First();
            if(corner<0||(sections[^1][corner].Point(0)-At(reversed?first:last)).Length>1e-7)
                throw CadMessage.Failure("Kernel.LoftGuideCornerToCorner","A loft guide runs from a corner of the first section to the same corner of the last section.");
            if(guided[corner])throw CadMessage.Failure("Kernel.LoftGuidesShareCorner","Two loft guides start at one corner.");
            guided[corner]=true;
            // Where the guide passes the same corner of every inner section, in the direction of the loft.
            var at=new double[sections.Length];at[0]=reversed?last:first;at[^1]=reversed?first:last;
            for(int k=1;k<pieces;k++)
            {
                var c=sections[k][corner].Point(0);using var point=new global::OCCT.gp_Pnt(c.X,c.Y,c.Z);using var projection=new global::OCCT.GeomAPI_ProjectPointOnCurve(point,curve,first,last);
                double best=double.PositiveInfinity;
                for(int p=1;p<=projection.NbPoints();p++){double s=projection.Parameter(p),d=(At(s)-c).Length;if(d<best){best=d;at[k]=s;}}
                if(best>1e-7)throw CadMessage.Failure("Kernel.LoftGuideMissesCorner",FormattableString.Invariant($"A loft guide misses the corner of section {k+1} by {(double.IsFinite(best)?best:double.NaN):G3} mm; it must pass every section within 1e-7 mm."),k+1,(double.IsFinite(best)?best:double.NaN));
            }
            for(int k=0;k<pieces;k++)
            {
                if(reversed?at[k+1]>=at[k]:at[k+1]<=at[k])throw CadMessage.Failure("Kernel.LoftGuideSectionOrder","A loft guide must pass the sections in their order.");
                rails[k][corner]=reversed?FromCurve(curve,at[k+1],at[k],true):FromCurve(curve,at[k],at[k+1],false);
            }
        }
        var result=new Spline[pieces][];
        for(int k=0;k<pieces;k++)
        {
            Vector3d? s=k==0?start:null,e=k==pieces-1?end:null;
            result[k]=Enumerable.Range(0,corners).Select(i=>rails[k][i] is {} rail?Reparametrized(rail,s,e):Plain(sections[k][i].Point(0),sections[k+1][i].Point(0),s,e)).ToArray();
        }
        return result;
    }
    /// <summary>The rail of a corner without a guide: the line, or the Bézier curve that leaves and reaches the corners with the end tangents.</summary>
    private static Spline Plain(Vector3d a,Vector3d b,Vector3d? start,Vector3d? end)
    {
        static double[] H(Vector3d p)=>[p.X,p.Y,p.Z,1];
        return (start,end) switch
        {
            ({} s,{} e)=>new(3,[0,0,0,0,1,1,1,1],[H(a),H(a+s*(1d/3)),H(b-e*(1d/3)),H(b)]),
            ({} s,null)=>new(2,[0,0,0,1,1,1],[H(a),H(a+s*.5),H(b)]),
            (null,{} e)=>new(2,[0,0,0,1,1,1],[H(a),H(b-e*.5),H(b)]),
            _=>new(1,[0,0,1,1],[H(a),H(b)])
        };
    }
    /// <summary>
    /// The same guide traversed so that it leaves (reaches) its corner with the end tangent itself: its direction must already be that of the tangent, its speed is
    /// changed by a monotone cubic φ with φ(0)=0, φ(1)=1. L∘φ is a spline of three times the degree with the knots moved to φ⁻¹, written down by matching.
    /// </summary>
    private static Spline Reparametrized(Spline rail,Vector3d? start,Vector3d? end)
    {
        double a=1,b=1;
        foreach(var (tangent,atEnd) in new[]{(start,false),(end,true)})
        {
            if(tangent is not {} wanted)continue;var d=rail.Derivative(atEnd);double angle=Angle(d,wanted);
            if(!(d.Length>1e-12)||!(angle<=1e-9))
                throw atEnd?CadMessage.Failure("Kernel.LoftGuideContradictsEndTangent",FormattableString.Invariant($"A loft guide reaches the last section {angle:G3} rad away from the end tangent; guides and end tangents contradict each other."),angle):
                    CadMessage.Failure("Kernel.LoftGuideContradictsStartTangent",FormattableString.Invariant($"A loft guide leaves the first section {angle:G3} rad away from the start tangent; guides and end tangents contradict each other."),angle);
            if(atEnd)b=wanted.Length/d.Length;else a=wanted.Length/d.Length;
        }
        if(Math.Abs(a-1)<=1e-12&&Math.Abs(b-1)<=1e-12)return rail;
        // φ(v)=3v²-2v³+a(v-2v²+v³)+b(v³-v²); its slope c0+c1·v+c2·v² must stay positive.
        double c0=a,c1=6-4*a-2*b,c2=-6+3*a+3*b;double least=Math.Min(a,b);
        if(c2>0&&-c1/(2*c2) is >0 and <1)least=Math.Min(least,c0-c1*c1/(4*c2));
        if(!(least>1e-9))throw CadMessage.Failure("Kernel.LoftEndTangentLengthsMismatch","The end tangent lengths differ too much from the speed of a loft guide to follow the guide exactly.");
        double Phi(double v)=>v*v*(3-2*v)+a*v*(1-v)*(1-v)+b*v*v*(v-1);
        double Inverse(double k){double lo=0,hi=1;for(int i=0;i<200&&hi-lo>1e-16;i++){double mid=(lo+hi)/2;if(Phi(mid)<k)lo=mid;else hi=mid;}return(lo+hi)/2;}
        int degree=3*rail.Degree;
        if(degree>25)throw CadMessage.Failure("Kernel.LoftGuideTooComplexForTangents","A loft guide is too complex to follow the end tangents exactly.");
        double[] knots=[..Enumerable.Repeat(0d,degree+1),..Inner(rail).SelectMany(k=>Enumerable.Repeat(Inverse(k.Knot),Math.Min(degree,2*rail.Degree+k.Multiplicity))),..Enumerable.Repeat(1d,degree+1)];
        var result=new Spline(degree,knots,Match(degree,knots,v=>rail.At(Phi(v))));
        for(int i=0;i<=64;i++)
        {
            double v=(i+.29)/65.3;
            if((result.Point(v)-rail.Point(Phi(v))).Length>1e-9)throw CadMessage.Failure("Kernel.LoftGuideNotExactWithTangent","A loft guide could not be written exactly with the end tangent.");
        }
        return result;
    }

    private static double[] Parameters(LoftRecipe recipe,LoftSpacing spacing)
    {
        var t=new double[recipe.Stations.Length];
        for(int i=1;i<t.Length;i++)
        {
            double d=(recipe.Stations[i].Translation-recipe.Stations[i-1].Translation).Length;
            t[i]=t[i-1]+(spacing==LoftSpacing.Uniform?1:spacing==LoftSpacing.Centripetal?Math.Sqrt(d):d);
        }
        return t.Select(x=>x/t[^1]).ToArray();
    }
    /// <summary>The cubic in v through one row of poles of every section. The weights along u are those of the sections, at every v.</summary>
    private static FreeformSurfaceDefinition Through(Spline[] curves,LoftRecipe recipe,LoftOptions options)
    {
        var t=Parameters(recipe,options.Spacing);int n=t.Length,rows=curves[0].Poles.Length;bool smooth=options.Continuity!=LoftContinuity.Tangent;
        if(n==2&&options.StartTangent is null&&options.EndTangent is null)throw CadMessage.Failure("Kernel.LoftTwoSectionsNeedTangent","A loft between two sections needs an end tangent; without one it is ruled.");
        Vector3d? start=options.StartTangent is {} a?recipe.Stations[0].Rotation.Rotate(a):null,end=options.EndTangent is {} b?recipe.Stations[^1].Rotation.Rotate(b):null;
        // Two knots at every section for one tangent, one for one curvature as well.
        var inner=t.Skip(1).Take(n-2).SelectMany(x=>Enumerable.Repeat(x,smooth?1:2)).ToArray();
        double[] full=[0,0,0,0,..inner,1,1,1,1];int columns=full.Length-4;var poles=new ModelPoint[rows*columns];var weights=new double[rows*columns];
        for(int k=0;k<rows;k++)
        {
            double w=curves[0].Poles[k][3];var p=curves.Select(c=>new Vector3d(c.Poles[k][0]/w,c.Poles[k][1]/w,c.Poles[k][2]/w)).ToArray();var d=Slopes(t,p,start,end,smooth);
            Vector3d Blossom(int s,double x,double y,double z)
            {
                // The polar form of the cubic on [t[s],t[s+1]] from its Bézier points.
                double h=t[s+1]-t[s];Vector3d[] q=[p[s],p[s]+d[s]*(h/3),p[s+1]-d[s+1]*(h/3),p[s+1]];
                foreach(var value in new[]{x,y,z}){double u=(value-t[s])/h;q=q.Zip(q.Skip(1),(l,r)=>l*(1-u)+r*u).ToArray();}
                return q[0];
            }
            for(int c=0;c<columns;c++)
            {
                // A pole is the polar form at its three knots, on any span it acts on: take the one around its middle knot.
                double x=full[c+1],y=full[c+2],z=full[c+3];int s=0;while(s<n-2&&t[s+1]<=(x+y+z)/3)s++;
                // With two equal knots the pole belongs to the span beside them that the third knot is on.
                if(x==y&&y<z)s=Array.IndexOf(t,y);else if(y==z&&x<y)s=Array.IndexOf(t,y)-1;
                var pole=Blossom(s,x,y,z);poles[k*columns+c]=new(pole.X,pole.Y,pole.Z);weights[k*columns+c]=w;
            }
        }
        return Surface(rows,columns,poles,weights,curves[0].Degree,curves[0].Knots,3,full);
    }
    private static Vector3d[] Slopes(double[] t,Vector3d[] p,Vector3d? start,Vector3d? end,bool smooth)
    {
        int n=t.Length;var d=new Vector3d[n];double[] h=Enumerable.Range(0,n-1).Select(i=>t[i+1]-t[i]).ToArray();
        Vector3d Chord(int i)=>(p[i+1]-p[i])*(1/h[i]);
        if(!smooth)
        {
            for(int i=1;i<n-1;i++)d[i]=(Chord(i-1)*h[i]+Chord(i)*h[i-1])*(1/(h[i-1]+h[i]));
            d[0]=start??(n==2?Chord(0)*1.5-(end??Chord(0))*.5:Chord(0)*2-d[1]);d[^1]=end??(n==2?Chord(0)*1.5-d[0]*.5:Chord(n-2)*2-d[n-2]);return d;
        }
        // Equal curvature from both sides at inner sections; at an end without a tangent, none.
        var low=new double[n];var mid=new double[n];var high=new double[n];var right=new Vector3d[n];
        for(int i=1;i<n-1;i++){low[i]=h[i];mid[i]=2*(h[i-1]+h[i]);high[i]=h[i-1];right[i]=(Chord(i-1)*h[i]+Chord(i)*h[i-1])*3;}
        if(start is {} a){mid[0]=1;right[0]=a;}else{mid[0]=2;high[0]=1;right[0]=Chord(0)*3;}
        if(end is {} b){mid[^1]=1;right[^1]=b;}else{mid[^1]=2;low[^1]=1;right[^1]=Chord(n-2)*3;}
        for(int i=1;i<n;i++){double f=low[i]/mid[i-1];mid[i]-=f*high[i-1];right[i]-=right[i-1]*f;}
        d[^1]=right[^1]*(1/mid[^1]);for(int i=n-2;i>=0;i--)d[i]=(right[i]-d[i+1]*high[i])*(1/mid[i]);return d;
    }
    /// <summary>
    /// The Coons patch of two section edges and the rails at their ends. Over the common denominator W(u)·A(v)·B(v) it is a polynomial spline of known
    /// degree and knots, so matching it at as many points as it has poles writes it down exactly. At an end with a tangent the sections are blended with
    /// functions of zero slope there (cubic Hermite, or quadratic with one tangent), so that the slope across that section is the one of the rails.
    /// </summary>
    private static FreeformSurfaceDefinition Guided(Spline c0,Spline c1,Spline left,Spline right,Vector3d? start=null,Vector3d? end=null)
    {
        static bool Same(Spline x,Spline y)=>x.Degree==y.Degree&&x.Knots.Length==y.Knots.Length&&x.Knots.Zip(y.Knots).All(k=>Math.Abs(k.First-k.Second)<1e-12)&&x.Poles.Zip(y.Poles).All(p=>Math.Abs(p.First[3]-p.Second[3])<1e-12);
        bool one=Same(left,right)||!left.IsRational&&!right.IsRational,leftOnly=!one&&!right.IsRational,rightOnly=!one&&!left.IsRational;
        double Denominator(double v)=>one?left.At(v)[3]:leftOnly?left.At(v)[3]:rightOnly?right.At(v)[3]:left.At(v)[3]*right.At(v)[3];
        int rail=one?left.Degree==right.Degree?left.Degree:Math.Max(left.Degree,right.Degree):left.Degree+right.Degree;
        Func<double,double> f0,f1;int blend;
        if(start is not null&&end is not null){f0=v=>1-v*v*(3-2*v);f1=v=>v*v*(3-2*v);blend=3;}
        else if(start is not null){f0=v=>1-v*v;f1=v=>v*v;blend=2;}
        else if(end is not null){f0=v=>(1-v)*(1-v);f1=v=>1-(1-v)*(1-v);blend=2;}
        else{f0=v=>1-v;f1=v=>v;blend=1;}
        bool rational=left.IsRational||right.IsRational;int uDegree=c0.Degree+1,vDegree=rational?rail+blend:Math.Max(blend,rail);
        var uKnots=Knots(uDegree,[(c0,1)]);var vKnots=Knots(vDegree,[(left,vDegree-left.Degree),(right,vDegree-right.Degree)]);
        if(vKnots.Length-vDegree-1>512||vDegree>25)throw CadMessage.Failure("Kernel.LoftGuidesTooComplex","The loft guides are too complex.");
        Vector3d p00=c0.Point(0),p10=c0.Point(1),p01=c1.Point(0),p11=c1.Point(1);
        double[] Homogeneous(double u,double v)
        {
            double w=c0.At(u)[3]*Denominator(v),a=f0(v),b=f1(v);
            var s=c0.Point(u)*a+c1.Point(u)*b+left.Point(v)*(1-u)+right.Point(v)*u-(p00*((1-u)*a)+p10*(u*a)+p01*((1-u)*b)+p11*(u*b));
            return[s.X*w,s.Y*w,s.Z*w,w];
        }
        int rows=uKnots.Length-uDegree-1,columns=vKnots.Length-vDegree-1;
        // First along v for every u needed, then along u.
        var uValues=Enumerable.Range(0,rows).Select(i=>{double x=0;for(int k=1;k<=uDegree;k++)x+=uKnots[i+k];return x/uDegree;}).ToArray();
        var alongV=uValues.Select(u=>Match(vDegree,vKnots,v=>Homogeneous(u,v)).SelectMany(x=>x).ToArray()).ToArray();int next=0;
        var alongU=Match(uDegree,uKnots,_=>alongV[next++]);
        var poles=new ModelPoint[rows*columns];var weights=new double[rows*columns];
        for(int i=0;i<rows;i++)for(int j=0;j<columns;j++)
        {
            var h=alongU[i].AsSpan(4*j,4);if(h[3]<=1e-9)throw CadMessage.Failure("Kernel.LoftGuidesNonPositiveWeight","The loft guides give a surface with a non-positive weight.");
            poles[i*columns+j]=new(h[0]/h[3],h[1]/h[3],h[2]/h[3]);weights[i*columns+j]=h[3];
        }
        // Proof of the matching: the surface equals the patch between the points it was matched at.
        for(int i=0;i<=8;i++)for(int j=0;j<=8;j++)
        {
            double u=(i+.37)/9.1,v=(j+.61)/9.3;var bu=Basis(uDegree,uKnots,rows,u);var bv=Basis(vDegree,vKnots,columns,v);var sum=new double[4];
            for(int r=0;r<rows;r++)if(bu[r]!=0)for(int c=0;c<columns;c++){double b=bu[r]*bv[c];for(int k=0;k<4;k++)sum[k]+=b*alongU[r][4*c+k];}
            var expected=Homogeneous(u,v);
            for(int k=0;k<3;k++)if(Math.Abs(sum[k]/sum[3]-expected[k]/expected[3])>1e-8)throw CadMessage.Failure("Kernel.GuidedLoftSurfaceNotExact","The guided loft surface could not be written exactly.");
        }
        // Measured on the poles written: the sides follow the rails, and across a section with a tangent the surface leaves along it.
        double[] Column(double u,int c){var bu=Basis(uDegree,uKnots,rows,u);var h=new double[4];for(int r=0;r<rows;r++)if(bu[r]!=0)for(int k=0;k<4;k++)h[k]+=bu[r]*alongU[r][4*c+k];return h;}
        Vector3d Point(double[] h)=>new(h[0]/h[3],h[1]/h[3],h[2]/h[3]);
        Vector3d On(double u,double v){var bv=Basis(vDegree,vKnots,columns,v);var h=new double[4];for(int c=0;c<columns;c++)if(bv[c]!=0){var x=Column(u,c);for(int k=0;k<4;k++)h[k]+=bv[c]*x[k];}return Point(h);}
        for(int i=0;i<=32;i++)
        {
            double v=i/32d;
            if((On(0,v)-left.Point(v)).Length>1e-7||(On(1,v)-right.Point(v)).Length>1e-7)throw CadMessage.Failure("Kernel.GuidedLoftLeavesGuide","The guided loft surface leaves its guide by more than 1e-7 mm.");
        }
        foreach(var (tangent,atEnd) in new[]{(start,false),(end,true)})
        {
            if(tangent is not {} wanted)continue;
            for(int i=0;i<=32;i++)
            {
                double u=i/32d;var slope=atEnd?Point(Column(u,columns-1))-Point(Column(u,columns-2)):Point(Column(u,1))-Point(Column(u,0));
                if(!(Angle(slope,wanted)<=1e-9))throw CadMessage.Failure("Kernel.GuidedLoftLeavesSectionAngle",FormattableString.Invariant($"The guided loft surface leaves its section {Angle(slope,wanted):G3} rad away from the end tangent."),Angle(slope,wanted));
            }
        }
        return Surface(rows,columns,poles,weights,uDegree,uKnots,vDegree,vKnots);
    }
    private static FreeformSurfaceDefinition Surface(int rows,int columns,ModelPoint[] poles,double[] weights,int uDegree,double[] uKnots,int vDegree,double[] vKnots)
    {
        static (double[] Values,int[] Counts) Split(double[] knots){var g=knots.GroupBy(k=>k).ToArray();return(g.Select(x=>x.Key).ToArray(),g.Select(x=>x.Count()).ToArray());}
        var (u,uc)=Split(uKnots);var (v,vc)=Split(vKnots);
        return FreeformSurfaceDefinition.BSpline(rows,columns,poles,u,uc,v,vc,uDegree,vDegree,weights:weights.All(w=>Math.Abs(w-weights[0])<1e-14)?null:weights);
    }
    private static Shape Join(List<FreeformSurfaceDefinition> patches,Spline[][] edges,GuidedOutput output,CancellationToken token)
    {
        using var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-7);var owned=new List<Shape>();
        try
        {
            foreach(var patch in patches){var face=FreeformAuthoring.CreateSurfaceFace(patch);owned.Add(face);sewing.Add(face);}
            if(output==GuidedOutput.Solid)foreach(var end in new[]{edges[0],edges[^1]}){var cap=Cap(end);owned.Add(cap);sewing.Add(cap);}
            token.ThrowIfCancellationRequested();using(var progress=new global::OCCT.Message_ProgressRange())sewing.Perform(progress);
            using var sewed=sewing.SewedShape();
            if(sewed.IsNull())throw CadMessage.Failure("Kernel.LoftSurfacesNotJoined","The loft surfaces could not be joined.");
            if(output==GuidedOutput.Sheet)return new Shape(sewed);
            var shells=sewed.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL);
            try
            {
                if(shells.Length!=1||sewing.NbFreeEdges()!=0)throw CadMessage.Failure("Kernel.LoftSurfacesNotClosed","The loft surfaces do not close a solid.");
                using var shell=global::OCCT.TopoDSFunctions.Shell(shells[0]);using var maker=new global::OCCT.BRepBuilderAPI_MakeSolid(shell);
                using var solid=maker.Solid();global::OCCT.BRepLib.OrientClosedSolid(solid);return new Shape(solid);
            }
            finally{foreach(var s in shells)s?.Dispose();}
        }
        finally{foreach(var s in owned)s?.Dispose();}
    }
    /// <summary>The plane face of a section, bounded by the very curves the side surfaces end in.</summary>
    private static Shape Cap(Spline[] edges)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeWire();
        foreach(var e in edges)
        {
            var knots=e.Knots.GroupBy(k=>k).ToArray();
            using var shape=FreeformAuthoring.CreateCurve(FreeformCurveDefinition.BSpline(e.Poles.Select(p=>new ModelPoint(p[0]/p[3],p[1]/p[3],p[2]/p[3])),knots.Select(k=>k.Key),knots.Select(k=>k.Count()),e.Degree,
                weights:e.IsRational?e.Poles.Select(p=>p[3]).ToArray():null));
            using var edge=global::OCCT.TopoDSFunctions.Edge(shape);maker.Add(edge);
            if(!maker.IsDone())throw CadMessage.Failure("Kernel.LoftSectionBoundaryNotJoined","A loft section boundary could not be joined.");
        }
        using var wire=maker.Wire();using var face=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
        if(!face.IsDone())throw CadMessage.Failure("Kernel.LoftSectionNotPlanar","A loft section is not planar.");
        using var result=face.Face();return new Shape(result);
    }
}
