using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <summary>One edge of the exact body: a fine polyline with the curve parameter of every point. Seams are not listed.</summary>
/// <param name="Start">Index of the corner at the first point; the same as <paramref name="End"/> for a closed edge.</param>
public sealed record AnalysisEdge(int Start,int End,ImmutableArray<int> Faces,ImmutableArray<double> Parameters,ImmutableArray<Vector3d> Points);

/// <summary>
/// The boundary of one solid as the mesher sees it: its corners, its edges and a fine triangulation of every face with surface
/// parameters. Points produced on it are put back on the exact curves and surfaces by the kernel afterwards.
/// </summary>
public sealed class AnalysisSurface
{
    public required ImmutableArray<Vector3d> Corners {get;init;}
    /// <summary>The faces around each corner.</summary>
    public required ImmutableArray<ImmutableArray<int>> CornerFaces {get;init;}
    public required ImmutableArray<AnalysisEdge> Edges {get;init;}
    /// <summary>Three points per triangle, outward oriented or not; the orientation is not used.</summary>
    public required Vector3d[] Triangles {get;init;}
    public required int[] TriangleFaces {get;init;}
    /// <summary>u,v of the three corners of every triangle.</summary>
    public required double[] TriangleParameters {get;init;}
    /// <summary>Whether a face is a plane; faces are numbered 0..n-1.</summary>
    public required ImmutableArray<bool> Planar {get;init;}
    public required ImmutableArray<double> FaceAreas {get;init;}
    /// <summary>Identity of each face in the kernel's own topology order.</summary>
    public required ImmutableArray<int> FaceIndices {get;init;}
    public required double VolumeMm3 {get;init;}
    public int FaceCount=>Planar.Length;
    public double AreaMm2=>FaceAreas.Sum();
    public const int MaximumTriangles=600_000;

    public void Validate()
    {
        int n=TriangleFaces.Length;
        if(n is <4 or >MaximumTriangles||Triangles.Length!=3*n||TriangleParameters.Length!=6*n||FaceCount<1||FaceAreas.Length!=FaceCount||FaceIndices.Length!=FaceCount||
            Corners.Length!=CornerFaces.Length||TriangleFaces.Any(f=>f<0||f>=FaceCount)||!double.IsFinite(VolumeMm3)||VolumeMm3<=0||FaceAreas.Any(a=>!double.IsFinite(a)||a<=0)||
            Triangles.Any(p=>!double.IsFinite(p.X+p.Y+p.Z)))
            throw CadMessage.Failure("Kernel.MeshBodyBoundaryFailed","The body boundary cannot be meshed.");
        foreach(var e in Edges)
            if(e.Points.Length<2||e.Points.Length!=e.Parameters.Length||e.Start<0||e.Start>=Corners.Length||e.End<0||e.End>=Corners.Length||e.Faces.IsDefaultOrEmpty||
                e.Faces.Any(f=>f<0||f>=FaceCount)||e.Points.Any(p=>!double.IsFinite(p.X+p.Y+p.Z))||e.Parameters.Any(t=>!double.IsFinite(t)))
                throw CadMessage.Failure("Kernel.MeshBodyBoundaryFailed","The body boundary cannot be meshed.");
    }
}

/// <summary>One tree per face, made when it is first needed.</summary>
internal sealed class FaceTrees(AnalysisSurface surface)
{
    private readonly SurfaceTree?[] trees=new SurfaceTree?[surface.FaceCount];
    private int[][]? lists;
    public IReadOnlyList<int> Triangles(int face)
    {
        if(lists is null)
        {
            var build=new List<int>[surface.FaceCount];for(int f=0;f<build.Length;f++)build[f]=[];
            for(int t=0;t<surface.TriangleFaces.Length;t++)build[surface.TriangleFaces[t]].Add(t);
            lists=[..build.Select(b=>b.ToArray())];
        }
        return lists[face];
    }
    /// <summary>The closest point of a face, with the triangle of the whole surface it lies on.</summary>
    public (double Distance,Vector3d Point,int Triangle,double B,double C) Closest(int face,Vector3d p,double limit=double.MaxValue)
    {
        var list=Triangles(face);
        var own=trees[face]??=new([..list.SelectMany(t=>new[]{surface.Triangles[3*t],surface.Triangles[3*t+1],surface.Triangles[3*t+2]})]);
        var hit=own.Closest(p,limit);return hit with{Triangle=hit.Triangle<0?-1:list[hit.Triangle]};
    }
}

