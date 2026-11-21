using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Drawings;

public sealed class DrawingAuxiliaryViewTests
{
    [Fact]
    public async Task AnAuxiliaryViewProjectsAlongItsOwnDirectionWithoutCutting()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Aux"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var id=Guid.NewGuid();var direction=new Vector3d(1,1,0).Normalized();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Aux",DrawingViewKind.Auxiliary,new(100,100),1,sectionNormal:direction));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(view.StaleReason);
        Assert.DoesNotContain(view.Strokes,s=>s.Kind==DrawingLineKind.SectionHatch);
        var points=view.Strokes.Where(s=>!s.Hidden).SelectMany(s=>s.Points).ToArray();
        double width=points.Max(p=>p.X)-points.Min(p=>p.X),height=points.Max(p=>p.Y)-points.Min(p=>p.Y);
        // Along (1,1,0)/√2 the 10 x 20 footprint shows (10+20)/√2 wide; the 30 mm height stays.
        Assert.Equal(30/Math.Sqrt(2),Math.Min(width,height),3);
        Assert.Equal(30,Math.Max(width,height),3);

        using var files=new TestFiles();var path=files.PathFor("aux.cadoryx");
        await session.SaveAsync(new Cadoryx.IO.CadDocumentStorage(),path);
        using(var loaded=await new Cadoryx.IO.CadDocumentStorage().LoadAsync(path,session.Assets))
        {
            var stored=loaded.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
            Assert.Equal(DrawingViewKind.Auxiliary,stored.Kind);Assert.Equal(direction,stored.SectionNormal);
        }

        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(
            TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"No direction",DrawingViewKind.Auxiliary,new(50,50),1)));
    }

    [Fact]
    public async Task ABrokenOutSectionCutsARoundPocketAndHatchesOnlyInsideIt()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Broken out"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        // A closed box with a hidden pocket: 40 x 40 x 20 outside, 20 x 20 x 10 hollow inside from z = 5 to 15.
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,40,20,RigidTransform3d.Identity),"Outer"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,10,RigidTransform3d.Translate(10,10,5)),"Inner"));
        var outer=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Outer").Id;var inner=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Inner").Id;
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[outer,inner]));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var id=Guid.NewGuid();var center=new Point2d(20,20);
        // Looking down Z, cut a 8 mm circle down to z = 17, inside the 5 mm top wall.
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,id,"Broken",DrawingViewKind.BrokenOut,new(100,100),1,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:17,detailCenter:center,detailRadius:8));
        var view=session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
        Assert.Null(view.StaleReason);
        var hatch=view.Strokes.Where(s=>s.Kind==DrawingLineKind.SectionHatch).SelectMany(s=>s.Points).ToArray();
        Assert.NotEmpty(hatch);
        Assert.All(hatch,p=>Assert.True(double.Hypot(p.X-center.X,p.Y-center.Y)<=8+1e-6));
        // The edge of the pocket shows as a visible 8 mm circle.
        Assert.Contains(view.Strokes,s=>!s.Hidden&&s.Kind!=DrawingLineKind.SectionHatch&&s.Points.All(p=>Math.Abs(double.Hypot(p.X-center.X,p.Y-center.Y)-8)<1e-3));

        using var files=new TestFiles();var path=files.PathFor("broken-out.cadoryx");
        await session.SaveAsync(new Cadoryx.IO.CadDocumentStorage(),path);
        using(var loaded=await new Cadoryx.IO.CadDocumentStorage().LoadAsync(path,session.Assets))
        {
            var stored=loaded.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==id);
            Assert.Equal(DrawingViewKind.BrokenOut,stored.Kind);Assert.Equal(center,stored.DetailCenter);Assert.Equal(8,stored.DetailRadius);Assert.Equal(17,stored.SectionOffsetMm);
        }
        // Down to z = 10 the plane is in the hollow: nothing there to hatch.
        var deeper=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,deeper,"Deeper",DrawingViewKind.BrokenOut,new(200,100),1,
            sectionNormal:Vector3d.UnitZ,sectionOffsetMm:10,detailCenter:center,detailRadius:8));
        Assert.DoesNotContain(session.Snapshot.DrawingSheets[sheet.Id].Views.Single(v=>v.Id==deeper).Strokes,s=>s.Kind==DrawingLineKind.SectionHatch);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"No circle",
            DrawingViewKind.BrokenOut,new(50,50),1,sectionNormal:Vector3d.UnitZ,sectionOffsetMm:10)));
    }

    [Fact]
    public async Task AutoDimensionAddsOverallSizesAndDiametersOnce()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Auto"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var part=session.Snapshot.Bodies.Values.Single().PartId;
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,30,RigidTransform3d.Translate(40,0,0)),"Pin",part));
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        var top=Guid.NewGuid();
        await session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,top,"Top",DrawingViewKind.Top,new(100,100),1));
        await session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top));
        var dimensions=session.Snapshot.DrawingSheets[sheet.Id].Dimensions;
        // Seen from above: 10 along X, 20 along Y (both faces square to the view) and the pin's 6 mm diameter.
        Assert.Equal(new[]{10.0,20.0},dimensions.Where(d=>d.Kind==DrawingMeasureKind.Length).Select(d=>Math.Round(d.Value,6)).Order());
        Assert.Equal(6,Assert.Single(dimensions,d=>d.Kind==DrawingMeasureKind.Diameter).Value,6);
        Assert.All(dimensions,d=>Assert.Null(d.StaleReason));
        // Running it again finds nothing new and changes nothing; one undo takes them all back.
        var before=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(DrawingAutoDimensions.AutoDimension(sheet.Id,top)));
        Assert.Same(before,session.Snapshot);
        await session.UndoAsync();Assert.Empty(session.Snapshot.DrawingSheets[sheet.Id].Dimensions);
    }
}
