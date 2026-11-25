using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <param name="SizeMm">Wanted edge length; small details get smaller elements, curved surfaces at least eight per turn.</param>
public sealed record AnalysisMeshOptions(double SizeMm,int MaximumElements=AnalysisMeshOptions.ElementLimit)
{
    public const int ElementLimit=120_000;
    public void Validate()
    {
        if(!double.IsFinite(SizeMm)||SizeMm<=0||SizeMm>1e6)throw new CadValidationException("The mesh size must be a positive number of millimetres.");
        if(MaximumElements is <1 or >ElementLimit)throw new CadValidationException($"At most {ElementLimit} elements are allowed.");
    }
}

/// <summary>Where a mesh vertex lies: inside (no face), on one face with surface parameters, on an edge with its parameter, or at a corner.</summary>
internal struct MeshSite
{
    public int[] Faces;
    /// <summary>Edge index, or -1.</summary>
    public int Edge;
    /// <summary>Corner index, or -1.</summary>
    public int Corner;
    public double U,V;
    public readonly bool IsInterior=>Faces.Length==0;
    public readonly bool On(int face)=>Array.IndexOf(Faces,face)>=0;
}

/// <summary>A linear tetrahedral mesh of the body; vertices lie on the fine triangulation and are not yet on the exact surface.</summary>
internal sealed class LinearMesh
{
    public required List<Vector3d> Points {get;init;}
    public required List<MeshSite> Sites {get;init;}
    public required List<int[]> Tets {get;set;}
    /// <summary>Edge parameters of the pieces of the body's edges, by their end vertices.</summary>
    public required Dictionary<(int,int),(int Edge,double From,double To)> Segments {get;init;}
    /// <summary>Boundary triangles, outward, with their face.</summary>
    public List<(int A,int B,int C,int Face)> Boundary {get;set;}=[];
}

/// <summary>
/// Delaunay refinement of a body given by its exact boundary: the edges are divided first, then points are added on the faces until
/// the restricted Delaunay triangulation follows them within the size and shape limits, then a body-centred lattice fills the inside.
/// The order of every step is fixed, so the same input gives the same mesh.
/// </summary>
internal sealed class TetMesher
{
    private readonly AnalysisSurface surface;
    private readonly SurfaceTree tree;
    private readonly double size,minimum;
    private readonly int limit;
    private readonly ulong seed;
    private readonly CancellationToken token;
    private readonly Action<double>? progress;
    private readonly DelaunayVolume volume;
    private readonly List<MeshSite> sites=[];
    private readonly Dictionary<(int,int),(int Edge,double From,double To)> segments=[];
    private readonly Dictionary<(int,int,int),List<(int A,int B)>> buckets=[];
    private readonly int[][] faceSets;

    private readonly double[] cornerRadius;
    private byte[] restricted=new byte[4096];
    private double[] ball=new double[6*4096];
    private int[] ballTriangle=new int[4096];
    private double bucketSize;
    private readonly double longest;
    /// <summary>Edges whose faces meet at a narrow angle: points of the faces do not divide them, or they would divide each other for ever.</summary>
    private readonly bool[] narrow;

    public TetMesher(AnalysisSurface surface,SurfaceTree tree,AnalysisMeshOptions options,ulong seed,Action<double>? progress,CancellationToken token)
    {
        this.surface=surface;this.tree=tree;size=options.SizeMm;limit=options.MaximumElements;this.seed=seed;this.token=token;this.progress=progress;
        minimum=Math.Max(size*.004,tree.Diagonal*1e-6);longest=1.05*size;bucketSize=longest;
        volume=new(tree.Min,tree.Max,size*1e-6,seed);
        for(int i=0;i<DelaunayVolume.Super;i++)sites.Add(new(){Faces=[],Edge=-1,Corner=-1});
        narrow=[..surface.Edges.Select(IsNarrow)];
        faceSets=Enumerable.Range(0,surface.FaceCount).Select(f=>new[]{f}).ToArray();cornerRadius=new double[surface.Corners.Length];
    }

