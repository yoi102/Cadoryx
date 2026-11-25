using System.Numerics;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <summary>
/// Incremental Delaunay tetrahedralisation. Decisions are exact: they are taken on integer coordinates that differ from the real
/// ones by about a millionth of the mesh size (a fixed pseudo-random offset that also breaks ties), so the structure is always
/// consistent; measurements use the real coordinates.
/// </summary>
internal sealed class DelaunayVolume
{
    public const int Super=4;
    public static readonly int[][] Facet=[[1,3,2],[0,2,3],[0,3,1],[0,1,2]];
    private readonly double scale,jitter;
    private readonly Vector3d origin;
    private ulong random;
    public List<Vector3d> Points {get;}=[];
    private readonly List<(double X,double Y,double Z)> grid=[];
    public int[] V=new int[4096];
    public int[] N=new int[4096];
    /// <summary>Changes whenever a slot is reused, so that queued work on a removed tetrahedron is recognised.</summary>
    public int[] Stamp=new int[1024];
    private readonly Stack<int> free=new();
    public int Count {get;private set;}
    private int last;
    private int[] mark=new int[1024];
    private int stamp;
    private readonly List<int> cavity=[];
    private readonly List<(int Tet,int Facet)> rim=[];
    private readonly Dictionary<(int,int),(int Tet,int Facet)> links=[];
    public List<int> Created {get;}=[];
    /// <summary>The position the decisions were taken with; spheres through it are empty even where the real points lie on one circle.</summary>
    public Vector3d Decided(int v){var g=grid[v];return origin+new Vector3d(g.X,g.Y,g.Z)/scale;}

    public DelaunayVolume(Vector3d min,Vector3d max,double jitter,ulong seed)
    {
        origin=(min+max)/2;double extent=Math.Max(max.X-min.X,Math.Max(max.Y-min.Y,max.Z-min.Z));
        scale=Math.Pow(2,38)/(40*extent);this.jitter=jitter*scale;random=seed*0x9E3779B97F4A7C15UL+0x1234567;
        double r=40*extent;
        Span<Vector3d> far=[new(r,r,r),new(r,-r,-r),new(-r,r,-r),new(-r,-r,r)];
        foreach(var f in far){Points.Add(origin+f*.9);grid.Add((Math.Round(f.X*.9*scale),Math.Round(f.Y*.9*scale),Math.Round(f.Z*.9*scale)));}
        int t=Allocate();(V[0],V[1],V[2],V[3])=(0,1,2,3);
        if(Orient(0,1,2,3)<0)(V[2],V[3])=(V[3],V[2]);
        for(int i=0;i<4;i++)N[i]=-1;
        last=t;
    }
    private double Next()
    {
        random+=0x9E3779B97F4A7C15UL;ulong z=random;z=(z^(z>>30))*0xBF58476D1CE4E5B9UL;z=(z^(z>>27))*0x94D049BB133111EBUL;z^=z>>31;
        return (z>>11)/(double)(1UL<<53)-.5;
    }
    private int Allocate()
    {
        if(free.TryPop(out int t))return t;
        t=Count++;
        if(4*Count>V.Length){Array.Resize(ref V,2*V.Length);Array.Resize(ref N,2*N.Length);Array.Resize(ref Stamp,V.Length/4);Array.Resize(ref mark,V.Length/4);}
        return t;
    }
    public bool Alive(int t)=>V[4*t]>=0;
    public bool IsSuper(int t)=>V[4*t]<Super||V[4*t+1]<Super||V[4*t+2]<Super||V[4*t+3]<Super;
    /// <summary>The facet of the neighbour that leads back to this tetrahedron.</summary>
    public int Mate(int neighbour,int tet){for(int i=0;i<4;i++)if(N[4*neighbour+i]==tet)return i;return -1;}

