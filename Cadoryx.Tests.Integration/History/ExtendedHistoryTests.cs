using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.History;

/// <summary>The faces, edges and vertices of one source followed through extrusions, shells, offsets, scales and splits.</summary>
public sealed class ExtendedHistoryTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static SketchProfile Square(double s)=>new([new(0,0),new(s,0),new(s,s),new(0,s)]);
    private sealed class Box:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public FeatureDefinition Source=>Session.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe);
        public static async Task<Box> Create(){var f=new Box();f.Session=new(DocumentSnapshot.Create("History"),f.Assets,Kernel,new InlineSessionDispatcher());await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Box"));return f;}
        public ExactTopologySelection Pick(FeatureDefinition feature,HistoryShapeKind kind,Func<ModelBounds,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(feature.Result,Assets);using var map=TopologySnapshot.Create(shape);
            var native=kind==HistoryShapeKind.Face?OCCT.TopAbs_ShapeEnum.TopAbs_FACE:OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
            var item=map.Topology.Single(t=>{if(t.Kind!=native)return false;using var s=map.CopySubshape(t.Selection);return choose(s.GetBoundingBox());});
            return new(Session.Snapshot.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,item.Selection.Index,kind,OcctGeometryKernel.HistoryAdapterVersion);
        }
        public ExactTopologySelection Top=>Pick(Source,HistoryShapeKind.Face,b=>b.Minimum.Z>19.9);
        public ExactTopologySelection Left=>Pick(Source,HistoryShapeKind.Face,b=>b.Maximum.X<.1);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static (Vector3d Normal,double Offset)? Plane(TopologySnapshot map,int index)
    {
        using var face=map.CopySubshape(map.Select(index));var s=face.GetFaceSurfaceSnapshot();
        if(s.SurfaceType!=OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return null;
        var p=face.EvaluateFace((s.FirstUParameter+s.LastUParameter)/2,(s.FirstVParameter+s.LastVParameter)/2);
        var n=new Vector3d(p.Normal.X,p.Normal.Y,p.Normal.Z).Normalized();return (n,n.Dot(new(p.Point.X,p.Point.Y,p.Point.Z)));
    }
    public static readonly string[] Operations=["cut","fuse","through","next","two-sides","shell","shell-walls","offset-in","offset-out","face-offset","scale","split","move","thin-wall","side-draft"];
    public static TheoryData<string> Cases=>[..Operations];
    private static GeometryRecipe Recipe(Box f,string name)
    {
        var g=f.Source.Result;var top=RigidTransform3d.Translate(5,6,20);
        return name switch
        {
            "cut"=>new ExtrudeRecipe(Square(8),6,top,new(ExtrusionSide.Negative,Operation:ExtrusionOperation.Cut,Source:g)),
            "fuse"=>new ExtrudeRecipe(Square(8),6,top,new(Operation:ExtrusionOperation.Fuse,Source:g)),
            "through"=>new ExtrudeRecipe(Square(8),0,top,new(ExtrusionSide.Negative,Operation:ExtrusionOperation.Cut,Source:g,Termination:ExtrusionTermination.Through)),
            "next"=>new ExtrudeRecipe(Square(8),0,RigidTransform3d.Translate(5,6,-10),new(Operation:ExtrusionOperation.Fuse,Source:g,Termination:ExtrusionTermination.Next)),
            "two-sides"=>new ExtrudeRecipe(Square(8),6,top,new(ExtrusionSide.TwoSides,3,ExtrusionOperation.Fuse,Source:g)),
            "shell"=>new ShellRecipe(g,[f.Top],2),
            "shell-walls"=>new ShellRecipe(g,[f.Top],2){FaceThicknesses=[new(f.Left,5)]},
            "offset-in"=>new SolidOffsetRecipe(g,-2),
            "offset-out"=>new SolidOffsetRecipe(g,2){SharpCorners=true},
            "face-offset"=>new FaceOffsetRecipe(g,[f.Top],3),
            "scale"=>new ScaleRecipe(g,1.5,new(10,0,0)),
            "move"=>new TransformRecipe(g,new(new(7,8,9),Quaterniond.FromEulerDegrees(0,0,90))),
            "thin-wall"=>new ThinWallRecipe(g,RigidTransform3d.Identity,3),
            "side-draft"=>new SideDraftRecipe(g,RigidTransform3d.Identity,.1),
            _=>new SplitRecipe(g,new(new(15,0,0),Quaterniond.FromEulerDegrees(0,90,0)),true)
        };
    }

    [Theory,MemberData(nameof(Cases))]
    public async Task EverySourceFaceLeadsToItsOwnGeometry(string name)
    {
        await using var f=await Box.Create();var recipe=Recipe(f,name);
        using var result=await Kernel.EvaluateAsync(recipe,f.Assets);
        Assert.True(result.TopologyHistory is not null,string.Join("; ",result.Diagnostics.Select(d=>d.Message)));
        var history=result.TopologyHistory;Assert.Equal(1,history.ArgumentCount);
        using var before=OcctGeometryBridge.ReadShape(f.Source.Result,f.Assets);using var source=TopologySnapshot.Create(before);
        using var after=OcctGeometryBridge.ReadShape(result.Geometry,f.Assets);using var map=TopologySnapshot.Create(after);
        // Where the plane of each source face goes: null when the operation removes the face.
        (Vector3d Normal,double Offset)? Expected((Vector3d Normal,double Offset) p)=>name switch
        {
            "offset-in"=>(p.Normal,p.Offset-2),"offset-out"=>(p.Normal,p.Offset+2),
            "face-offset"=>(p.Normal,p.Normal.Z>.5?p.Offset+3:p.Offset),
            "scale"=>(p.Normal,1.5*(p.Offset-10*p.Normal.X)+10*p.Normal.X),
            "split"=>p.Normal.X<-.5?null:p,
            "move"=>(new(-p.Normal.Y,p.Normal.X,p.Normal.Z),p.Offset+new Vector3d(-p.Normal.Y,p.Normal.X,p.Normal.Z).Dot(new(7,8,9))),
            _=>p
        };
        int followed=0;
        foreach(var item in source.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            var before2=Plane(source,item.Selection.Index)!.Value;
            var resolution=TopologyHistoryReduction.Resolve(history,item.Selection.Index,HistoryShapeKind.Face);
            if(name=="side-draft"&&Math.Abs(before2.Normal.Z)<.5)
            {
                // The native draft reports a tilted face as generated, so it is not followed by itself.
                Assert.Equal(HistoryResolutionStatus.Generated,resolution.Status);continue;
            }
            if(Expected(before2) is not {} expected){Assert.Equal(HistoryResolutionStatus.Deleted,resolution.Status);continue;}
            Assert.True(resolution.Status==HistoryResolutionStatus.Resolved,$"{before2}: {resolution}");
            var actual=Plane(map,resolution.Target!.FullTopologyIndex)!.Value;
            Assert.True((actual.Normal-expected.Normal).Length<1e-9&&Math.Abs(actual.Offset-expected.Offset)<1e-7,$"{before2} -> {actual}, not {expected}");followed++;
        }
        Assert.Equal(name switch{"split"=>5,"side-draft"=>2,_=>6},followed);
        // Every edge that is followed stays between images of its own two faces.
        foreach(var item in source.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
        {
            var resolution=TopologyHistoryReduction.Resolve(history,item.Selection.Index,HistoryShapeKind.Edge);
            if(resolution.Status!=HistoryResolutionStatus.Resolved)continue;
            using var edge=source.CopySubshape(item.Selection);using var image=map.CopySubshape(map.Select(resolution.Target!.FullTopologyIndex));
            var a=edge.GetBoundingBox();var b=image.GetBoundingBox();
            if(name is "cut" or "fuse" or "through" or "next" or "two-sides" or "shell" or "shell-walls" or "thin-wall")
                Assert.True((new Vector3d(a.Minimum.X,a.Minimum.Y,a.Minimum.Z)-new Vector3d(b.Minimum.X,b.Minimum.Y,b.Minimum.Z)).Length<1e-6);
            if(name=="scale")Assert.Equal(1.5*(a.Maximum.X-a.Minimum.X),b.Maximum.X-b.Minimum.X,5);
        }
    }

    /// <summary>One face and one edge of the box, followed by the kernel's exact trace through a chain of the new operations.</summary>
    [Fact]
    public async Task AFaceAndAnEdgeCrossAChainOfExtendedOperations()
    {
        await using var f=await Box.Create();var box=f.Source;var session=f.Session;
        var left=f.Left;var corner=f.Pick(box,HistoryShapeKind.Edge,b=>b.Minimum.X>39.9&&b.Minimum.Y>29.9);
        await session.ExecuteAsync(new AddExtrusionCommand((ExtrudeRecipe)Recipe(f,"cut"),"Cut",targetBody:box.OutputBodyId));
        var cut=session.Snapshot.Features.Values.Single(x=>x.Recipe is ExtrudeRecipe);
        await session.ExecuteAsync(BodyEditCommands.Move(cut.OutputBodyId,RigidTransform3d.Translate(5,0,0),false));
        var move=session.Snapshot.Features.Values.Single(x=>x.Recipe is TransformRecipe);
        await session.ExecuteAsync(BodyEditCommands.Scale(move.OutputBodyId,2,new(0,0,0)));
        var last=session.Snapshot.Features.Values.Single(x=>x.Recipe is ScaleRecipe);session.Snapshot.Validate();
        Assert.All(new[]{cut,move,last},x=>Assert.NotNull(x.TopologyHistory));
        var face=await Kernel.TraceExactAsync(session.Snapshot,left,last.Id,f.Assets);var edge=await Kernel.TraceExactAsync(session.Snapshot,corner,last.Id,f.Assets);
        Assert.Equal(HistoryResolutionStatus.Resolved,face.Status);Assert.Equal(3,face.CompletedSteps);Assert.Equal(HistoryResolutionStatus.Resolved,edge.Status);
        using(var shape=OcctGeometryBridge.ReadShape(last.Result,f.Assets))using(var map=TopologySnapshot.Create(shape))
        {
            var plane=Plane(map,face.Target!.FullTopologyIndex)!.Value;Assert.Equal(-1,plane.Normal.X,9);Assert.Equal(-10,plane.Offset,7);
            using var found=map.CopySubshape(map.Select(edge.Target!.FullTopologyIndex));var b=found.GetBoundingBox();Assert.Equal(90,b.Maximum.X,5);Assert.Equal(60,b.Maximum.Y,5);
        }
        using var files=new TestFiles();var path=files.PathFor("extended.cadoryx");var storage=new CadDocumentStorage();await session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Equal(ExtendedModelingCapability.ExtendedHistoryVersion,manifest.ApplicationVersion);Assert.Contains(ExtendedModelingCapability.ExtendedHistory,manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,f.Assets))Assert.Equal(face,await Kernel.TraceExactAsync(loaded.Snapshot,left,last.Id,f.Assets));
        // A swapped map is not what the operation produces.
        var history=cut.TopologyHistory!;var faces=history.Entries.Where(e=>e.SourceKind==HistoryShapeKind.Face&&e.Evolution==TopologyEvolution.Unchanged).Take(2).ToArray();
        var swapped=history with{Entries=[..history.Entries.Select(e=>e==faces[0]?e with{ResultIndex=faces[1].ResultIndex}:e==faces[1]?e with{ResultIndex=faces[0].ResultIndex}:e)]};
        var forged=session.Snapshot with{Features=session.Snapshot.Features.SetItem(cut.Id,cut with{TopologyHistory=swapped})};
        Assert.Equal("HISTORY.NATIVE_REPLAY_MISMATCH",(await Kernel.TraceExactAsync(forged,left,cut.Id,f.Assets)).Diagnostic);
        // A changed source makes the selection stale; undo restores it.
        await session.ExecuteAsync(new RecomputeCommand(box.Id,new BoxRecipe(41,30,20,RigidTransform3d.Identity)));
        Assert.Equal(HistoryResolutionStatus.Stale,(await Kernel.TraceExactAsync(session.Snapshot,left,last.Id,f.Assets)).Status);
        await session.UndoAsync();Assert.Equal(face,await Kernel.TraceExactAsync(session.Snapshot,left,last.Id,f.Assets));
    }

    [Fact]
    public async Task ACopyOrABodyWithoutAFeatureCarriesNoHistory()
    {
        await using var f=await Box.Create();
        await f.Session.ExecuteAsync(BodyEditCommands.Move(f.Source.OutputBodyId,RigidTransform3d.Translate(50,0,0),true));
        var copy=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is TransformRecipe);Assert.Empty(copy.Inputs);Assert.Null(copy.TopologyHistory);f.Session.Snapshot.Validate();
        await f.Session.ExecuteAsync(BodyEditCommands.EditFeature(f.Session.Snapshot,copy.Id,((TransformRecipe)copy.Recipe) with{Transform=RigidTransform3d.Translate(60,0,0)}));
        Assert.Null(f.Session.Snapshot.Features[copy.Id].TopologyHistory);f.Session.Snapshot.Validate();
    }

    [Fact]
    public async Task ExtrusionsThatDependOnMoreThanTheirTargetKeepExplicitReselection()
    {
        await using var f=await Box.Create();
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,5,RigidTransform3d.Translate(0,0,40)),"Other",f.Source.PartId));
        var other=f.Session.Snapshot.Features.Values.Single(x=>x.Name=="Other");var face=f.Pick(other,HistoryShapeKind.Face,b=>b.Maximum.Z<40.1);
        var recipe=new ExtrudeRecipe(Square(8),0,RigidTransform3d.Translate(5,6,20),new(Operation:ExtrusionOperation.Fuse,Source:f.Session.Snapshot.Features.Values.First(x=>x.Name!="Other").Result,
            Termination:ExtrusionTermination.PlanarFace,LimitFace:face,LimitGeometry:other.Result));
        using var result=await Kernel.EvaluateAsync(recipe,f.Assets);
        Assert.Null(result.TopologyHistory);Assert.Contains(result.Diagnostics,d=>d.Code=="HISTORY.UNSUPPORTED");
    }
}