    public LinearMesh Build()
    {
        Divide();progress?.Invoke(.1);
        RefineSegments();SeedFaces();RefineFaces();progress?.Invoke(.5);
        FillInside();progress?.Invoke(.7);
        RefineCells();progress?.Invoke(.85);
        return Extract();
    }
    private void Step()
    {
        token.ThrowIfCancellationRequested();
        if(volume.Points.Count>limit||volume.Count>60L*limit)
            throw new CadValidationException($"The mesh needs more than {limit} elements: choose a larger mesh size, or remove small details from the body.");
    }

    // ---- edges

    private bool IsNarrow(AnalysisEdge edge)
    {
        if(edge.Faces.Length<2)return false;
        int last=edge.Points.Length-1;
        foreach(int i in new[]{0,last/2,last-1}.Distinct())
        {
            if(i<0||i>=last)continue;
            var a=edge.Points[i];var t=edge.Points[i+1]-a;var m=a+t/2;if(t.Length<=0)continue;
            t/=t.Length;var into=new List<Vector3d>();
            foreach(int face in edge.Faces)
            {
                var hit=tree.Closest(m,k=>surface.TriangleFaces[k]==face);
                var c=(surface.Triangles[3*hit.Triangle]+surface.Triangles[3*hit.Triangle+1]+surface.Triangles[3*hit.Triangle+2])/3-m;c-=t*t.Dot(c);
                if(c.Length>0)into.Add(c/c.Length);
            }
            for(int j=1;j<into.Count;j++)if(into[0].Dot(into[j])>.25)return true;
        }
        return false;
    }
    private readonly List<double[]> lengths=[];
    private void Divide()
    {
        var corner=new int[surface.Corners.Length];
        var counts=new int[surface.Edges.Length];
        for(int e=0;e<surface.Edges.Length;e++)
        {
            var edge=surface.Edges[e];var s=new double[edge.Points.Length];double turn=0;Vector3d? previous=null;
            for(int i=1;i<s.Length;i++)
            {
                var d=edge.Points[i]-edge.Points[i-1];s[i]=s[i-1]+d.Length;
                if(d.Length<=0)continue;
                d/=d.Length;if(previous is {} p)turn+=Math.Acos(Math.Clamp(p.Dot(d),-1,1));
                previous=d;
            }
            lengths.Add(s);double length=s[^1];
            int n=Math.Max(1,(int)Math.Ceiling(length/longest-1e-6));
            // The last angle of a closed polyline is missing from the sum.
            if(edge.Start==edge.End)turn=Math.Max(turn,2*Math.PI);
            n=Math.Max(n,(int)Math.Ceiling(turn/(Math.PI/5)-.2));
            if(edge.Start==edge.End)n=Math.Max(n,4);
            counts[e]=Math.Min(n,200_000);
            double part=length/n;
            foreach(int c in new[]{edge.Start,edge.End})cornerRadius[c]=cornerRadius[c]==0?part:Math.Min(cornerRadius[c],part);
        }
        for(int c=0;c<corner.Length;c++)
        {
            corner[c]=-1;
            if(surface.CornerFaces[c].Length==0)continue;
            corner[c]=Add(surface.Corners[c],new(){Faces=[..surface.CornerFaces[c]],Edge=-1,Corner=c});
            if(corner[c]<0)throw new CadValidationException("Two corners of the body are too close together to be meshed.");
        }
        for(int e=0;e<surface.Edges.Length;e++)
        {
            Step();var edge=surface.Edges[e];double length=lengths[e][^1];int n=counts[e];
            // The same distance from a corner along each of its edges keeps sharp corners from dividing each other for ever.
            double first=n==1?length:Math.Min(cornerRadius[edge.Start],length/n),final=n==1?length:Math.Min(cornerRadius[edge.End],length/n);
            var marks=new List<double>{0};
            if(n>=2)
            {
                marks.Add(first);double rest=length-first-final;int inner=Math.Max(0,(int)Math.Ceiling(rest/(length/n)-1e-6));
                for(int i=1;i<inner;i++)marks.Add(first+rest*i/inner);
                if(rest>1e-9*length)marks.Add(length-final);
            }
            marks.Add(length);
            int from=corner[edge.Start];double parameter=0;
            for(int i=1;i<marks.Count;i++)
            {
                int to=i==marks.Count-1?corner[edge.End]:Add(At(e,marks[i]),new(){Faces=[..edge.Faces],Edge=e,Corner=-1,U=marks[i]});
                if(to<0)continue;
                AddSegment(from,to,e,parameter,marks[i]);from=to;parameter=marks[i];
            }
        }
    }
    /// <summary>The curve parameter at a length along an edge.</summary>
    public static double Parameter(AnalysisEdge edge,double[] length,double s)
    {
        int i=Array.BinarySearch(length,s);if(i>=0)return edge.Parameters[i];
        i=Math.Clamp(~i,1,length.Length-1);double d=length[i]-length[i-1];
        return d<=0?edge.Parameters[i]:edge.Parameters[i-1]+(edge.Parameters[i]-edge.Parameters[i-1])*(s-length[i-1])/d;
    }
    public double ParameterAt(int edge,double s)=>Parameter(surface.Edges[edge],lengths[edge],s);
    private Vector3d At(int e,double s)
    {
        var length=lengths[e];var points=surface.Edges[e].Points;int i=Array.BinarySearch(length,s);if(i>=0)return points[i];
        i=Math.Clamp(~i,1,length.Length-1);double d=length[i]-length[i-1];return d<=0?points[i]:points[i-1]+(points[i]-points[i-1])*((s-length[i-1])/d);
    }
    private static (int,int) Key(int a,int b)=>a<b?(a,b):(b,a);
    private void AddSegment(int a,int b,int edge,double from,double to)
    {
        segments[Key(a,b)]=a<b?(edge,from,to):(edge,to,from);
        var m=(volume.Points[a]+volume.Points[b])/2;var cell=Cell(m);
        if(!buckets.TryGetValue(cell,out var list))buckets.Add(cell,list=[]);
        list.Add(Key(a,b));
    }
    private (int,int,int) Cell(Vector3d p)=>((int)Math.Floor((p.X-tree.Min.X)/bucketSize),(int)Math.Floor((p.Y-tree.Min.Y)/bucketSize),(int)Math.Floor((p.Z-tree.Min.Z)/bucketSize));
    /// <summary>The pieces of edges whose smallest sphere contains the point.</summary>
    private List<(int A,int B)>? Encroached(Vector3d p,int except=-1)
    {
        List<(int,int)>? found=null;var c=Cell(p);
        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
            if(buckets.TryGetValue((c.Item1+x,c.Item2+y,c.Item3+z),out var list))
                foreach(var (a,b) in list)
                {
                    if(a==except||b==except||!segments.ContainsKey((a,b)))continue;
                    var pa=volume.Points[a];var pb=volume.Points[b];
                    if((pa-p).Dot(pb-p)< -1e-9*(pa-pb).Dot(pa-pb)&&!(found??=[]).Contains((a,b)))found.Add((a,b));
                }
        return found;
    }
    private bool Split((int A,int B) key)
    {
        if(!segments.TryGetValue(key,out var s))return false;
        double length=Math.Abs(s.To-s.From);
        if(length<2.5*minimum)return false;
        double middle=(s.From+s.To)/2;
        // Pieces at a corner are divided at the same lengths on all its edges.
        if(sites[key.A].Corner>=0!=sites[key.B].Corner>=0)
        {
            bool atA=sites[key.A].Corner>=0;int c=sites[atA?key.A:key.B].Corner;double r=cornerRadius[c];
            while(r>.75*length)r/=2;
            if(r>.2*length)middle=atA?s.From+Math.Sign(s.To-s.From)*r:s.To+Math.Sign(s.From-s.To)*r;
        }
        var edge=surface.Edges[s.Edge];int v=Add(At(s.Edge,middle),new(){Faces=[..edge.Faces],Edge=s.Edge,Corner=-1,U=middle});
        if(v<0)return false;
        segments.Remove(key);AddSegment(key.A,v,s.Edge,s.From,middle);AddSegment(v,key.B,s.Edge,middle,s.To);return true;
    }
    private void RefineSegments()
    {
        // Every vertex on an edge against every piece, once; later vertices check themselves when they are added.
        for(int v=DelaunayVolume.Super;v<volume.Points.Count;v++)
            Resolve(v);
    }
    /// <summary>Divides the pieces of edges that a vertex is too close to.</summary>
    private void Resolve(int v)
    {
        for(int round=0;round<24&&Encroached(volume.Points[v],v) is {} list;round++)
        {
            bool any=false;foreach(var s in list){Step();any|=Split(s);}
            if(!any)return;
        }
    }

