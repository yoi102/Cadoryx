using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.History;

/// <summary>Faces followed through ribs, curve patterns, thickening, sewing, trimming, healing and analysis.</summary>
public sealed class SurfaceHistoryTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static OCCT.TopoDS_Shape Polygon(params (double X,double Y,double Z)[] points)
    {
        using var polygon=new OCCT.BRepBuilderAPI_MakePolygon();foreach(var (x,y,z) in points){using var p=new OCCT.gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}
        private DefinitionId? part;
        public Fixture(){Session=new(DocumentSnapshot.Create("History"),Assets,Kernel,new InlineSessionDispatcher());}
        public async Task<FeatureDefinition> Add(string name,GeometryRecipe recipe)
        {await Session.ExecuteAsync(new AddBodyCommand(recipe,name,part));var f=Session.Snapshot.Features.Values.Single(x=>x.Name==name);part=f.PartId;return f;}
        public async Task<FeatureDefinition> Add(string name,OCCT.TopoDS_Shape shape)
        {using(shape)using(var stored=OcctGeometryBridge.StoreShape(shape,Assets))return await Add(name,new ImportedRecipe(stored.Geometry));}
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static (Vector3d Normal,double Offset,Vector3d Center)? Plane(TopologySnapshot map,int index)
    {
        using var face=map.CopySubshape(map.Select(index));var s=face.GetFaceSurfaceSnapshot();
        if(s.SurfaceType!=OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return null;
        var p=face.EvaluateFace((s.FirstUParameter+s.LastUParameter)/2,(s.FirstVParameter+s.LastVParameter)/2);
        var n=new Vector3d(p.Normal.X,p.Normal.Y,p.Normal.Z).Normalized();return(n,n.Dot(new(p.Point.X,p.Point.Y,p.Point.Z)),new(p.Point.X,p.Point.Y,p.Point.Z));
    }
    /// <summary>Every planar source face that is followed ends on its own plane (either side up); returns how many were.</summary>
    private static int Followed(GeometryResult result,IAssetStore assets,params GeometryAssetRef[] sources)
    {
        Assert.True(result.TopologyHistory is not null,string.Join("; ",result.Diagnostics.Select(d=>d.Message)));var history=result.TopologyHistory;Assert.Equal(sources.Length,history.ArgumentCount);
        using var after=OcctGeometryBridge.ReadShape(result.Geometry,assets);using var map=TopologySnapshot.Create(after);int followed=0;
        for(int argument=0;argument<sources.Length;argument++)
        {
            using var before=OcctGeometryBridge.ReadShape(sources[argument],assets);using var source=TopologySnapshot.Create(before);
            foreach(var item in source.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
            {
                var resolution=TopologyHistoryReduction.Resolve(history,argument,item.Selection.Index,HistoryShapeKind.Face);
                if(resolution.Status!=HistoryResolutionStatus.Resolved)continue;
                var a=Plane(source,item.Selection.Index);var b=Plane(map,resolution.Target!.FullTopologyIndex);Assert.Equal(a is null,b is null);followed++;
                if(a is {} p&&b is {} q)
                {double side=Math.Sign(p.Normal.Dot(q.Normal));Assert.True((p.Normal-q.Normal*side).Length<1e-9&&Math.Abs(p.Offset-side*q.Offset)<1e-7,$"{p} -> {q}");}
            }
        }
        return followed;
    }
    private static SweepPath Line(double x1,double y1,double x2,double y2,RigidTransform3d plane)=>new([new(new(x1,y1),new(x2,y2))],plane);
    public static TheoryData<string> Cases=>["rib","pattern","pattern-fused","thicken","analyze","repair"];

    [Theory,MemberData(nameof(Cases))]
    public async Task OneSourceIsFollowed(string name)
    {
        await using var f=new Fixture();
        var box=await f.Add("Box",new BoxRecipe(10,10,10,RigidTransform3d.Identity));var sheet=await f.Add("Sheet",Polygon((0,0,0),(20,0,0),(20,10,0),(0,10,0)));
        // An angle of two plates for the rib, in the plane y = 5.
        using var upright=new OCCT.BRepPrimAPI_MakeBox(30,10,3);using var wall=new OCCT.BRepPrimAPI_MakeBox(3,10,30);using var fusedShape=new OCCT.TopoDS_Shape(upright.Shape()).Fuse(new OCCT.TopoDS_Shape(wall.Shape()));
        var angle=await f.Add("Angle",fusedShape.Clone());var across=new RigidTransform3d(new(0,5,0),Quaterniond.FromEulerDegrees(90,0,0));
        GeometryRecipe recipe=name switch
        {
            "rib"=>new RibRecipe(angle.Result,Line(20,3,3,20,across),2,false),
            "pattern"=>new CurvePatternRecipe(box.Result,Line(0,0,60,0,RigidTransform3d.Identity),4,true,false),
            "pattern-fused"=>new CurvePatternRecipe(box.Result,Line(0,0,24,0,RigidTransform3d.Identity),4,true,true),
            "thicken"=>new ThickenRecipe(sheet.Result,2),
            "analyze"=>new SurfaceEditRecipe(SurfaceEditOperation.Analyze,[box.Result]),
            _=>new SurfaceEditRecipe(SurfaceEditOperation.Repair,[box.Result],1e-6)
        };
        var source=name=="rib"?angle.Result:name=="thicken"?sheet.Result:box.Result;
        using(var result=await Kernel.EvaluateAsync(recipe,f.Assets))
        {
            int followed=Followed(result,f.Assets,source);
            // The boolean union of the angle keeps 14 faces, all of which stay with the rib in place; overlapping copies split the other faces of the row.
            Assert.InRange(followed,name switch{"rib"=>14,"thicken"=>1,"pattern-fused"=>1,_=>6},name switch{"rib"=>14,"thicken"=>1,_=>6});
            Assert.DoesNotContain(result.Diagnostics,d=>d.Code=="HISTORY.UNSUPPORTED");
            // The same answer again, as the trace needs.
            using var replay=await Kernel.EvaluateAsync(recipe,f.Assets);
            Assert.Equal(result.TopologyHistory!.Entries.ToHashSet(),replay.TopologyHistory!.Entries.ToHashSet());
        }
    }

    [Theory][InlineData(false)][InlineData(true)]
    public async Task EverySewnSheetIsFollowed(bool solid)
    {
        await using var f=new Fixture();var faces=new List<FeatureDefinition>();
        (double,double,double)[] p=[(0,0,0),(10,0,0),(10,10,0),(0,10,0),(0,0,10),(10,0,10),(10,10,10),(0,10,10)];
        int[][] sides=[[0,3,2,1],[4,5,6,7],[0,1,5,4],[1,2,6,5],[2,3,7,6],[3,0,4,7]];
        foreach(var (side,i) in sides.Select((s,i)=>(s,i)).Take(solid?6:3))faces.Add(await f.Add("F"+i,Polygon([..side.Select(k=>p[k])])));
        using var result=await Kernel.EvaluateAsync(new SurfaceEditRecipe(SurfaceEditOperation.Sew,[..faces.Select(x=>x.Result)],1e-6,solid?1:0),f.Assets);
        Assert.Equal(solid?BodyKind.Solid:BodyKind.Sheet,result.Geometry.Kind);Assert.Equal(faces.Count,Followed(result,f.Assets,[..faces.Select(x=>x.Result)]));
        Assert.Contains(result.Diagnostics,d=>d.Code=="SURFACE.SEW");Assert.DoesNotContain(result.Diagnostics,d=>d.Code=="HISTORY.UNSUPPORTED");
        // Two edges sewn into one are not followed (which of them the result would be is not decided); free edges are.
        var history=result.TopologyHistory!;var targets=new HashSet<int>();int edges=0;
        for(int a=0;a<faces.Count;a++)foreach(var index in history.Entries.Where(e=>e.SourceArgument==a&&e.SourceKind==HistoryShapeKind.Edge).Select(e=>e.SourceIndex).Distinct())
        {var r=TopologyHistoryReduction.Resolve(history,a,index,HistoryShapeKind.Edge);if(r.Status==HistoryResolutionStatus.Resolved){edges++;targets.Add(r.Target!.FullTopologyIndex);}}
        Assert.Equal(solid?0:8,edges);Assert.Equal(edges,targets.Count);
    }

    [Theory][InlineData(0)][InlineData(1)]
    public async Task ATrimmedSheetIsFollowedAndTracedAcrossSaving(int keep)
    {
        await using var f=new Fixture();var sheet=await f.Add("Sheet",Polygon((0,0,0),(20,0,0),(20,10,0),(0,10,0)));var tool=await f.Add("Tool",new BoxRecipe(8,30,10,RigidTransform3d.Translate(-1,-10,-5)));
        var bodies=f.Session.Snapshot.Bodies.Values.ToDictionary(b=>b.Name);
        await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Trim,[bodies["Sheet"].Id,bodies["Tool"].Id],0,keep,"Trimmed"));
        var trimmed=f.Session.Snapshot.Features.Values.Single(x=>x.Name=="Trimmed");f.Session.Snapshot.Validate();Assert.NotNull(trimmed.TopologyHistory);
        using var shape=OcctGeometryBridge.ReadShape(sheet.Result,f.Assets);using var map=TopologySnapshot.Create(shape);
        var face=map.Topology.Single(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var selection=new ExactTopologySelection(f.Session.Snapshot.Id,sheet.Id,sheet.Result.Revision,sheet.Result.AssetId,map.Fingerprint,face.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        var traced=await Kernel.TraceExactAsync(f.Session.Snapshot,selection,trimmed.Id,f.Assets);Assert.Equal(HistoryResolutionStatus.Resolved,traced.Status);
        using var files=new TestFiles();var path=files.PathFor("trim.cadoryx");var storage=new CadDocumentStorage();await f.Session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal("0.7.22",manifest.ApplicationVersion);Assert.Contains(ExtendedModelingCapability.SurfaceHistory,manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,f.Assets))Assert.Equal(traced,await Kernel.TraceExactAsync(loaded.Snapshot,selection,trimmed.Id,f.Assets));
        // A map with swapped targets is not what the operation produces.
        var history=trimmed.TopologyHistory!;var pair=history.Entries.Where(e=>e.SourceArgument==0&&e.SourceKind==HistoryShapeKind.Edge&&e.ResultIndex is not null).GroupBy(e=>e.ResultIndex).Where(g=>g.Count()==1&&history.Entries.Count(e=>e.ResultIndex==g.Key)==1).Select(g=>g.Single()).Take(2).ToArray();
        var swapped=history with{Entries=[..history.Entries.Select(e=>e==pair[0]?e with{ResultIndex=pair[1].ResultIndex}:e==pair[1]?e with{ResultIndex=pair[0].ResultIndex}:e)]};
        var forged=f.Session.Snapshot with{Features=f.Session.Snapshot.Features.SetItem(trimmed.Id,trimmed with{TopologyHistory=swapped})};
        Assert.Equal("HISTORY.NATIVE_REPLAY_MISMATCH",(await Kernel.TraceExactAsync(forged,selection,trimmed.Id,f.Assets)).Diagnostic);
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.SurfaceHistory)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,f.Assets));
    }
}
