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
}
