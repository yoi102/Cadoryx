using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Xunit;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Native;

public sealed class NativeConstructionSemanticsTests
{
    private static global::OCCT.TopoDS_Wire CircleWire(double z)
    {
        using var center=new global::OCCT.gp_Pnt(0,0,z);
        using var normal=new global::OCCT.gp_Dir(0,0,1);
        using var x=new global::OCCT.gp_Dir(1,0,0);
        using var axis=new global::OCCT.gp_Ax2(center,normal,x);
        using var circle=new global::OCCT.gp_Circ(axis,2);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle);using var edge=maker.Edge();
        using var wire=new global::OCCT.BRepBuilderAPI_MakeWire(edge);return wire.Wire();
    }

    [Fact]
    public void CompoundFixtureRetainsBothDistinctAndRepeatedOccurrencesAfterInputsDispose()
    {
        using var box=NativePrimitiveFixtures.CreateBox(2,3,4);
        using var first=NativeConstructionFixtures.CreateCompound([box]);
        using var second=NativeConstructionFixtures.CreateCompound([box]);
        using var combined=NativeConstructionFixtures.CreateCompound([first,second]);
        var before=combined.GetTopologySummary();box?.Dispose();first?.Dispose();second?.Dispose();
        var after=combined.GetTopologySummary();Assert.Equal(before,after);
        Assert.Equal(1,after.UniqueCounts.SolidCount);Assert.Equal(2,after.OccurrenceCounts.SolidCount);
    }

    [Fact]
    public void CompoundRawInitializationAndSnapshotReassignmentStayExplicit()
    {
        using var compound=new global::OCCT.TopoDS_Compound();using var empty=new global::OCCT.TopoDS_Shape(compound);
        using var builder=new global::OCCT.TopoDS_Builder();Assert.True(empty.IsNull());builder.MakeCompound(compound);
        // A TopoDS value copy taken before MakeCompound stays null (C++ value semantics), and TopoDS_Builder::Add
        // on a null shape is undefined in release OCCT; add through a copy that shares the new TShape instead.
        Assert.True(empty.IsNull());using var alias=new global::OCCT.TopoDS_Shape(compound);
        using var first=new global::OCCT.TopoDS_Shape(compound);using var box=NativePrimitiveFixtures.CreateBox(2,3,4);
        builder.Add(alias,box);Assert.Equal(1,first.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID));
        builder.MakeCompound(compound);using var second=new global::OCCT.TopoDS_Shape(compound);
        Assert.Equal(0,second.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID));Assert.Equal(1,first.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID));
    }

    [Fact]
    public void LoftDiagnosticFixtureBuildsOriginalSolidAndShellWithoutLosingInputLifetime()
    {
        using var lower=CircleWire(0);using var upper=CircleWire(5);
        using var solid=NativeConstructionFixtures.CreateLoft([lower,upper],true,true);
        using var shell=NativeConstructionFixtures.CreateLoft([lower,upper],false,true);
        lower?.Dispose();upper?.Dispose();Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,solid.ShapeType());Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL,shell.ShapeType());
        Assert.InRange(solid.GetBoundingBox().SizeZ,4.99999,5.00001);
        Assert.InRange(shell.GetBoundingBox().SizeZ,4.99999,5.00001);
    }

    [Fact]
    public void LoftNativeSettingsAndReferenceOutputsDoNotPerformAnImplicitBuild()
    {
        using var loft=new global::OCCT.BRepOffsetAPI_ThruSections(false,false,1e-6);Assert.False(loft.IsDone());
        loft.SetCriteriumWeight(1,2,3);loft.SetMaxDegree(6);loft.SetMutableInput(false);loft.CheckCompatibility(false);
        double a=-1,b=-2,c=-3;loft.CriteriumWeight(ref a,ref b,ref c);
        Assert.Equal((1d,2d,3d),(a,b,c));Assert.Equal(6,loft.MaxDegree());Assert.False(loft.IsMutableInput());
        Assert.False(loft.IsDone());
    }

    [Fact]
    public void PipeFixtureRetainsSolidAndOriginalFirstLastQueriesRemainIndependent()
    {
        using var start=new global::OCCT.gp_Pnt(0,0,0);using var end=new global::OCCT.gp_Pnt(0,0,5);
        using var edgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(start,end);
        using var edge=edgeMaker.Edge();using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire(edge);using var spine=wireMaker.Wire();
        using var circle=CircleWire(0);using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(circle,true);using var profile=faceMaker.Face();
        using var fixture=NativeConstructionFixtures.CreatePipe(spine,profile);
        using var maker=new global::OCCT.BRepOffsetAPI_MakePipe(spine,profile,global::OCCT.GeomFill_Trihedron.GeomFill_IsCorrectedFrenet,false);
        Assert.True(maker.IsDone());using var first=maker.FirstShape();using var last=maker.LastShape();
        maker?.Dispose();spine?.Dispose();profile?.Dispose();Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,fixture.ShapeType());
        Assert.InRange(first.GetBoundingBox().Minimum.Z,-1e-5,1e-5);Assert.InRange(last.GetBoundingBox().Minimum.Z,4.99999,5.00001);
    }

    [Fact]
    public void SewingFixturePreservesAllSixFacesAfterInputsAndSharedOwnerDispose()
    {
        using var box=NativePrimitiveFixtures.CreateBox(2,3,4);var faces=box.GetFaces();
        try
        {
            using var result=NativeConstructionFixtures.Sew(faces);
            foreach(var face in faces)face?.Dispose();box?.Dispose();
            Assert.Equal(6,result.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));var b=result.GetBoundingBox();
            Assert.InRange(b.SizeX,1.99999,2.00001);Assert.InRange(b.SizeY,2.99999,3.00001);Assert.InRange(b.SizeZ,3.99999,4.00001);
        }
        finally{foreach(var face in faces)face?.Dispose();}
    }

    [Fact]
    public void SewingEmptyOriginalResultsAreNullBeforeAndAfterExplicitPerform()
    {
        using var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6,true,true,true,false);using var before=sewing.SewedShape();
        Assert.True(before.IsNull());using var progress=new global::OCCT.Message_ProgressRange();sewing.Perform(progress);
        using var after=sewing.SewedShape();sewing?.Dispose();Assert.True(before.IsNull());Assert.True(after.IsNull());
    }

    [Fact(Skip="OCCT.CSharp.Wrapper proxies are not SafeHandles: a call racing Dispose is undefined (native use-after-free), not ObjectDisposedException.")]
    public async Task SharedSewingSafeHandleQueryAndReleaseCompleteAll64Rounds()
    {
        for(int round=0;round<64;round++)
        {
            using var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6,true,true,true,false);using var gate=new Barrier(2);
            var task=Task.Run(()=>{gate.SignalAndWait();try{using var result=sewing.SewedShape();Assert.True(result.IsNull());}catch(ObjectDisposedException){}});
            gate.SignalAndWait();sewing?.Dispose();await task;
        }
    }
}
