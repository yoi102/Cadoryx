using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Features;

/// <summary>Conical bends: exact folded solids, exact developed blanks, and unfolding of imported ones.</summary>
public sealed class SheetMetalConeTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    private static SheetMetalFlange Cone(int edge,double start,double end,double angle=90,SheetMetalBendDirection direction=SheetMetalBendDirection.Up,double length=20)=>
        new(edge,length,angle,direction){StartRadius=start,EndRadius=end};
    private static SheetMetalRecipe Part(double k,params SheetMetalFlange[] flanges)=>new(Rectangle,2,1,k,[..flanges],RigidTransform3d.Identity);
    private static async Task<CadDocumentSession> Session(GeometryRecipe recipe)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Cone"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe,"Sheet"));return session;
    }
    private static GeometryAssetRef Geometry(CadDocumentSession session)=>session.Snapshot.Bodies.Values.Single().Geometry;

    [Theory]
    [InlineData(2,12,90,SheetMetalBendDirection.Up)]
    [InlineData(12,2,90,SheetMetalBendDirection.Up)]
    [InlineData(5,25,60,SheetMetalBendDirection.Down)]
    [InlineData(0,10,120,SheetMetalBendDirection.Up)]
    [InlineData(7,7,90,SheetMetalBendDirection.Down)]
    public async Task AFoldedConeHasItsAngleAndVolume(double start,double end,double angle,SheetMetalBendDirection direction)
    {
        var recipe=Part(0.44,Cone(0,start,end,angle,direction));await using var session=await Session(recipe);var bend=recipe.Bend(recipe.Flanges[0]);
        Assert.Equal(2*(6000+2000)+bend.Volume,Geometry(session).VolumeMm3,4);
        using var shape=OcctGeometryBridge.ReadShape(Geometry(session),session.Assets);
        var faces=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);var normals=new List<Vector3d>();double inner=0;int cones=0;
        foreach(var f in faces)
        {
            using var face=global::OCCT.TopoDSFunctions.Face(f);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
            if(surface.GetType()==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)cones++;
            double area=f.InspectProperties(MassPropertyKind.Area).Mass;
            // The two sides of the wall: 100 × 20.
            if(surface.GetType()==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane&&Math.Abs(area-2000)<1e-6){using var plane=surface.Plane();using var axis=plane.Axis();using var d=axis.Direction();normals.Add(new(d.X(),d.Y(),d.Z()));}
            inner+=area;f.Dispose();
        }
        Assert.Equal(2,normals.Count);Assert.All(normals,n=>Assert.Equal(Math.Abs(Math.Cos(angle*Math.PI/180)),Math.Abs(n.Z),9));
        Assert.Equal(start==end?0:4,cones);// two skins and the two ends, square to the sheet
    }

    [Theory][InlineData(2,12,SheetMetalBendDirection.Up)][InlineData(12,2,SheetMetalBendDirection.Down)][InlineData(0,8,SheetMetalBendDirection.Up)]
    public async Task TheBlankIsTheDevelopmentOfTheNeutralCone(double start,double end,SheetMetalBendDirection direction)
    {
        // With K = 0 the neutral surface is the inner skin, whose area the kernel measures.
        var recipe=Part(0,Cone(0,start,end,75,direction));await using var folded=await Session(recipe);
        using var shape=OcctGeometryBridge.ReadShape(Geometry(folded),folded.Assets);
        var areas=new List<double>();
        foreach(var f in shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            using var face=global::OCCT.TopoDSFunctions.Face(f);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
            // The ends of the bend are steep cones; its skins are shallow ones.
            if(surface.GetType()==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone){using var cone=surface.Cone();if(Math.Abs(cone.SemiAngle())<Math.PI/4)areas.Add(f.InspectProperties(MassPropertyKind.Area).Mass);}
            f.Dispose();
        }
        var bend=recipe.Bend(recipe.Flanges[0]);Assert.Equal(2,areas.Count);Assert.Equal(areas.Min(),bend.FlatArea,6);
        Assert.Equal((bend.AllowanceAt(0)+bend.AllowanceAt(100))/2*100,bend.FlatArea,6);
        await using var flat=await Session(recipe with{Flat=true});Assert.Equal(2*recipe.FlatArea,Geometry(flat).VolumeMm3,4);
        Assert.Equal(2,Geometry(flat).Bounds.Max.Z-Geometry(flat).Bounds.Min.Z,5);
        var row=recipe.BendTable().Single();Assert.True(row.IsConical);Assert.Equal((start,end),(row.InnerRadius,row.EndRadius));Assert.Equal(start/(double)end,row.Allowance/row.EndAllowance,9);
    }

    [Theory]
    [InlineData(2,12,90,SheetMetalBendDirection.Up,0.44,0)]
    [InlineData(12,2,90,SheetMetalBendDirection.Up,0.44,1)]
    [InlineData(3,18,60,SheetMetalBendDirection.Down,0.3,0)]
    [InlineData(20,6,110,SheetMetalBendDirection.Down,0.5,1)]
    [InlineData(0,8,90,SheetMetalBendDirection.Up,0.0,0)]
    public async Task AnImportedConicalBendUnfoldsToTheNativeBlank(double start,double end,double angle,SheetMetalBendDirection direction,double k,int face)
    {
        var folded=Part(k,Cone(0,start,end,angle,direction),new(2,15));var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Unfold"),assets,kernel,new InlineSessionDispatcher());
        using(var shape=kernel.SheetMetalShape(folded,CancellationToken.None))
        {
            using var stored=OcctGeometryBridge.StoreShape(shape,assets);await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"Imported"));
        }
        await session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Unfold,[session.Snapshot.Bodies.Values.Single().Id],k,face,"Flat"));
        await using var native=await Session(folded with{Flat=true});var flat=Geometry(session);
        Assert.Equal(2*folded.FlatArea,flat.VolumeMm3,3);
        double[] Size(GeometryAssetRef g)=>[g.Bounds.Max.X-g.Bounds.Min.X,g.Bounds.Max.Y-g.Bounds.Min.Y];
        Assert.All(Size(flat).Order().Zip(Size(Geometry(native)).Order()),p=>Assert.Equal(p.Second,p.First,3));
    }

    [Fact]
    public async Task TheOutlineSenseKeepsStartAndEnd()
    {
        // The bottom edge, walked right to left: its start is at x = 100.
        var reversed=new SheetMetalRecipe([new(0,0),new(0,60),new(100,60),new(100,0)],2,1,0.44,[Cone(3,2,12)],RigidTransform3d.Identity);
        var forward=Part(0.44,Cone(0,12,2));
        await using var a=await Session(reversed);await using var b=await Session(forward);
        Assert.Equal(Geometry(b).VolumeMm3,Geometry(a).VolumeMm3,5);
        Assert.Equal(Geometry(b).Bounds.Max.X,Geometry(a).Bounds.Max.X,5);Assert.Equal(Geometry(b).Bounds.Min.X,Geometry(a).Bounds.Min.X,5);
        Assert.Equal(2,reversed.BendTable().Single().InnerRadius);Assert.Equal(reversed.BendTable().Single().Allowance,forward.BendTable().Single().EndAllowance,9);
    }

    [Fact]
    public void ImpossibleConesAreRefused()
    {
        foreach(var bad in new[]{Part(0.4,Cone(1,0,61)),Part(0.4,Cone(0,-1,5)),Part(0.4,Cone(0,2,12,175)),Part(0.4,Cone(1,2,5)) with{Bulges=[0,0.5,0,0]},Part(0.4,new SheetMetalFlange(0,20){EndRadius=double.NaN})})
            Assert.Throws<CadValidationException>(bad.Validate);
        // Without a taper every angle up to the hem is reached, and such a flange does not close a corner.
        Part(0.4,Cone(0,3,3,180)).Validate();
        Assert.Empty((Part(0.4,Cone(0,1,1),new(1,20)) with{CloseCorners=true}).ClosedCorners());
    }

    [Fact]
    public async Task RadiiAreStoredWithTheirCapabilityAndAreParameters()
    {
        foreach(bool own in new[]{true,false})
        {
            var recipe=own?Part(0.44,new SheetMetalFlange(0,20){EndRadius=9},new(2,15)):Part(0.44,new SheetMetalFlange(0,20));
            await using var session=await Session(recipe);var feature=session.Snapshot.Features.Values.Single();
            Assert.Equal(own,ParameterTargets.All(session.Snapshot).Any(t=>t.Property=="Flange0.EndRadius"));
            if(own)
            {
                var r=new CadParameter(Guid.NewGuid(),"r",ParameterDimension.Length,"14 mm");
                await session.ExecuteAsync(new SetParametersCommand(new([r],[new ParameterBinding(Guid.NewGuid(),r.Id,ParameterTarget.Feature(feature.Id,"Flange0.EndRadius"))])));
            }
            using var files=new TestFiles();string path=files.PathFor("cone.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
            Assert.Equal(own,CadoryxArchive.Manifest(path).RequiredCapabilities.Contains(ExtendedModelingCapability.FlangeRadii));
            using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
            var saved=Assert.IsType<SheetMetalRecipe>(loaded.Snapshot.Features.Values.Single().Recipe);
            Assert.Equal(own?[new SheetMetalFlange(0,20){EndRadius=14},new(2,15)]:recipe.Flanges.ToArray(),saved.Flanges.ToArray());
        }
    }
}
