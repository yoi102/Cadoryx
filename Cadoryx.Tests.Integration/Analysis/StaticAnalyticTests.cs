using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor.Analysis;
using Xunit;
using Xunit.Abstractions;
using static Cadoryx.Tests.Analysis.StudyBody;

namespace Cadoryx.Tests.Analysis;

/// <summary>Static studies of real bodies against closed solutions; the tolerance of each test is the accuracy that is claimed.</summary>
public sealed class StaticAnalyticTests(ITestOutputHelper output)
{
    private static readonly RigidTransform3d At=RigidTransform3d.Identity;
    private void Report(StaticStudyResult r,string text="")=>output.WriteLine(string.Create(CultureInfo.InvariantCulture,$"{text} iterations {r.Solution.Iterations}; {r.Label}"));
    private static void Near(double expected,double actual,double relative)=>Assert.True(Math.Abs(actual-expected)<=relative*Math.Abs(expected),FormattableString.Invariant($"expected {expected:R}, found {actual:R}, off by {actual/expected-1:E2}"));

    [Theory][InlineData(10)][InlineData(4)]
    public async Task ABarInTensionIsExactOnAnyMesh(double size)
    {
        await using var b=await Create(new BoxRecipe(100,10,20,At),Steel);
        var r=await b.Run(size,[Fix(b.Plane(-1,0,0,0),true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false),Fix(b.Plane(0,0,-1,0),false,false,true)],Force(b.Plane(1,0,0,100),2000,0,0));
        Report(r);double sigma=10;
        Assert.Equal(0,r.Mesh.Report.VolumeError,12);Assert.Equal(0,r.Mesh.Report.AreaError,12);
        for(int i=0;i<r.Mesh.Nodes.Length;i++)
        {
            var p=r.Mesh.Nodes[i];var u=r.Displacement(i);
            Assert.True((u-new Vector3d(p.X,-.3*p.Y,-.3*p.Z)*(sigma/210000)).Length<1e-9*sigma/210000*100,$"{p} {u}");
            Assert.Equal(sigma,r.Solution.NodalStress[6*i],7);for(int c=1;c<6;c++)Assert.Equal(0,r.Solution.NodalStress[6*i+c],7);
        }
        Near(sigma,r.MaximumVonMisesMPa,1e-8);Near(35.5,r.MinimumSafetyFactor,1e-8);Assert.Empty(r.Warnings);
        // Energy = σ²V/2E, and equal to half the work of the load.
        Near(sigma*sigma*20000/(2*210000),r.Solution.StrainEnergyNmm,1e-8);Near(r.Solution.ExternalWorkNmm/2,r.Solution.StrainEnergyNmm,1e-8);
        Assert.True((r.Solution.ReactionForce+new Vector3d(2000,0,0)).Length<1e-6);Assert.True(r.Solution.RelativeResidual<=1e-9);
    }

    [Fact]
    public async Task UniformPressurePassesThePatchTestOnAnObliqueBody()
    {
        // Faces that no lattice is aligned with: the state −pI has to come out exactly.
        await using var b=await Create(new WedgeRecipe(30,20,10,12,At),Steel);
        var r=await b.Run(5,[Fix(b.Plane(-1,0,0,0),true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false),Fix(b.Plane(0,0,-1,0),false,false,true)],
            Pressure(7,[..b.Faces.Where(f=>f.Normal is {} n&&!(n.X< -.999||n.Y< -.999||n.Z< -.999)).Select(f=>f.Selection)]));
        Report(r);Assert.Equal(0,r.Mesh.Report.VolumeError,12);double strain=-7*(1-.6)/210000;
        for(int i=0;i<r.Mesh.Nodes.Length;i++)
        {
            Assert.True((r.Displacement(i)-r.Mesh.Nodes[i]*strain).Length<1e-12);
            for(int c=0;c<6;c++)Assert.Equal(c<3?-7:0,r.Solution.NodalStress[6*i+c],6);
        }
        for(int e=0;e<r.Mesh.ElementCount;e++)for(int c=0;c<6;c++)Assert.Equal(c<3?-7:0,r.Solution.ElementStress[6*e+c],6);
    }

    [Theory][InlineData(0,10,.004)][InlineData(0,5,.002)][InlineData(.3,5,.01)]
    public async Task ACantileverFollowsTimoshenko(double nu,double size,double tolerance)
    {
        const double length=200,width=10,height=20,load=500,e=70000;
        await using var b=await Create(new BoxRecipe(length,width,height,At),new(){YoungsModulusMPa=e,PoissonRatio=nu,YieldStrengthMPa=250});
        var r=await b.Run(size,[Fix(b.Plane(-1,0,0,0))],Force(b.Plane(1,0,0,length),0,0,-load));
        double inertia=width*height*height*height/12,g=e/(2*(1+nu)),expected=load*length*length*length/(3*e*inertia)+load*length/(5/6.0*g*width*height);
        double tip=0;int count=0;for(int i=0;i<r.Mesh.Nodes.Length;i++)if(Math.Abs(r.Mesh.Nodes[i].X-length)<1e-9){tip-=r.Displacement(i).Z;count++;}
        Report(r,FormattableString.Invariant($"tip {tip/count:R} expected {expected:R} ({tip/count/expected-1:E2})"));Near(expected,tip/count,tolerance);
        // Bending stress at mid length, away from the clamped end.
        double best=double.MaxValue,stress=0;
        for(int i=0;i<r.Mesh.Nodes.Length;i++)
        {
            var p=r.Mesh.Nodes[i];double d=(p-new Vector3d(length/2,width/2,height)).Length;
            if(Math.Abs(p.Z-height)<1e-9&&d<best){best=d;stress=r.Solution.NodalStress[6*i]/(load*(length-p.X)*(height/2)/inertia);}
        }
        Near(1,stress,size>5?.03:.015);Assert.True(r.Solution.ForceImbalance<1e-9&&r.Solution.MomentImbalance<1e-9);
    }

