using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using OCCT;
using Xunit;

namespace Cadoryx.Tests.Surfaces;

/// <summary>
/// Extrusions that start or stop at cones, tori, surfaces of revolution and extrusion, offset surfaces, rational B-splines and the far side of
/// freeform surfaces. Every
/// volume is compared with a value worked out by hand: closed forms over an annulus (Pappus) or a square ring, and for the lying cone a closed form
/// across the axis integrated by Simpson's rule along it.
/// </summary>
public sealed class GeneralSpanTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private const double A1=1.5,A2=4;
    private static SketchProfile Annulus=>new([],new(new(5,5),A2),[new(new(5,5),A1)]);
    private static readonly double AnnulusArea=Math.PI*(A2*A2-A1*A1);

    private static TopoDS_Shape Plane(double z)
    {
        using var polygon=new BRepBuilderAPI_MakePolygon();foreach(var (x,y) in new[]{(-2d,-2d),(12d,-2d),(12d,12d),(-2d,12d)}){using var p=new gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    /// <summary>A cone around a line along Y through (5, ·, 10) whose radius is 3 at y = −10 and grows by tan 4° per millimetre.</summary>
    private static TopoDS_Shape LyingCone()
    {
        using var at=new gp_Pnt(5,-10,10);using var along=new gp_Dir(0,1,0);using var axes=new gp_Ax3(at,along);using var cone=new gp_Cone(axes,ConeAngle,3);
        using var maker=new BRepBuilderAPI_MakeFace(cone,0,2*Math.PI,0,30/Math.Cos(ConeAngle));return maker.Face();
    }
    private static readonly double ConeAngle=4*Math.PI/180;
    private static double ConeRadius(double y)=>3+(y+10)*Math.Tan(ConeAngle);
    /// <summary>A cone with its apex at (5, 5, 2) opening along Z with a half angle of 30°, from radius 0.5 to radius <paramref name="outer"/>.</summary>
    private static TopoDS_Shape Funnel(double outer=5)
    {
        using var at=new gp_Pnt(5,5,2);using var up=new gp_Dir(0,0,1);using var axes=new gp_Ax3(at,up);using var cone=new gp_Cone(axes,Math.PI/6,0);
        using var maker=new BRepBuilderAPI_MakeFace(cone,0,2*Math.PI,1,2*outer);return maker.Face();
    }
    private static TopoDS_Shape FlatTorus(double z,double minor=1.5)
    {
        using var at=new gp_Pnt(5,5,z);using var up=new gp_Dir(0,0,1);using var axes=new gp_Ax3(at,up);using var torus=new gp_Torus(axes,2.75,minor);using var maker=new BRepBuilderAPI_MakeFace(torus);return maker.Face();
    }
    private static TopoDS_Shape StandingTorus()
    {
        using var at=new gp_Pnt(5,5,10);using var along=new gp_Dir(0,1,0);using var axes=new gp_Ax3(at,along);using var torus=new gp_Torus(axes,3,2.5);using var maker=new BRepBuilderAPI_MakeFace(torus);return maker.Face();
    }
    private static TopoDS_Shape Edge(params ModelPoint[] poles)=>FreeformAuthoring.CreateCurve(FreeformCurveDefinition.Bezier(poles));
    private static TopoDS_Shape Spline(params ModelPoint[] poles)=>FreeformAuthoring.CreateCurve(FreeformCurveDefinition.BSpline(poles,[0,1],[poles.Length,poles.Length],poles.Length-1));
    /// <summary>The paraboloid z = 4 + 0.2 ρ² around (5, 5) from ρ = 0.5 to 5, revolved from a quadratic Bézier meridian.</summary>
    private static TopoDS_Shape Paraboloid()
    {
        using var edge=Edge(new(5.5,5,4+.2*.25),new(5+2.75,5,4+.2*.5*5),new(10,5,4+.2*25));
        using var at=new gp_Pnt(5,5,0);using var up=new gp_Dir(0,0,1);using var axis=new gp_Ax1(at,up);using var maker=new BRepPrimAPI_MakeRevol(edge,axis,2*Math.PI,false);return Single(maker.Shape());
    }
    /// <summary>The quadratic Bézier x = x0 + 8 ((z − 10) / 6)² in the plane y = −10: met twice by lines along Z where x &gt; x0.</summary>
    private static ModelPoint[] Trough(double x0,double y)=>[new(x0+8,y,4),new(x0-8,y,10),new(x0+8,y,16)];
    private static TopoDS_Shape Swept(TopoDS_Shape edge)
    {
        using(edge){using var by=new gp_Vec(0,30,0);using var maker=new BRepPrimAPI_MakePrism(edge,by,false,false);return Single(maker.Shape());}
    }
    private static TopoDS_Shape TroughExtrusion(double x0=1)=>Swept(Spline(Trough(x0,-10)));
    private static TopoDS_Shape TroughBezier()
    {
        var low=Trough(1,-10);var high=Trough(1,20);
        return FreeformAuthoring.CreateSurfaceFace(FreeformSurfaceDefinition.Bezier(3,2,[low[0],high[0],low[1],high[1],low[2],high[2]]));
    }
    /// <summary>A cubic in the plane y = −10 that goes up and to the right, turns back and goes on: three lines along Z over the middle meet it three times.</summary>
    private static TopoDS_Shape Fold()=>Swept(Spline(new(0,-10,4),new(12,-10,6),new(-2,-10,8),new(10,-10,10)));
    /// <summary>A fold like the one above as a polynomial Bézier surface of degree 3 × 1; the larger <paramref name="over"/>, the deeper the fold around x = 5.</summary>
    private static TopoDS_Shape FoldBezier(double over=2)
    {
        var x=new[]{0d,10+over,-over,10};var z=new[]{4d,6,8,10};
        return FreeformAuthoring.CreateSurfaceFace(FreeformSurfaceDefinition.Bezier(4,2,Enumerable.Range(0,4).SelectMany(i=>new ModelPoint[]{new(x[i],-10,z[i]),new(x[i],20,z[i])})));
    }
    /// <summary>A round plane of radius 9 around (5, 5, z): a plane with a curved edge, which sends the pair to the analytic path.</summary>
    private static TopoDS_Shape Disc(double z)
    {
        using var at=new gp_Pnt(5,5,z);using var up=new gp_Dir(0,0,1);using var axes=new gp_Ax2(at,up);using var circle=new gp_Circ(axes,9);
        using var edge=new BRepBuilderAPI_MakeEdge(circle);using var wire=new BRepBuilderAPI_MakeWire(edge.Edge());using var maker=new BRepBuilderAPI_MakeFace(wire.Wire(),true);return maker.Face();
    }
    /// <summary>The rational quadratic B-spline circle of radius 4 around (5, ·, 10) in the XZ plane, swept along Y as a degree 2 × 1 NURBS.</summary>
    private static FreeformSurfaceDefinition Nurbs(SurfaceParameterBounds? bounds=null)
    {
        double r=4,w=Math.Sqrt(.5);var ring=new (double X,double Z,double W)[]{(r,0,1),(r,r,w),(0,r,1),(-r,r,w),(-r,0,1),(-r,-r,w),(0,-r,1),(r,-r,w),(r,0,1)};
        var poles=ring.SelectMany(p=>new ModelPoint[]{new(5+p.X,-10,10+p.Z),new(5+p.X,20,10+p.Z)}).ToArray();var weights=ring.SelectMany(p=>new[]{p.W,p.W}).ToArray();
        return FreeformSurfaceDefinition.BSpline(9,2,poles,[0,1,2,3,4],[3,2,2,2,3],[0,1],[2,2],2,1,weights:weights,bounds:bounds);
    }
    private static TopoDS_Shape NurbsFace()=>FreeformAuthoring.CreateSurfaceFace(Nurbs());
    /// <summary>
    /// The NURBS cylinder from 45° to 315° (open on the side of x = 9, outside the profile) offset by 0.5 along its normal by OCCT's simple offset; the
    /// radius it gets is read back from the face.
    /// </summary>
    private static TopoDS_Shape Offset(out double radius)
    {
        using var basis=FreeformAuthoring.CreateSurfaceFace(Nurbs(new(.5,3.5,0,1)));using var maker=new BRepOffsetAPI_MakeOffsetShape();maker.PerformBySimple(basis,.5);
        var result=Single(maker.Shape());
        using var made=TopoDSFunctions.Face(result);using var adaptor=Handle_BRepAdaptor_Surface.Create(made,false);using var p=adaptor.Value(1,.5);
        radius=Math.Sqrt((p.X()-5)*(p.X()-5)+(p.Z()-10)*(p.Z()-10));return result;
    }
    private static TopoDS_Shape Single(TopoDS_Shape shape)
    {
        using(shape){var faces=shape.GetFaces();try{Assert.Single(faces);return faces[0].Clone();}finally{foreach(var f in faces)f.Dispose();}}
    }

    // Closed forms.
    /// <summary>∫ ρ √(r² − (ρ − R)²) dρ, in t = ρ − R.</summary>
    private static double TorusMoment(double R,double r,double low,double high)
    {
        double F(double t)=>-Math.Pow(r*r-t*t,1.5)/3+R/2*(t*Math.Sqrt(r*r-t*t)+r*r*Math.Asin(t/r));
        return 2*Math.PI*(F(high-R)-F(low-R));
    }
    /// <summary>∫ √(r² − u²) du.</summary>
    private static double Chord(double r,double low,double high){double G(double u)=>(u*Math.Sqrt(r*r-u*u)+r*r*Math.Asin(u/r))/2;return G(high)-G(low);}
    /// <summary>The integral over the square ring 3..7 less 4..6 of a height that depends on x only, from its antiderivative.</summary>
    private static double RingOfX(Func<double,double,double> integral)=>4*integral(3,7)-2*integral(4,6);
    private static double TroughDepth(double low,double high)=>6*(2.0/3)*(Math.Pow(high-1,1.5)-Math.Pow(low-1,1.5))/Math.Sqrt(8);
    private static double Simpson(Func<double,double> f,double a,double b)
    {const int n=2000;double h=(b-a)/n,s=f(a)+f(b);for(int i=1;i<n;i++)s+=f(a+i*h)*(i%2==1?4:2);return s*h/3;}
    /// <summary>The integral over the square ring of the half chord of the lying cone: closed form across, Simpson along the axis on four rectangles.</summary>
    private static double ConeRing()
    {
        double Rectangle(double x1,double x2,double y1,double y2)=>Simpson(y=>Chord(ConeRadius(y),x1-5,x2-5),y1,y2);
        return Rectangle(3,7,3,4)+Rectangle(3,7,6,7)+Rectangle(3,4,4,6)+Rectangle(6,7,4,6);
    }
    private const double SquareRing=12;

    public static TheoryData<string,bool> Cases
    {
        get
        {
            var data=new TheoryData<string,bool>();
            foreach(var name in new[]{"cone","cone-far","cone-until","through-cone","funnel","torus","torus-far","through-torus","torus-until","paraboloid","trough","trough-far",
                "through-trough","bezier-far","through-bezier","nurbs","nurbs-arc","nurbs-far","through-nurbs","offset","offset-far"})
            foreach(var rotated in new[]{false,true})data.Add(name,rotated);
            return data;
        }
    }

    [Theory,MemberData(nameof(Cases))]
    public async Task TheMaterialHasItsClosedFormVolume(string name,bool rotated)
    {
        var frame=rotated?new RigidTransform3d(new(17,-9,3),Quaterniond.FromEulerDegrees(18,27,-35)):RigidTransform3d.Identity;var near=ExtrusionSurfaceBranch.Near;var far=ExtrusionSurfaceBranch.Far;
        double offsetRadius=0;
        double torus=TorusMoment(2.75,1.5,A1,A2),cone=ConeRing(),trough=RingOfX(TroughDepth),nurbs=RingOfX((a,b)=>Chord(4,a-5,b-5));
        var (from,until,start,stop,profile,volume,kind)=name switch
        {
            "cone"=>(LyingCone(),Plane(20),near,near,(SketchProfile?)null,SquareRing*10+cone,GeomAbs_SurfaceType.GeomAbs_Cone),
            "cone-far"=>(LyingCone(),Plane(20),far,near,null,SquareRing*10-cone,GeomAbs_SurfaceType.GeomAbs_Cone),
            "cone-until"=>(Plane(2),LyingCone(),near,near,null,SquareRing*8-cone,GeomAbs_SurfaceType.GeomAbs_Cone),
            "through-cone"=>(LyingCone(),Plane(0),near,far,null,2*cone,GeomAbs_SurfaceType.GeomAbs_Cone),
            // z = 2 + √3 ρ over the annulus.
            "funnel"=>(Funnel(),Plane(20),near,near,Annulus,18*AnnulusArea-2*Math.PI*Math.Sqrt(3)*(A2*A2*A2-A1*A1*A1)/3,GeomAbs_SurfaceType.GeomAbs_Cone),
            "torus"=>(FlatTorus(10),Plane(20),near,near,Annulus,10*AnnulusArea+torus,GeomAbs_SurfaceType.GeomAbs_Torus),
            "torus-far"=>(FlatTorus(10),Plane(20),far,near,Annulus,10*AnnulusArea-torus,GeomAbs_SurfaceType.GeomAbs_Torus),
            "through-torus"=>(FlatTorus(10),Plane(0),near,far,Annulus,2*torus,GeomAbs_SurfaceType.GeomAbs_Torus),
            "torus-until"=>(Plane(2),FlatTorus(10),near,near,Annulus,8*AnnulusArea-torus,GeomAbs_SurfaceType.GeomAbs_Torus),
            // z = 4 + 0.2 ρ² over the annulus.
            "paraboloid"=>(Paraboloid(),Plane(20),near,near,Annulus,16*AnnulusArea-Math.PI*.2*(Math.Pow(A2,4)-Math.Pow(A1,4))/2,GeomAbs_SurfaceType.GeomAbs_SurfaceOfRevolution),
            "trough"=>(TroughExtrusion(),Plane(20),near,near,null,SquareRing*10+trough,GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion),
            "trough-far"=>(TroughExtrusion(),Plane(20),far,near,null,SquareRing*10-trough,GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion),
            "through-trough"=>(TroughExtrusion(),Plane(0),near,far,null,2*trough,GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion),
            "bezier-far"=>(TroughBezier(),Plane(20),far,near,null,SquareRing*10-trough,GeomAbs_SurfaceType.GeomAbs_BezierSurface),
            "through-bezier"=>(TroughBezier(),Plane(0),near,far,null,2*trough,GeomAbs_SurfaceType.GeomAbs_BezierSurface),
            "nurbs"=>(NurbsFace(),Plane(20),near,near,null,SquareRing*10+nurbs,GeomAbs_SurfaceType.GeomAbs_BSplineSurface),
            "nurbs-arc"=>(FreeformAuthoring.CreateSurfaceFace(Nurbs(new(2.5,3.5,0,1))),Plane(20),near,near,null,SquareRing*10+nurbs,GeomAbs_SurfaceType.GeomAbs_BSplineSurface),
            "nurbs-far"=>(NurbsFace(),Plane(20),far,near,null,SquareRing*10-nurbs,GeomAbs_SurfaceType.GeomAbs_BSplineSurface),
            "through-nurbs"=>(NurbsFace(),Plane(0),near,far,null,2*nurbs,GeomAbs_SurfaceType.GeomAbs_BSplineSurface),
            "offset"=>(Offset(out offsetRadius),Plane(20),near,near,null,double.NaN,GeomAbs_SurfaceType.GeomAbs_OffsetSurface),
            _=>(Offset(out offsetRadius),Plane(20),far,near,null,double.NaN,GeomAbs_SurfaceType.GeomAbs_OffsetSurface)
        };
        if(name.StartsWith("offset"))
        {
            Assert.InRange(Math.Abs(offsetRadius-3.5),0,1e-12);double chord=RingOfX((a,b)=>Chord(offsetRadius,a-5,b-5));
            volume=SquareRing*10+(start==near?chord:-chord);
        }
        bool same=name.StartsWith("through");
        var (session,recipe,target)=await AnalyticSpanTests.Setup(from,until,frame,ExtrusionOperation.NewBody,start,stop,same,profile);
        await using var _=session;await AnalyticSpanTests.Add(session,recipe,target);
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Span");
        Assert.InRange(Math.Abs(feature.Result.VolumeMm3-volume),0,2e-6);
        await Kernel.ConfirmFiniteSurfaceExtrusionAsync(recipe,feature.Result,session.Assets);
        // The cap keeps the surface it was chosen on.
        using(var shape=OcctGeometryBridge.ReadShape(feature.Result,session.Assets))
        {
            var faces=shape.GetFaces();var types=faces.Select(f=>f.GetFaceSurfaceSnapshot().SurfaceType).ToArray();foreach(var f in faces)f.Dispose();
            Assert.Contains(kind,types);
        }
        if(rotated)return;
        using var files=new TestFiles();string path=files.PathFor("general-span.cadoryx");var storage=new CadDocumentStorage(surfaceExtrusionResolver:Kernel);await session.SaveAsync(storage,path);
        using var loaded=await storage.LoadAsync(path,session.Assets);
        var reloaded=loaded.Snapshot.Features[feature.Id];Assert.Equal(recipe.Options,Assert.IsType<ExtrudeRecipe>(reloaded.Recipe).Options);
        await using var reopened=new CadDocumentSession(loaded.Snapshot,session.Assets,Kernel,new InlineSessionDispatcher());
        await reopened.ExecuteAsync(new RecomputeCommand(feature.Id,reloaded.Recipe));
        Assert.InRange(Math.Abs(reopened.Snapshot.Features[feature.Id].Result.VolumeMm3-volume),0,2e-6);
    }

    [Theory][InlineData(ExtrusionOperation.Fuse)][InlineData(ExtrusionOperation.Cut)]
    public async Task ATorusBoundsAFuseOrACut(ExtrusionOperation operation)
    {
        // The lower half of the torus around z = 3 lies between 1.5 and 3 inside the box, which is 5 high.
        var (session,recipe,target)=await AnalyticSpanTests.Setup(FlatTorus(3),Plane(8),RigidTransform3d.Identity,operation,profile:Annulus);await using var _=session;
        var before=session.Snapshot;await AnalyticSpanTests.Add(session,recipe,target);var after=session.Snapshot;
        double expected=operation==ExtrusionOperation.Fuse?500+3*AnnulusArea:500-(2*AnnulusArea+TorusMoment(2.75,1.5,A1,A2));
        Assert.InRange(Math.Abs(after.Features.Values.Single(f=>f.Name=="Span").Result.VolumeMm3-expected),0,2e-6);
        await session.UndoAsync();Assert.Same(before,session.Snapshot);await session.RedoAsync();Assert.Same(after,session.Snapshot);
    }

    [Fact]
    public async Task WhatIsNotMetOnceOrTwiceOverTheWholeProfileIsRefused()
    {
        async Task<string> Refused(TopoDS_Shape from,TopoDS_Shape until,ExtrusionSurfaceBranch start=ExtrusionSurfaceBranch.Near,ExtrusionSurfaceBranch stop=ExtrusionSurfaceBranch.Near,
            SketchProfile? profile=null,bool same=false)
        {
            var (session,recipe,target)=await AnalyticSpanTests.Setup(from,until,RigidTransform3d.Identity,ExtrusionOperation.NewBody,start,stop,same,profile);await using var _=session;
            var before=session.Snapshot;int assets=((MemoryAssetStore)session.Assets).Count;
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>AnalyticSpanTests.Add(session,recipe,target));
            Assert.Same(before,session.Snapshot);Assert.Equal(assets,((MemoryAssetStore)session.Assets).Count);return error.Message;
        }
        var far=ExtrusionSurfaceBranch.Far;
        // Met once: there is no far side.
        Assert.Contains("near branch",await Refused(Funnel(),Plane(20),far,profile:Annulus));
        // Too small, or the silhouette (where the direction is tangent) lies over the profile.
        Assert.Contains("whole material profile",await Refused(Funnel(3),Plane(20),profile:Annulus));
        Assert.Contains("whole material profile",await Refused(FlatTorus(10,1),Plane(20),profile:Annulus));
        Assert.Contains("whole material profile",await Refused(TroughExtrusion(4),Plane(20)));
        Assert.Contains("whole material profile",await Refused(TroughExtrusion(4),Plane(20),far));
        // Met more than twice, or folding back.
        Assert.Contains("more than twice",await Refused(StandingTorus(),Plane(30)));
        var fold=await Refused(Fold(),Plane(20));Assert.True(fold.Contains("more than once")||fold.Contains("folds back"),fold);
        // The wrong order, crossing, and behind the profile.
        Assert.Contains("in front of the Until",await Refused(FlatTorus(10),Plane(0),far,ExtrusionSurfaceBranch.Near,Annulus,same:true));
        Assert.Contains("in front of the Until",await Refused(FlatTorus(10),Plane(9),ExtrusionSurfaceBranch.Near,ExtrusionSurfaceBranch.Near,Annulus));
        await Refused(FlatTorus(-10),Plane(20),profile:Annulus);
        // OCCT cannot check a surface of extrusion of a Bézier curve for self-interference (the check aborts); it is refused, not assumed clear.
        Assert.Contains("could not complete the self-interference check",await Refused(Swept(Edge(Trough(1,-10))),Plane(20)));
    }

    [Theory][InlineData(.3,false)][InlineData(.6,false)][InlineData(1d,false)][InlineData(2d,false)][InlineData(.3,true)][InlineData(.6,true)][InlineData(1d,true)][InlineData(2d,true)]
    public async Task AFoldOfAPolynomialFreeformOnTheAnalyticPathIsRefusedAsAFold(double over,bool until)
    {
        // A polynomial Bézier near side (From or Until) with a curved-edge plane takes the existing analytic path: the face as it lies in the column. Its
        // fold layers are closer than the √area = 3.46 mm prism whose self-interference check was the only fold guard there. Before the one-piece check was
        // added these were refused only by accident (the volume difference identity or a failed Boolean), never as a fold; now they are refused as folds.
        var (session,recipe,target)=await AnalyticSpanTests.Setup(until?Disc(2):FoldBezier(over),until?FoldBezier(over):Disc(14),RigidTransform3d.Identity,ExtrusionOperation.NewBody);await using var _=session;
        var before=session.Snapshot;var error=await Assert.ThrowsAnyAsync<Exception>(()=>AnalyticSpanTests.Add(session,recipe,target));
        Assert.Contains("folds back",error.Message);Assert.Same(before,session.Snapshot);
    }
}