    private int Orient(int a,int b,int c,int d)=>Orient(grid[a],grid[b],grid[c],grid[d]);
    private static int Orient((double X,double Y,double Z) a,(double X,double Y,double Z) b,(double X,double Y,double Z) c,(double X,double Y,double Z) d)
    {
        double bx=b.X-a.X,by=b.Y-a.Y,bz=b.Z-a.Z,cx=c.X-a.X,cy=c.Y-a.Y,cz=c.Z-a.Z,dx=d.X-a.X,dy=d.Y-a.Y,dz=d.Z-a.Z;
        double m1=by*cz,m2=bz*cy,m3=bz*cx,m4=bx*cz,m5=bx*cy,m6=by*cx;
        double det=dx*(m1-m2)+dy*(m3-m4)+dz*(m5-m6);
        double bound=8e-16*(Math.Abs(dx)*(Math.Abs(m1)+Math.Abs(m2))+Math.Abs(dy)*(Math.Abs(m3)+Math.Abs(m4))+Math.Abs(dz)*(Math.Abs(m5)+Math.Abs(m6)));
        if(det>bound)return 1;
        if(det< -bound)return -1;
        Int128 X(double v)=>(Int128)v;
        var exact=X(dx)*(X(by)*X(cz)-X(bz)*X(cy))+X(dy)*(X(bz)*X(cx)-X(bx)*X(cz))+X(dz)*(X(bx)*X(cy)-X(by)*X(cx));
        return Int128.Sign(exact);
    }
    /// <summary>Positive when e lies inside the sphere of a positively oriented tetrahedron.</summary>
    private int InSphere(int t,(double X,double Y,double Z) e)
    {
        var a=grid[V[4*t]];var b=grid[V[4*t+1]];var c=grid[V[4*t+2]];var d=grid[V[4*t+3]];
        double aex=a.X-e.X,bex=b.X-e.X,cex=c.X-e.X,dex=d.X-e.X,aey=a.Y-e.Y,bey=b.Y-e.Y,cey=c.Y-e.Y,dey=d.Y-e.Y,aez=a.Z-e.Z,bez=b.Z-e.Z,cez=c.Z-e.Z,dez=d.Z-e.Z;
        double ab=aex*bey-bex*aey,bc=bex*cey-cex*bey,cd=cex*dey-dex*cey,da=dex*aey-aex*dey,ac=aex*cey-cex*aey,bd=bex*dey-dex*bey;
        double abc=aez*bc-bez*ac+cez*ab,bcd=bez*cd-cez*bd+dez*bc,cda=cez*da+dez*ac+aez*cd,dab=dez*ab+aez*bd+bez*da;
        double al=aex*aex+aey*aey+aez*aez,bl=bex*bex+bey*bey+bez*bez,cl=cex*cex+cey*cey+cez*cez,dl=dex*dex+dey*dey+dez*dez;
        double det=dl*abc-cl*dab+(bl*cda-al*bcd);
        double A(double v)=>Math.Abs(v);
        double pab=A(aex*bey)+A(bex*aey),pbc=A(bex*cey)+A(cex*bey),pcd=A(cex*dey)+A(dex*cey),pda=A(dex*aey)+A(aex*dey),pac=A(aex*cey)+A(cex*aey),pbd=A(bex*dey)+A(dex*bey);
        double permanent=(pcd*A(bez)+pbd*A(cez)+pbc*A(dez))*al+(pda*A(cez)+pac*A(dez)+pcd*A(aez))*bl+(pab*A(dez)+pbd*A(aez)+pda*A(bez))*cl+(pbc*A(aez)+pac*A(bez)+pab*A(cez))*dl;
        double bound=2e-15*permanent;
        // Shewchuk's determinant is positive inside when orient3d is positive by his convention, which is the opposite of ours.
        if(det>bound)return -1;
        if(det< -bound)return 1;
        BigInteger X(double v)=>new(v);
        BigInteger Xab=X(aex)*X(bey)-X(bex)*X(aey),Xbc=X(bex)*X(cey)-X(cex)*X(bey),Xcd=X(cex)*X(dey)-X(dex)*X(cey),Xda=X(dex)*X(aey)-X(aex)*X(dey),Xac=X(aex)*X(cey)-X(cex)*X(aey),Xbd=X(bex)*X(dey)-X(dex)*X(bey);
        BigInteger Xabc=X(aez)*Xbc-X(bez)*Xac+X(cez)*Xab,Xbcd=X(bez)*Xcd-X(cez)*Xbd+X(dez)*Xbc,Xcda=X(cez)*Xda+X(dez)*Xac+X(aez)*Xcd,Xdab=X(dez)*Xab+X(aez)*Xbd+X(bez)*Xda;
        BigInteger Lift(double x,double y,double z)=>X(x)*X(x)+X(y)*X(y)+X(z)*X(z);
        var exact=Lift(dex,dey,dez)*Xabc-Lift(cex,cey,cez)*Xdab+Lift(bex,bey,bez)*Xcda-Lift(aex,aey,aez)*Xbcd;
        return -exact.Sign;
    }
    private (double X,double Y,double Z) Snap(Vector3d p)=>(Math.Round((p.X-origin.X)*scale+Next()*jitter),Math.Round((p.Y-origin.Y)*scale+Next()*jitter),Math.Round((p.Z-origin.Z)*scale+Next()*jitter));

