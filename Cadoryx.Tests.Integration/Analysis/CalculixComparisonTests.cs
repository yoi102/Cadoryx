using System.Globalization;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor.Analysis;
using Cadoryx.Kernel.Abstractions.Analysis;
using Xunit;
using Xunit.Abstractions;
using static Cadoryx.Tests.Analysis.StudyBody;

namespace Cadoryx.Tests.Analysis;

/// <summary>
/// The studies of <see cref="StaticAnalyticTests"/> against CalculiX: (a) our own mesh, fixtures and loads solved by ccx (C3D10, the same four point rule),
/// which must agree to the printed digits; (b) the body written as STEP, meshed by Gmsh with second-order tetrahedra and solved by ccx, compared as approximations.
/// Run by scripts/compare-freecad.ps1; skipped unless CADORYX_FREECAD and CADORYX_FREECAD_OUT are set.
/// </summary>
public sealed class CalculixComparisonTests(ITestOutputHelper output)
{
    private static readonly RigidTransform3d At=RigidTransform3d.Identity;
    /// <summary>A face of the body: picked exactly for our study, recognised by position on the other mesh.</summary>
    private sealed record Side(Func<StudyBody,ExactTopologySelection> Face,Func<Vector3d,bool> On);
    private sealed record Load(Side Side,StudyLoadKind Kind,Vector3d Force,double Pressure=0);
    private delegate (string Name,double Value,double Expected)[] Measure(Vector3d[] nodes,double[] u,double[] stress);
    private sealed record Case(string Name,Func<Task<StudyBody>> Body,double Size,double[] GmshSizes,(Side Side,bool X,bool Y,bool Z)[] Fixtures,Load[] Loads,Measure Measure);

    private static Side Plane(double x,double y,double z,double d)=>new(b=>b.Plane(x,y,z,d),p=>Math.Abs(p.X*x+p.Y*y+p.Z*z-d)<1e-6);
    private static Side Cylinder(double radius)=>new(b=>b.Faces.Single(f=>f.SurfaceKind=="Cylinder"&&f.Triangles.All(t=>Math.Abs(Math.Sqrt(t.X*t.X+t.Y*t.Y)-radius)<1e-3)).Selection,p=>Math.Abs(Math.Sqrt(p.X*p.X+p.Y*p.Y)-radius)<1e-6);
    private static double Mean(Vector3d[] nodes,Func<Vector3d,bool> on,Func<int,double> value)
    {
        double s=0;int n=0;for(int i=0;i<nodes.Length;i++)if(on(nodes[i])){s+=value(i);n++;}
        return s/n;
    }
    private static double VonMises(double[] s,int i)=>ElasticSolver.VonMises(s.AsSpan(6*i,6));

    private static readonly Case Bar=new("tension-bar",()=>Create(new BoxRecipe(100,10,20,At),Steel),10,[10,5],
        [(Plane(-1,0,0,0),true,false,false),(Plane(0,-1,0,0),false,true,false),(Plane(0,0,-1,0),false,false,true)],[new(Plane(1,0,0,100),StudyLoadKind.Force,new(2000,0,0))],
        (n,u,s)=>[("mean ux at x=100 mm",Mean(n,p=>Math.Abs(p.X-100)<1e-6,i=>u[3*i]),100*10/210000.0),("largest nodal von Mises MPa",Enumerable.Range(0,n.Length).Max(i=>VonMises(s,i)),10)]);