    // ---- vertices

    private readonly List<int> fresh=[];
    private bool checkSegments;
    private int Add(Vector3d p,MeshSite site,double clearance=0)
    {
        Step();
        if(!volume.Prepare(p))return -1;
        if(volume.Clearance(p)<Math.Max(minimum,clearance))return -1;
        int v=Commit(p,site);
        if(checkSegments)Resolve(v);
        return v;
    }
    private int Commit(Vector3d p,MeshSite site)
    {
        int v=volume.Commit(p);sites.Add(site);Grow();fresh.AddRange(volume.Created);
        foreach(int t in volume.Created)
        {
            for(int i=0;i<4;i++)restricted[4*t+i]=0;
            // The facet of the old neighbour has a new tetrahedron on its other side.
            int n=volume.N[4*t+3];if(n>=0)restricted[4*n+volume.Mate(n,t)]=0;
        }
        return v;
    }
    private void Grow()
    {
        if(restricted.Length>=volume.V.Length)return;
        Array.Resize(ref restricted,volume.V.Length);Array.Resize(ref ballTriangle,volume.V.Length);Array.Resize(ref ball,6*volume.V.Length);
    }

    // ---- faces

    private void SeedFaces()
    {
        checkSegments=true;
        // A few scattered points per face start the refinement; faces that already have corners need fewer.
        var byFace=new List<int>[surface.FaceCount];
        for(int f=0;f<byFace.Length;f++)byFace[f]=[];
        for(int t=0;t<surface.TriangleFaces.Length;t++)byFace[surface.TriangleFaces[t]].Add(t);
        for(int f=0;f<byFace.Length;f++)
        {
            var list=byFace[f];if(list.Count==0)throw new CadValidationException("A face of the body has no triangulation.");
            int wanted=Math.Min(12,list.Count);
            for(int k=0;k<wanted;k++)
            {
                int t=list[(int)((k+.5)*list.Count/wanted)];var p=(surface.Triangles[3*t]+surface.Triangles[3*t+1]+surface.Triangles[3*t+2])/3;
                if(Encroached(p) is not null)continue;
                Add(p,FaceSite(t,1/3.0,1/3.0),.7*size);
            }
        }
    }
    private MeshSite FaceSite(int triangle,double b,double c)
    {
        double a=1-b-c;var uv=surface.TriangleParameters;int k=6*triangle;
        return new(){Faces=faceSets[surface.TriangleFaces[triangle]],Edge=-1,Corner=-1,U=a*uv[k]+b*uv[k+2]+c*uv[k+4],V=a*uv[k+1]+b*uv[k+3]+c*uv[k+5]};
    }
    /// <summary>Whether the dual edge of a facet meets the surface; the meeting point and its distance to the vertices are kept.</summary>
    private bool Restricted(int t,int facet)
    {
        int slot=4*t+facet;
        if(restricted[slot]!=0)return restricted[slot]==2;
        restricted[slot]=1;
        int n=volume.N[slot];int mate=-1;
        if(n>=0){mate=4*n+volume.Mate(n,t);restricted[mate]=1;}
        else return false;
        var f=DelaunayVolume.Facet[facet];int ia=volume.V[4*t+f[0]],ib=volume.V[4*t+f[1]],ic=volume.V[4*t+f[2]];
        var a=volume.Decided(ia);var b=volume.Decided(ib);var c=volume.Decided(ic);
        if(!Circle(a,b,c,out var centre,out var normal,out double r2))return false;
        double far=2.5*tree.Diagonal;
        double high=Offset(volume.Decided(volume.V[slot])),low=Offset(volume.Decided(volume.V[mate]));
        if(low>high)(low,high)=(high,low);
        double pad=1e-7*size;low=Math.Max(low,-far)-pad;high=Math.Min(high,far)+pad;
        if(high<low)return false;
        var from=centre+normal*low;var to=centre+normal*high;double prefer=Math.Clamp(-low/(high-low),0,1);
        if(tree.NearestHit(from,to,prefer) is not {} hit)return false;
        var p=from+(to-from)*hit.T;
        restricted[slot]=restricted[mate]=2;ballTriangle[slot]=ballTriangle[mate]=hit.Triangle;
        double radius=(p-a).Dot(p-a);
        for(int k=0;k<2;k++){int s=6*(k==0?slot:mate);ball[s]=p.X;ball[s+1]=p.Y;ball[s+2]=p.Z;ball[s+3]=radius;ball[s+4]=hit.B;ball[s+5]=hit.C;}
        return true;
        double Offset(Vector3d d)
        {
            var w=d-centre;double h=normal.Dot(w),q=w.Dot(w)-r2;
            return Math.Abs(h)<1e-12*Math.Sqrt(r2)?(q>=0?1:-1)*(h>=0?1:-1)*1e30:q/(2*h);
        }
    }
    internal static bool Circle(Vector3d a,Vector3d b,Vector3d c,out Vector3d centre,out Vector3d normal,out double r2)
    {
        var u=b-a;var v=c-a;var n=u.Cross(v);double d=n.Dot(n);centre=a;normal=n;r2=0;
        if(d<=1e-24*u.Dot(u)*v.Dot(v))return false;
        var w=(n.Cross(u)*v.Dot(v)+v.Cross(n)*u.Dot(u))/(2*d);centre=a+w;r2=w.Dot(w);normal=n/Math.Sqrt(d);return true;
    }
    private static int Common(int[] a,int[] b,int[] c)
    {
        foreach(int f in a)if(Array.IndexOf(b,f)>=0&&Array.IndexOf(c,f)>=0)return f;
        return -1;
    }
    private bool IsBad(int t,int facet)
    {
        if(!Restricted(t,facet))return false;
        var f=DelaunayVolume.Facet[facet];int ia=volume.V[4*t+f[0]],ib=volume.V[4*t+f[1]],ic=volume.V[4*t+f[2]];
        if(ia<DelaunayVolume.Super||ib<DelaunayVolume.Super||ic<DelaunayVolume.Super)return true;
        double r2=ball[6*(4*t+facet)+3];
        if(r2>.36*longest*longest)return true;
        if(Common(sites[ia].Faces,sites[ib].Faces,sites[ic].Faces)<0)return true;
        var a=volume.Points[ia];var b=volume.Points[ib];var c=volume.Points[ic];
        double shortest=Math.Min((a-b).Dot(a-b),Math.Min((b-c).Dot(b-c),(a-c).Dot(a-c)));
        if(r2>1.6*1.6*shortest)return true;
        if(!Circle(a,b,c,out var centre,out _,out double flat))return true;
        // The tip of a cone is never smooth; it is not divided for ever.
        if((IsTip(ia)||IsTip(ib)||IsTip(ic))&&r2<.09*size*size)return false;
        var p=Ball(t,facet);var away=p-centre;
        return away.Dot(away)>.16*.16*flat;
    }
    private bool IsTip(int v)=>sites[v].Corner>=0&&cornerRadius[sites[v].Corner]==0;
    private Vector3d Ball(int t,int facet){int s=6*(4*t+facet);return new(ball[s],ball[s+1],ball[s+2]);}
    private void RefineFaces()
    {
        var queue=new Queue<(int Tet,int Facet,int Stamp)>();
        void Push(int t){if(!volume.Alive(t))return;for(int i=0;i<4;i++)if(volume.N[4*t+i]>=0&&IsBad(t,i))queue.Enqueue((t,i,volume.Stamp[t]));}
        int guard=0;fresh.Clear();
        for(int t=0;t<volume.Count;t++)Push(t);

        while(queue.TryDequeue(out var item))
        {
            if((++guard&255)==0)Step();
            if(!volume.Alive(item.Tet)||volume.Stamp[item.Tet]!=item.Stamp||!IsBad(item.Tet,item.Facet))continue;
            int slot=6*(4*item.Tet+item.Facet);var p=Ball(item.Tet,item.Facet);int triangle=ballTriangle[4*item.Tet+item.Facet];double radius=Math.Sqrt(ball[slot+3]);
            fresh.Clear();
            if(Encroached(p) is {} list){if(!list.Any(s=>narrow[segments[s].Edge]))foreach(var s in list)Split(s);}
            // Points very near the existing ones cannot improve anything.
            else Add(p,FaceSite(triangle,ball[slot+4],ball[slot+5]),Math.Min(.3*radius,.2*size));
            foreach(int t in fresh)Push(t);
        }
    }
    // ---- inside

