using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions.Analysis;

/// <summary>Improves the worst elements of a mesh by removing edges, swapping facets and moving vertices; the boundary keeps its shape.</summary>
internal sealed class MeshOptimizer
{
    /// <summary>The smallest sine of a dihedral angle the improvement aims at.</summary>
    private const double Target=.36;
    private readonly LinearMesh mesh;
    private readonly AnalysisSurface surface;
    private readonly List<int[]?> tets;
    private readonly List<List<int>> around;
    private readonly Dictionary<(int,int,int),int> facets=[];
    private readonly CancellationToken token;
    private readonly List<Vector3d> points;
    private readonly FaceTrees faceTrees;
    /// <summary>Counts the changes around every vertex, so that a vertex that could not be improved is not tried again in vain.</summary>
    private readonly List<int> changes,tried;

    public MeshOptimizer(LinearMesh mesh,AnalysisSurface surface,FaceTrees faceTrees,CancellationToken token)
    {
        this.mesh=mesh;this.surface=surface;this.faceTrees=faceTrees;this.token=token;points=mesh.Points;tets=[..mesh.Tets];
        around=[..points.Select(_=>new List<int>())];changes=[..points.Select(_=>0)];tried=[..points.Select(_=>-1)];
        for(int t=0;t<tets.Count;t++)Register(t);
    }
    private static (int,int,int) Key(int a,int b,int c)
    {
        if(a>b)(a,b)=(b,a);
        if(b>c)(b,c)=(c,b);
        if(a>b)(a,b)=(b,a);
        return (a,b,c);
    }
    private static IEnumerable<(int,int,int)> Facets(int[] t){foreach(var f in DelaunayVolume.Facet)yield return Key(t[f[0]],t[f[1]],t[f[2]]);}
    private void Register(int index)
    {
        var t=tets[index]!;foreach(int v in t){around[v].Add(index);changes[v]++;}
        foreach(var f in Facets(t))facets[f]=facets.GetValueOrDefault(f)+1;
    }
    private void Remove(int index)
    {
        var t=tets[index]!;foreach(int v in t)around[v].Remove(index);
        foreach(var f in Facets(t)){int n=facets[f]-1;if(n==0)facets.Remove(f);else facets[f]=n;}
        tets[index]=null;
    }
    private void Replace(IReadOnlyList<int> old,List<int[]> added){foreach(int t in old)Remove(t);foreach(var t in added){tets.Add(t);Register(tets.Count-1);}}
    private bool IsBoundary((int,int,int) f)=>facets.GetValueOrDefault(f)==1;

    /// <summary>The smallest sine of the six dihedral angles; negative for an inverted element.</summary>
    public static double Quality(Vector3d a,Vector3d b,Vector3d c,Vector3d d)
    {
        var ab=b-a;var ac=c-a;var ad=d-a;var bc=c-b;var bd=d-b;
        double volume=ab.Dot(ac.Cross(ad));// six times
        double na=bc.Cross(bd).Length,nb=ac.Cross(ad).Length,nc=ab.Cross(ad).Length,nd=ab.Cross(ac).Length;
        double q=ab.Length/(nc*nd);q=Math.Min(q,ac.Length/(nb*nd));q=Math.Min(q,ad.Length/(nb*nc));
        q=Math.Min(q,bc.Length/(na*nd));q=Math.Min(q,bd.Length/(na*nc));q=Math.Min(q,(d-c).Length/(na*nb));
        double result=volume*q;return double.IsFinite(result)?result:-1;
    }
    private double Quality(int[] t)=>Quality(points[t[0]],points[t[1]],points[t[2]],points[t[3]]);
    private double Quality(int a,int b,int c,int d)=>Quality(points[a],points[b],points[c],points[d]);
    private double Volume6(int[] t){var a=points[t[0]];return (points[t[1]]-a).Dot((points[t[2]]-a).Cross(points[t[3]]-a));}

