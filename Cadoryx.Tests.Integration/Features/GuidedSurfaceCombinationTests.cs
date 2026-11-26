using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Xunit.Abstractions;
using Shape=OCCT.TopoDS_Shape;

namespace Cadoryx.Tests.Features;

/// <summary>Loft guides with end tangents and through more than two sections; sweeps on a copied freeform support surface.</summary>
public sealed class GuidedSurfaceCombinationTests(ITestOutputHelper output)
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static readonly Guid Channel=Guid.Parse("7d0c2f67-2f1d-4d44-9d0f-5d8e51a40003");
    private static readonly double Root=Math.Sqrt(2);
    private static SketchProfile Square(double half)=>new([new(-half,-half),new(half,-half),new(half,half),new(-half,half)]);
    private static LoftRecipe Loft(LoftOptions? options,params (double Z,SketchProfile Profile)[] stations)=>new(stations.Select(s=>RigidTransform3d.Translate(0,0,s.Z)).ToImmutableArray(),
        [new(Channel,null,stations.Select(s=>s.Profile).ToImmutableArray())]){Options=options};
    /// <summary>A curve in the plane through the Z axis and a corner of the squares: X is the distance from the axis, Y the height.</summary>
    private static SweepPath Corner(int quarter,SketchBoundaryCurve curve)=>
        new([curve],new(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,(225+90*quarter)*Math.PI/180)*Quaterniond.FromEulerDegrees(90,0,0)));
    private static SketchBoundaryCurve Bezier(params Point2d[] poles)=>new(poles[0],poles[^1]){Freeform=new(SketchFreeformKind.Bezier,[..poles],[],[],[],poles.Length-1,false,0,1)};
    private static LoftOptions Guided(Point2d[] guide,Vector3d? start=null,Vector3d? end=null)=>new(){StartTangent=start,EndTangent=end,Guides=[..Enumerable.Range(0,4).Select(i=>Corner(i,Bezier(guide)))]};
    /// <summary>A guide that leaves and reaches its corners straight up, at 10 mm per unit of its parameter.</summary>
    private static readonly Point2d[] Upright=[new(Root,0),new(Root,2.5),new(2*Root,5),new(Root,7.5),new(Root,10)];
    private static readonly Point2d[] Bulge=[new(Root,0),new(3*Root,5),new(Root,10)];
    private static (double X,double Y,double DX,double DY) Bernstein(Point2d[] poles,double s)
    {
        int n=poles.Length-1;double x=0,y=0,dx=0,dy=0;
        double B(int k,int m,double t){double c=1;for(int i=1;i<=k;i++)c=c*(m-k+i)/i;return c*Math.Pow(t,k)*Math.Pow(1-t,m-k);}
        for(int k=0;k<=n;k++){x+=B(k,n,s)*poles[k].X;y+=B(k,n,s)*poles[k].Y;}
        for(int k=0;k<n;k++){dx+=n*B(k,n-1,s)*(poles[k+1].X-poles[k].X);dy+=n*B(k,n-1,s)*(poles[k+1].Y-poles[k].Y);}
        return(x,y,dx,dy);
    }
    private static double Integrate(Func<double,double> f,double a,double b,int n=20000)
    {double h=(b-a)/n,s=f(a)+f(b);for(int i=1;i<n;i++)s+=f(a+i*h)*(i%2==1?4:2);return s*h/3;}
    /// <summary>Four equal guides over squares with straight edges: every cross-section is a square with the guide's distance as half diagonal.</summary>
    private static double SquareVolume(Point2d[] guide)=>Integrate(s=>{var g=Bernstein(guide,s);return 2*g.X*g.X*g.DY;},0,1);
    private static async Task<(double Volume,Shape Shape)> Build(GeometryRecipe recipe)
    {
        var assets=new MemoryAssetStore();using var result=await Kernel.EvaluateAsync(recipe,assets);var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
        Assert.True(shape.GetSelfInterferenceReport().IsClear);return(result.Geometry.VolumeMm3,shape);
    }
    private static async Task<string> Refused(GeometryRecipe recipe)=>(await Assert.ThrowsAnyAsync<Exception>(()=>Kernel.EvaluateAsync(recipe,new MemoryAssetStore()))).Message;
    private static double Farthest(Shape shape,IEnumerable<Vector3d> points)
    {
        var faces=shape.GetSubShapes(OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            return points.Max(q=>
            {
                using var at=new OCCT.gp_Pnt(q.X,q.Y,q.Z);using var maker=new OCCT.BRepBuilderAPI_MakeVertex(at);using var probe=new Shape(maker.Vertex());
                return faces.Min(f=>f.DistanceTo(probe).Distance);
            });
        }
        finally{foreach(var f in faces)f.Dispose();}
    }
    /// <summary>Points, cross derivatives and normals of the curved faces where they end at a height (corners of a face left out).</summary>
    private static List<(Vector3d Point,Vector3d Across,Vector3d Normal,int Face)> Boundary(Shape shape,double z)
    {
        var found=new List<(Vector3d,Vector3d,Vector3d,int)>();var faces=shape.GetSubShapes(OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            for(int index=0;index<faces.Length;index++)
            {
                using var face=OCCT.TopoDSFunctions.Face(faces[index]);using var surface=OCCT.BRep_Tool.Surface(face);
                using(var plane=OCCT.Handle_Geom_Plane.DownCast(surface))if(!plane.IsNull())continue;
                double u1=0,u2=0,v1=0,v2=0;OCCT.BRepTools.UVBounds(face,ref u1,ref u2,ref v1,ref v2);
                foreach(var v in new[]{v1,v2})for(int i=1;i<=15;i++)
                {
                    using var p=new OCCT.gp_Pnt();using var du=new OCCT.gp_Vec();using var dv=new OCCT.gp_Vec();surface.D1(u1+(u2-u1)*i/16,v,p,du,dv);
                    if(Math.Abs(p.Z()-z)>1e-6)continue;
                    var a=new Vector3d(du.X(),du.Y(),du.Z());var b=new Vector3d(dv.X(),dv.Y(),dv.Z());found.Add((new(p.X(),p.Y(),p.Z()),b,a.Cross(b).Normalized(),index));
                }
            }
        }
        finally{foreach(var f in faces)f.Dispose();}
        return found;
    }
    private static double LineAngle(Vector3d a,Vector3d b)=>Math.Atan2(a.Cross(b).Length,Math.Abs(a.Dot(b)));
    /// <summary>The largest angle between the line a face leaves a section along and the tangent; and how many points were measured.</summary>
    private static (double Worst,int Count) Leaving(Shape shape,double z,Vector3d tangent)
    {var points=Boundary(shape,z);return(points.Count==0?double.NaN:points.Max(p=>LineAngle(p.Across,tangent)),points.Count);}
    /// <summary>The largest angle between the normals of two faces that meet at a section.</summary>
    private static (double Worst,int Pairs) Kink(Shape shape,double z)
    {
        var points=Boundary(shape,z);double worst=0;int pairs=0;
        foreach(var a in points)foreach(var b in points)if(a.Face<b.Face&&(a.Point-b.Point).Length<1e-6){pairs++;worst=Math.Max(worst,LineAngle(a.Normal,b.Normal));}
        return(worst,pairs);
    }
    private static IEnumerable<Vector3d> AlongGuides(Point2d[] guide,int count)=>Enumerable.Range(0,4).SelectMany(q=>Enumerable.Range(0,count+1).Select(i=>
    {var g=Bernstein(guide,i/(double)count);return Corner(q,Bezier(guide)).Placement.Apply(new(g.X,g.Y,0));}));

    [Theory][InlineData(10,10)][InlineData(5,20)][InlineData(4,0)]
    public async Task GuidesMeetTheEndTangentsExactly(double start,double end)
    {
        // The guides leave at 10 mm per unit; other lengths only change how fast the surface runs along them.
        var options=Guided(Upright,new(0,0,start),end==0?null:new(0,0,end));
        var (volume,shape)=await Build(Loft(options,(0,Square(1)),(10,Square(1))));
        using(shape)
        {
            output.WriteLine(FormattableString.Invariant($"volume error {volume-SquareVolume(Upright):G3}, guide {Farthest(shape,AlongGuides(Upright,32)):G3} mm, start angle {Leaving(shape,0,Vector3d.UnitZ).Worst:G3} rad, end angle {Leaving(shape,10,Vector3d.UnitZ).Worst:G3} rad"));
            Assert.InRange(Math.Abs(volume-SquareVolume(Upright)),0,1e-7);
            Assert.InRange(Farthest(shape,AlongGuides(Upright,32)),0,1e-7);
            var (bottom,measured)=Leaving(shape,0,Vector3d.UnitZ);Assert.True(measured>=40);Assert.InRange(bottom,0,1e-9);
            if(end!=0){var (top,count)=Leaving(shape,10,Vector3d.UnitZ);Assert.True(count>=40);Assert.InRange(top,0,1e-9);}
        }
    }

    [Fact]
    public async Task ACornerWithoutAGuideLeavesAlongTheTangent()
    {
        // One guide leaning out; the other corners follow the cubic that leaves and arrives with the same tangents.
        var guide=new[]{new Point2d(Root,0),new(2*Root,5),new(Root,10)};var leaving=Corner(0,Bezier(guide)).Placement.Rotation.Rotate(new(2*Root,10,0));
        var arriving=Corner(0,Bezier(guide)).Placement.Rotation.Rotate(new(-2*Root,10,0));
        var (volume,shape)=await Build(Loft(new(){StartTangent=leaving,EndTangent=arriving,Guides=[Corner(0,Bezier(guide))]},(0,Square(1)),(10,Square(1))));
        using(shape)
        {
            Assert.True(volume>0);Assert.InRange(Farthest(shape,Enumerable.Range(0,33).Select(i=>{var g=Bernstein(guide,i/32d);return Corner(0,Bezier(guide)).Placement.Apply(new(g.X,g.Y,0));})),0,1e-7);
            Assert.InRange(Leaving(shape,0,leaving).Worst,0,1e-9);Assert.InRange(Leaving(shape,10,arriving).Worst,0,1e-9);
        }
    }

    [Fact]
    public async Task GuidesAndTangentsThatContradictAreRefused()
    {
        // The bulging guide leaves outwards, not straight up.
        Assert.Contains("contradict",await Refused(Loft(Guided(Bulge,new(0,0,10)),(0,Square(1)),(10,Square(1)))));
        Assert.Contains("contradict",await Refused(Loft(Guided(Bulge,null,new(0,0,10)),(0,Square(1)),(10,Square(1)))));
        // A hundred times the speed of the guide cannot be reached by a monotone change of its parameter.
        Assert.Contains("speed",await Refused(Loft(Guided(Upright,new(0,0,1000)),(0,Square(1)),(10,Square(1)))));
        Assert.Throws<CadValidationException>(()=>Loft(Guided(Upright,new(0,0,10)) with{Continuity=LoftContinuity.Tangent},(0,Square(1)),(10,Square(1))).Validate());
    }

    [Fact]
    public async Task GuidesRunThroughEverySection()
    {
        // The bulge passes the corners of the wider middle square: piecewise between the sections, smooth across the middle one.
        var (volume,shape)=await Build(Loft(Guided(Bulge),(0,Square(1)),(5,Square(2)),(10,Square(1))));
        using(shape)
        {
            Assert.InRange(Math.Abs(volume-40*43d/15),0,1e-7);Assert.Equal(10,shape.GetTopologySummary().UniqueCounts.FaceCount);
            Assert.InRange(Farthest(shape,AlongGuides(Bulge,32)),0,1e-7);
            output.WriteLine(FormattableString.Invariant($"three sections: volume error {volume-40*43d/15:G3}, guide {Farthest(shape,AlongGuides(Bulge,32)):G3} mm, angle across the middle {Kink(shape,5).Worst:G3} rad"));
            var (kink,pairs)=Kink(shape,5);Assert.True(pairs>=40);Assert.InRange(kink,0,1e-7);
        }
        // With tangents at the ends as well; the tangents act over the first and last piece (half of the loft by distance).
        var middle=Bernstein(Upright,.5).X/Root;
        var (tangent,shaped)=await Build(Loft(Guided(Upright,new(0,0,8),new(0,0,10)),(0,Square(1)),(5,Square(middle)),(10,Square(1))));
        using(shaped){Assert.InRange(Math.Abs(tangent-SquareVolume(Upright)),0,1e-7);Assert.InRange(Leaving(shaped,0,Vector3d.UnitZ).Worst,0,1e-9);}
        // One guide: the other corners go straight from section to section, so the middle section is only a common edge (G0).
        var (single,kinked)=await Build(Loft(new(){Guides=[Corner(2,Bezier(Bulge))]},(0,Square(1)),(5,Square(2)),(10,Square(1))));
        using(kinked)
        {
            double R(double s)=>Bernstein(Bulge,s).X;
            double expected=Integrate(v=>{double d=Root*(1+v);return 5*d*(d+R(v/2));},0,1)+Integrate(v=>{double d=Root*(2-v);return 5*d*(d+R(.5+v/2));},0,1);
            output.WriteLine(FormattableString.Invariant($"one guide: volume error {single-expected:G3}, angle across the middle {Kink(kinked,5).Worst:G3} rad"));
            Assert.InRange(Math.Abs(single-expected),0,1e-7);Assert.True(Kink(kinked,5).Worst>1e-3);
        }
    }

    [Fact]
    public async Task AGuideThatMissesAnInnerCornerIsRefused()
    {
        // This bulge passes 1.5·√2 from the axis at the middle, the corner of the middle square is 2·√2 away.
        var flat=new[]{new Point2d(Root,0),new(2*Root,5),new(Root,10)};
        Assert.Contains("misses the corner of section 2",await Refused(Loft(Guided(flat),(0,Square(1)),(5,Square(2)),(10,Square(1)))));
    }

    /// <summary>A ruled Bézier surface through the path c(u) (a parabola in z=0), whose rulings d(u) lean along the path: its normal turns about the path.</summary>
    private static readonly Vector3d[] Path3=[new(0,0,0),new(10,10,0),new(20,0,0)],Rulings=[new(0,0,5),new(4,0,5),new(0,-4,5)];
    private static SweepSupportSurface Ruled(Vector3d[]? rulings=null)=>new(2,1,[0,1],[3,3],[0,1],[2,2],3,[..Path3.Zip(rulings??Rulings).SelectMany(p=>new[]{p.First-p.Second,p.First+p.Second})]);
    private static SweepPath Parabola(double z=0)=>new([new(new(0,0),new(20,0)){BezierControl=new(10,10)}],RigidTransform3d.Translate(0,0,z));
    private static (Vector3d Point,Vector3d Tangent,Vector3d Ruling) OnParabola(double u)
    {
        double a=(1-u)*(1-u),b=2*u*(1-u),c=u*u;
        return(Path3[0]*a+Path3[1]*b+Path3[2]*c,((Path3[1]-Path3[0])*(1-u)+(Path3[2]-Path3[1])*u)*2,Rulings[0]*a+Rulings[1]*b+Rulings[2]*c);
    }
    private static double ParabolaLength=>Integrate(u=>OnParabola(u).Tangent.Length,0,1);
    /// <summary>The rotation whose X is a direction and whose Z is another at right angles to it.</summary>
    private static Quaterniond Frame(Vector3d x,Vector3d z)
    {
        var y=z.Cross(x);double trace=x.X+y.Y+z.Z;
        if(trace>0){double s=Math.Sqrt(trace+1)*2;return new Quaterniond((y.Z-z.Y)/s,(z.X-x.Z)/s,(x.Y-y.X)/s,s/4);}
        if(x.X>y.Y&&x.X>z.Z){double s=Math.Sqrt(1+x.X-y.Y-z.Z)*2;return new Quaterniond(s/4,(y.X+x.Y)/s,(z.X+x.Z)/s,(y.Z-z.Y)/s);}
        if(y.Y>z.Z){double s=Math.Sqrt(1+y.Y-x.X-z.Z)*2;return new Quaterniond((y.X+x.Y)/s,s/4,(z.Y+y.Z)/s,(z.X-x.Z)/s);}
        {double s=Math.Sqrt(1+z.Z-x.X-y.Y)*2;return new Quaterniond((z.X+x.Z)/s,(z.Y+y.Z)/s,s/4,(x.Y-y.X)/s);}
    }
    private static SweepRecipe OnRuled(SweepSupport? support)
    {
        var (p,t,d)=OnParabola(0);var z=t.Normalized();var x=t.Cross(d).Normalized();
        return new SweepRecipe(new(Square(1),new(p,Frame(x,z))),Parabola()){Options=support is null?null:new(){Support=support}};
    }

    [Fact]
    public async Task AFreeformSupportTurnsTheSectionWithItsNormal()
    {
        var support=SweepSupport.FromSurface(Ruled(),RigidTransform3d.Identity);
        var (volume,shape)=await Build(OnRuled(support));var (_,plain)=await Build(OnRuled(null));
        using(shape)using(plain)
        {
            // The section has its centre on the path and stays at right angles to it: the volume is its area times the path length.
            Assert.InRange(Math.Abs(volume-4*ParabolaLength),0,1e-6);
            // Its corners, carried along with the surface normal (computed here from the Bézier poles), lie on the result at every parameter.
            var corners=Enumerable.Range(0,41).SelectMany(i=>
            {
                var (p,t,d)=OnParabola(i/40d);var tangent=t.Normalized();var n=t.Cross(d).Normalized();var b=tangent.Cross(n);
                return new[]{(1,1),(1,-1),(-1,1),(-1,-1)}.Select(c=>p+n*c.Item1+b*c.Item2);
            }).ToArray();
            output.WriteLine(FormattableString.Invariant($"freeform support: volume error {volume-4*ParabolaLength:G3}, corners {Farthest(shape,corners):G3} mm, without support {Farthest(plain,corners):G3} mm"));
            Assert.InRange(Farthest(shape,corners),0,1e-6);
            // Without the support the section does not turn with the surface.
            Assert.True(Farthest(plain,corners)>1e-2);
        }
    }

    [Fact]
    public async Task AFreeformSupportThatThePathDoesNotFollowIsRefused()
    {
        Assert.Contains("leaves the support surface",await Refused(OnRuled(SweepSupport.FromSurface(Ruled(),RigidTransform3d.Translate(0,0,1e-6)))));
        // The ruling at the start is zero, so the surface has no normal there.
        Assert.Contains("normal is not defined",await Refused(OnRuled(SweepSupport.FromSurface(Ruled([Vector3d.Zero,Rulings[1],Rulings[2]]),RigidTransform3d.Identity))));
        Assert.Throws<CadValidationException>(()=>new SweepSupport(SweepSupportKind.Freeform,RigidTransform3d.Identity,1){Surface=Ruled()}.Validate());
        Assert.Throws<CadValidationException>(()=>new SweepSupport(SweepSupportKind.Freeform,RigidTransform3d.Identity,0).Validate());
        Assert.Throws<CadValidationException>(()=>(Ruled() with{UCount=2}).Validate());
        Assert.Throws<CadValidationException>(()=>(Ruled() with{UMultiplicities=[3,2]}).Validate());
        Assert.Throws<CadValidationException>(()=>new SweepSupport(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20){Surface=Ruled()}.Validate());
    }

    private static Point2d OnCircle(double degrees)=>new(20*Math.Cos(degrees*Math.PI/180),20*Math.Sin(degrees*Math.PI/180));
    private static SweepRecipe Around(double from,double to,SweepSupport support)
    {
        var path=new SweepPath([new(OnCircle(from),OnCircle(to),OnCircle((from+to)/2))],RigidTransform3d.Translate(0,0,10));
        double a=from*Math.PI/180;var radial=new Vector3d(Math.Cos(a),Math.Sin(a),0);var tangent=new Vector3d(-Math.Sin(a),Math.Cos(a),0);
        return new SweepRecipe(new(Square(1),new(radial*20+new Vector3d(0,0,10),Frame(radial,tangent))),path){Options=new(){Support=support}};
    }

    [Fact]
    public async Task CopiedFacesOfABodyAreSupports()
    {
        var assets=new MemoryAssetStore();using var cylinder=await Kernel.EvaluateAsync(new CylinderRecipe(20,40,RigidTransform3d.Identity),assets);
        var faces=await Kernel.ReadSupportFacesAsync(cylinder.Geometry,assets);Assert.Equal(3,faces.Count);
        var side=faces.Single(f=>f.Kind.Contains("Cylind",StringComparison.Ordinal));var copied=SweepSupport.FromSurface(side.Surface,RigidTransform3d.Identity);
        // A quarter around the copied cylinder: the same as on the analytic one (Pappus).
        var (volume,shape)=await Build(Around(30,120,copied));shape.Dispose();
        output.WriteLine(FormattableString.Invariant($"copied cylinder: volume error {volume-40*Math.PI:G3}"));
        Assert.InRange(Math.Abs(volume-40*Math.PI),0,1e-6);
        var (analytic,other)=await Build(Around(30,120,new(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20)));other.Dispose();Assert.InRange(Math.Abs(analytic-volume),0,1e-6);
        // The copy has its seam where the face had it; a path across it is refused.
        Assert.Contains("seam",await Refused(Around(-60,240,copied)));
        // The side of an extruded Bézier region is a surface of extrusion; a parabola halfway up lies on it.
        var region=new SketchProfile([]){BoundaryCurves=[new(new(0,0),new(20,0)){BezierControl=new(10,10)},new(new(20,0),new(10,-5)),new(new(10,-5),new(0,0))]};
        using var extruded=await Kernel.EvaluateAsync(new ExtrudeRecipe(region,10,RigidTransform3d.Identity),assets);
        var wall=(await Kernel.ReadSupportFacesAsync(extruded.Geometry,assets)).Single(f=>f.Kind.Contains("Extrusion",StringComparison.Ordinal)&&(f.Surface.UDegree==2||f.Surface.VDegree==2));
        var (p,t,_)=OnParabola(0);var start=t.Normalized();var normal=start.Cross(Vector3d.UnitZ);
        var sweep=new SweepRecipe(new(Square(.5),new(p+new Vector3d(0,0,5),Frame(normal,start))),Parabola(5)){Options=new(){Support=SweepSupport.FromSurface(wall.Surface,RigidTransform3d.Identity)}};
        var (length,swept)=await Build(sweep);swept.Dispose();output.WriteLine(FormattableString.Invariant($"copied extrusion ({wall.Kind}): volume error {length-ParabolaLength:G3}"));Assert.InRange(Math.Abs(length-ParabolaLength),0,1e-6);
    }

    [Fact]
    public async Task TheCombinationsAreSavedWithTheirOwnDeclaration()
    {
        using var files=new TestFiles();var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Combined"),assets,Kernel,new InlineSessionDispatcher());
        var recipes=new GeometryRecipe[]{Loft(Guided(Upright,new(0,0,5),new(0,0,20)),(0,Square(1)),(10,Square(1))),Loft(Guided(Bulge),(0,Square(1)),(5,Square(2)),(10,Square(1))),
            OnRuled(SweepSupport.FromSurface(Ruled(),RigidTransform3d.Identity))};
        for(int i=0;i<recipes.Length;i++)await session.ExecuteAsync(new AddBodyCommand(recipes[i],"C"+i));
        var path=files.PathFor("combined.cadoryx");await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal("0.7.23",manifest.ApplicationVersion);Assert.Contains("cadoryx.guided-surfaces.2",manifest.RequiredCapabilities);Assert.Contains("cadoryx.guided-surfaces.1",manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,assets))
        {
            var features=loaded.Snapshot.Features.Values.ToArray();
            Assert.Equal(((LoftRecipe)recipes[0]).Options,((LoftRecipe)features.Single(f=>f.Name=="C0").Recipe).Options);
            Assert.Equal(((LoftRecipe)recipes[1]).Options,((LoftRecipe)features.Single(f=>f.Name=="C1").Recipe).Options);
            Assert.True(((SweepRecipe)recipes[2]).Options!.SameAs(((SweepRecipe)features.Single(f=>f.Name=="C2").Recipe).Options));
            Assert.Equal(4*ParabolaLength,features.Single(f=>f.Name=="C2").Result.VolumeMm3,6);
        }
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.guided-surfaces.2")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,assets));
        // The recipe text that modeling reports hash is unchanged for an analytic support: the empty surface is not written.
        GeometryRecipe analytic=Around(30,120,new(SweepSupportKind.Cylinder,RigidTransform3d.Identity,20));var text=System.Text.Json.JsonSerializer.Serialize(analytic,GuidedModelingReport.JsonOptions);
        Assert.Contains("\"support\"",text);Assert.DoesNotContain("\"surface\"",text);
        // Undo takes the sweep away again.
        await session.UndoAsync();Assert.Equal(2,session.Snapshot.Features.Count);
        // What older versions could already write still goes out as 0.7.22 without the new declaration, and is refused with it.
        await session.UndoAsync();await session.UndoAsync();Assert.Empty(session.Snapshot.Features);
        await session.ExecuteAsync(new AddBodyCommand(Loft(new(){Guides=[Corner(0,Bezier(Bulge))]},(0,Square(1)),(10,Square(1))),"Old"));
        var plain=files.PathFor("plain.cadoryx");await session.SaveAsync(storage,plain);
        Assert.Equal("0.7.22",CadoryxArchive.Manifest(plain).ApplicationVersion);Assert.DoesNotContain("cadoryx.guided-surfaces.2",CadoryxArchive.Manifest(plain).RequiredCapabilities);
        using(var reopened=await storage.LoadAsync(plain,assets))Assert.Single(reopened.Snapshot.Features);
        CadoryxArchive.RewriteManifest(plain,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add("cadoryx.guided-surfaces.2")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(plain,assets));
    }

    [Fact]
    public async Task TheEditorCombinesGuidesWithTangentsAndCopiesASupportFace()
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());var solver=new ManagedSketchConstraintSolver();
        async Task<CadSketch> Store(string name,RigidTransform3d plane,Action<SketchDraft> draw)
        {
            var d=new SketchDraft(CadSketch.Create(part,name,plane));draw(d);await session.ExecuteAsync(new UpsertSketchCommand(d.Value,solver));return session.Snapshot.Sketches[d.Value.Id];
        }
        var first=await Store("First",RigidTransform3d.Identity,d=>d.AddRectangle(new(-1,-1),new(1,1)));var last=await Store("Last",RigidTransform3d.Translate(0,0,10),d=>d.AddRectangle(new(-1,-1),new(1,1)));
        var rail=await Store("Rail",Corner(0,Bezier(Bulge)).Placement,d=>d.AddBezier(new(Root,0),new(2*Root,5),new(Root,10)));
        double a=30*Math.PI/180;var radial=new Vector3d(Math.Cos(a),Math.Sin(a),0);var along=new Vector3d(-Math.Sin(a),Math.Cos(a),0);
        var section=await Store("Section",new(radial*20+new Vector3d(0,0,10),Frame(radial,along)),d=>d.AddRectangle(new(-1,-1),new(1,1)));
        var path=await Store("Path",RigidTransform3d.Translate(0,0,10),d=>d.AddArc(OnCircle(30),OnCircle(75),OnCircle(120)));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(20,40,RigidTransform3d.Identity),"Drum",part));
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            FeatureId loft,sweep;
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft))
            {
                foreach(var sketch in new[]{first,last}){editor.SelectedAssignmentProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==sketch.Id);editor.AddStationCommand.Execute(null);editor.AssignProfileCommand.Execute(null);}
                editor.SelectedLoftGuideSketch=editor.PathSketches.Single(p=>p.Value==rail.Id);editor.AddLoftGuideCommand.Execute(null);
                // The guide leaves its corner along (−2, −2, 10) and arrives along (2, 2, 10).
                editor.HasStartTangent=editor.HasEndTangent=true;editor.StartTangent.X=editor.StartTangent.Y=-2;editor.EndTangent.X=editor.EndTangent.Y=2;editor.StartTangent.Z=editor.EndTangent.Z=10;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
                loft=session.Snapshot.Features.Values.Single(f=>f.Recipe is LoftRecipe).Id;
            }
            var options=((LoftRecipe)session.Snapshot.Features[loft].Recipe).Options!;Assert.Single(options.Guides);Assert.Equal(new Vector3d(-2,-2,10),options.StartTangent);
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft,loft))
            {
                // A tangent that the guide does not leave along is refused with the reason.
                editor.StartTangent.X=0;await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);Assert.Contains("contradict",editor.Status);
            }
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Sweep))
            {
                editor.SelectedSweepProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==section.Id);editor.SelectedPathSketch=editor.PathSketches.Single(p=>p.Value==path.Id);
                editor.SelectedAvailableEdge=editor.AvailableEdges.Single();editor.AddEdgeCommand.Execute(null);
                editor.SupportKind=SweepSupportKind.Freeform;await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);
                editor.SelectedSupportBody=editor.SupportBodies.Single(b=>b.Label.EndsWith("Drum",StringComparison.Ordinal));await editor.ReadSupportFacesCommand.ExecuteAsync(null);
                Assert.Equal(3,editor.SupportFaces.Count);editor.SelectedSupportFace=editor.SupportFaces.Single(f=>f.Label.Contains("Cylind",StringComparison.Ordinal));
                Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);Assert.NotEqual("",editor.SupportSurfaceLabel);
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
                sweep=session.Snapshot.Features.Values.Single(f=>f.Recipe is SweepRecipe).Id;
            }
            Assert.Equal(40*Math.PI,session.Snapshot.Features[sweep].Result.VolumeMm3,6);
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Sweep,sweep))
            {
                Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);
                Assert.True(((SweepRecipe)session.Snapshot.Features[sweep].Recipe).Options!.SameAs(((SweepRecipe)editor.BuildRecipe()).Options));
            }
            await session.UndoAsync();Assert.DoesNotContain(session.Snapshot.Features.Values,f=>f.Recipe is SweepRecipe);
        }
        finally{document.Detach();}
    }
}