    /// <summary>Whether the prepared point would destroy a facet that lies on the surface.</summary>
    private bool Disturbs(Vector3d p)
    {
        foreach(int t in volume.Cavity)
            for(int i=0;i<4;i++)
            {
                if(volume.N[4*t+i]<0||!Restricted(t,i))continue;
                var f=DelaunayVolume.Facet[i];
                if(volume.V[4*t+f[0]]<DelaunayVolume.Super||volume.V[4*t+f[1]]<DelaunayVolume.Super||volume.V[4*t+f[2]]<DelaunayVolume.Super)continue;
                var d=p-Ball(t,i);if(d.Dot(d)<ball[6*(4*t+i)+3]*1.0000001)return true;
            }
        return false;
    }
    private bool AddInside(Vector3d p,double clearance)
    {
        if(Encroached(p) is not null||!volume.Prepare(p)||volume.Clearance(p)<clearance||Disturbs(p))return false;
        Commit(p,new(){Faces=[],Edge=-1,Corner=-1});return true;
    }
    private void FillInside()
    {
        double a=1.1*size;var extent=tree.Max-tree.Min;
        long nx=(long)Math.Floor(extent.X/a),ny=(long)Math.Floor(extent.Y/a),nz=(long)Math.Floor(extent.Z/a);
        if((nx+1)*(ny+1)*(nz+1)>8L*limit)throw new CadValidationException($"The mesh needs more than {limit} elements: choose a larger mesh size.");
        // Centred in the box, so that a symmetric body gets a symmetric lattice; runs through the thinnest direction last.
        var low=tree.Min+(extent-new Vector3d(nx*a,ny*a,nz*a))/2;
        for(long i=0;i<=nx;i++)
        {
            Step();
            for(long j=0;j<=ny;j++)
                for(long k=0;k<=nz;k++)
                    for(int h=0;h<2;h++)
                    {
                        var p=low+new Vector3d(i+.5*h,j+.5*h,k+.5*h)*a;
                        if(!tree.Contains(p)||tree.Closest(p,null,.5*size).Triangle>=0)continue;
                        AddInside(p,.6*size);
                    }
        }
    }
    private bool IsInside(int t)
    {
        if(volume.IsSuper(t))return false;
        for(int i=0;i<4;i++)if(sites[volume.V[4*t+i]].IsInterior)return true;
        var c=(volume.Points[volume.V[4*t]]+volume.Points[volume.V[4*t+1]]+volume.Points[volume.V[4*t+2]]+volume.Points[volume.V[4*t+3]])/4;
        return tree.Contains(c);
    }
    internal static bool Sphere(Vector3d a,Vector3d b,Vector3d c,Vector3d d,out Vector3d centre,out double r2)
    {
        var u=b-a;var v=c-a;var w=d-a;double det=2*u.Dot(v.Cross(w));centre=a;r2=0;
        if(Math.Abs(det)<=1e-12*u.Length*v.Length*w.Length)return false;
        var o=(v.Cross(w)*u.Dot(u)+w.Cross(u)*v.Dot(v)+u.Cross(v)*w.Dot(w))/det;centre=a+o;r2=o.Dot(o);return true;
    }
    private void RefineCells()
    {
        var queue=new Queue<(int Tet,int Stamp)>();
        for(int t=0;t<volume.Count;t++)if(volume.Alive(t))queue.Enqueue((t,volume.Stamp[t]));
        int guard=0;
        while(queue.TryDequeue(out var item))
        {
            if((++guard&255)==0)Step();
            int t=item.Tet;
            if(!volume.Alive(t)||volume.Stamp[t]!=item.Stamp||volume.IsSuper(t))continue;
            var a=volume.Decided(volume.V[4*t]);var b=volume.Decided(volume.V[4*t+1]);var c=volume.Decided(volume.V[4*t+2]);var d=volume.Decided(volume.V[4*t+3]);
            if(!Sphere(a,b,c,d,out var centre,out double r2))continue;
            double shortest=Math.Min(Math.Min(Square(a-b),Math.Min(Square(a-c),Square(a-d))),Math.Min(Square(b-c),Math.Min(Square(b-d),Square(c-d))));
            if(r2<=1.1*size*size&&r2<=4*shortest)continue;
            if(!tree.Contains(centre)||!IsInside(t))continue;
            if(!AddInside(centre,Math.Max(.35*Math.Sqrt(r2),minimum)))continue;
            foreach(int n in volume.Created)queue.Enqueue((n,volume.Stamp[n]));
        }
    }
    private static double Square(Vector3d v)=>v.Dot(v);

