using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Analysis;

namespace Cadoryx.Tests.Analysis;

/// <summary>
/// A model for CalculiX: ten-node tetrahedra in its order (corners, then the middles of 12, 23, 31, 14, 24, 34, which is also ours), held degrees of freedom,
/// pressures on element faces, nodal forces and gravity. Results are read back from the .dat (7 digits) and .frd (6 digits) files.
/// </summary>
internal sealed class CalculixModel
{
    /// <summary>Corners of the faces 1 to 4 of C3D10.</summary>
    public static readonly int[][] FaceCorners=[[0,1,2],[0,3,1],[1,3,2],[2,3,0]];
    public required Vector3d[] Nodes {get;init;}
    public required int[] Elements {get;init;}
    public double YoungsModulus {get;init;}
    public double PoissonRatio {get;init;}
    public double Density {get;init;}
    public bool[] Held=[];
    public List<(int Element,int Face,double Pressure)> Pressures {get;}=[];
    public double[] Forces=[];
    public Vector3d Gravity {get;set;}
    public int ElementCount=>Elements.Length/10;

    public static CalculixModel Create(Vector3d[] nodes,int[] elements,double e,double nu,double density)
        =>new(){Nodes=nodes,Elements=elements,YoungsModulus=e,PoissonRatio=nu,Density=density,Held=new bool[3*nodes.Length],Forces=new double[3*nodes.Length]};

    /// <summary>The element and C3D10 face number of every boundary face, by its sorted corners.</summary>
    public Dictionary<(int,int,int),(int Element,int Face)> BoundaryFaces()
    {
        var all=new Dictionary<(int,int,int),(int,int)>();var count=new Dictionary<(int,int,int),int>();
        for(int e=0;e<ElementCount;e++)
            for(int f=0;f<4;f++)
            {
                var k=Key(Elements[10*e+FaceCorners[f][0]],Elements[10*e+FaceCorners[f][1]],Elements[10*e+FaceCorners[f][2]]);
                all[k]=(e,f+1);count[k]=count.GetValueOrDefault(k)+1;
            }
        return all.Where(p=>count[p.Key]==1).ToDictionary(p=>p.Key,p=>p.Value);
    }
    public static (int,int,int) Key(int a,int b,int c){Span<int> s=[a,b,c];s.Sort();return(s[0],s[1],s[2]);}
    /// <summary>The six nodes of a face in triangle order (corners, then middles of 01, 12, 20).</summary>
    public int[] FaceNodes(int element,int face)
    {
        var c=FaceCorners[face-1];var e=Elements[(10*element)..(10*element+10)];
        int Middle(int a,int b)=>e[(Math.Min(a,b),Math.Max(a,b)) switch{(0,1)=>4,(1,2)=>5,(0,2)=>6,(0,3)=>7,(1,3)=>8,_=>9}];
        return[e[c[0]],e[c[1]],e[c[2]],Middle(c[0],c[1]),Middle(c[1],c[2]),Middle(c[2],c[0])];
    }
    /// <summary>
    /// A uniform traction of total force on straight flat six-node triangles, in closed form: nothing on the corners, a third of each triangle's share on each middle.
    /// </summary>
    public void Traction(IReadOnlyList<int[]> triangles,Vector3d force)
    {
        double total=0;var areas=new double[triangles.Count];
        for(int t=0;t<triangles.Count;t++)
        {
            var n=triangles[t];var a=Nodes[n[0]];var b=Nodes[n[1]];var c=Nodes[n[2]];areas[t]=(b-a).Cross(c-a).Length/2;total+=areas[t];
            double scale=Math.Max((b-a).Length,(c-a).Length);
            if((Nodes[n[3]]-(a+b)/2).Length>1e-9*scale||(Nodes[n[4]]-(b+c)/2).Length>1e-9*scale||(Nodes[n[5]]-(c+a)/2).Length>1e-9*scale)
                throw new InvalidOperationException("The closed form of the traction needs straight triangles.");
        }
        for(int t=0;t<triangles.Count;t++)
            for(int k=3;k<6;k++){int node=triangles[t][k];var f=force*(areas[t]/total/3);Forces[3*node]+=f.X;Forces[3*node+1]+=f.Y;Forces[3*node+2]+=f.Z;}
    }
    /// <summary>
    /// A pressure on curved six-node triangles as nodal forces: ∫ N p n dA with a collapsed 12 × 12 Gauss rule (written here, not taken from our solver),
    /// far more points than the degree four of the integrand needs.
    /// </summary>
    public void PressureForces(IReadOnlyList<int[]> triangles,double pressure,bool threePoints=false)
    {
        if(threePoints)
        {
            // The three point rule (degree two) for comparison: exact on flat triangles, not on curved ones.
            foreach(var t in triangles)foreach(var (r,s) in new[]{(1/6.0,1/6.0),(2/3.0,1/6.0),(1/6.0,2/3.0)})Point(t,r,s,1/6.0);
            return;
        }
        // Gauss-Legendre on [0, 1] from the Golub-Welsch-free Newton iteration on P12.
        const int order=12;var x=new double[order];var w=new double[order];
        for(int i=0;i<order;i++)
        {
            double z=Math.Cos(Math.PI*(i+.75)/(order+.5)),dp=0;
            for(int it=0;it<100;it++)
            {
                double p0=1,p1=z;for(int k=2;k<=order;k++){double p2=((2*k-1)*z*p1-(k-1)*p0)/k;p0=p1;p1=p2;}
                dp=order*(z*p1-p0)/(z*z-1);double dz=p1/dp;z-=dz;if(Math.Abs(dz)<1e-16)break;
            }
            x[i]=(1+z)/2;w[i]=1/((1-z*z)*dp*dp);
        }
        // (u, v) in the square to (r, s) in the triangle: r = u, s = v (1 - u), dA = (1 - u) du dv.
        foreach(var t in triangles)for(int i=0;i<order;i++)for(int j=0;j<order;j++)Point(t,x[i],x[j]*(1-x[i]),w[i]*w[j]*(1-x[i]));
        void Point(int[] t,double r,double s,double weight)
        {
            Span<double> n=stackalloc double[6],dr=stackalloc double[6],ds=stackalloc double[6];double q=1-r-s;
            n[0]=q*(2*q-1);n[1]=r*(2*r-1);n[2]=s*(2*s-1);n[3]=4*q*r;n[4]=4*r*s;n[5]=4*q*s;
            dr[0]=1-4*q;dr[1]=4*r-1;dr[2]=0;dr[3]=4*(q-r);dr[4]=4*s;dr[5]=-4*s;
            ds[0]=1-4*q;ds[1]=0;ds[2]=4*s-1;ds[3]=-4*r;ds[4]=4*r;ds[5]=4*(q-s);
            var a=Vector3d.Zero;var b=Vector3d.Zero;for(int k=0;k<6;k++){a+=Nodes[t[k]]*dr[k];b+=Nodes[t[k]]*ds[k];}
            var f=a.Cross(b)*(-pressure*weight);
            for(int k=0;k<6;k++){Forces[3*t[k]]+=f.X*n[k];Forces[3*t[k]+1]+=f.Y*n[k];Forces[3*t[k]+2]+=f.Z*n[k];}
        }
    }

