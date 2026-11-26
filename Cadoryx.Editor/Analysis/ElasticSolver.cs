using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Kernel.Abstractions.Analysis;

namespace Cadoryx.Editor.Analysis;

public sealed record ElasticMaterial(double YoungsModulusMPa,double PoissonRatio,double DensityKgPerMm3)
{
    public void Validate()
    {
        if(!double.IsFinite(YoungsModulusMPa)||YoungsModulusMPa is <=0 or >=1e9||!double.IsFinite(PoissonRatio)||PoissonRatio is <0 or >.495||!double.IsFinite(DensityKgPerMm3)||DensityKgPerMm3<=0)
            throw CadMessage.Failure("Commands.MaterialValuesUsedStatic","The material values cannot be used for a static study.");
    }
}
/// <summary>Faces by their index in the mesh, held in the chosen directions.</summary>
public sealed record ElasticFixture(IReadOnlySet<int> Faces,bool X,bool Y,bool Z);
public sealed record ElasticLoad(StudyLoadKind Kind,IReadOnlySet<int> Faces,Vector3d Vector,double PressureMPa);
public sealed record ElasticSolverOptions(double Tolerance=1e-10,int MaximumIterations=20_000)
{
    /// <summary>A result whose true relative residual is larger than this is refused.</summary>
    public const double LargestResidual=1e-8;
}

/// <summary>Displacements and stresses of one solved model. Stresses are xx, yy, zz, xy, yz, zx in MPa.</summary>
public sealed record ElasticSolution(double[] Displacements,double[] NodalStress,double[] NodalVonMises,double[] ElementStress,double[] ElementVonMises,double MaximumPointVonMises,
    Vector3d AppliedForce,Vector3d ReactionForce,double ForceImbalance,double MomentImbalance,double StrainEnergyNmm,double ExternalWorkNmm,double RelativeResidual,int Iterations);

/// <summary>
/// Small displacement, linear elastic statics with ten-node tetrahedra: block sparse stiffness matrix, conjugate gradients with an
/// incomplete Cholesky preconditioner. Everything runs in a fixed order, so equal input gives equal output.
/// </summary>
public sealed class ElasticSolver
{
    private readonly AnalysisMesh mesh;
    private readonly ElasticMaterial material;
    private readonly int n;
    private int[] rows=[];
    private int[] columns=[];
    private double[] values=[];
    private readonly bool[] held;

    private ElasticSolver(AnalysisMesh mesh,ElasticMaterial material){this.mesh=mesh;this.material=material;n=mesh.Nodes.Length;held=new bool[3*n];}

    public static ElasticSolution Solve(AnalysisMesh mesh,ElasticMaterial material,IReadOnlyList<ElasticFixture> fixtures,IReadOnlyList<ElasticLoad> loads,
        ElasticSolverOptions? options=null,IProgress<double>? progress=null,CancellationToken token=default)
    {
        material.Validate();options??=new();
        if(options.Tolerance is not (>0 and <=1e-6)||options.MaximumIterations is <1 or >1_000_000)throw new CadValidationException("Invalid solver options.");
        return new ElasticSolver(mesh,material).Run(fixtures,loads,options,progress,token);
    }
    private ElasticSolution Run(IReadOnlyList<ElasticFixture> fixtures,IReadOnlyList<ElasticLoad> loads,ElasticSolverOptions options,IProgress<double>? progress,CancellationToken token)
    {
        Hold(fixtures);RequireSupport();
        var force=Loads(loads,token);progress?.Report(.05);
        Pattern(token);Assemble(token);progress?.Report(.25);
        var b=new double[3*n];for(int i=0;i<b.Length;i++)b[i]=held[i]?0:force[i];
        var (u,residual,iterations)=ConjugateGradients(b,options,p=>progress?.Report(.25+.65*p),token);
        if(!(residual<=ElasticSolverOptions.LargestResidual))
            throw CadMessage.Failure("Commands.EquationsWereSolvedRelative",$"The equations were not solved: relative residual {residual:E2} after {iterations} iterations. Choose another mesh size or check the supports.",residual,iterations);
        // Reactions are what the stiffness needs beyond the loads where the body is held.
        var ku=new double[3*n];Multiply(u,ku,false);
        double energy=0,work=0;var applied=Vector3d.Zero;var reaction=Vector3d.Zero;var moment=Vector3d.Zero;double scale=0,lever=0;
        for(int i=0;i<n;i++)
        {
            var f=new Vector3d(force[3*i],force[3*i+1],force[3*i+2]);
            var r=new Vector3d(held[3*i]?ku[3*i]-force[3*i]:0,held[3*i+1]?ku[3*i+1]-force[3*i+1]:0,held[3*i+2]?ku[3*i+2]-force[3*i+2]:0);
            for(int k=0;k<3;k++){energy+=.5*u[3*i+k]*ku[3*i+k];work+=u[3*i+k]*force[3*i+k];}
            applied+=f;reaction+=r;moment+=(mesh.Nodes[i]-mesh.Nodes[0]).Cross(f+r);scale+=f.Length;lever=Math.Max(lever,(mesh.Nodes[i]-mesh.Nodes[0]).Length);
        }
        double imbalance=scale>0?(applied+reaction).Length/scale:0,momentImbalance=scale>0?moment.Length/(scale*lever):0;
        if(!(imbalance<=1e-6)||!(momentImbalance<=1e-6))throw CadMessage.Failure("Commands.ReactionsBalanceLoadsForce",$"The reactions do not balance the loads (force {imbalance:E2}, moment {momentImbalance:E2}); the result is not used.",imbalance,momentImbalance);
        var (nodal,nodalMises,element,elementMises,point)=Stresses(u,token);progress?.Report(1);
        return new(u,nodal,nodalMises,element,elementMises,point,applied,reaction,imbalance,momentImbalance,energy,work,residual,iterations);
    }