    public void Run()
    {
        Peel();
        for(int pass=0;pass<9;pass++)
        {
            token.ThrowIfCancellationRequested();
            var bad=new List<(double Q,int T)>();
            for(int t=0;t<tets.Count;t++)if(tets[t] is {} tet){double q=Quality(tet);if(q<Target)bad.Add((q,t));}
            bad.Sort();bool changed=false;int step=0;
            foreach(var (_,t) in bad)
            {
                if((++step&127)==0)token.ThrowIfCancellationRequested();
                if(tets[t] is not {} tet||Quality(tet)>=Target)continue;
                changed|=Improve(t,tet);
            }
            changed|=Peel();
            if(!changed)break;
        }
        SplitCurved();
        for(int pass=0;pass<3;pass++)
            for(int t=0;t<tets.Count;t++)
                if(tets[t] is {} tet&&Quality(tet)<Target)foreach(int v in tet)Move(v);
        Finish();
    }
    /// <summary>
    /// An element with two boundary triangles across a smooth edge would be flat there once its sides are curved; it is divided at
    /// its centre, so that every new element has one boundary triangle.
    /// </summary>
    private void SplitCurved()
    {
        int count=tets.Count;Span<int> open=stackalloc int[4];
        for(int t=0;t<count;t++)
        {
            if(tets[t] is not {} tet)continue;
            int n=0;for(int i=0;i<4;i++){var f=DelaunayVolume.Facet[i];if(IsBoundary(Key(tet[f[0]],tet[f[1]],tet[f[2]])))open[n++]=i;}
            if(n<2)continue;
            bool smooth=false;
            for(int i=0;i<n&&!smooth;i++)
                for(int j=i+1;j<n&&!smooth;j++)
                {
                    // The common edge joins the two vertices that face neither triangle.
                    int k=0;while(k==open[i]||k==open[j])k++;
                    int l=6-open[i]-open[j]-k,a=tet[k],b=tet[l];
                    if(surface.Planar[FaceOf(tet,open[i])]&&surface.Planar[FaceOf(tet,open[j])])continue;
                    smooth=!mesh.Segments.ContainsKey(Order(a,b))||Outward(tet,open[i]).Dot(Outward(tet,open[j]))>.7;
                }
            if(!smooth)continue;
            int g=points.Count;points.Add((points[tet[0]]+points[tet[1]]+points[tet[2]]+points[tet[3]])/4);mesh.Sites.Add(new(){Faces=[],Edge=-1,Corner=-1});around.Add([]);changes.Add(0);tried.Add(-1);
            Replace([t],[..DelaunayVolume.Facet.Select(f=>new[]{tet[f[0]],tet[f[1]],tet[f[2]],g})]);
        }
        int FaceOf(int[] tet,int i){var f=DelaunayVolume.Facet[i];return mesh.Sites[tet[f[0]]].Faces.FirstOrDefault(x=>mesh.Sites[tet[f[1]]].On(x)&&mesh.Sites[tet[f[2]]].On(x),0);}
        Vector3d Outward(int[] tet,int i){var f=DelaunayVolume.Facet[i];var a=points[tet[f[0]]];var m=(points[tet[f[2]]]-a).Cross(points[tet[f[1]]]-a);return m/m.Length;}
    }
    private bool Improve(int index,int[] tet)
    {
        for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)if(RemoveEdge(tet[i],tet[j]))return true;
        for(int i=0;i<4;i++)if(SwapFacet(index,i))return true;
        bool moved=false;
        foreach(int v in tet)moved|=Move(v);
        return moved;
    }

    // ---- flat elements on the boundary

    private int[]? CommonFaces(int[] t)
    {
        List<int>? common=null;
        foreach(int f in mesh.Sites[t[0]].Faces)
            if(mesh.Sites[t[1]].On(f)&&mesh.Sites[t[2]].On(f)&&mesh.Sites[t[3]].On(f))(common??=[]).Add(f);
        return common?.ToArray();
    }
    /// <summary>Removes the thin elements whose vertices all lie on one face: the other side of them follows the face as well.</summary>
    private bool Peel()
    {
        bool any=false,again=true;
        while(again)
        {
            again=false;
            for(int t=0;t<tets.Count;t++)
            {
                if(tets[t] is not {} tet||CommonFaces(tet) is not {} common)continue;
                double longest=0;for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)longest=Math.Max(longest,(points[tet[i]]-points[tet[j]]).Length);
                bool planar=common.Any(f=>surface.Planar[f]);
                double flat=Math.Abs(Volume6(tet))/(longest*longest*longest);
                if(flat>(planar?1e-5:.06)||!planar&&Quality(tet)>.3)continue;
                var open=new List<int>();for(int i=0;i<4;i++){var f=DelaunayVolume.Facet[i];if(IsBoundary(Key(tet[f[0]],tet[f[1]],tet[f[2]])))open.Add(i);}
                bool remove=false;
                if(open.Count==1)
                {
                    int apex=tet[open[0]];remove=!OnBoundary(apex,t);
                }
                else if(open.Count==2)
                {
                    // The edge that becomes part of the boundary joins the two vertices opposite the open facets.
                    int a=tet[open[0]],b=tet[open[1]];int c=tet.First(v=>v!=a&&v!=b),d=tet.First(v=>v!=a&&v!=b&&v!=c);
                    remove=!mesh.Segments.ContainsKey(Order(c,d))&&Ring(a,b) is {Closed:true};
                }
                else if(open.Count==3)
                {
                    int shut=Enumerable.Range(0,4).First(i=>!open.Contains(i));int v=tet[shut];
                    remove=around[v].Count==1&&mesh.Sites[v].Edge<0&&mesh.Sites[v].Corner<0;
                }
                else if(open.Count==4)remove=true;
                if(remove){Remove(t);any=again=true;}
            }
        }
        return any;
    }
    private static (int,int) Order(int a,int b)=>a<b?(a,b):(b,a);
    private bool OnBoundary(int v,int except)
    {
        foreach(int t in around[v])
        {
            if(t==except)continue;
            foreach(var f in Facets(tets[t]!))if((f.Item1==v||f.Item2==v||f.Item3==v)&&IsBoundary(f))return true;
        }
        return false;
    }

    // ---- swaps

    private sealed record EdgeRing(List<int> Tets,List<int> Vertices,bool Closed);
    /// <summary>The elements around an edge and the vertices facing it, in order.</summary>
    private EdgeRing? Ring(int a,int b)
    {
        var members=new List<int>();foreach(int t in around[a])if(Array.IndexOf(tets[t]!,b)>=0)members.Add(t);
        if(members.Count==0||members.Count>12)return null;
        var next=new Dictionary<int,(int To,int Tet)>();var incoming=new HashSet<int>();
        foreach(int t in members)
        {
            var tet=tets[t]!;int p=-1,q=-1;foreach(int v in tet)if(v!=a&&v!=b){if(p<0)p=v;else q=v;}
            if(!Positive(tet,a,b,p,q))(p,q)=(q,p);
            if(!next.TryAdd(p,(q,t))||!incoming.Add(q))return null;
        }
        int start=-1;foreach(int p in next.Keys)if(!incoming.Contains(p)){if(start>=0)return null;start=p;}
        bool closed=start<0;if(closed)start=next.Keys.First();
        var vertices=new List<int>{start};var ordered=new List<int>();int at=start;
        while(next.TryGetValue(at,out var n)){ordered.Add(n.Tet);at=n.To;if(at==start)break;vertices.Add(at);if(vertices.Count>members.Count+1)return null;}
        return ordered.Count==members.Count?new(ordered,vertices,closed):null;
    }
    private static bool Positive(int[] tet,int a,int b,int p,int q)
    {
        // The parity of the permutation, so that flat elements are handled as well.
        Span<int> order=[Array.IndexOf(tet,a),Array.IndexOf(tet,b),Array.IndexOf(tet,p),Array.IndexOf(tet,q)];
        int inversions=0;for(int i=0;i<4;i++)for(int j=i+1;j<4;j++)if(order[i]>order[j])inversions++;
        return (inversions&1)==0;
    }
    private bool RemoveEdge(int a,int b)
    {
        if(mesh.Segments.ContainsKey(Order(a,b))||Ring(a,b) is not {} ring)return false;
        var r=ring.Vertices;int m=r.Count;if(m is <3 or >9)return false;
        if(!ring.Closed)
        {
            // A boundary edge inside one planar face may be swapped in that face.
            int first=r[0],last=r[^1];
            if(CommonFaces([a,b,first,last]) is not {} common||!common.Any(f=>surface.Planar[f]))return false;
            double size=(points[a]-points[b]).Length;var n=(points[b]-points[a]).Cross(points[first]-points[a]);double nl=n.Length;
            if(nl<=0||Math.Abs(n.Dot(points[last]-points[a]))/nl>1e-9*size)return false;
            if(facets.ContainsKey(Key(a,first,last))||facets.ContainsKey(Key(b,first,last)))return false;
        }
        double old=double.MaxValue,volume=0;foreach(int t in ring.Tets){old=Math.Min(old,Quality(tets[t]!));volume+=Volume6(tets[t]!);}
        if(old>=Target)return false;
        // The best triangulation of the ring, by the worst element it gives.
        var best=new double[m,m];var cut=new int[m,m];
        for(int length=2;length<m;length++)
            for(int i=0;i+length<m;i++)
            {
                int j=i+length;best[i,j]=-2;
                for(int k=i+1;k<j;k++)
                {
                    double q=Math.Min(Quality(r[i],r[k],r[j],b),Quality(r[i],r[j],r[k],a));
                    if(k>i+1)q=Math.Min(q,best[i,k]);
                    if(k<j-1)q=Math.Min(q,best[k,j]);
                    if(q>best[i,j]){best[i,j]=q;cut[i,j]=k;}
                }
            }
        if(best[0,m-1]<=old+1e-6||best[0,m-1]<=1e-9)return false;
        var added=new List<int[]>();Collect(0,m-1);
        double after=0;foreach(var t in added)after+=Volume6(t);
        if(Math.Abs(after-volume)>1e-8*Math.Abs(after))return false;
        Replace(ring.Tets,added);return true;
        void Collect(int i,int j)
        {
            if(j-i<2)return;
            int k=cut[i,j];added.Add([r[i],r[k],r[j],b]);added.Add([r[i],r[j],r[k],a]);Collect(i,k);Collect(k,j);
        }
    }
    private bool SwapFacet(int index,int i)
    {
        var t=tets[index]!;var f=DelaunayVolume.Facet[i];int p=t[f[0]],q=t[f[1]],r=t[f[2]],d=t[i];
        int other=-1;foreach(int n in around[p])if(n!=index&&Array.IndexOf(tets[n]!,q)>=0&&Array.IndexOf(tets[n]!,r)>=0){other=n;break;}
        if(other<0)return false;
        int e=tets[other]!.First(v=>v!=p&&v!=q&&v!=r);
        if(around[d].Any(n=>Array.IndexOf(tets[n]!,e)>=0))return false;
        double old=Math.Min(Quality(t),Quality(tets[other]!));
        if(Quality(e,d,p,q)<=old+1e-6||Quality(e,d,q,r)<=old+1e-6||Quality(e,d,r,p)<=old+1e-6)return false;
        if(Math.Min(Quality(e,d,p,q),Math.Min(Quality(e,d,q,r),Quality(e,d,r,p)))<=1e-9)return false;
        Replace([index,other],[[e,d,p,q],[e,d,q,r],[e,d,r,p]]);return true;
    }

    // ---- moves

    private static readonly Vector3d[] Directions=MakeDirections();
    private static Vector3d[] MakeDirections()
    {
        var list=new List<Vector3d>();
        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)if(x!=0||y!=0||z!=0)list.Add(new Vector3d(x,y,z).Normalized());
        return [..list];
    }
    private bool Move(int v)
    {
        var site=mesh.Sites[v];if(site.Edge>=0||site.Corner>=0||site.Faces.Length>1)return false;
        var cells=around[v];if(cells.Count==0||tried[v]==changes[v])return false;
        double worst=Worst(),start=worst;if(worst>=Target)return false;
        double size=0;int n=0;
        foreach(int t in cells)foreach(int w in tets[t]!)if(w!=v){size+=(points[w]-points[v]).Length;n++;}
        double step=.25*size/n;var origin=points[v];bool moved=false;int first=0;
        List<(int A,int B,Vector3d N)>? fan=null;
        if(!site.IsInterior)
        {
            // The triangles of the face around the vertex must keep facing the same way.
            fan=[];
            foreach(int t in cells)
                for(int i=0;i<4;i++)
                {
                    var f=DelaunayVolume.Facet[i];int a=tets[t]![f[0]],b=tets[t]![f[1]],c=tets[t]![f[2]];
                    if(a!=v&&b!=v&&c!=v||!IsBoundary(Key(a,b,c)))continue;
                    if(b==v)(a,b,c)=(b,c,a);else if(c==v)(a,b,c)=(c,a,b);
                    var normal=(points[b]-points[a]).Cross(points[c]-points[a]);fan.Add((b,c,normal));
                }
            if(fan.Count==0)return false;
        }
        for(int scale=0;scale<4&&worst<Target;scale++,step*=.5)
        {
            bool improved=true;
            for(int round=0;round<3&&improved&&worst<Target;round++)
            {
                improved=false;var best=points[v];var bestSite=mesh.Sites[v];var from=points[v];var fromSite=mesh.Sites[v];
                foreach(var d in Directions)
                {
                    var p=from+d*step;var s=fromSite;
                    if(fan is not null)
                    {
                        var hit=faceTrees.Closest(fromSite.Faces[0],p,2*step);if(hit.Triangle<0)continue;
                        p=hit.Point;s.U=Interpolate(hit.Triangle,0,hit.B,hit.C);s.V=Interpolate(hit.Triangle,1,hit.B,hit.C);
                        bool turned=false;
                        foreach(var (a,b,normal) in fan)
                        {
                            var m=(points[a]-p).Cross(points[b]-p);if(m.Dot(normal)<.5*m.Length*normal.Length){turned=true;break;}
                        }
                        if(turned)continue;
                    }
                    points[v]=p;double q=double.MaxValue;bool better=true;
                    for(int k=0;k<cells.Count;k++)
                    {
                        // The element that stopped the last attempt is asked first.
                        int at=(k+first)%cells.Count;double own=Quality(tets[cells[at]]!);q=Math.Min(q,own);
                        if(own<=worst+1e-4){first=at;better=false;break;}
                    }
                    if(better){worst=q;best=p;bestSite=s;improved=true;}
                }
                points[v]=best;mesh.Sites[v]=bestSite;moved|=improved;
            }
        }
        if(worst>start+1e-3)
        {
            foreach(int t in cells)foreach(int w in tets[t]!)changes[w]++;
            return moved;
        }
        tried[v]=changes[v];points[v]=origin;mesh.Sites[v]=site;return false;
        double Worst(){double q=double.MaxValue;foreach(int t in cells)q=Math.Min(q,Quality(tets[t]!));return q;}
    }
    private double Interpolate(int triangle,int k,double b,double c){var uv=surface.TriangleParameters;int s=6*triangle+k;return (1-b-c)*uv[s]+b*uv[s+2]+c*uv[s+4];}

    // ---- result

    private void Finish()
    {
        mesh.Tets=tets.Where(t=>t is not null).Select(t=>t!).ToList();
        var boundary=new List<(int,int,int,int)>();
        foreach(var t in mesh.Tets)
            foreach(var f in DelaunayVolume.Facet)
            {
                // Facets are listed facing the inside.
                int a=t[f[0]],b=t[f[2]],c=t[f[1]];if(!IsBoundary(Key(a,b,c)))continue;
                var common=mesh.Sites[a].Faces.Where(x=>mesh.Sites[b].On(x)&&mesh.Sites[c].On(x)).ToArray();
                var p=(points[a]+points[b]+points[c])/3;
                if(common.Length==0)
                    throw new CadMessage("Kernel.MeshDoesNotFollowBody",FormattableString.Invariant($"The mesh does not follow the body near ({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}) mm: choose a smaller mesh size."),p.X,p.Y,p.Z).On(new MeshShapeException(FormattableString.Invariant($"The mesh does not follow the body near ({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}) mm: choose a smaller mesh size.")));
                int face=common[0];
                if(common.Length>1)face=common.OrderBy(x=>Math.Round(faceTrees.Closest(x,p).Distance,9)).ThenBy(x=>x).First();
                boundary.Add((a,b,c,face));
            }
        mesh.Boundary=boundary;
    }
}

/// <summary>A mesh that does not represent the body; another start or a smaller size may.</summary>
internal sealed class MeshShapeException(string message):Exception(message);
