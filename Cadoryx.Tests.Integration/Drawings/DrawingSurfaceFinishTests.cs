using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.IO;
using Cadoryx.IO.Drawings;
using Xunit;

namespace Cadoryx.Tests.Drawings;

public sealed partial class DrawingAnnotationTests
{
    [Fact] public async Task ASurfaceFinishSymbolIsDrawnStoredAndGoesStaleWithItsFace()
    {
        await using var f=new Fixture();await f.Init();using var files=new TestFiles();var face=await f.Reference(plane:true);
        var symbol=new DrawingSurfaceFinishSymbol(Guid.NewGuid(),f.View,face,new(50,40),1.6,MaterialRemoval:true);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutSurfaceFinish(f.Sheet,symbol));
        var sheet=f.Session.Snapshot.DrawingSheets[f.Sheet];
        Assert.Null(Assert.Single(sheet.SurfaceFinishSymbols).StaleReason);
        var layout=DrawingPageLayout.Create(sheet,1,1);
        Assert.Contains(layout.Labels,l=>l.Text=="Ra 1.6");
        // The check mark with its closing bar starts at the symbol's point.
        Assert.True(layout.Lines.Count(l=>l.B==symbol.PositionMm||l.A==symbol.PositionMm)>=2);
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(
            DrawingAnnotationCommands.PutSurfaceFinish(f.Sheet,symbol with{Id=Guid.NewGuid(),RaUm=0})));

        var path=files.PathFor("finish.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,f.Assets))
        {
            var stored=Assert.Single(loaded.Snapshot.DrawingSheets[f.Sheet].SurfaceFinishSymbols);
            Assert.Equal(1.6,stored.RaUm);Assert.True(stored.MaterialRemoval);Assert.Equal(face,stored.Source);
            TechnicalDrawingPdf.Write(loaded.Snapshot,files.PathFor("finish.pdf"));
        }

        // A changed solid leaves the symbol stale until its face is picked again; then it can be moved and deleted.
        var feature=f.Session.Snapshot.Features.Values.Single();
        await f.Session.ExecuteAsync(new RecomputeCommand(feature.Id,new BoxRecipe(12,20,30,RigidTransform3d.Identity)));
        Assert.NotNull(f.Session.Snapshot.DrawingSheets[f.Sheet].SurfaceFinishSymbols[0].StaleReason);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutSurfaceFinish(f.Sheet,symbol with{Source=await f.Reference(plane:true)},replace:true));
        Assert.Null(f.Session.Snapshot.DrawingSheets[f.Sheet].SurfaceFinishSymbols[0].StaleReason);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.Move(f.Sheet,symbol.Id,new(60,40)));
        Assert.Equal(new Point2d(60,40),f.Session.Snapshot.DrawingSheets[f.Sheet].SurfaceFinishSymbols[0].PositionMm);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.Delete(f.Sheet,symbol.Id));
        Assert.Empty(f.Session.Snapshot.DrawingSheets[f.Sheet].SurfaceFinishSymbols);
    }
}
