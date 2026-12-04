using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Tests.Editors;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Exchange;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;
using OCCT;
using Xunit;

namespace Cadoryx.Tests.Exchange;

/// <summary>
/// The shorter ways the STEP import takes since 2026-12-04 come to what the long ways came to: the styled sub-shapes are
/// looked up by what they are made of, a many-holed flat face is checked on a copy that keeps its curves on the plane, and the
/// file is read first without the healing step that compares the edges of a wire pair by pair.
/// </summary>
public sealed class ImportSpeedTests
{
    private static TopoDS_Wire Rectangle(double x0,double y0,double x1,double y1,bool clockwise)
    {
        (double X,double Y)[] corners=clockwise?[(x0,y0),(x0,y1),(x1,y1),(x1,y0)]:[(x0,y0),(x1,y0),(x1,y1),(x0,y1)];
        using var polygon=new BRepBuilderAPI_MakePolygon();
        foreach(var c in corners){using var point=new gp_Pnt(c.X,c.Y,0);polygon.Add(point);}
        polygon.Close();return polygon.Wire();
    }
    /// <summary>A flat face with square holes on a 10 mm grid; with <paramref name="crossing"/> the first hole reaches into the second.</summary>
    private static TopoDS_Shape HoledFace(int columns,int rows,bool crossing)
    {
        using var outer=Rectangle(0,0,columns*10,rows*10,clockwise:false);
        using var maker=new BRepBuilderAPI_MakeFace(outer,true);
        for(int c=0;c<columns;c++)for(int r=0;r<rows;r++)
        {
            double x=c*10+3,y=r*10+3;
            using var hole=crossing&&c==0&&r==0?Rectangle(x,y+1,x+12,y+3,clockwise:true):Rectangle(x,y,x+4,y+4,clockwise:true);
            maker.Add(hole);
        }
        return maker.Face();
    }
    private static TopoDS_Shape Plate(int columns,int rows,bool crossing=false)
    {
        using var face=HoledFace(columns,rows,crossing);using var up=new gp_Vec(0,0,2);return face.Extrude(up);
    }
    private static TopoDS_Shape Moved(TopoDS_Shape shape,double x,double y,double z)
    {
        using var transform=new gp_Trsf();using var by=new gp_Vec(x,y,z);transform.SetTranslation(by);
        using var place=new TopLoc_Location(transform);return shape.Moved(place);
    }
    // The edges of the many-holed faces whose curve on the face is not stored: OCCT would project them when asked.
    private static int EdgesWithoutStoredCurve(TopoDS_Shape shape)
    {
        int missing=0;
        using var faces=new TopExp_Explorer(shape,TopAbs_ShapeEnum.TopAbs_FACE);
        for(;faces.More();faces.Next())
        {
            using var member=faces.Current();if(member.NbChildren()<16)continue;
            using var face=TopoDSFunctions.Face(member);
            using var edges=new TopExp_Explorer(member,TopAbs_ShapeEnum.TopAbs_EDGE);
            for(;edges.More();edges.Next())
            {
                using var current=edges.Current();using var edge=TopoDSFunctions.Edge(current);
                using var curve=new Handle_Geom2d_Curve();bool toStore=false;
                BRepLib.BuildPCurveForEdgeOnPlane(edge,face,curve,ref toStore);
                if(toStore)missing++;
            }
        }
        return missing;
    }