    // ---- supports

    private IEnumerable<int> NodesOf(IReadOnlySet<int> faces)
    {
        for(int t=0;t<mesh.TriangleCount;t++)if(faces.Contains(mesh.TriangleFaces[t]))for(int k=0;k<6;k++)yield return mesh.Triangles[6*t+k];
    }
    private void RequireFaces(IReadOnlySet<int> faces)
    {
        var present=mesh.TriangleFaces.ToHashSet();
        foreach(int f in faces)if(!present.Contains(f))throw CadMessage.Failure("Commands.FaceHasNoElements",$"Face #{f} has no elements.",f);
    }
    private void Hold(IReadOnlyList<ElasticFixture> fixtures)
    {
        foreach(var f in fixtures)
        {
            RequireFaces(f.Faces);
            foreach(int node in NodesOf(f.Faces)){held[3*node]|=f.X;held[3*node+1]|=f.Y;held[3*node+2]|=f.Z;}
        }
    }
    /// <summary>Refuses a body that can still move as a whole, and says how.</summary>
    private void RequireSupport()
    {
        var centre=Vector3d.Zero;foreach(var p in mesh.Nodes)centre+=p;
        centre/=n;double size=mesh.Nodes.Max(p=>(p-centre).Length);
        var gram=new double[6,6];int count=0;Span<double> row=stackalloc double[6];
        for(int i=0;i<n;i++)
            for(int k=0;k<3;k++)
            {
                if(!held[3*i+k])continue;
                var r=(mesh.Nodes[i]-centre)/size;count++;row.Clear();row[k]=1;
                // The displacement along k of a turn w about the centre is w·(r×e).
                var e=k==0?new Vector3d(1,0,0):k==1?new Vector3d(0,1,0):new Vector3d(0,0,1);var c=r.Cross(e);row[3]=c.X;row[4]=c.Y;row[5]=c.Z;
                for(int a=0;a<6;a++)for(int b=0;b<6;b++)gram[a,b]+=row[a]*row[b];
            }
        if(count>0)for(int a=0;a<6;a++)for(int b=0;b<6;b++)gram[a,b]/=count;
        var free=NullSpace(gram,1e-12);
        if(free.Count==0)return;
        var text=free.Select(v=>
        {
            var t=new Vector3d(v[0],v[1],v[2]);var w=new Vector3d(v[3],v[4],v[5])/size;
            string N(double x)=>(Math.Abs(x)<5e-7?0:x).ToString("0.###",CultureInfo.InvariantCulture);
            if(w.Length*size<1e-7){t/=t.Length;return new CadMessage("Commands.FreeTranslation",$"translation along ({N(t.X)}, {N(t.Y)}, {N(t.Z)})",N(t.X),N(t.Y),N(t.Z));}
            var d=w/w.Length;var p=centre+w.Cross(t)/w.Dot(w);
            return new CadMessage("Commands.FreeRotation",$"rotation about ({N(d.X)}, {N(d.Y)}, {N(d.Z)}) through ({N(p.X)}, {N(p.Y)}, {N(p.Z)}) mm",N(d.X),N(d.Y),N(d.Z),N(p.X),N(p.Y),N(p.Z));
        }).ToArray();
        throw CadMessage.Failure("Commands.BodyNotHeld","The body is not held: it is free to move by "+string.Join("; ",text.Select(m=>m.Text))+".",Cadoryx.Commands.CommandMessages.Join(text,"; "));
    }
    /// <summary>A simple basis of the null space of a small symmetric matrix, found by full pivoting.</summary>
    private static List<double[]> NullSpace(double[,] source,double tolerance)
    {
        const int size=6;var m=(double[,])source.Clone();var column=Enumerable.Range(0,size).ToArray();int rank=0;
        for(;rank<size;rank++)
        {
            int r=rank,c=rank;for(int i=rank;i<size;i++)for(int j=rank;j<size;j++)if(Math.Abs(m[i,j])>Math.Abs(m[r,c])){r=i;c=j;}
            if(Math.Abs(m[r,c])<=tolerance)break;
            for(int j=0;j<size;j++)(m[rank,j],m[r,j])=(m[r,j],m[rank,j]);
            for(int i=0;i<size;i++)(m[i,rank],m[i,c])=(m[i,c],m[i,rank]);
            (column[rank],column[c])=(column[c],column[rank]);
            double pivot=m[rank,rank];for(int j=0;j<size;j++)m[rank,j]/=pivot;
            for(int i=0;i<size;i++)if(i!=rank){double f=m[i,rank];if(f!=0)for(int j=0;j<size;j++)m[i,j]-=f*m[rank,j];}
        }
        var result=new List<double[]>();
        for(int j=rank;j<size;j++){var v=new double[size];v[column[j]]=1;for(int i=0;i<rank;i++)v[column[i]]=-m[i,j];result.Add(v);}
        return result;
    }

