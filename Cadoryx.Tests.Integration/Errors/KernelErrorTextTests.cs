using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Kernel.Occt.Workers;
using Cadoryx.Tests.Analysis;
using Cadoryx.Tests.Surfaces;
using Cadoryx.ViewModels;
using OCCT;
using Xunit;

namespace Cadoryx.Tests.Errors;

/// <summary>
/// Refusals of the geometry kernel reach the window in its language: the English text stays what it was (logs, files, the command line), and the
/// message it carries is shown in Chinese or Japanese, with its numbers and the names of the limits it speaks of.
/// </summary>
public sealed class KernelErrorTextTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static readonly Guid Channel=Guid.Parse("4b8e2a61-7f3d-4c55-9a1e-2d6f0c8b7e31");

    private static string In(string culture,Exception error)
    {
        var previous=CultureInfo.CurrentUICulture;CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo(culture);
        try{return CadMessageText.Of(error);}finally{CultureInfo.CurrentUICulture=previous;}
    }
    private static SketchProfile Square(double half)=>new([new(-half,-half),new(half,-half),new(half,half),new(-half,half)]);
    private static LoftRecipe Loft(params (double Z,SketchProfile Profile)[] stations)=>new(stations.Select(s=>RigidTransform3d.Translate(0,0,s.Z)).ToImmutableArray(),
        [new(Channel,null,stations.Select(s=>s.Profile).ToImmutableArray())]){Options=new(){StartTangent=new(0,0,10),EndTangent=new(0,0,10)}};
    private static async Task<Exception> Refused(GeometryRecipe recipe)=>await Assert.ThrowsAnyAsync<Exception>(()=>Kernel.EvaluateAsync(recipe,new MemoryAssetStore()));
    private static TopoDS_Shape Plane(double z,double low=-2,double high=12)
    {
        using var polygon=new BRepBuilderAPI_MakePolygon();foreach(var (x,y) in new[]{(low,low),(high,low),(high,high),(low,high)}){using var p=new gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private static TopoDS_Shape Disc(double z,double radius)
    {
        using var at=new gp_Pnt(5,5,z);using var up=new gp_Dir(0,0,1);using var axes=new gp_Ax2(at,up);using var circle=new gp_Circ(axes,radius);
        using var edge=new BRepBuilderAPI_MakeEdge(circle);using var wire=new BRepBuilderAPI_MakeWire(edge.Edge());using var maker=new BRepBuilderAPI_MakeFace(wire.Wire(),true);return maker.Face();
    }
    private static TopoDS_Shape Barrel(double z,double radius,double length=30)
    {
        using var at=new gp_Pnt(5,5-length/2,z);using var along=new gp_Dir(0,1,0);using var axes=new gp_Ax3(at,along);using var cylinder=new gp_Cylinder(axes,radius);
        using var maker=new BRepBuilderAPI_MakeFace(cylinder,0,2*Math.PI,0,length);return maker.Face();
    }
    /// <summary>An extrusion from one face up to another, refused by the document session: the message survives the command.</summary>
    private static async Task<Exception> SpanRefused(TopoDS_Shape from,TopoDS_Shape until)
    {
        var (session,recipe,target)=await AnalyticSpanTests.Setup(from,until,RigidTransform3d.Identity,ExtrusionOperation.NewBody);await using var _=session;
        return await Assert.ThrowsAnyAsync<Exception>(()=>AnalyticSpanTests.Add(session,recipe,target));
    }

    [Fact]
    public async Task ALoftWhoseSectionsDifferIsRefusedInTheLanguageOfTheWindow()
    {
        var error=await Refused(Loft((0,Square(1)),(10,new([new(0,0),new(1,0),new(0,1)]))));
        Assert.Equal("The sections of this loft need the same number of edges.",error.Message);
        Assert.Equal("此放样的各截面需要相同数量的边。",In("zh-CN",error));
        Assert.Equal("このロフトの断面には同じ数のエッジが必要です。",In("ja-JP",error));
        Assert.Equal(error.Message,In("en-US",error));
    }

    [Fact]
    public async Task ArcsOfDifferentShapeAreRefusedInChinese()
    {
        var half=new SketchProfile([]){BoundaryCurves=[new(new(1,0),new(-1,0),new(0,1)),new(new(-1,0),new(0,0)),new(new(0,0),new(1,0))]};
        var flat=new SketchProfile([]){BoundaryCurves=[new(new(2,0),new(-2,0),new(0,1)),new(new(-2,0),new(0,0)),new(new(0,0),new(2,0))]};
        var error=await Refused(Loft((0,half),(10,flat)));
        Assert.Contains("sweep angles",error.Message);
        Assert.Equal("相互对应的截面边需要相同形状的圆弧（扫过的角度相等），才能精确连接。",In("zh-CN",error));
    }

    [Fact]
    public async Task AMeshLimitIsRefusedWithItsNumber()
    {
        await using var body=await StudyBody.Create(new BoxRecipe(60,20,10,RigidTransform3d.Identity));
        var limit=await Assert.ThrowsAnyAsync<Exception>(()=>StudyBody.Kernel.MeshAnalysisBodyAsync(body.Document.Bodies[body.Body].Geometry,[],new(1,10),body.Session.Assets,null,default));
        Assert.Equal("The mesh needs more than 10 elements: choose a larger mesh size.",limit.Message);
        Assert.Equal("网格需要超过 10 个单元：请选择更大的网格尺寸。",In("zh-CN",limit));
        Assert.Equal("メッシュに 10 個を超える要素が必要です。より大きなメッシュサイズを選んでください。",In("ja-JP",limit));
    }

    [Fact]
    public async Task AnExtrusionBetweenCrossingFacesIsRefusedThroughTheDocument()
    {
        var error=await SpanRefused(Barrel(10,4),Plane(3));
        Assert.Equal("The From surface has to lie wholly in front of the Until surface over the whole profile.",error.Message);
        Assert.Equal("在整个轮廓范围内，起始曲面必须完全位于终止曲面之前。",In("zh-CN",error));
    }

    [Fact]
    public async Task TheLimitThatDoesNotCoverTheProfileIsNamedInChinese()
    {
        var error=await SpanRefused(Disc(2,2.5),Plane(12));
        Assert.StartsWith("The From surface",error.Message);Assert.Contains("whole material profile",error.Message);
        var chinese=In("zh-CN",error);
        Assert.StartsWith("起始曲面",chinese);Assert.Contains("整个材料轮廓",chinese);Assert.DoesNotContain("From",chinese);
        Assert.StartsWith("開始サーフェス",In("ja-JP",error));
    }

    [Fact]
    public void ARefusalOfANativeWorkerKeepsItsMessageAcrossTheProcess()
    {
        var inner=new CadMessage("Kernel.SpanRoleUntil","Until");
        var raised=CadMessage.Failure("Kernel.SpanSurfaceUndercoversProfile","The Until surface does not cover the whole material profile on this branch (2.5 of 16 mm²).",inner,2.5,16);
        var carried=JsonSerializer.Deserialize<WorkerRefusal>(JsonSerializer.Serialize(WorkerRefusal.Of(raised)));
        var back=WorkerRefusal.Failure(carried,raised.Message);
        Assert.Equal(raised.Message,back.Message);
        Assert.Equal("终止曲面在此分支上没有覆盖整个材料轮廓（16 mm² 中的 2.5）。",In("zh-CN",back));
        Assert.Equal(In("ja-JP",raised),In("ja-JP",back));
        // A text that is not the one carried keeps its English.
        Assert.Equal("Native thread validation failed.",In("zh-CN",WorkerRefusal.Failure(carried,"Native thread validation failed.")));
    }

    /// <summary>
    /// An argument that is neither a plain value nor a message (here the 3D sketch constraints that conflict) crosses the process as its English
    /// text, so the message still comes back; in the process itself the interface names the constraints in its own language (2026-12-01).
    /// </summary>
    [Fact]
    public void AWorkerCarriesOtherArgumentsAsTheirText()
    {
        ImmutableArray<Vector3d> points=[new(0,0,0),new(100,0,0),new(100,100,0)];
        var raised=Assert.Throws<CadValidationException>(()=>Sketch3DSolver.Solve(points,false,[new(Sketch3DConstraintKind.Length,0,-1,100),new(Sketch3DConstraintKind.Length,0,-1,200)]));
        Assert.EndsWith("段长度: 段 1 = 100 mm；段长度: 段 1 = 200 mm",In("zh-CN",raised));
        var carried=JsonSerializer.Deserialize<WorkerRefusal>(JsonSerializer.Serialize(WorkerRefusal.Of(raised)));
        var back=WorkerRefusal.Failure(carried,raised.Message);
        Assert.Equal(raised.Message,back.Message);
        Assert.EndsWith("无法同时满足：Length 1 100; Length 1 200",In("zh-CN",back));
    }
}