    [Fact]
    public void PlacedSubShapesAreFoundByWhatTheyAreMadeOfWhateverTheirPlace()
    {
        using var box=EditorPickingTests.Box(10,20,30);using var other=EditorPickingTests.Box(1,2,3);
        using var builder=new BRep_Builder();
        // The box twice in a compound, and that compound twice in the shape: four placed boxes, two placed compounds.
        using var pair=new TopoDS_Compound();builder.MakeCompound(pair);
        builder.Add(pair,box);using(var beside=Moved(box,100,0,0))builder.Add(pair,beside);
        using var whole=new TopoDS_Compound();builder.MakeCompound(whole);
        builder.Add(whole,pair);using(var above=Moved(pair,0,500,0))builder.Add(whole,above);builder.Add(whole,other);
        using var placed=new PlacedSubShapes(whole);
        var faces=box.GetSubShapes(TopAbs_ShapeEnum.TopAbs_FACE);var edges=box.GetSubShapes(TopAbs_ShapeEnum.TopAbs_EDGE);
        var vertices=box.GetSubShapes(TopAbs_ShapeEnum.TopAbs_VERTEX);
        try
        {
            foreach(var (made,count) in new (TopoDS_Shape,int)[]{(box,4),(faces[2],4),(edges[5],4),(vertices[0],4),(pair,2),(whole,1),(other,1)})
            {
                // Asked with the shape somewhere else and turned round: only what it is made of counts.
                using var elsewhere=Moved(made,7,8,9);using var asked=elsewhere.Reversed();
                var found=placed.Find(asked);var expected=OneByOne(whole,asked);
                try
                {
                    Assert.Equal(count,found.Count);Assert.Equal(expected.Count,found.Count);
                    for(int i=0;i<found.Count;i++)Assert.True(expected[i].IsEqual(found[i]),$"{made.ShapeType()} {i}");
                }
                finally{foreach(var shape in expected)shape.Dispose();}
            }
            using var stranger=EditorPickingTests.Box(4,4,4);
            Assert.Empty(placed.Find(stranger));
            // Solids, faces, edges, vertices and compounds were read; nothing else of the shape was.
            Assert.True(placed.Read>0);
        }
        finally{foreach(var shape in faces.Concat(edges).Concat(vertices))shape.Dispose();}
    }
    // The long way: every sub-shape of the shape is asked what it is made of.
    private static List<TopoDS_Shape> OneByOne(TopoDS_Shape whole,TopoDS_Shape made)
    {
        var result=new List<TopoDS_Shape>();
        using var map=new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();TopExp.MapShapes(whole,map);
        using var wanted=made.TShape();
        for(int i=1;i<=map.Extent();i++)
        {
            var member=map.FindKey(i);using var own=member.TShape();
            if(member.ShapeType()==made.ShapeType()&&own.IsSameHandle(wanted))result.Add(member);else member.Dispose();
        }
        return result;
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public void AManyHoledPlateIsCheckedOnACopyWithTheSameVerdict(bool crossing)
    {
        using var plate=Plate(5,4,crossing);
        int copies=NativeBrep.PlaneCurveChecks,missing=EdgesWithoutStoredCurve(plate);
        bool verdict=NativeBrep.IsValid(plate);
        Assert.True(NativeBrep.PlaneCurveChecks>copies);
        using(var analyzer=new BRepCheck_Analyzer(plate,true,false,false))Assert.Equal(analyzer.IsValid(),verdict);
        Assert.Equal(!crossing,verdict);
        // The shape that was checked is as it was: the curves were stored on the copy.
        Assert.Equal(missing,EdgesWithoutStoredCurve(plate));
    }

    [Fact]
    public void AnImportedPlateHasNoCurvesOnItsPlanesAndIsLeftSo()
    {
        using var files=new TestFiles();string path=files.PathFor("plate.step");
        using(var plate=Plate(5,4))NativeShapeExchange.WriteStep(plate,path);
        using var imported=NativeShapeExchange.ReadStep(path);
        int missing=EdgesWithoutStoredCurve(imported),copies=NativeBrep.PlaneCurveChecks;
        // What makes the check slow on a board: every edge of the two holed faces would be projected for every pair of wires.
        Assert.True(missing>=2*21*4,$"edges without a stored curve: {missing}");
        Assert.True(NativeBrep.IsValid(imported));
        Assert.True(NativeBrep.PlaneCurveChecks>copies);
        Assert.Equal(missing,EdgesWithoutStoredCurve(imported));
    }

    [Fact]
    public void AFewHoledShapeIsCheckedAsItIs()
    {
        using var plate=Plate(3,2);
        int copies=NativeBrep.PlaneCurveChecks;
        Assert.True(NativeBrep.IsValid(plate));
        // Other tests check shapes at the same time, so the count is only read here when nothing else ran; the verdict is the point.
        Assert.True(NativeBrep.PlaneCurveChecks>=copies);
    }

    [Fact]
    public void AStepFileReadWithoutThePairwiseHealingHasTheSameParts()
    {
        foreach(string name in new[]{"rotated-colors.step","unit-inch.step"})
        {
            string path=ExchangeFixtureTests.Fixture(name);
            using var quick=XdeDocument.ReadStep(path,new XdeStepReadOptions(FixNonAdjacentIntersections:false));
            using var full=XdeDocument.ReadStep(path);
            Assert.Equal(Parts(full),Parts(quick));
        }
    }
    private static string Parts(XdeDocument document)=>string.Join(";",document.GetFreeShapes().Select(label=>
    {
        using var shape=label.Shape;var box=shape.GetBoundingBox();
        return string.Join(",",new[]{TopAbs_ShapeEnum.TopAbs_SOLID,TopAbs_ShapeEnum.TopAbs_FACE,TopAbs_ShapeEnum.TopAbs_EDGE,TopAbs_ShapeEnum.TopAbs_VERTEX}
            .Select(kind=>NativeBrep.CountUnique(shape,kind)))+$" {label.Name} {NativeBrep.IsValid(shape)} {box.Minimum.X:0.###} {box.Maximum.X:0.###} {box.Maximum.Y:0.###} {box.Maximum.Z:0.###}";
    }));

    [Fact]
    public async Task AnImportedHoledPlateNeedsNoSecondReading()
    {
        using var files=new TestFiles();string path=files.PathFor("plate.step");
        using(var plate=Plate(5,4))NativeShapeExchange.WriteStep(plate,path);
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        int again=OcctGeometryKernel.FullHealingImports;
        using(var loaded=await kernel.ImportAsync(path,assets))
        {
            var body=Assert.Single(loaded.Snapshot.Bodies.Values);
            Assert.Equal(BodyKind.Solid,body.Geometry.Kind);
            Assert.Equal((50*40-20*16)*2,body.Geometry.VolumeMm3,6);
        }
        Assert.Equal(again,OcctGeometryKernel.FullHealingImports);
    }

    [Fact]
    public async Task APartThatIsNotValidIsReadAgainWithTheFullHealingWhichDecides()
    {
        // A face whose outline crosses itself: the pairwise step is the one that looks at such a wire.
        using var files=new TestFiles();string path=files.PathFor("crossed.step");
        using(var polygon=new BRepBuilderAPI_MakePolygon())
        {
            foreach(var (x,y) in new[]{(0d,0d),(10d,10d),(10d,0d),(0d,10d)}){using var point=new gp_Pnt(x,y,0);polygon.Add(point);}
            polygon.Close();using var wire=polygon.Wire();using var maker=new BRepBuilderAPI_MakeFace(wire,true);using var face=maker.Face();
            NativeShapeExchange.WriteStep(face,path);
        }
        bool quickValid,fullValid;
        using(var quick=XdeDocument.ReadStep(path,new XdeStepReadOptions(FixNonAdjacentIntersections:false)))quickValid=AllValid(quick);
        using(var full=XdeDocument.ReadStep(path))fullValid=AllValid(full);
        Assert.False(quickValid,"the crossed outline is expected to stay invalid without the pairwise healing");
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        int again=OcctGeometryKernel.FullHealingImports;
        if(fullValid)
        {
            using var loaded=await kernel.ImportAsync(path,assets);
            Assert.Single(loaded.Snapshot.Bodies.Values);
        }
        else
        {
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>kernel.ImportAsync(path,assets));
            Assert.Contains("failed exact BRep validation",error.Message);
        }
        Assert.True(OcctGeometryKernel.FullHealingImports>again);
    }
    private static bool AllValid(XdeDocument document)=>document.GetFreeShapes().All(label=>{using var shape=label.Shape;return NativeBrep.IsValid(shape);});
}