    // ---- loads

    private double[] Loads(IReadOnlyList<ElasticLoad> loads,CancellationToken token)
    {
        var force=new double[3*n];Span<double> shape=stackalloc double[10],d=stackalloc double[30];
        void Add(int node,Vector3d f){force[3*node]+=f.X;force[3*node+1]+=f.Y;force[3*node+2]+=f.Z;}
        foreach(var load in loads)
        {
            token.ThrowIfCancellationRequested();
            if(load.Kind==StudyLoadKind.Gravity)
            {
                // kg/mm³ · m/s² is N/mm³.
                var body=load.Vector*material.DensityKgPerMm3;
                for(int e=0;e<mesh.ElementCount;e++)
                {
                    var element=mesh.Elements.AsSpan(10*e,10);
                    foreach(var (r,s,t,w) in QuadraticTetrahedron.Eleven)
                    {
                        QuadraticTetrahedron.Derivatives(r,s,t,d);double v=w*QuadraticTetrahedron.Jacobian(mesh.Nodes,element,d,out _,out _,out _);
                        QuadraticTetrahedron.Shape(r,s,t,shape);for(int i=0;i<10;i++)Add(element[i],body*(v*shape[i]));
                    }
                }
                continue;
            }
            RequireFaces(load.Faces);double area=0;
            for(int t=0;t<mesh.TriangleCount;t++)if(load.Faces.Contains(mesh.TriangleFaces[t]))area+=QuadraticTriangle.Area(mesh.Nodes,mesh.Triangles.AsSpan(6*t,6));
            for(int t=0;t<mesh.TriangleCount;t++)
            {
                if(!load.Faces.Contains(mesh.TriangleFaces[t]))continue;
                var triangle=mesh.Triangles.AsSpan(6*t,6);
                foreach(var (r,s,w) in QuadraticTriangle.Seven)
                {
                    var normal=QuadraticTriangle.Normal(mesh.Nodes,triangle,r,s);QuadraticTriangle.Shape(r,s,shape);
                    // Pressure pushes against the outward normal.
                    var traction=load.Kind==StudyLoadKind.Force?load.Vector*(w*normal.Length/area):normal*(-load.PressureMPa*w);
                    for(int i=0;i<6;i++)Add(triangle[i],traction*shape[i]);
                }
            }
        }
        return force;
    }

    // ---- stiffness