    private static readonly Case Cantilever=Make();
    private static Case Make()
    {
        const double length=200,width=10,height=20,load=500,e=70000,nu=.3;
        double inertia=width*height*height*height/12,g=e/(2*(1+nu)),tip=load*length*length*length/(3*e*inertia)+load*length/(5/6.0*g*width*height);
        return new("cantilever",()=>Create(new BoxRecipe(length,width,height,At),new(){YoungsModulusMPa=e,PoissonRatio=nu,YieldStrengthMPa=250}),5,[5,2.5],
            [(Plane(-1,0,0,0),true,true,true)],[new(Plane(1,0,0,length),StudyLoadKind.Force,new(0,0,-load))],
            (n,u,s)=>
            {
                int top=Enumerable.Range(0,n.Length).Where(i=>Math.Abs(n[i].Z-height)<1e-6).MinBy(i=>(n[i]-new Vector3d(length/2,width/2,height)).Length);
                return[("mean uz at the free end mm (Timoshenko)",Mean(n,p=>Math.Abs(p.X-length)<1e-6,i=>u[3*i+2]),-tip),
                    ($"sxx at the top node nearest mid length (x={n[top].X:0.##}) MPa",s[6*top],load*(length-n[top].X)*(height/2)/inertia)];
            });
    }

    private static readonly Case Lame=MakeLame();
    private static Case MakeLame()
    {
        const double a=10,c=20,p=50,e=210000,nu=.3;double k=p*a*a/(c*c-a*a);
        bool Inner(Vector3d q)=>Math.Abs(Math.Sqrt(q.X*q.X+q.Y*q.Y)-a)<1e-6;
        return new("lame-cylinder",StaticAnalyticTests.QuarterTube,2.5,[2.5,1.25],
            [(Plane(-1,0,0,0),true,false,false),(Plane(0,-1,0,0),false,true,false),(Plane(0,0,-1,0),false,false,true),(Plane(0,0,1,8),false,false,true)],
            [new(Cylinder(a),StudyLoadKind.Pressure,Vector3d.Zero,p)],
            (n,u,s)=>
            [
                ("mean radial u at r=10 mm",Mean(n,Inner,i=>(u[3*i]*n[i].X+u[3*i+1]*n[i].Y)/a),(1+nu)/e*k*((1-2*nu)*a+c*c/a)),
                ("mean hoop stress at r=10 MPa",Mean(n,Inner,i=>{double x=n[i].X/a,y=n[i].Y/a;return s[6*i]*y*y+s[6*i+1]*x*x-2*s[6*i+3]*x*y;}),k*(1+c*c/(a*a)))
            ]);
    }

    private static readonly Case Plate=new("plate-with-hole",
        ()=>Create(new BoxRecipe(50,50,2,At),Steel,(BooleanOperation.Cut,new CylinderRecipe(5,10,RigidTransform3d.Translate(0,0,-5)))),2,[2,1],
        [(Plane(-1,0,0,0),true,false,false),(Plane(0,-1,0,0),false,true,false),(Plane(0,0,-1,0),false,false,true)],[new(Plane(1,0,0,50),StudyLoadKind.Force,new(100*100,0,0))],
        (n,u,s)=>
        [
            ("largest sxx at x=0 by the hole / 100 MPa (Kt)",Enumerable.Range(0,n.Length).Where(i=>Math.Abs(n[i].X)<1e-6&&n[i].Y<5+1e-6).Max(i=>s[6*i])/100,3.03),
            ("mean sxx at x=50 MPa",Mean(n,p=>Math.Abs(p.X-50)<1e-6,i=>s[6*i]),100)
        ]);

    [ExternalFreeCadFact] public Task ATensionBarAgreesWithCalculix()=>Compare(Bar);
    [ExternalFreeCadFact] public Task ACantileverAgreesWithCalculix()=>Compare(Cantilever);
    [ExternalFreeCadFact] public Task AThickCylinderAgreesWithCalculix()=>Compare(Lame);
    [ExternalFreeCadFact] public Task APlateWithAHoleAgreesWithCalculix()=>Compare(Plate);