    // ---- result

    private LinearMesh Extract()
    {
        var map=new int[volume.Points.Count];Array.Fill(map,-1);var points=new List<Vector3d>();var kept=new List<MeshSite>();var tets=new List<int[]>();
        var inside=new List<int>();
        for(int t=0;t<volume.Count;t++)
        {
            if((t&1023)==0)Step();
            if(volume.Alive(t)&&IsInside(t))inside.Add(t);
        }
        if(inside.Count==0)throw new CadValidationException("No elements were found inside the body.");
        foreach(int t in inside)
        {
            var tet=new int[4];
            for(int i=0;i<4;i++)
            {
                int v=volume.V[4*t+i];if(map[v]<0){map[v]=points.Count;points.Add(volume.Points[v]);kept.Add(sites[v]);}
                tet[i]=map[v];
            }
            tets.Add(tet);
        }
        var pieces=new Dictionary<(int,int),(int,double,double)>();
        foreach(var (key,s) in segments)
        {
            int a=map[key.Item1],b=map[key.Item2];if(a<0||b<0)continue;
            pieces[Key(a,b)]=a<b?(s.Edge,s.From,s.To):(s.Edge,s.To,s.From);
        }
        return new(){Points=points,Sites=kept,Tets=tets,Segments=pieces};
    }

}