    private void Pattern(CancellationToken token)
    {
        var start=new int[n+1];foreach(int v in mesh.Elements)start[v+1]++;
        for(int i=0;i<n;i++)start[i+1]+=start[i];
        var uses=new int[mesh.Elements.Length];var fill=(int[])start.Clone();
        for(int k=0;k<mesh.Elements.Length;k++)uses[fill[mesh.Elements[k]]++]=k/10;
        token.ThrowIfCancellationRequested();
        rows=new int[n+1];var list=new List<int>(30*n);var seen=new int[n];Array.Fill(seen,-1);var own=new List<int>();
        for(int i=0;i<n;i++)
        {
            own.Clear();
            for(int k=start[i];k<start[i+1];k++)
                for(int j=0;j<10;j++){int v=mesh.Elements[10*uses[k]+j];if(seen[v]!=i){seen[v]=i;own.Add(v);}}
            own.Sort();list.AddRange(own);rows[i+1]=list.Count;
        }
        columns=[..list];
        if(9L*columns.Length>Array.MaxLength)throw CadMessage.Failure("Commands.EquationsFitMemoryChoose","The equations do not fit in memory: choose a larger mesh size.");
        values=new double[9*columns.Length];
    }
    private int Slot(int row,int column)=>Array.BinarySearch(columns,rows[row],rows[row+1]-rows[row],column);
    private void Assemble(CancellationToken token)
    {
        double e=material.YoungsModulusMPa,nu=material.PoissonRatio,lambda=e*nu/((1+nu)*(1-2*nu)),mu=e/(2*(1+nu));
        Span<double> d=stackalloc double[30];Span<Vector3d> g=stackalloc Vector3d[10];Span<int> slots=stackalloc int[100];Span<double> local=stackalloc double[900];
        for(int el=0;el<mesh.ElementCount;el++)
        {
            if((el&255)==0)token.ThrowIfCancellationRequested();
            var element=mesh.Elements.AsSpan(10*el,10);local.Clear();
            foreach(var (r,s,t,w) in QuadraticTetrahedron.Four)
            {
                double v=w*Gradients(element,r,s,t,d,g);
                for(int a=0;a<10;a++)
                    for(int b=0;b<10;b++)
                    {
                        var ga=g[a];var gb=g[b];int k=9*(10*a+b);double dot=mu*(ga.X*gb.X+ga.Y*gb.Y+ga.Z*gb.Z);
                        local[k]+=v*(lambda*ga.X*gb.X+mu*gb.X*ga.X+dot);local[k+1]+=v*(lambda*ga.X*gb.Y+mu*ga.Y*gb.X);local[k+2]+=v*(lambda*ga.X*gb.Z+mu*ga.Z*gb.X);
                        local[k+3]+=v*(lambda*ga.Y*gb.X+mu*ga.X*gb.Y);local[k+4]+=v*(lambda*ga.Y*gb.Y+mu*gb.Y*ga.Y+dot);local[k+5]+=v*(lambda*ga.Y*gb.Z+mu*ga.Z*gb.Y);
                        local[k+6]+=v*(lambda*ga.Z*gb.X+mu*ga.X*gb.Z);local[k+7]+=v*(lambda*ga.Z*gb.Y+mu*ga.Y*gb.Z);local[k+8]+=v*(lambda*ga.Z*gb.Z+mu*gb.Z*ga.Z+dot);
                    }
            }
            for(int a=0;a<10;a++)
                for(int b=0;b<10;b++)
                {
                    int slot=9*Slot(element[a],element[b]),k=9*(10*a+b);
                    for(int q=0;q<9;q++)values[slot+q]+=local[k+q];
                }
        }
    }
    /// <summary>The gradients of the shape functions at a point; returns the Jacobian.</summary>
    private double Gradients(ReadOnlySpan<int> element,double r,double s,double t,Span<double> d,Span<Vector3d> g)
    {
        QuadraticTetrahedron.Derivatives(r,s,t,d);
        double j=QuadraticTetrahedron.Jacobian(mesh.Nodes,element,d,out var jr,out var js,out var jt);
        if(!(j>0))throw CadMessage.Failure("Commands.ElementMeshFoldedChoose","An element of the mesh is folded: choose another mesh size.");
        var c0=js.Cross(jt)/j;var c1=jt.Cross(jr)/j;var c2=jr.Cross(js)/j;
        for(int i=0;i<10;i++)g[i]=c0*d[3*i]+c1*d[3*i+1]+c2*d[3*i+2];
        return j;
    }
    private void Multiply(double[] x,double[] y,bool constrained)
    {
        void Range(int from,int to)
        {
            for(int i=from;i<to;i++)
            {
                double a=0,b=0,c=0;
                for(int k=rows[i];k<rows[i+1];k++)
                {
                    int j=3*columns[k],q=9*k;double x0=x[j],x1=x[j+1],x2=x[j+2];
                    a+=values[q]*x0+values[q+1]*x1+values[q+2]*x2;b+=values[q+3]*x0+values[q+4]*x1+values[q+5]*x2;c+=values[q+6]*x0+values[q+7]*x1+values[q+8]*x2;
                }
                y[3*i]=constrained&&held[3*i]?x[3*i]:a;y[3*i+1]=constrained&&held[3*i+1]?x[3*i+1]:b;y[3*i+2]=constrained&&held[3*i+2]?x[3*i+2]:c;
            }
        }
        // Every row is summed on its own, so the number of threads does not change the result.
        const int part=512;int parts=(n+part-1)/part;
        if(parts<8)Range(0,n);else Parallel.For(0,parts,p=>Range(p*part,Math.Min(n,(p+1)*part)));
    }