    public void Write(string path)
    {
        var w=new StringBuilder();// CalculiX reads at most 20 characters a number.
        string N(double v)=>v.ToString("G14",CultureInfo.InvariantCulture);
        void List(string keyword,IEnumerable<int> numbers)
        {
            w.Append(keyword).Append('\n');int i=0;
            foreach(int k in numbers){w.Append(k+1).Append(++i%8==0?",\n":",");}
            if(i%8!=0)w.Append('\n');
        }
        w.Append("*HEADING\nCadoryx comparison\n*NODE,NSET=NODES\n");
        for(int i=0;i<Nodes.Length;i++)w.Append(i+1).Append(',').Append(N(Nodes[i].X)).Append(',').Append(N(Nodes[i].Y)).Append(',').Append(N(Nodes[i].Z)).Append('\n');
        w.Append("*ELEMENT,TYPE=C3D10,ELSET=EALL\n");
        for(int e=0;e<ElementCount;e++){w.Append(e+1);for(int j=0;j<10;j++)w.Append(j==7?",\n":",").Append(Elements[10*e+j]+1);w.Append('\n');}
        var held=Enumerable.Range(0,Nodes.Length).Where(i=>Held[3*i]||Held[3*i+1]||Held[3*i+2]).ToArray();
        List("*NSET,NSET=HELD",held);
        for(int d=0;d<3;d++){var set=Enumerable.Range(0,Nodes.Length).Where(i=>Held[3*i+d]).ToArray();if(set.Length>0)List($"*NSET,NSET=HELD{d+1}",set);}
        w.Append("*MATERIAL,NAME=M\n*ELASTIC\n").Append(N(YoungsModulus)).Append(',').Append(N(PoissonRatio)).Append('\n');
        w.Append("*DENSITY\n").Append(N(Density)).Append('\n');
        w.Append("*SOLID SECTION,ELSET=EALL,MATERIAL=M\n*STEP\n*STATIC,SOLVER=SPOOLES\n*BOUNDARY\n");
        for(int d=0;d<3;d++)if(held.Any(i=>Held[3*i+d]))w.Append($"HELD{d+1},{d+1},{d+1}\n");
        if(Forces.Any(f=>f!=0))
        {
            w.Append("*CLOAD\n");
            for(int i=0;i<Forces.Length;i++)if(Forces[i]!=0)w.Append(i/3+1).Append(',').Append(i%3+1).Append(',').Append(N(Forces[i])).Append('\n');
        }
        if(Pressures.Count>0){w.Append("*DLOAD\n");foreach(var (e,f,p) in Pressures)w.Append(e+1).Append(",P").Append(f).Append(',').Append(N(p)).Append('\n');}
        if(Gravity!=Vector3d.Zero)
        {
            double g=Gravity.Length;var d=Gravity/g;
            w.Append("*DLOAD\nEALL,GRAV,").Append(N(g)).Append(',').Append(N(d.X)).Append(',').Append(N(d.Y)).Append(',').Append(N(d.Z)).Append('\n');
        }
        w.Append("*NODE PRINT,NSET=NODES\nU\n*NODE PRINT,NSET=HELD\nRF\n*EL PRINT,ELSET=EALL\nS\n*NODE FILE\nS\n*END STEP\n");
        File.WriteAllText(path,w.ToString(),new UTF8Encoding(false));
    }