    private async Task Compare(Case c)
    {
        string root=FreeCadTools.Folder(Path.Combine("cae",c.Name));
        await using var b=await c.Body();
        var study=b.Study(c.Size,[..c.Fixtures.Select(f=>Fix(f.Side.Face(b),f.X,f.Y,f.Z))],
            [..c.Loads.Select(l=>l.Kind==StudyLoadKind.Pressure?StudyBody.Pressure(l.Pressure,l.Side.Face(b)):Force(l.Side.Face(b),l.Force.X,l.Force.Y,l.Force.Z))]);
        var r=await b.Run(study);var mesh=r.Mesh;var e=r.Material;
        var report=new Dictionary<string,object>{["case"]=c.Name,["ours"]=Summary(r.Label,mesh.Nodes,r.Solution.Displacements,r.Solution.NodalStress,r.Solution.ReactionForce,c,mesh.Report.VolumeError)};

        // (a) The same mesh, fixtures and loads. A pressure goes in twice: as nodal forces integrated here, and as CalculiX's own face load (*DLOAD),
        // which integrates curved faces with fewer points: the second run measures that difference alone.
        int[] Triangle(int t)=>mesh.Triangles.AsSpan(6*t,6).ToArray();
        IEnumerable<int> On(ExactTopologySelection face)=>Enumerable.Range(0,mesh.TriangleCount).Where(t=>mesh.TriangleFaces[t]==face.FullTopologyIndex);
        bool pressure=study.Loads.Any(l=>l.Kind==StudyLoadKind.Pressure);
        var agreement=(Displacement:1.0,ElementStress:1.0,NodalStress:1.0,Reaction:1.0);
        foreach(int variant in pressure?new[]{0,1,2}:[0])
        {
            var same=CalculixModel.Create(mesh.Nodes,mesh.Elements,e.YoungsModulusMPa,e.PoissonRatio,e.DensityKgPerMm3);
            var faces=same.BoundaryFaces();
            foreach(var f in study.Fixtures)
                foreach(int t in On(f.Faces[0]))foreach(int node in Triangle(t)){same.Held[3*node]|=f.X;same.Held[3*node+1]|=f.Y;same.Held[3*node+2]|=f.Z;}
            foreach(var l in study.Loads)
            {
                if(l.Kind==StudyLoadKind.Force)same.Traction([..On(l.Faces[0]).Select(Triangle)],l.Vector);
                else if(variant!=1)same.PressureForces([..On(l.Faces[0]).Select(Triangle)],l.PressureMPa,threePoints:variant==2);
                else foreach(int t in On(l.Faces[0])){var n=Triangle(t);var (el,face)=faces[CalculixModel.Key(n[0],n[1],n[2])];same.Pressures.Add((el,face,l.PressureMPa));}
            }
            var d=SameMesh(c,r,same,variant switch{0=>"same-mesh",1=>"same-mesh-ccx-face-loads",_=>"same-mesh-three-point-forces"},report);
            if(variant==0)agreement=d;
        }

        // (b) STEP, Gmsh and CalculiX.
        string step=Path.Combine(root,"body.step");await StudyBody.Kernel.ExportAsync(b.Document,b.Session.Assets,step);
        var independent=new List<object>();double gmshAgreement=0,largestDisplacementSpread=0;
        foreach(double size in c.GmshSizes)
        {
            string folder=FreeCadTools.Folder(Path.Combine("cae",c.Name,FormattableString.Invariant($"gmsh-{size}")));
            var (nodes,elements,_)=GmshMesh.Create(step,size,folder);
            var g=CalculixModel.Create(nodes,elements,e.YoungsModulusMPa,e.PoissonRatio,e.DensityKgPerMm3);double volume=0;
            for(int el=0;el<g.ElementCount;el++)volume+=QuadraticTetrahedron.Volume(nodes,elements.AsSpan(10*el,10));
            foreach(var (side,hx,hy,hz) in c.Fixtures)for(int i=0;i<nodes.Length;i++)if(side.On(nodes[i])){g.Held[3*i]|=hx;g.Held[3*i+1]|=hy;g.Held[3*i+2]|=hz;}
            var boundary=g.BoundaryFaces();
            foreach(var l in c.Loads)
            {
                var on=boundary.Values.Select(f=>(f,n:g.FaceNodes(f.Element,f.Face))).Where(f=>f.n.All(i=>l.Side.On(nodes[i]))).ToArray();
                Assert.NotEmpty(on);
                if(l.Kind==StudyLoadKind.Force)g.Traction([..on.Select(f=>f.n)],l.Force);else foreach(var (f,_) in on)g.Pressures.Add((f.Element,f.Face,l.Pressure));
            }
            var y=g.Solve(folder);var gr=Reaction(y,g.Held,g.Forces);
            var s=Summary(FormattableString.Invariant($"Gmsh 4.15.0 -clmax {size}, CalculiX 2.22"),nodes,y.Displacements,y.NodalStress,gr,c,volume/mesh.Report.ExactVolumeMm3-1);
            s["clmax"]=size;s["nodes"]=nodes.Length;s["elements"]=g.ElementCount;
            // Our solver on the Gmsh mesh: the same comparison as (a) on a mesh we did not make; CalculiX keeps its own face loads here.
            var sides=c.Fixtures.Select(f=>f.Side).Concat(c.Loads.Select(l=>l.Side)).Distinct().ToList();
            var triangles=new List<int>();var triangleFaces=new List<int>();
            foreach(var f in boundary.Values)
            {
                var n=g.FaceNodes(f.Element,f.Face);var opposite=nodes[elements[10*f.Element+Enumerable.Range(0,4).Single(k=>!CalculixModel.FaceCorners[f.Face-1].Contains(k))]];
                if((nodes[n[1]]-nodes[n[0]]).Cross(nodes[n[2]]-nodes[n[0]]).Dot(opposite-nodes[n[0]])>0)n=[n[0],n[2],n[1],n[5],n[4],n[3]];
                triangles.AddRange(n);int side=sides.FindIndex(x=>n.All(i=>x.On(nodes[i])));triangleFaces.Add(side<0?sides.Count:side);
            }
            var gmshMesh=new AnalysisMesh(nodes,elements,[..triangles],[..triangleFaces],new(size,g.ElementCount,nodes.Length,volume,mesh.Report.ExactVolumeMm3,0,0,0,0,0,0,0));
            var ours=ElasticSolver.Solve(gmshMesh,r.Material,[..c.Fixtures.Select(f=>new ElasticFixture(new HashSet<int>{sides.IndexOf(f.Side)},f.X,f.Y,f.Z))],
                [..c.Loads.Select(l=>new ElasticLoad(l.Kind,new HashSet<int>{sides.IndexOf(l.Side)},l.Force,l.Pressure))]);
            double du=0;for(int i=0;i<nodes.Length;i++)du=Math.Max(du,Norm(ours.Displacements,y.Displacements,i));
            var oursOnGmsh=Summary("our solver on the Gmsh mesh",nodes,ours.Displacements,ours.NodalStress,ours.ReactionForce,c,volume/mesh.Report.ExactVolumeMm3-1);
            oursOnGmsh["largestDisplacementDifferenceToCcxOverLargest"]=du/MaxNorm(ours.Displacements);s["oursOnThisMesh"]=oursOnGmsh;
            var at=size==c.Size?r:await b.Run(study with{MeshSizeMm=size});
            s["oursOwnMeshOfThisSize"]=Summary(at.Label,at.Mesh.Nodes,at.Solution.Displacements,at.Solution.NodalStress,at.Solution.ReactionForce,c,at.Mesh.Report.VolumeError);
            independent.Add(s);
            output.WriteLine(FormattableString.Invariant($"{c.Name} gmsh {size}: our solver against ccx on that mesh, displacement {du/MaxNorm(ours.Displacements):E2} of the largest"));
            gmshAgreement=Math.Max(gmshAgreement,du/MaxNorm(ours.Displacements));
            largestDisplacementSpread=Math.Max(largestDisplacementSpread,Math.Abs(MaxNorm(y.Displacements)/MaxNorm(at.Solution.Displacements)-1));
        }
        report["gmsh"]=independent;
        File.WriteAllText(Path.Combine(root,"summary.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        output.WriteLine(File.ReadAllText(Path.Combine(root,"summary.json")));
        // With the same loads only the printed digits of CalculiX are left (7 in .dat).
        Assert.True(agreement.Displacement<=2e-6,"displacements");Assert.True(agreement.ElementStress<=2e-5,"element stresses");
        Assert.True(agreement.NodalStress<=2e-5,"nodal stresses with our weights");Assert.True(agreement.Reaction<=1e-5,"reactions");
        // On Gmsh's mesh only CalculiX's three point face loads differ (curved faces); different meshes of the same size are approximations of each other.
        Assert.True(gmshAgreement<=(pressure?1e-3:2e-6),"our solver on the Gmsh mesh");Assert.True(largestDisplacementSpread<=.01,"largest displacement on the two meshes");
    }

    private (double Displacement,double ElementStress,double NodalStress,double Reaction) SameMesh(Case c,StaticStudyResult r,CalculixModel same,string name,Dictionary<string,object> report)
    {
        var mesh=r.Mesh;string folder=FreeCadTools.Folder(Path.Combine("cae",c.Name,name));var x=same.Solve(folder);
        double largest=MaxNorm(r.Solution.Displacements),peak=r.Solution.NodalVonMises.Max(),du=0;
        for(int i=0;i<mesh.Nodes.Length;i++)du=Math.Max(du,Norm(r.Solution.Displacements,x.Displacements,i));
        // Element means of the stress: ccx's four points weighted by our Jacobians.
        Span<double> d=stackalloc double[30];double ds=0;
        var weights=new double[4*mesh.ElementCount];
        for(int el=0;el<mesh.ElementCount;el++)
        {
            double volume=0;var mean=new double[6];
            for(int q=0;q<4;q++)
            {
                var (rr,ss,tt,w)=QuadraticTetrahedron.Four[q];QuadraticTetrahedron.Derivatives(rr,ss,tt,d);
                double v=w*QuadraticTetrahedron.Jacobian(mesh.Nodes,mesh.Elements.AsSpan(10*el,10),d,out _,out _,out _);weights[4*el+q]=v;volume+=v;
                for(int k=0;k<6;k++)mean[k]+=v*x.PointStress[24*el+6*q+k];
            }
            for(int k=0;k<6;k++)ds=Math.Max(ds,Math.Abs(mean[k]/volume-r.Solution.ElementStress[6*el+k]));
        }
        // Nodal stresses: ours are volume weighted means of the corner values, CalculiX's plain means; both are rebuilt from ccx's points to show it.
        var (weighted,plain)=Extrapolate(mesh.Nodes.Length,mesh.Elements,x.PointStress,weights);
        double dn=MaxDifference(r.Solution.NodalStress,x.NodalStress),dw=MaxDifference(r.Solution.NodalStress,weighted),dp=MaxDifference(x.NodalStress,plain);
        var reaction=Reaction(x,same.Held,same.Forces);
        report[name]=new Dictionary<string,object>
        {
            ["nodes"]=mesh.Nodes.Length,["elements"]=mesh.ElementCount,["largestDisplacementDifferenceOverLargest"]=du/largest,
            ["elementMeanStressDifferenceOverPeakVonMises"]=ds/peak,["nodalStressDifferenceOverPeakVonMises"]=dn/peak,
            ["oursAgainstCcxPointsVolumeWeightedOverPeak"]=dw/peak,["ccxNodalAgainstCcxPointsPlainMeanOverPeak"]=dp/peak,
            ["reactionOurs"]=V(r.Solution.ReactionForce),["reactionCcx"]=V(reaction),["reactionDifferenceOverApplied"]=(reaction-r.Solution.ReactionForce).Length/r.Solution.AppliedForce.Length,
            ["ccx"]=Summary("CalculiX 2.22 on our mesh, "+name,mesh.Nodes,x.Displacements,x.NodalStress,reaction,c,mesh.Report.VolumeError)
        };
        output.WriteLine(FormattableString.Invariant($"{c.Name} {name}: displacement {du/largest:E2}, element stress {ds/peak:E2}, nodal stress {dn/peak:E2} (weighted {dw/peak:E2}, ccx plain {dp/peak:E2}) of the peak"));
        return(du/largest,ds/peak,dw/peak,(reaction-r.Solution.ReactionForce).Length/r.Solution.AppliedForce.Length);
    }

    private static Dictionary<string,object> Summary(string label,Vector3d[] nodes,double[] u,double[] stress,Vector3d reaction,Case c,double volumeError)
    {
        var s=new Dictionary<string,object>{["label"]=label,["volumeError"]=volumeError,["largestDisplacementMm"]=MaxNorm(u),
            ["peakNodalVonMisesMPa"]=Enumerable.Range(0,nodes.Length).Max(i=>VonMises(stress,i)),["reactionN"]=V(reaction)};
        foreach(var (name,value,expected) in c.Measure(nodes,u,stress))s[name]=new Dictionary<string,double>{["value"]=value,["closedForm"]=expected,["relative"]=value/expected-1};
        return s;
    }
    private static double[] V(Vector3d v)=>[v.X,v.Y,v.Z];
    private static double Norm(double[] a,double[] b,int i)=>new Vector3d(a[3*i]-b[3*i],a[3*i+1]-b[3*i+1],a[3*i+2]-b[3*i+2]).Length;
    private static double MaxNorm(double[] u){double m=0;for(int i=0;i<u.Length/3;i++)m=Math.Max(m,new Vector3d(u[3*i],u[3*i+1],u[3*i+2]).Length);return m;}
    private static double MaxDifference(double[] a,double[] b){double m=0;for(int i=0;i<a.Length;i++)m=Math.Max(m,Math.Abs(a[i]-b[i]));return m;}
    /// <summary>CalculiX's nodal forces (RF, the internal forces) over the held directions, less the loads put on those nodes: the reaction as we report it.</summary>
    private static Vector3d Reaction(CalculixResult r,bool[] held,double[] forces)
    {
        var sum=Vector3d.Zero;
        foreach(var (node,f) in r.Reactions)sum+=new Vector3d(held[3*node]?f.X-forces[3*node]:0,held[3*node+1]?f.Y-forces[3*node+1]:0,held[3*node+2]?f.Z-forces[3*node+2]:0);
        return sum;
    }
    /// <summary>Point values extended linearly to the corners, middles as the mean of their corners; averaged at the nodes by volume and plainly.</summary>
    private static (double[] Weighted,double[] Plain) Extrapolate(int count,int[] elements,double[] point,double[] weights)
    {
        double b=.13819660112501051518,a=1-3*b,det=a-b,diagonal=(a+2*b)/det,off=-b/det;
        ReadOnlySpan<int> first=[0,1,0,0,1,2],second=[1,2,2,3,3,3];
        var weighted=new double[6*count];var plain=new double[6*count];var w=new double[count];var n=new int[count];var corner=new double[60];
        for(int el=0;el<elements.Length/10;el++)
        {
            double volume=weights[4*el]+weights[4*el+1]+weights[4*el+2]+weights[4*el+3];
            for(int c=0;c<6;c++)
            {
                double sum=0;for(int q=0;q<4;q++)sum+=point[24*el+6*q+c];
                for(int i=0;i<4;i++)corner[6*i+c]=off*sum+(diagonal-off)*point[24*el+6*i+c];
                for(int i=0;i<6;i++)corner[6*(4+i)+c]=.5*(corner[6*first[i]+c]+corner[6*second[i]+c]);
            }
            for(int i=0;i<10;i++){int node=elements[10*el+i];w[node]+=volume;n[node]++;for(int c=0;c<6;c++){weighted[6*node+c]+=volume*corner[6*i+c];plain[6*node+c]+=corner[6*i+c];}}
        }
        for(int i=0;i<count;i++)for(int c=0;c<6;c++){weighted[6*i+c]/=w[i];plain[6*i+c]/=n[i];}
        return(weighted,plain);
    }
}