    // ---- equations

    private int[] lowerRows=[];
    private int[] lowerColumns=[];
    private double[] lower=[];
    private double[] inverse=[];
    /// <summary>Incomplete Cholesky factors on the pattern of the matrix, in 3×3 blocks, with a growing diagonal shift until it succeeds.</summary>
    private void Factor(CancellationToken token)
    {
        lowerRows=new int[n+1];var list=new List<int>();
        for(int i=0;i<n;i++){for(int k=rows[i];k<rows[i+1]&&columns[k]<i;k++)list.Add(columns[k]);lowerRows[i+1]=list.Count;}
        lowerColumns=[..list];lower=new double[9*lowerColumns.Length];inverse=new double[9*n];
        foreach(double shift in new[]{0,.01,.03,.1,.3,1.0,3})
        {
            token.ThrowIfCancellationRequested();
            if(TryFactor(shift,token))return;
        }
        // The diagonal blocks alone always work.
        Array.Clear(lower);
        for(int i=0;i<n;i++)if(!InvertCholesky(Diagonal(i,0),inverse.AsSpan(9*i,9)))throw CadMessage.Failure("Commands.StiffnessMatrixPositiveMaterial","The stiffness matrix is not positive: the material values or the mesh cannot be used.");
    }
    private double[] Diagonal(int i,double shift)
    {
        var block=values.AsSpan(9*Slot(i,i),9).ToArray();
        for(int a=0;a<3;a++)
            for(int b=0;b<3;b++)
            {
                if(held[3*i+a]||held[3*i+b])block[3*a+b]=a==b?1:0;
                else if(a==b)block[3*a+b]*=1+shift;
            }
        return block;
    }
    private bool TryFactor(double shift,CancellationToken token)
    {
        Span<double> s=stackalloc double[9];
        for(int i=0;i<n;i++)
        {
            if((i&1023)==0)token.ThrowIfCancellationRequested();
            var diagonal=Diagonal(i,shift);int from=lowerRows[i],to=lowerRows[i+1];
            for(int k=from;k<to;k++)
            {
                int j=lowerColumns[k];
                // Row i of the matrix starts with the same columns as row i of the factor.
                int source=9*(rows[i]+k-from);
                for(int a=0;a<3;a++)for(int b=0;b<3;b++)s[3*a+b]=held[3*i+a]||held[3*j+b]?0:values[source+3*a+b];
                int p=from,q=lowerRows[j],end=lowerRows[j+1];
                while(p<k&&q<end)
                {
                    int c=lowerColumns[p],d=lowerColumns[q];
                    if(c<d)p++;
                    else if(c>d)q++;
                    else
                    {
                        int x=9*p++,y=9*q++;
                        for(int a=0;a<3;a++)for(int b=0;b<3;b++)s[3*a+b]-=lower[x+3*a]*lower[y+3*b]+lower[x+3*a+1]*lower[y+3*b+1]+lower[x+3*a+2]*lower[y+3*b+2];
                    }
                }
                // L(i,j) = S · L(j,j)⁻ᵀ
                int inv=9*j,at=9*k;
                for(int a=0;a<3;a++)for(int b=0;b<3;b++){double v=0;for(int c=0;c<=b;c++)v+=s[3*a+c]*inverse[inv+3*b+c];lower[at+3*a+b]=v;}
                for(int a=0;a<3;a++)for(int b=0;b<3;b++)diagonal[3*a+b]-=lower[at+3*a]*lower[at+3*b]+lower[at+3*a+1]*lower[at+3*b+1]+lower[at+3*a+2]*lower[at+3*b+2];
            }
            if(!InvertCholesky(diagonal,inverse.AsSpan(9*i,9)))return false;
        }
        return true;
    }
    /// <summary>The inverse of the Cholesky factor of a 3×3 block, lower triangular.</summary>
    private static bool InvertCholesky(double[] a,Span<double> inv)
    {
        double l00=a[0];if(!(l00>1e-300))return false;
        l00=Math.Sqrt(l00);double l10=a[3]/l00,l20=a[6]/l00,l11=a[4]-l10*l10;if(!(l11>1e-6*a[4])||!(a[4]>0))return false;
        l11=Math.Sqrt(l11);double l21=(a[7]-l20*l10)/l11,l22=a[8]-l20*l20-l21*l21;if(!(l22>1e-6*a[8])||!(a[8]>0))return false;
        l22=Math.Sqrt(l22);
        inv.Clear();inv[0]=1/l00;inv[4]=1/l11;inv[8]=1/l22;inv[3]=-l10*inv[0]/l11;inv[7]=-l21*inv[4]/l22;inv[6]=-(l20*inv[0]+l21*inv[3])/l22;return true;
    }
    private void Precondition(double[] r,double[] z)
    {
        for(int i=0;i<n;i++)
        {
            double a=r[3*i],b=r[3*i+1],c=r[3*i+2];
            for(int k=lowerRows[i];k<lowerRows[i+1];k++)
            {
                int j=3*lowerColumns[k],q=9*k;double x=z[j],y=z[j+1],w=z[j+2];
                a-=lower[q]*x+lower[q+1]*y+lower[q+2]*w;b-=lower[q+3]*x+lower[q+4]*y+lower[q+5]*w;c-=lower[q+6]*x+lower[q+7]*y+lower[q+8]*w;
            }
            int v=9*i;z[3*i]=inverse[v]*a;z[3*i+1]=inverse[v+3]*a+inverse[v+4]*b;z[3*i+2]=inverse[v+6]*a+inverse[v+7]*b+inverse[v+8]*c;
        }
        for(int i=n-1;i>=0;i--)
        {
            int v=9*i;double a=z[3*i],b=z[3*i+1],c=z[3*i+2];
            double x=inverse[v]*a+inverse[v+3]*b+inverse[v+6]*c,y=inverse[v+4]*b+inverse[v+7]*c,w=inverse[v+8]*c;
            z[3*i]=x;z[3*i+1]=y;z[3*i+2]=w;
            for(int k=lowerRows[i];k<lowerRows[i+1];k++)
            {
                int j=3*lowerColumns[k],q=9*k;
                z[j]-=lower[q]*x+lower[q+3]*y+lower[q+6]*w;z[j+1]-=lower[q+1]*x+lower[q+4]*y+lower[q+7]*w;z[j+2]-=lower[q+2]*x+lower[q+5]*y+lower[q+8]*w;
            }
        }
    }
    private static double Dot(double[] a,double[] b){double s=0;for(int i=0;i<a.Length;i++)s+=a[i]*b[i];return s;}
    private (double[] U,double Residual,int Iterations) ConjugateGradients(double[] b,ElasticSolverOptions options,Action<double> progress,CancellationToken token)
    {
        int size=3*n;var u=new double[size];double norm=Math.Sqrt(Dot(b,b));
        if(norm==0)return(u,0,0);
        Factor(token);
        var r=(double[])b.Clone();var z=new double[size];var p=new double[size];var q=new double[size];
        Precondition(r,z);z.CopyTo(p,0);double rz=Dot(r,z);int iteration=0;
        while(iteration<options.MaximumIterations)
        {
            token.ThrowIfCancellationRequested();
            Multiply(p,q,true);double pq=Dot(p,q);
            if(!(pq>0)||!double.IsFinite(pq))break;
            double alpha=rz/pq;for(int i=0;i<size;i++){u[i]+=alpha*p[i];r[i]-=alpha*q[i];}
            iteration++;double relative=Math.Sqrt(Dot(r,r))/norm;
            if((iteration&15)==0)progress(Math.Clamp(Math.Log10(Math.Max(relative,options.Tolerance))/Math.Log10(options.Tolerance),0,1));
            if(relative<=options.Tolerance)break;
            Precondition(r,z);double next=Dot(r,z),beta=next/rz;rz=next;
            for(int i=0;i<size;i++)p[i]=z[i]+beta*p[i];
        }
        // The residual that counts is computed from the solution itself.
        Multiply(u,q,true);double error=0;for(int i=0;i<size;i++){double d=b[i]-q[i];error+=d*d;}
        return(u,Math.Sqrt(error)/norm,iteration);
    }