    [Theory][InlineData(5,.02)][InlineData(2.5,.006)]
    public async Task AThickCylinderUnderPressureFollowsLame(double size,double tolerance)
    {
        const double a=10,c=20,p=50,e=210000,nu=.3;
        await using var b=await QuarterTube();
        var r=await b.Run(size,[Fix(b.Plane(-1,0,0,0),true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false),Fix(b.Plane(0,0,-1,0),false,false,true),Fix(b.Plane(0,0,1,8),false,false,true)],
            Pressure(p,b.Faces.Where(f=>f.SurfaceKind=="Cylinder").OrderBy(f=>f.AreaMm2).First().Selection));
        double k=p*a*a/(c*c-a*a);double Radial(double x)=>(1+nu)/e*k*((1-2*nu)*x+c*c/x);
        double worstU=0,worstHoop=0,inner=0;int innerCount=0;
        for(int i=0;i<r.Mesh.Nodes.Length;i++)
        {
            var q=r.Mesh.Nodes[i];double x=Math.Sqrt(q.X*q.X+q.Y*q.Y);var n=new Vector3d(q.X/x,q.Y/x,0);double u=r.Displacement(i).Dot(n);
            worstU=Math.Max(worstU,Math.Abs(u/Radial(x)-1));
            var s=r.Solution.NodalStress.AsSpan(6*i,6);double hoop=s[0]*n.Y*n.Y+s[1]*n.X*n.X-2*s[3]*n.X*n.Y;worstHoop=Math.Max(worstHoop,Math.Abs(hoop-k*(1+c*c/(x*x)))/(k*(1+c*c/(a*a))));
            if(Math.Abs(x-a)<1e-6){inner+=hoop;innerCount++;}
        }
        Report(r,FormattableString.Invariant($"displacement off {worstU:E2}, hoop stress off {worstHoop:E2}, mean inner hoop off {inner/innerCount/(k*(1+c*c/(a*a)))-1:E2}"));
        Assert.True(worstU<=tolerance);Assert.True(worstHoop<=8*tolerance);Near(k*(1+c*c/(a*a)),inner/innerCount,3*tolerance);
    }
    internal static Task<StudyBody> QuarterTube()
        =>Create(new CylinderRecipe(20,8,At),Steel,(BooleanOperation.Common,new BoxRecipe(30,30,8,At)),(BooleanOperation.Cut,new CylinderRecipe(10,20,RigidTransform3d.Translate(0,0,-5))));

    [Fact]
    public async Task AHangingBarUnderGravityIsExact()
    {
        const double length=3000,density=7.85e-6,g=9.81;
        await using var b=await Create(new BoxRecipe(200,200,length,At),Steel with{PoissonRatio=0},density);
        var r=await b.Run(150,[Fix(b.Plane(0,0,1,length),false,false,true),Fix(b.Plane(-1,0,0,0),true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false)],Gravity(0,0,-g));
        Report(r);double body=density*g;
        for(int i=0;i<r.Mesh.Nodes.Length;i++)
        {
            double z=r.Mesh.Nodes[i].Z,expected=body*(z*z-length*length)/(2*210000);
            Assert.True(Math.Abs(r.Displacement(i).Z-expected)<1e-8*body*length*length/210000);Assert.True(Math.Abs(body*z-r.Solution.NodalStress[6*i+2])<1e-8*body*length);
        }
        Near(body*200*200*length,r.Solution.ReactionForce.Z,1e-9);Near(-body*200*200*length,r.Solution.AppliedForce.Z,1e-12);
    }

    [Fact]
    public async Task AHoleInAPlateConcentratesTheStress()
    {
        // A quarter of a 100 × 100 plate with a hole of 10 mm: Kt of the gross stress is 3.03 (Peterson, d/w = 0.1). Loose: 8 %.
        await using var b=await Create(new BoxRecipe(50,50,2,At),Steel,(BooleanOperation.Cut,new CylinderRecipe(5,10,RigidTransform3d.Translate(0,0,-5))));
        var r=await b.Run(2,[Fix(b.Plane(-1,0,0,0),true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false),Fix(b.Plane(0,0,-1,0),false,false,true)],Force(b.Plane(1,0,0,50),100*100,0,0));
        double peak=0;for(int i=0;i<r.Mesh.Nodes.Length;i++){var p=r.Mesh.Nodes[i];if(p.X<1e-9&&p.Y<5+1e-6)peak=Math.Max(peak,r.Solution.NodalStress[6*i]);}
        Report(r,FormattableString.Invariant($"Kt {peak/100:R}"));Near(303,peak,.08);
        double far=r.Solution.NodalStress.Where((_,i)=>i%6==0&&r.Mesh.Nodes[i/6].X>49.999).Average();Near(100,far,.02);
    }
}