    /// <summary>Writes job.inp in the folder, runs ccx and reads the results.</summary>
    public CalculixResult Solve(string folder)
    {
        Write(Path.Combine(folder,"job.inp"));
        string log=FreeCadTools.Run("ccx.exe",["-i","job"],folder,TimeSpan.FromMinutes(20));
        if(log.Contains("*ERROR",StringComparison.Ordinal))throw new InvalidOperationException("CalculiX: "+FreeCadTools.Tail(log));
        return CalculixResult.Read(folder,Nodes.Length,ElementCount);
    }
}

/// <summary>Displacements, reactions of the held nodes, stresses at the four points of each element and stresses CalculiX extrapolated and averaged at the nodes.</summary>
/// <remarks>Stresses are in our order xx, yy, zz, xy, yz, zx.</remarks>
internal sealed record CalculixResult(double[] Displacements,Dictionary<int,Vector3d> Reactions,double[] PointStress,double[] NodalStress)
{
    public static CalculixResult Read(string folder,int nodes,int elements)
    {
        var u=new double[3*nodes];var rf=new Dictionary<int,Vector3d>();var point=new double[24*elements];var nodal=new double[6*nodes];
        string? block=null;
        foreach(var line in File.ReadLines(Path.Combine(folder,"job.dat")))
        {
            var t=line.Trim();if(t.Length==0)continue;
            if(t.StartsWith("displacements",StringComparison.Ordinal)){block="u";continue;}
            if(t.StartsWith("forces",StringComparison.Ordinal)){block="rf";continue;}
            if(t.StartsWith("stresses",StringComparison.Ordinal)){block="s";continue;}
            if(!char.IsDigit(t[0])&&t[0]!='-'){block=null;continue;}
            var v=t.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            switch(block)
            {
                case "u":{int i=int.Parse(v[0],CultureInfo.InvariantCulture)-1;for(int k=0;k<3;k++)u[3*i+k]=Number(v[1+k]);break;}
                case "rf":rf[int.Parse(v[0],CultureInfo.InvariantCulture)-1]=new(Number(v[1]),Number(v[2]),Number(v[3]));break;
                case "s":
                {
                    int e=int.Parse(v[0],CultureInfo.InvariantCulture)-1,q=int.Parse(v[1],CultureInfo.InvariantCulture)-1;var s=point.AsSpan(24*e+6*q,6);
                    // CalculiX prints sxx syy szz sxy sxz syz.
                    s[0]=Number(v[2]);s[1]=Number(v[3]);s[2]=Number(v[4]);s[3]=Number(v[5]);s[5]=Number(v[6]);s[4]=Number(v[7]);break;
                }
            }
        }
        bool stress=false;
        foreach(var line in File.ReadLines(Path.Combine(folder,"job.frd")))
        {
            if(line.StartsWith(" -4",StringComparison.Ordinal)){stress=line.Contains("STRESS",StringComparison.Ordinal);continue;}
            if(!stress||!line.StartsWith(" -1",StringComparison.Ordinal))continue;
            // Fixed columns: the node in 10 characters, then values of 12 (SXX SYY SZZ SXY SYZ SZX).
            int i=int.Parse(line.AsSpan(3,10),CultureInfo.InvariantCulture)-1;
            for(int c=0;c<6;c++)nodal[6*i+c]=Number(line.Substring(13+12*c,12));
        }
        return new(u,rf,point,nodal);
    }
    /// <summary>Also reads the Fortran form without E of three digit exponents (1.234567-100).</summary>
    private static double Number(string text)
    {
        text=text.Trim();
        if(double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double v))return v;
        int k=Math.Max(text.LastIndexOf('-'),text.LastIndexOf('+'));
        return double.Parse(text[..k]+"E"+text[k..],NumberStyles.Float,CultureInfo.InvariantCulture);
    }
}