    // ---- stresses

    private (double[] Nodal,double[] NodalMises,double[] Element,double[] ElementMises,double Point) Stresses(double[] u,CancellationToken token)
    {
        double e=material.YoungsModulusMPa,nu=material.PoissonRatio,lambda=e*nu/((1+nu)*(1-2*nu)),mu=e/(2*(1+nu));
        // Values at the four integration points are extended linearly to the corners.
        double b=.13819660112501051518,a=1-3*b,det=a-b,diagonal=(a+2*b)/det,off=-b/det;
        var nodal=new double[6*n];var weight=new double[n];var element=new double[6*mesh.ElementCount];var mises=new double[mesh.ElementCount];double point=0;
        Span<double> d=stackalloc double[30];Span<Vector3d> g=stackalloc Vector3d[10];Span<double> at=stackalloc double[24];Span<double> corner=stackalloc double[60];
        ReadOnlySpan<int> first=[0,1,0,0,1,2],second=[1,2,2,3,3,3];
        for(int el=0;el<mesh.ElementCount;el++)
        {
            if((el&1023)==0)token.ThrowIfCancellationRequested();
            var nodes=mesh.Elements.AsSpan(10*el,10);double volume=0;
            for(int q=0;q<4;q++)
            {
                var (r,s,t,w)=QuadraticTetrahedron.Four[q];double v=w*Gradients(nodes,r,s,t,d,g);volume+=v;
                double xx=0,yy=0,zz=0,xy=0,yz=0,zx=0;
                for(int i=0;i<10;i++)
                {
                    int k=3*nodes[i];double ux=u[k],uy=u[k+1],uz=u[k+2];var h=g[i];
                    xx+=h.X*ux;yy+=h.Y*uy;zz+=h.Z*uz;xy+=h.Y*ux+h.X*uy;yz+=h.Z*uy+h.Y*uz;zx+=h.X*uz+h.Z*ux;
                }
                double trace=lambda*(xx+yy+zz);
                at[6*q]=trace+2*mu*xx;at[6*q+1]=trace+2*mu*yy;at[6*q+2]=trace+2*mu*zz;at[6*q+3]=mu*xy;at[6*q+4]=mu*yz;at[6*q+5]=mu*zx;
                for(int c=0;c<6;c++)element[6*el+c]+=v*at[6*q+c];
                point=Math.Max(point,VonMises(at.Slice(6*q,6)));
            }
            for(int c=0;c<6;c++)element[6*el+c]/=volume;
            mises[el]=VonMises(element.AsSpan(6*el,6));
            for(int c=0;c<6;c++)
            {
                double sum=at[c]+at[6+c]+at[12+c]+at[18+c];
                for(int i=0;i<4;i++)corner[6*i+c]=off*sum+(diagonal-off)*at[6*i+c];
                for(int i=0;i<6;i++)corner[6*(4+i)+c]=.5*(corner[6*first[i]+c]+corner[6*second[i]+c]);
            }
            for(int i=0;i<10;i++){weight[nodes[i]]+=volume;for(int c=0;c<6;c++)nodal[6*nodes[i]+c]+=volume*corner[6*i+c];}
        }
        var nodalMises=new double[n];
        for(int i=0;i<n;i++){for(int c=0;c<6;c++)nodal[6*i+c]/=weight[i];nodalMises[i]=VonMises(nodal.AsSpan(6*i,6));}
        return(nodal,nodalMises,element,mises,point);
    }
    public static double VonMises(ReadOnlySpan<double> s)
    {
        double a=s[0]-s[1],b=s[1]-s[2],c=s[2]-s[0];return Math.Sqrt(.5*(a*a+b*b+c*c)+3*(s[3]*s[3]+s[4]*s[4]+s[5]*s[5]));
    }
}
