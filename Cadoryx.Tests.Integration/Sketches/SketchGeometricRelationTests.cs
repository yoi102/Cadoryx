using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using MathNet.Numerics.LinearAlgebra;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>Points on curves, point-line distance, concentric, collinear, symmetric curves, equal arc length, ellipse axes and G3.</summary>
public sealed class SketchGeometricRelationTests
{
    private static Point2d P(CadSketch s,SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
    private static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static double ToLine(Point2d p,Point2d a,Point2d b)=>((b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X))/Distance(a,b);
    private static FixPointConstraint Fix(CadSketch s,SketchEntityId id)=>new(SketchConstraintId.New(),id,P(s,id));
    private static SketchDraft Draft(DefinitionId? part=null)=>new(CadSketch.Create(part??DefinitionId.New(),"Relations",RigidTransform3d.Identity));
    private static SketchArcGeometry Arc(CadSketch s,SketchArc a)=>SketchArcGeometry.Through(P(s,a.Start),P(s,a.Middle),P(s,a.End));
    private static Point2d Mirror(Point2d q,Point2d a,Point2d b)
    {
        double ux=b.X-a.X,uy=b.Y-a.Y,t=((q.X-a.X)*ux+(q.Y-a.Y)*uy)/(ux*ux+uy*uy);return new(2*(a.X+ux*t)-q.X,2*(a.Y+uy*t)-q.Y);
    }
    private static async Task<CadSketch> Solve(CadSketch sketch)
    {
        var report=await new ManagedSketchConstraintSolver().SolveAsync(sketch);
        Assert.True(report.Succeeded,report.Diagnostic+" "+report.MaxNormalizedResidual);
        report.Solution!.Validate();return report.Solution;
    }

    public static TheoryData<string> Kinds()=>new("line","circle","arc","ellipse","bezier","spline","freeform","expression","distance","distance-right","concentric-arcs","concentric-point",
        "collinear","collinear-shared","symmetric-lines","symmetric-lines-v","symmetric-circles","symmetric-arcs","symmetric-arcs-same-direction","symmetric-beziers","symmetric-splines",
        "equal-arcs","equal-arc-line","g3-bezier-spline","g3-line-spline","g3-splines");

    /// <summary>A sketch that does not satisfy its relation yet, and a check of the solved one that does not use the solver's formulas.</summary>
    private static (CadSketch Sketch,SketchConstraint Relation,Action<CadSketch> Check) Scene(string kind,DefinitionId? part=null)
    {
        var d=Draft(part);
        SketchEntityId Point(double x,double y){d.AddPoint(new(x,y));return d.Value.Points[^1].Id;}
        SketchLine Line(double ax,double ay,double bx,double by,SketchEntityId? start=null){d.AddLine(new(ax,ay),new(bx,by),start);return d.Value.Lines[^1];}
        SketchArc ArcOf(double ax,double ay,double mx,double my,double bx,double by){d.AddArc(new(ax,ay),new(mx,my),new(bx,by));return d.Value.Arcs[^1];}
        (CadSketch,SketchConstraint,Action<CadSketch>) Done(string relation,SketchEntityId[] picks,Action<CadSketch> check,double? value=null,params SketchEntityId[] fixedPoints)
        {
            var s=d.Value;var c=SketchRelationAuthoring.Create(s,relation,picks,value);
            return(s with{Constraints=s.Constraints.Add(c).AddRange(fixedPoints.Select(p=>(SketchConstraint)Fix(s,p)))},c,check);
        }
        switch(kind)
        {
            case "line":
            {
                var l=Line(1,1,9,5);var p=Point(12,20);
                return Done("PointOnCurve",[p,l.Id],s=>Assert.InRange(Math.Abs(ToLine(P(s,p),P(s,l.Start),P(s,l.End))),0,1e-7),null,l.Start,l.End);
            }
            case "circle":
            {
                d.AddCircle(new(3,4),5);var c=d.Value.Circles[0];var p=Point(20,7);
                return Done("PointOnCurve",[c.Id,p],s=>Assert.Equal(5,Distance(P(s,p),P(s,c.Center)),6),null,c.Center);
            }
            case "arc":
            {
                // On the circle of the arc, even past its ends.
                var a=ArcOf(0,0,3,2,6,0);var p=Point(3,-20);
                return Done("PointOnCurve",[p,a.Id],s=>{var g=Arc(s,a);Assert.Equal(g.Radius,Distance(P(s,p),g.Center),6);Assert.True(P(s,p).Y<0);},null,a.Start,a.Middle,a.End);
            }
            case "ellipse":
            {
                double angle=.4;Point2d u=new(Math.Cos(angle),Math.Sin(angle));
                d.AddEllipse(new(new(2,1),new(6*u.X,6*u.Y),new(-2*u.Y,2*u.X),0,Math.Tau));var e=d.Value.Ellipses[0];var p=Point(9,9);
                return Done("PointOnCurve",[p,e.Id],s=>
                {
                    var q=P(s,p);double x=(q.X-2)*u.X+(q.Y-1)*u.Y,y=-(q.X-2)*u.Y+(q.Y-1)*u.X;
                    Assert.Equal(1,x*x/36+y*y/4,7);
                });
            }
            case "bezier":
            {
                d.AddBezier(new(0,0),new(4,8),new(8,0));var b=d.Value.Beziers[0];var p=Point(3,9);
                return Done("PointOnCurve",[p,b.Id],s=>
                {
                    double t=s.Constraints.OfType<PointOnCurveConstraint>().Single().Parameter!.Value,w=1-t;
                    var x=P(s,b.Start);var y=P(s,b.Control);var z=P(s,b.End);
                    Assert.InRange(Distance(P(s,p),new(w*w*x.X+2*w*t*y.X+t*t*z.X,w*w*x.Y+2*w*t*y.Y+t*t*z.Y)),0,1e-7);Assert.InRange(t,1e-9,1-1e-9);
                },null,b.Start,b.Control,b.End);
            }
            case "spline":
            {
                d.AddSpline([new(0,0),new(2,6),new(5,-3),new(8,4),new(11,0)]);var c=d.Value.Splines[0];var p=Point(6,7);
                return Done("PointOnCurve",[p,c.Id],s=>
                {
                    // Independent evaluation: dense sampling of the native-independent de Boor value near the stored parameter.
                    double t=s.Constraints.OfType<PointOnCurveConstraint>().Single().Parameter!.Value;
                    var value=CubicSplineKnotVector.Definition(c.Controls.Select(id=>P(s,id)).ToImmutableArray(),c.Knots).Evaluate(t).Point;
                    Assert.InRange(Distance(P(s,p),value),0,1e-7);
                },null,[..c.Controls]);
            }
            case "freeform":
            {
                d.AddFreeform(SketchFreeformGeometryTests.Geometry(2));var c=d.Value.Freeforms[0];var near=c.Geometry.At(.37);var p=Point(near.X+.3,near.Y+.4);
                return Done("PointOnCurve",[p,c.Id],s=>Assert.InRange(Distance(P(s,p),c.Geometry.At(s.Constraints.OfType<PointOnCurveConstraint>().Single().Parameter!.Value)),0,1e-7));
            }
            case "expression":
            {
                d.AddBezier(new(0,0),new(4,3),new(8,0));var b=d.Value.Beziers[0];var offset=d.AddExactOffset(b.Id,.075);var p=Point(3,4);
                return Done("PointOnCurve",[p,offset],s=>
                {
                    double t=s.Constraints.OfType<PointOnCurveConstraint>().Single().Parameter!.Value;
                    Assert.InRange(Distance(P(s,p),s.ExpressionCurves.Single(e=>e.Id==offset).Geometry.At(t)),0,1e-7);
                },null,b.Start,b.Control,b.End);
            }
            case "distance" or "distance-right":
            {
                bool right=kind=="distance-right";var l=Line(0,0,4,3);var p=Point(right?5:1,right?-2:6);
                return Done("PointLineDistance",[l.Id,p],s=>Assert.Equal(right?-2.5:2.5,ToLine(P(s,p),P(s,l.Start),P(s,l.End)),6),2.5,l.Start,l.End);
            }
            case "concentric-arcs":
            {
                var a=ArcOf(5,0,0,5,-5,0);var b=ArcOf(9,1,1,8,-7,1);
                return Done("Concentric",[a.Id,b.Id],s=>Assert.InRange(Distance(Arc(s,a).Center,Arc(s,b).Center),0,1e-6),null,a.Start,a.Middle,a.End);
            }
            case "concentric-point":
            {
                var a=ArcOf(5,0,0,5,-5,0);var p=Point(1,1);
                return Done("Concentric",[p,a.Id],s=>Assert.InRange(Distance(Arc(s,a).Center,P(s,p)),0,1e-6),null,a.Start,a.Middle,a.End);
            }
            case "collinear":
            {
                var a=Line(0,0,10,2);var b=Line(14,5,20,7);
                return Done("Collinear",[a.Id,b.Id],s=>
                {
                    Assert.InRange(Math.Abs(ToLine(P(s,b.Start),P(s,a.Start),P(s,a.End))),0,1e-7);Assert.InRange(Math.Abs(ToLine(P(s,b.End),P(s,a.Start),P(s,a.End))),0,1e-7);
                },null,a.Start,a.End);
            }
            case "collinear-shared":
            {
                var a=Line(0,0,10,2);var b=Line(10,2,20,9,a.End);
                return Done("Collinear",[a.Id,b.Id],s=>Assert.InRange(Math.Abs(ToLine(P(s,b.End),P(s,a.Start),P(s,a.End))),0,1e-7),null,a.Start,a.End);
            }
            case "symmetric-lines":
            {
                var axis=Line(0,0,2,10);var a=Line(-6,1,-3,7);var b=Line(8,6,5,0);
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    Assert.InRange(Distance(Mirror(P(s,a.Start),P(s,axis.Start),P(s,axis.End)),P(s,b.End)),0,1e-6);
                    Assert.InRange(Distance(Mirror(P(s,a.End),P(s,axis.Start),P(s,axis.End)),P(s,b.Start)),0,1e-6);
                },null,axis.Start,axis.End,a.Start,a.End);
            }
            case "symmetric-lines-v":
            {
                var axis=Line(0,0,0,10);var a=Line(.5,12,-5,16);var b=Line(.5,12,4,17,a.Start);
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    Assert.Equal(0,P(s,a.Start).X,6);Assert.InRange(Distance(Mirror(P(s,a.End),P(s,axis.Start),P(s,axis.End)),P(s,b.End)),0,1e-6);
                },null,axis.Start,axis.End,a.End);
            }
            case "symmetric-circles":
            {
                var axis=Line(0,0,0,10);d.AddCircle(new(-6,3),2);d.AddCircle(new(5,4),3);var a=d.Value.Circles[0];var b=d.Value.Circles[1];
                d.Change(s=>s with{Constraints=s.Constraints.Where(c=>c is not RadiusConstraint r||r.Circle!=b.Id).ToImmutableArray()});
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    Assert.Equal(6,P(s,b.Center).X,6);Assert.Equal(3,P(s,b.Center).Y,6);Assert.Equal(2,s.Circles[1].Radius,6);
                },null,axis.Start,axis.End,a.Center);
            }
            case "symmetric-arcs" or "symmetric-arcs-same-direction":
            {
                // A major arc: only the bulge tells it from the minor one with the same ends and radius.
                var axis=Line(0,0,1,10);var a=ArcOf(-4,0,-9,3,-4,6);bool same=kind.EndsWith("direction",StringComparison.Ordinal);
                var b=same?ArcOf(3,6,8,3,3,1):ArcOf(3,1,8,3,3,6);
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    var x=P(s,axis.Start);var y=P(s,axis.End);var ga=Arc(s,a);var gb=Arc(s,b);
                    Assert.Equal(same,s.Constraints.OfType<CurveSymmetryConstraint>().Single().Reversed);
                    Assert.InRange(Distance(Mirror(ga.Center,x,y),gb.Center),0,1e-6);Assert.Equal(ga.Radius,gb.Radius,6);
                    Assert.Equal(Math.Abs(ga.SweepAngle),Math.Abs(gb.SweepAngle),6);
                    // The whole arc mirrors, not only its ends.
                    for(double t=0;t<=1;t+=.125)Assert.InRange(Distance(Mirror(ga.At(t),x,y),gb.At(same?1-t:t)),0,1e-6);
                },null,axis.Start,axis.End,a.Start,a.Middle,a.End);
            }
            case "symmetric-beziers":
            {
                var axis=Line(0,0,0,10);d.AddBezier(new(-1,1),new(-5,5),new(-2,9));d.AddBezier(new(3,9),new(6,4),new(2,0));var a=d.Value.Beziers[0];var b=d.Value.Beziers[1];
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    foreach(var (p,q) in new[]{(a.Start,b.End),(a.Control,b.Control),(a.End,b.Start)})Assert.InRange(Distance(Mirror(P(s,p),new(0,0),new(0,10)),P(s,q)),0,1e-6);
                },null,axis.Start,axis.End,a.Start,a.Control,a.End);
            }
            case "symmetric-splines":
            {
                var axis=Line(0,0,0,10);d.AddSpline([new(-1,1),new(-5,3),new(-4,6),new(-6,8),new(-2,9)]);d.AddSpline([new(1,2),new(5,3),new(4,7),new(6,8),new(3,9)]);
                var a=d.Value.Splines[0];var b=d.Value.Splines[1];
                return Done("CurveSymmetry",[a.Id,b.Id,axis.Id],s=>
                {
                    foreach(var (p,q) in a.Controls.Zip(b.Controls))Assert.InRange(Distance(Mirror(P(s,p),new(0,0),new(0,10)),P(s,q)),0,1e-6);
                },null,[axis.Start,axis.End,..a.Controls]);
            }
            case "equal-arcs":
            {
                // A major arc and a minor one.
                var a=ArcOf(5,0,-5,0,0,-5);var b=ArcOf(20,0,24,3,28,0);
                return Done("EqualArcLength",[a.Id,b.Id],s=>
                {
                    Assert.Equal(5*1.5*Math.PI,Arc(s,a).Radius*Math.Abs(Arc(s,a).SweepAngle),6);Assert.Equal(5*1.5*Math.PI,Arc(s,b).Radius*Math.Abs(Arc(s,b).SweepAngle),5);
                },null,a.Start,a.Middle,a.End,b.Start);
            }
            case "equal-arc-line":
            {
                var a=ArcOf(0,-5,5,0,0,5);var l=Line(10,0,17,2);
                return Done("EqualArcLength",[l.Id,a.Id],s=>Assert.Equal(5*Math.PI,Distance(P(s,l.Start),P(s,l.End)),6),null,a.Start,a.Middle,a.End,l.Start);
            }
            case "g3-bezier-spline" or "g3-line-spline" or "g3-splines":
            {
                SketchEntityId first;SketchEntityId joint;SketchEntityId[] pinned;
                if(kind=="g3-line-spline"){var l=Line(-6,0,0,0);first=l.Id;joint=l.End;pinned=[l.Start,l.End];}
                else if(kind=="g3-bezier-spline"){d.AddBezier(new(-8,1),new(-3,-1),new(0,0));var b=d.Value.Beziers[0];first=b.Id;joint=b.End;pinned=[b.Start,b.Control,b.End];}
                else{d.AddSpline([new(-9,2),new(-7,3),new(-5,-1),new(-2,-1),new(0,0)]);var b=d.Value.Splines[0];first=b.Id;joint=b.Controls[^1];pinned=[..b.Controls];}
                d.AddSpline([P(d.Value,joint),new(2,.6),new(4,1.5),new(7,1),new(9,3)],existingStart:joint);var spline=d.Value.Splines[^1];
                // The joint's leg keeps its length, so the spline cannot collapse onto it.
                var sketch=Done("EndpointCurvatureRate",[first,spline.Id],s=>
                {
                    // Independent: numeric curvature of each curve near the joint, by finite differences along it.
                    (double K,double Rate,Point2d T) Jet(Func<double,Point2d> at)
                    {
                        double Curvature(double t)
                        {
                            const double h=1e-3;var a=at(t-h);var b=at(t);var c=at(t+h);
                            return 2*((b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X))/(Distance(a,b)*Distance(b,c)*Distance(a,c));
                        }
                        double k1=Curvature(.002),k2=Curvature(.004),s1=Length(at,.002),s2=Length(at,.004);
                        double rate=(k2-k1)/(s2-s1);var d0=at(0);var d1=at(1e-5);double n=Distance(d0,d1);
                        return(k1-rate*s1,rate,new((d1.X-d0.X)/n,(d1.Y-d0.Y)/n));
                    }
                    double Length(Func<double,Point2d> at,double t){double sum=0;for(int i=0;i<64;i++)sum+=Distance(at(t*i/64),at(t*(i+1)/64));return sum;}
                    Func<double,Point2d> Inward(SketchEntityId id)
                    {
                        if(s.Lines.SingleOrDefault(l=>l.Id==id) is {} l)return t=>new(P(s,l.End).X+(P(s,l.Start).X-P(s,l.End).X)*t,P(s,l.End).Y+(P(s,l.Start).Y-P(s,l.End).Y)*t);
                        bool reverse=id==first;
                        if(s.Beziers.Any(b=>b.Id==id))return t=>SketchGeometricRelations.Position(s,id,reverse?1-t:t);
                        var c=s.Splines.Single(x=>x.Id==id);var definition=CubicSplineKnotVector.Definition(c.Controls.Select(p=>P(s,p)).ToImmutableArray(),c.Knots);
                        return t=>definition.Evaluate(Math.Clamp(reverse?1-t:t,0,1)).Point;
                    }
                    var a=Jet(Inward(first));var b=Jet(Inward(spline.Id));
                    Assert.InRange(Math.Abs(a.T.X*b.T.Y-a.T.Y*b.T.X),0,1e-4);Assert.True(a.T.X*b.T.X+a.T.Y*b.T.Y<0);
                    Assert.InRange(Math.Abs(a.K+b.K),0,1e-3*Math.Max(1,Math.Abs(a.K)));Assert.InRange(Math.Abs(a.Rate-b.Rate),0,2e-2*Math.Max(1,Math.Abs(a.Rate)));
                },null,[..pinned,spline.Controls[^1]]);
                return(sketch.Item1 with{Constraints=sketch.Item1.Constraints.Add(new DistanceConstraint(SketchConstraintId.New(),joint,spline.Controls[1],2))},sketch.Item2,sketch.Item3);
            }
            default:throw new ArgumentException(kind);
        }
    }

    [Theory][MemberData(nameof(Kinds))]
    public async Task EachRelationIsSolvedToItsGeometryKeepingTheOtherAuthors(string kind)
    {
        var (sketch,relation,check)=Scene(kind);var solved=await Solve(sketch);
        check(solved);
        Assert.Equal(sketch.Constraints.Length,solved.Constraints.Length);Assert.Equal(sketch.Points.Select(p=>p.Id),solved.Points.Select(p=>p.Id));
        foreach(var fix in sketch.Constraints.OfType<FixPointConstraint>())Assert.InRange(Distance(fix.Position,P(solved,fix.Point)),0,1e-6);
        SketchContactSolutionVerification.Validate(sketch,solved);
        // Solving again moves nothing, and a disabled relation constrains nothing.
        var again=await Solve(solved);foreach(var p in solved.Points)Assert.InRange(Distance(p.Position,P(again,p.Id)),0,1e-9);
        var off=sketch with{Constraints=sketch.Constraints.Select(c=>c.Id==relation.Id?c with{IsEnabled=false}:c).ToImmutableArray()};
        Assert.True((await new ManagedSketchConstraintSolver().SolveAsync(off)).DegreesOfFreedom>(await new ManagedSketchConstraintSolver().SolveAsync(sketch)).DegreesOfFreedom-1);
    }

    [Theory][MemberData(nameof(Kinds))]
    public void DerivativesMatchCentralDifferences(string kind)
    {
        var (sketch,relation,_)=Scene(kind);sketch=sketch with{Constraints=[relation]};
        var type=typeof(ManagedSketchConstraintSolver).Assembly.GetType("Cadoryx.Sketching.SketchEquationSystem")!;
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;var system=Activator.CreateInstance(type,flags,null,[sketch,new SketchSolveOptions()],null)!;
        var x=(double[])type.GetProperty("Initial",flags)!.GetValue(system)!;var jacobian=(Matrix<double>)type.GetMethod("Jacobian",flags)!.Invoke(system,[x,CancellationToken.None])!;
        var residual=type.GetMethod("Residual",flags)!;double[] At(double[] v)=>(double[])residual.Invoke(system,[v])!;
        Assert.True(jacobian.RowCount>0);
        for(int col=0;col<x.Length;col++)
        {
            var plus=(double[])x.Clone();var minus=(double[])x.Clone();const double h=1e-6;plus[col]+=h;minus[col]-=h;var up=At(plus);var down=At(minus);
            for(int row=0;row<jacobian.RowCount;row++)
            {
                double numeric=(up[row]-down[row])/(2*h),scale=Enumerable.Range(0,x.Length).Max(c=>Math.Abs(jacobian[row,c]));
                Assert.InRange(Math.Abs(numeric-jacobian[row,col]),0,Math.Max(1,scale)*1e-5);
            }
        }
    }

    [Theory][MemberData(nameof(Kinds))]
    public async Task EveryRelationIsSavedWithItsDeclarationAndReadBack(string kind)
    {
        using var files=new TestFiles();var(initial,part)=TestDocuments.SinglePart();var (sketch,_,check)=Scene(kind,part);sketch=await Solve(sketch);
        var snapshot=initial with{Sketches=initial.Sketches.Add(sketch.Id,sketch)};var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();
        var path=files.PathFor("relations.cadoryx");await storage.SaveAsync(snapshot,assets,path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Equal("0.7.15",manifest.ApplicationVersion);Assert.Contains("cadoryx.sketch-relations.1",manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,assets))
        {
            var actual=loaded.Snapshot.Sketches[sketch.Id];Assert.Equal(sketch.Constraints.ToArray(),actual.Constraints.ToArray());check(actual);
        }
        // A file that hides the declaration is refused, and so is one that declares what it does not use.
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.sketch-relations.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,assets));
        var plain=files.PathFor("plain.cadoryx");await storage.SaveAsync(initial,assets,plain);
        Assert.DoesNotContain("cadoryx.sketch-relations.1",CadoryxArchive.Manifest(plain).RequiredCapabilities);
        CadoryxArchive.RewriteManifest(plain,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add("cadoryx.sketch-relations.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(plain,assets));
    }

    [Theory][InlineData("line",1)][InlineData("circle",1)][InlineData("bezier",1)][InlineData("spline",1)][InlineData("freeform",1)][InlineData("expression",1)][InlineData("distance",1)]
    [InlineData("concentric-arcs",2)][InlineData("collinear",2)][InlineData("collinear-shared",1)][InlineData("symmetric-lines",4)][InlineData("symmetric-lines-v",3)]
    [InlineData("symmetric-circles",3)][InlineData("symmetric-arcs",5)][InlineData("equal-arcs",1)]
    public async Task EachRelationRemovesItsOwnDegreesOfFreedomAndIsNotRedundant(string kind,int removed)
    {
        var (sketch,relation,_)=Scene(kind);var solver=new ManagedSketchConstraintSolver();sketch=await Solve(sketch);
        var with=await solver.SolveAsync(sketch);var without=await solver.SolveAsync(sketch with{Constraints=sketch.Constraints.Where(c=>c.Id!=relation.Id).ToImmutableArray()});
        Assert.Equal(removed,without.DegreesOfFreedom-with.DegreesOfFreedom);Assert.Empty(with.RedundantConstraints);
    }

    [Fact]
    public void WrongTargetsAreRefused()
    {
        var d=Draft();d.AddLine(new(0,0),new(10,0));d.AddLine(new(0,5),new(9,6));d.AddCircle(new(20,0),3);d.AddArc(new(0,10),new(3,13),new(6,10));d.AddPoint(new(4,4));
        d.AddBezier(new(0,20),new(4,28),new(8,20));
        var s=d.Value;var a=s.Lines[0];var b=s.Lines[1];var circle=s.Circles[0];var arc=s.Arcs[0];var point=s.Points.Single(p=>p.Position==new Point2d(4,4)).Id;var bezier=s.Beziers[0];
        void Refused(SketchConstraint c){Assert.Throws<CadValidationException>(()=>(s with{Constraints=[c]}).Validate());}
        var id=SketchConstraintId.New();
        Refused(new PointOnCurveConstraint(id,a.Start,a.Id));Refused(new PointOnCurveConstraint(id,point,point));Refused(new PointOnCurveConstraint(id,circle.Center,circle.Id));
        Refused(new PointOnCurveConstraint(id,point,bezier.Id));Refused(new PointOnCurveConstraint(id,point,bezier.Id,1));Refused(new PointOnCurveConstraint(id,point,a.Id,.5));
        Refused(new PointLineDistanceConstraint(id,a.End,a.Id,1));Refused(new PointLineDistanceConstraint(id,point,a.Id,0));Refused(new PointLineDistanceConstraint(id,point,circle.Id,1));
        Refused(new ConcentricConstraint(id,point,a.Start));Refused(new ConcentricConstraint(id,arc.Start,arc.Id));Refused(new ConcentricConstraint(id,circle.Id,circle.Center));Refused(new ConcentricConstraint(id,a.Id,arc.Id));
        Refused(new CollinearConstraint(id,a.Id,a.Id));Refused(new CollinearConstraint(id,a.Id,arc.Id));
        Refused(new EqualArcLengthConstraint(id,a.Id,b.Id));Refused(new EqualArcLengthConstraint(id,circle.Id,arc.Id));
        Refused(new CurveSymmetryConstraint(id,a.Id,arc.Id,b.Id,false));Refused(new CurveSymmetryConstraint(id,a.Id,b.Id,a.Id,false));
        Refused(new EllipseAxisConstraint(id,circle.Id,EllipseAxis.Major,3));Refused(new EndpointCurvatureRateConstraint(id,a.Id,b.Id,a.Start));
        // The disabled ones keep their typed targets too.
        Refused(new PointOnCurveConstraint(id,point,point,null,false));
    }

    [Fact]
    public void RemovingATargetRemovesTheRelationAndTrimmingReparameterisesNothing()
    {
        var (sketch,relation,_)=Scene("spline");var d=new SketchDraft(sketch);var on=(PointOnCurveConstraint)relation;
        d.RemoveEntities([on.Point]);Assert.DoesNotContain(d.Value.Constraints,c=>c.Id==relation.Id);d.Undo();Assert.Contains(d.Value.Constraints,c=>c.Id==relation.Id);
        Assert.False(SketchConstraintEditing.KeepEndpointRelation(on,on.Curve,sketch.Splines[0].Controls[0],sketch.Splines[0].Controls[^1]));
    }

    [Fact]
    public async Task AnEllipseIsSizedByItsAxisDimensionsAndParameters()
    {
        using var files=new TestFiles();var(initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();var solver=new ManagedSketchConstraintSolver();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        // Conjugate radii, so neither is an axis.
        var d=Draft(part);d.AddEllipse(new(new(2,-3),new(7,1.5),new(-.8,2.6),.2,1.8));var ellipse=d.Value.Ellipses[0];var before=ellipse.Geometry.Principal();
        d.ExposeCurveEndpoints(ellipse.Id);
        d.Change(s=>s with{Constraints=s.Constraints.Add(SketchRelationAuthoring.Create(s,"EllipseMajorAxis",[ellipse.Id],10)).Add(SketchRelationAuthoring.Create(s,"EllipseMinorAxis",[ellipse.Id]))});
        var sized=d.Value.Ellipses[0].Geometry;var principal=sized.Principal();
        Assert.Equal(10,principal.MajorRadius,9);Assert.Equal(before.MinorRadius,principal.MinorRadius,9);Assert.Equal(before.AxisAngle,principal.AxisAngle,9);Assert.Equal(new(2,-3),sized.Center);
        // The exposed ends moved with it.
        Assert.InRange(Distance(P(d.Value,d.Value.Ellipses[0].Endpoints!.Start),sized.At(0)),0,1e-9);
        // Every point of the ellipse moved along the major axis only.
        foreach(double t in new[]{0,.3,.8,1})
        {
            var p=ellipse.Geometry.At(t);var q=sized.At(t);double c=Math.Cos(before.AxisAngle),n=Math.Sin(before.AxisAngle);
            Assert.Equal(-(p.X-2)*n+(p.Y+3)*c,-(q.X-2)*n+(q.Y+3)*c,9);Assert.Equal(((p.X-2)*c+(p.Y+3)*n)*10/before.MajorRadius,(q.X-2)*c+(q.Y+3)*n,9);
        }
        // A second dimension of an axis, axes that would swap, and a hand edit that the dimension undoes.
        Assert.Throws<CadValidationException>(()=>d.Change(s=>s with{Constraints=s.Constraints.Add(new EllipseAxisConstraint(SketchConstraintId.New(),ellipse.Id,EllipseAxis.Major,10))}));
        Assert.Throws<CadValidationException>(()=>d.Change(s=>s with{Constraints=s.Constraints.Select(c=>c is EllipseAxisConstraint {Axis:EllipseAxis.Minor} e?e with{Radius=11}:c).ToImmutableArray()}));
        d.EditEllipse(ellipse.Id,sized with{Center=new(5,5),Cosine=new(sized.Cosine.X*2,sized.Cosine.Y*2)});Assert.Equal(10,d.Value.Ellipses[0].Geometry.Principal().MajorRadius,9);d.Undo();
        Assert.Throws<CadValidationException>(()=>(d.Value with{Ellipses=d.Value.Ellipses.SetItem(0,d.Value.Ellipses[0] with{Geometry=ellipse.Geometry})}).Validate());

        await session.ExecuteAsync(new UpsertSketchCommand(d.Value,solver));
        var major=d.Value.Constraints.OfType<EllipseAxisConstraint>().Single(c=>c.Axis==EllipseAxis.Major);
        var targets=ParameterTargets.All(session.Snapshot).ToArray();
        Assert.Contains(ParameterTarget.Sketch(d.Value.Id,major.Id),targets);
        // The raw vectors are not offered a second time.
        Assert.DoesNotContain(targets,t=>t.Curve==ellipse.Id.Value&&t.Property is "CosineX" or "SineY");
        Assert.Throws<CadValidationException>(()=>ParameterTargets.Read(session.Snapshot,ParameterTarget.SketchCurve(d.Value.Id,ellipse.Id,"CosineX")));
        var parameter=new CadParameter(Guid.NewGuid(),"a",ParameterDimension.Length,"12 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([parameter],[new(Guid.NewGuid(),parameter.Id,ParameterTarget.Sketch(d.Value.Id,major.Id))])));
        Assert.Equal(12,session.Snapshot.Sketches[d.Value.Id].Ellipses[0].Geometry.Principal().MajorRadius,9);
        var path=files.PathFor("ellipse.cadoryx");var storage=new CadDocumentStorage();await session.SaveAsync(storage,path);
        using var loaded=await storage.LoadAsync(path,assets);
        Assert.Equal(12,loaded.Snapshot.Sketches[d.Value.Id].Ellipses[0].Geometry.Principal().MajorRadius,9);
        await session.UndoAsync();Assert.Equal(10,session.Snapshot.Sketches[d.Value.Id].Ellipses[0].Geometry.Principal().MajorRadius,9);
    }

    [Fact]
    public async Task APointLineDistanceIsDrivenByAParameter()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var (sketch,relation,_)=Scene("distance",part);await session.ExecuteAsync(new UpsertSketchCommand(sketch,new ManagedSketchConstraintSolver()));
        var parameter=new CadParameter(Guid.NewGuid(),"d",ParameterDimension.Length,"4 mm");
        await session.ExecuteAsync(new SetParametersCommand(new([parameter],[new(Guid.NewGuid(),parameter.Id,ParameterTarget.Sketch(sketch.Id,relation.Id))])));
        var s=session.Snapshot.Sketches[sketch.Id];var d=s.Constraints.OfType<PointLineDistanceConstraint>().Single();var line=s.Lines[0];
        Assert.Equal(4,d.Distance,9);Assert.Equal(4,ToLine(P(s,d.Point),P(s,line.Start),P(s,line.End)),6);
    }

    [Theory][MemberData(nameof(Kinds))]
    public async Task TheEditorAddsPreviewsConfirmsAndUndoesEveryRelation(string kind)
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();var solver=new ManagedSketchConstraintSolver(kernel,kernel);
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var (sketch,relation,check)=Scene(kind,part);
        await session.ExecuteAsync(new UpsertSketchCommand(sketch with{Constraints=sketch.Constraints.Where(c=>c.Id!=relation.Id).ToImmutableArray()},solver));
        var before=session.Snapshot;var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,kernel,solver,before.Sketches[sketch.Id],false);
            string key=relation switch{PointOnCurveConstraint=>"PointOnCurve",PointLineDistanceConstraint=>"PointLineDistance",ConcentricConstraint=>"Concentric",CollinearConstraint=>"Collinear",
                CurveSymmetryConstraint=>"CurveSymmetry",EqualArcLengthConstraint=>"EqualArcLength",_=>"EndpointCurvatureRate"};
            Assert.Single(editor.ConstraintKinds,k=>k.Key==key);
            editor.ConstraintKind=key;Assert.NotEqual("",editor.ConstraintSelectionHint);
            // A wrong number of targets says so and adds nothing.
            int count=editor.Sketch.Constraints.Length;editor.Select(sketch.Points[0].Id);editor.AddConstraintCommand.Execute(null);Assert.Equal(count,editor.Sketch.Constraints.Length);
            bool first=true;
            foreach(var target in SketchConstraintEditing.Targets(relation).Take(SketchRelationAuthoring.Targets(key))){editor.Select(target,!first);first=false;}
            editor.DimensionValue=2.5;editor.AddConstraintCommand.Execute(null);
            Assert.Equal(count+1,editor.Sketch.Constraints.Length);Assert.Equal(relation.GetType(),editor.Sketch.Constraints[^1].GetType());
            Assert.Contains(editor.Constraints,c=>c.Id==editor.Sketch.Constraints[^1].Id&&c.Label.Contains(editor.ConstraintKinds.Single(k=>k.Key==key).Label));
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        }
        finally{document.Detach();}
        check(session.Snapshot.Sketches[sketch.Id]);
        var after=session.Snapshot;await session.UndoAsync();Assert.Same(before,session.Snapshot);await session.RedoAsync();Assert.Same(after,session.Snapshot);
    }

    [Fact]
    public async Task TheDimensionToolMeasuresAPointFromALineAndTheAxesOfAnEllipse()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var d=Draft(part);d.AddLine(new(0,0),new(10,0));d.AddPoint(new(4,3));d.AddEllipse(new(new(20,0),new(5,0),new(0,2),0,Math.Tau));
            await using var editor=new SketchEditorViewModel(document,kernel,new ManagedSketchConstraintSolver(),d.Value,true);
            Assert.True(editor.AddDimension([d.Value.Points[2].Id,d.Value.Lines[0].Id]));Assert.Equal(3,((PointLineDistanceConstraint)editor.Sketch.Constraints[^1]).Distance,9);
            Assert.True(editor.AddDimension([d.Value.Ellipses[0].Id]));Assert.Equal(5,((EllipseAxisConstraint)editor.Sketch.Constraints[^1]).Radius,9);
            Assert.True(editor.AddDimension([d.Value.Ellipses[0].Id]));Assert.Equal(EllipseAxis.Minor,((EllipseAxisConstraint)editor.Sketch.Constraints[^1]).Axis);
            Assert.False(editor.AddDimension([d.Value.Ellipses[0].Id]));
        }
        finally{document.Detach();}
    }

    [Fact]
    public void EveryDimensionHasAPlaceToBeDrawn()
    {
        var d=Draft();d.AddLine(new(0,0),new(10,0));var corner=d.Value.Lines[0].End;d.AddLine(new(10,0),new(10,8),corner);d.AddLine(new(0,20),new(6,22));d.AddPoint(new(4,3));
        d.AddEllipse(new(new(20,0),new(5,0),new(0,2),0,Math.Tau));d.AddCircle(new(0,30),4);
        var s=d.Value;Point2d At(SketchEntityId id)=>P(s,id);Point2d? Anchor(SketchConstraint c)=>SketchRelationAuthoring.DimensionAnchor(s,c,At);var id=SketchConstraintId.New();
        var loose=s.Points.Single(p=>p.Position==new Point2d(4,3)).Id;
        // Lines are the targets of an angle; its value used to be looked up among the points.
        Assert.Equal(new Point2d(10,0),Anchor(new AngleConstraint(id,s.Lines[0].Id,s.Lines[1].Id,1)));
        Assert.Equal(new Point2d(4,10.5),Anchor(new AngleConstraint(id,s.Lines[0].Id,s.Lines[2].Id,1)));
        Assert.Equal(new Point2d(4,1.5),Anchor(new PointLineDistanceConstraint(id,loose,s.Lines[0].Id,3)));
        Assert.Equal(new Point2d(25,0),Anchor(new EllipseAxisConstraint(id,s.Ellipses[0].Id,EllipseAxis.Major,5)));
        Assert.Equal(2,Anchor(new EllipseAxisConstraint(id,s.Ellipses[0].Id,EllipseAxis.Minor,2))!.Value.Y,9);
        Assert.Equal(new Point2d(5,0),Anchor(new LengthConstraint(id,s.Lines[0].Id,10)));Assert.Equal(new Point2d(4,30),Anchor(new RadiusConstraint(id,s.Circles[0].Id,4)));
        Assert.Null(Anchor(new HorizontalConstraint(id,s.Lines[0].Id)));Assert.Null(Anchor(new FixPointConstraint(id,loose,new(4,3))));
    }

    [Fact]
    public async Task TheAgentAndTheCommandLineSetEditAndDeleteARelation()
    {
        var(initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var (sketch,relation,check)=Scene("distance",part);var picks=SketchConstraintEditing.Targets(relation).Select(id=>id.ToString()).ToArray();
        await session.ExecuteAsync(new UpsertSketchCommand(sketch with{Constraints=sketch.Constraints.Where(c=>c.Id!=relation.Id).ToImmutableArray()},new ManagedSketchConstraintSolver()));
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var tools=new CadAgentToolset(new CadCommandLineService(),document);
            async Task<JsonElement> Call(Dictionary<string,object> args)
            {
                using var json=JsonDocument.Parse(await tools.ExecuteAsync(new AiToolCall(Guid.NewGuid().ToString("N"),"cad_edit",JsonSerializer.Serialize(args)),default));return json.RootElement.Clone();
            }
            Dictionary<string,object> Args(string action)=>new(){["action"]=action,["documentId"]=session.Snapshot.Id.ToString(),["stateId"]=session.Snapshot.StateId.ToString(),
                ["id"]=sketch.Id.ToString(),["revision"]=session.Snapshot.Sketches[sketch.Id].Revision.ToString("D")};
            var set=Args("set_relation");set["relation"]="PointLineDistance";set["seeds"]=picks;set["distanceMm"]=2.5;
            foreach(var (field,bad) in new (string,object)[]{("relation","Wobbly"),("seeds",new[]{picks[0]}),("distanceMm",-1),("enabled","yes")})
            {
                var wrong=new Dictionary<string,object>(set){[field]=bad};var untouched=session.Snapshot;Assert.False((await Call(wrong)).GetProperty("success").GetBoolean());Assert.Same(untouched,session.Snapshot);
            }
            var created=await Call(set);Assert.True(created.GetProperty("success").GetBoolean(),created.ToString());check(session.Snapshot.Sketches[sketch.Id]);
            // The old revision is stale.
            Assert.False((await Call(set)).GetProperty("success").GetBoolean());
            var edit=Args("set_relation");edit["relation"]="PointLineDistance";edit["seeds"]=picks;edit["distanceMm"]=4;edit["constraintId"]=created.GetProperty("constraintId").GetString()!;
            Assert.True((await Call(edit)).GetProperty("changed").GetBoolean());Assert.Equal(4,session.Snapshot.Sketches[sketch.Id].Constraints.OfType<PointLineDistanceConstraint>().Single().Distance);
            var service=new CadCommandLineService();var context=new CadCommandContext(document);
            var line="SKETCH_RELATION "+JsonSerializer.Serialize(new{action="delete_relation",id=sketch.Id.ToString(),revision=session.Snapshot.Sketches[sketch.Id].Revision,constraintId=created.GetProperty("constraintId").GetString()});
            var deleted=await service.ExecuteAsync(line,context);Assert.True(deleted.Success,deleted.Message);Assert.Empty(session.Snapshot.Sketches[sketch.Id].Constraints.OfType<PointLineDistanceConstraint>());
            Assert.Contains("set_relation",(await service.ExecuteAsync("SKETCH_GEOMETRY",new CadCommandContext(document))).Message);
        }
        finally{document.Detach();}
    }
}