    private (double X,double Y,double Z) pending;
    /// <summary>Finds the tetrahedra whose spheres contain the point; nothing changes yet.</summary>
    public bool Prepare(Vector3d p)
    {
        for(int attempt=0;attempt<8;attempt++)
        {
            pending=Snap(p);
            if(Locate() is not {} first)continue;
            stamp++;cavity.Clear();rim.Clear();cavity.Add(first);mark[first]=stamp;
            for(int k=0;k<cavity.Count;k++)
                for(int i=0;i<4;i++)
                {
                    int n=N[4*cavity[k]+i];
                    if(n>=0&&mark[n]!=stamp&&InSphere(n,pending)>0){mark[n]=stamp;cavity.Add(n);}
                }
            bool star=true;
            foreach(int t in cavity)
                for(int i=0;i<4&&star;i++)
                {
                    int n=N[4*t+i];if(n>=0&&mark[n]==stamp)continue;
                    var f=Facet[i];
                    if(Orient(grid[V[4*t+f[0]]],grid[V[4*t+f[1]]],grid[V[4*t+f[2]]],pending)<=0)star=false;
                    rim.Add((t,i));
                }
            if(star)return true;
        }
        return false;
    }
    public IReadOnlyList<int> Cavity=>cavity;
    private int? Locate()
    {
        int t=last;if(!Alive(t))for(t=0;!Alive(t);t++){}
        for(int step=0;step<4*Count+100;step++)
        {
            bool moved=false;
            for(int k=0;k<4;k++)
            {
                int i=(k+step)&3;var f=Facet[i];
                if(Orient(grid[V[4*t+f[0]]],grid[V[4*t+f[1]]],grid[V[4*t+f[2]]],pending)>=0)continue;
                int n=N[4*t+i];if(n<0)return null;
                t=n;moved=true;break;
            }
            if(!moved)return InSphere(t,pending)>0?t:null;
        }
        return null;
    }
    /// <summary>The distance from the prepared point to the nearest vertex of its cavity.</summary>
    public double Clearance(Vector3d p)
    {
        double best=double.MaxValue;
        foreach(int t in cavity)for(int i=0;i<4;i++){int v=V[4*t+i];if(v>=Super){var d=Points[v]-p;best=Math.Min(best,d.Dot(d));}}
        return Math.Sqrt(best);
    }
    /// <summary>Inserts the prepared point.</summary>
    public int Commit(Vector3d p)
    {
        int vertex=Points.Count;Points.Add(p);grid.Add(pending);Created.Clear();links.Clear();
        var outer=new (int A,int B,int C,int Neighbour,int Back)[rim.Count];
        for(int k=0;k<rim.Count;k++)
        {
            var (t,i)=rim[k];var f=Facet[i];int n=N[4*t+i];outer[k]=(V[4*t+f[0]],V[4*t+f[1]],V[4*t+f[2]],n,n<0?-1:Mate(n,t));
        }
        foreach(int t in cavity){V[4*t]=-1;Stamp[t]++;free.Push(t);}
        foreach(var (a,b,c,n,back) in outer)
        {
            int t=Allocate();V[4*t]=a;V[4*t+1]=b;V[4*t+2]=c;V[4*t+3]=vertex;Stamp[t]++;
            N[4*t+3]=n;if(n>=0)N[4*n+back]=t;
            Link(t,0,b,c);Link(t,1,a,c);Link(t,2,a,b);Created.Add(t);last=t;
        }
        return vertex;
        void Link(int t,int facet,int p,int q)
        {
            var key=p<q?(p,q):(q,p);
            if(links.Remove(key,out var other)){N[4*t+facet]=other.Tet;N[4*other.Tet+other.Facet]=t;}
            else links.Add(key,(t,facet));
        }
    }
    public bool Insert(Vector3d p){if(!Prepare(p))return false;Commit(p);return true;}
}