/// <summary>Bounding box tree over the triangles of an <see cref="AnalysisSurface"/>.</summary>
internal sealed class SurfaceTree
{
    private readonly Vector3d[] points;
    private readonly int[] order;
    private readonly double[] box;
    private readonly int[] left;
    private readonly int[] start;
    private readonly int[] count;
    private int nodes;
    public Vector3d Min {get;}
    public Vector3d Max {get;}
    public double Diagonal=>(Max-Min).Length;
    public SurfaceTree(Vector3d[] points)
    {
        this.points=points;int n=points.Length/3;order=new int[n];var centre=new Vector3d[n];
        for(int i=0;i<n;i++){order[i]=i;centre[i]=(points[3*i]+points[3*i+1]+points[3*i+2])/3;}
        int capacity=Math.Max(1,2*n);box=new double[6*capacity];left=new int[capacity];start=new int[capacity];count=new int[capacity];
        Build(0,n,centre);
        Min=new(box[0],box[1],box[2]);Max=new(box[3],box[4],box[5]);
    }
    private int Build(int from,int to,Vector3d[] centre)
    {
        int node=nodes++;double x0=double.MaxValue,y0=x0,z0=x0,x1=-x0,y1=-x0,z1=-x0;
        for(int i=from;i<to;i++)
            for(int k=0;k<3;k++)
            {
                var p=points[3*order[i]+k];x0=Math.Min(x0,p.X);y0=Math.Min(y0,p.Y);z0=Math.Min(z0,p.Z);x1=Math.Max(x1,p.X);y1=Math.Max(y1,p.Y);z1=Math.Max(z1,p.Z);
            }
        (box[6*node],box[6*node+1],box[6*node+2],box[6*node+3],box[6*node+4],box[6*node+5])=(x0,y0,z0,x1,y1,z1);
        start[node]=from;count[node]=to-from;
        if(to-from<=4)return node;
        double dx=x1-x0,dy=y1-y0,dz=z1-z0;int axis=dx>=dy&&dx>=dz?0:dy>=dz?1:2;
        double Key(int t)=>axis==0?centre[t].X:axis==1?centre[t].Y:centre[t].Z;
        Array.Sort(order,from,to-from,Comparer<int>.Create((a,b)=>{int c=Key(a).CompareTo(Key(b));return c!=0?c:a.CompareTo(b);}));
        int middle=(from+to)/2;count[node]=0;
        Build(from,middle,centre);left[node]=Build(middle,to,centre);return node;
    }
    /// <summary>The hit of a segment nearest to a parameter value; the ends count.</summary>
    public (double T,int Triangle,double B,double C)? NearestHit(Vector3d a,Vector3d b,double prefer)
    {
        var d=b-a;(double T,int Triangle,double B,double C)? best=null;double distance=double.MaxValue;
        Span<int> stack=stackalloc int[64];int top=0;stack[top++]=0;
        while(top>0)
        {
            int node=stack[--top];if(!Overlaps(node,a,d,0,1))continue;
            if(count[node]>0)
            {
                for(int i=start[node];i<start[node]+count[node];i++)
                {
                    int t=order[i];
                    if(!Cross(t,a,d,out double s,out double u,out double v,1e-9)||s<0||s>1)continue;
                    double e=Math.Abs(s-prefer);
                    if(e<distance||e==distance&&t<best!.Value.Triangle){distance=e;best=(s,t,u,v);}
                }
            }
            else{stack[top++]=left[node];stack[top++]=node+1;}
        }
        return best;
    }
    private static readonly Vector3d[] Rays=[new(.5377143,.2193217,.8141137),new(-.3021173,.8619439,.4071151),new(.1371911,-.5911731,.7947912),new(.7712233,.1233119,-.6245171),new(-.6611171,-.4190311,-.6222111)];
    /// <summary>Whether a point lies inside the closed surface: the parity of three clean rays decides.</summary>
    public bool Contains(Vector3d p)
    {
        if(p.X<=Min.X||p.Y<=Min.Y||p.Z<=Min.Z||p.X>=Max.X||p.Y>=Max.Y||p.Z>=Max.Z)return false;
        int inside=0,votes=0;
        foreach(var ray in Rays)
        {
            if(!Parity(p,ray*(2*Diagonal),out bool odd))continue;
            votes++;if(odd)inside++;
            if(votes==3)break;
        }
        return 2*inside>votes;
    }
    private bool Parity(Vector3d a,Vector3d d,out bool odd)
    {
        odd=false;Span<int> stack=stackalloc int[64];int top=0;stack[top++]=0;
        while(top>0)
        {
            int node=stack[--top];if(!Overlaps(node,a,d,0,1))continue;
            if(count[node]>0)
            {
                for(int i=start[node];i<start[node]+count[node];i++)
                {
                    if(!Cross(order[i],a,d,out double s,out double u,out double v,1e-9)||s<0||s>1)continue;
                    if(u<1e-9||v<1e-9||u+v>1-1e-9||s<1e-12)return false;
                    odd=!odd;
                }
            }
            else{stack[top++]=left[node];stack[top++]=node+1;}
        }
        return true;
    }
    private bool Cross(int t,Vector3d a,Vector3d d,out double s,out double u,out double v,double margin)
    {
        var p=points[3*t];var e1=points[3*t+1]-p;var e2=points[3*t+2]-p;var q=d.Cross(e2);double det=e1.Dot(q);s=u=v=0;
        if(Math.Abs(det)<=1e-14*e1.Length*e2.Length*d.Length)return false;
        var w=a-p;u=w.Dot(q)/det;if(u< -margin||u>1+margin)return false;
        var r=w.Cross(e1);v=d.Dot(r)/det;if(v< -margin||u+v>1+margin)return false;
        s=e2.Dot(r)/det;return true;
    }
    private bool Overlaps(int node,Vector3d a,Vector3d d,double t0,double t1)
    {
        int b=6*node;double pad=1e-9*(Math.Abs(box[b+3]-box[b])+Math.Abs(box[b+4]-box[b+1])+Math.Abs(box[b+5]-box[b+2]))+1e-12;
        return Slab(a.X,d.X,box[b]-pad,box[b+3]+pad,ref t0,ref t1)&&Slab(a.Y,d.Y,box[b+1]-pad,box[b+4]+pad,ref t0,ref t1)&&Slab(a.Z,d.Z,box[b+2]-pad,box[b+5]+pad,ref t0,ref t1);
        static bool Slab(double o,double d,double lo,double hi,ref double t0,ref double t1)
        {
            if(d==0)return o>=lo&&o<=hi;
            double x=(lo-o)/d,y=(hi-o)/d;if(x>y)(x,y)=(y,x);
            t0=Math.Max(t0,x);t1=Math.Min(t1,y);return t0<=t1;
        }
    }
    /// <summary>The closest point of the surface; no triangle when it is not nearer than the limit.</summary>
    public (double Distance,Vector3d Point,int Triangle,double B,double C) Closest(Vector3d p,double limit=double.MaxValue)
    {
        double best=limit==double.MaxValue?limit:limit*limit;int triangle=-1;Vector3d point=p;double bb=0,bc=0;
        Span<int> stack=stackalloc int[64];int top=0;stack[top++]=0;
        while(top>0)
        {
            int node=stack[--top];if(BoxDistance(node,p)>=best)continue;
            if(count[node]>0)
            {
                for(int i=start[node];i<start[node]+count[node];i++)
                {
                    int t=order[i];
                    var q=OnTriangle(p,points[3*t],points[3*t+1],points[3*t+2],out double b,out double c);double d=(q-p).Dot(q-p);
                    if(d<best||d==best&&t<triangle){best=d;triangle=t;point=q;bb=b;bc=c;}
                }
            }
            else
            {
                int l=node+1,r=left[node];
                if(BoxDistance(l,p)<BoxDistance(r,p)){stack[top++]=r;stack[top++]=l;}else{stack[top++]=l;stack[top++]=r;}
            }
        }
        return (triangle<0?double.MaxValue:Math.Sqrt(best),point,triangle,bb,bc);
    }
    private double BoxDistance(int node,Vector3d p)
    {
        int b=6*node;double x=Math.Max(0,Math.Max(box[b]-p.X,p.X-box[b+3])),y=Math.Max(0,Math.Max(box[b+1]-p.Y,p.Y-box[b+4])),z=Math.Max(0,Math.Max(box[b+2]-p.Z,p.Z-box[b+5]));
        return x*x+y*y+z*z;
    }
    private static Vector3d OnTriangle(Vector3d p,Vector3d a,Vector3d b,Vector3d c,out double v,out double w)
    {
        var ab=b-a;var ac=c-a;var ap=p-a;double d1=ab.Dot(ap),d2=ac.Dot(ap);v=w=0;
        if(d1<=0&&d2<=0)return a;
        var bp=p-b;double d3=ab.Dot(bp),d4=ac.Dot(bp);
        if(d3>=0&&d4<=d3){v=1;return b;}
        double vc=d1*d4-d3*d2;
        if(vc<=0&&d1>=0&&d3<=0){v=d1/(d1-d3);return a+ab*v;}
        var cp=p-c;double d5=ab.Dot(cp),d6=ac.Dot(cp);
        if(d6>=0&&d5<=d6){w=1;return c;}
        double vb=d5*d2-d1*d6;
        if(vb<=0&&d2>=0&&d6<=0){w=d2/(d2-d6);return a+ac*w;}
        double va=d3*d6-d5*d4;
        if(va<=0&&d4-d3>=0&&d5-d6>=0){w=(d4-d3)/(d4-d3+(d5-d6));v=1-w;return b+(c-b)*w;}
        double sum=va+vb+vc;
        if(sum==0)return a;
        v=vb/sum;w=vc/sum;return a+ab*v+ac*w;
    }
}