/// <summary>A second-order tetrahedral mesh made by Gmsh, in CalculiX order.</summary>
internal static class GmshMesh
{
    private static readonly (int A,int B)[] Middles=[(0,1),(1,2),(0,2),(0,3),(1,3),(2,3)];
    /// <summary>Meshes a STEP file with second-order tetrahedra of the given largest size; returns nodes and elements.</summary>
    public static (Vector3d[] Nodes,int[] Elements,string Log) Create(string step,double size,string folder)
    {
        string mesh=Path.Combine(folder,"gmsh.msh");
        string log=FreeCadTools.Run("gmsh.exe",[step,"-3","-order","2","-clmax",FreeCadTools.N(size),"-format","msh22","-nt","1","-o",mesh],folder,TimeSpan.FromMinutes(10));
        var (nodes,elements)=Read(mesh);return(nodes,elements,log);
    }
    public static (Vector3d[] Nodes,int[] Elements) Read(string path)
    {
        var lines=File.ReadAllLines(path);var index=new Dictionary<long,int>();var nodes=new List<Vector3d>();var elements=new List<int>();
        int at=Array.IndexOf(lines,"$Nodes");int count=int.Parse(lines[at+1],CultureInfo.InvariantCulture);
        for(int i=0;i<count;i++)
        {
            var v=lines[at+2+i].Split(' ',StringSplitOptions.RemoveEmptyEntries);index[long.Parse(v[0],CultureInfo.InvariantCulture)]=nodes.Count;
            nodes.Add(new(double.Parse(v[1],CultureInfo.InvariantCulture),double.Parse(v[2],CultureInfo.InvariantCulture),double.Parse(v[3],CultureInfo.InvariantCulture)));
        }
        at=Array.IndexOf(lines,"$Elements");count=int.Parse(lines[at+1],CultureInfo.InvariantCulture);Span<int> e=stackalloc int[10];Span<int> o=stackalloc int[10];
        for(int i=0;i<count;i++)
        {
            var v=lines[at+2+i].Split(' ',StringSplitOptions.RemoveEmptyEntries);if(v[1]!="11")continue;
            int tags=int.Parse(v[2],CultureInfo.InvariantCulture);
            for(int k=0;k<10;k++)e[k]=index[long.Parse(v[3+tags+k],CultureInfo.InvariantCulture)];
            // The middle nodes are matched to their corners by position, and the corners turned so that the volume is positive.
            o[0]=e[0];o[1]=e[1];o[2]=e[2];o[3]=e[3];
            var p=nodes;if((p[o[1]]-p[o[0]]).Cross(p[o[2]]-p[o[0]]).Dot(p[o[3]]-p[o[0]])<0)(o[1],o[2])=(o[2],o[1]);
            for(int m=0;m<6;m++)
            {
                var (a,b)=Middles[m];var mid=(p[o[a]]+p[o[b]])/2;int best=-1;double d=double.MaxValue;
                for(int k=4;k<10;k++){double x=(p[e[k]]-mid).Length;if(x<d){d=x;best=e[k];}}
                o[4+m]=best;
            }
            for(int k=0;k<10;k++)elements.Add(o[k]);
        }
        return([..nodes],[..elements]);
    }
}
