using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Xunit;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.Tests.Drawings;

public sealed partial class DrawingAnnotationTests
{
    /// <summary>A wall welded all around onto a plate, drawn in a top view.</summary>
    private static async Task<(Fixture Fixture,BodyId Weld,BodyId Plate,FeatureId WeldFeature)> WeldedDrawing()
    {
        var f=new Fixture();
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100,100,10,RigidTransform3d.Identity),"Plate"));
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,60,50,RigidTransform3d.Translate(40,20,10)),"Wall"));
        var bodies=f.Session.Snapshot.Bodies.Values.ToDictionary(b=>b.Name,b=>b.Id);
        await f.Session.ExecuteAsync(new AddFilletWeldCommand(bodies["Plate"],bodies["Wall"],5,"Weld"));
        var weld=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Weld");
        var sheet=DrawingSheetTemplate.Create("Welds");var view=Guid.NewGuid();
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        await f.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,view,"Top",DrawingViewKind.Top,new(120,100),1));
        f.Sheet=sheet.Id;f.View=view;
        return (f,weld.Id,bodies["Plate"],weld.Producer!.Value);
    }

    [Fact] public async Task AWeldSymbolCarriesTheBeadSizeOntoTheDrawing()
    {
        var (f,weld,plate,weldFeature)=await WeldedDrawing();
        await using var _=f;
        var source=await f.Reference(bodyId:weld,plane:true);
        var symbol=new DrawingWeldSymbol(Guid.NewGuid(),f.View,source,new(150,60),1,true);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutWeldSymbol(f.Sheet,symbol));
        var sheet=f.Session.Snapshot.DrawingSheets[f.Sheet];var placed=sheet.WeldSymbols.Single();
        Assert.Equal(5,placed.LegMm);Assert.Equal("a3.54",placed.ThroatText);Assert.Equal("z5",placed.LegText);
        var page=DrawingPageLayout.Create(sheet,1,1);
        Assert.Contains(page.Labels,l=>l.Text=="a3.54");Assert.Contains(page.Labels,l=>l.Text=="z5");
        // A thicker weld rebuilds the bead; like every manufacturing attachment the symbol turns stale instead of guessing a new face,
        // and reselecting the bead picks up the new size.
        var recipe=(FilletWeldRecipe)f.Session.Snapshot.Features[weldFeature].Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(weldFeature,recipe with{Leg=6}));
        Assert.NotNull(f.Session.Snapshot.DrawingSheets[f.Sheet].WeldSymbols.Single().StaleReason);
        Assert.Contains(DrawingPageLayout.Create(f.Session.Snapshot.DrawingSheets[f.Sheet],1,1).Labels,l=>l.Text=="[STALE]");
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.PutWeldSymbol(f.Sheet,placed with{Source=await f.Reference(bodyId:weld,plane:true)},replace:true));
        var refreshed=f.Session.Snapshot.DrawingSheets[f.Sheet].WeldSymbols.Single();
        Assert.Null(refreshed.StaleReason);Assert.Equal(6,refreshed.LegMm);Assert.Equal("z6",refreshed.LegText);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.Move(f.Sheet,placed.Id,new(160,70)));
        Assert.Equal(new Point2d(160,70),f.Session.Snapshot.DrawingSheets[f.Sheet].WeldSymbols.Single().PositionMm);
        using var files=new TestFiles();
        string path=files.PathFor("weld-drawing.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,f.Assets);
        var reloaded=loaded.Snapshot.DrawingSheets[f.Sheet].WeldSymbols.Single();
        Assert.True(reloaded.AllAround);Assert.Equal(new Point2d(160,70),reloaded.PositionMm);
        await f.Session.ExecuteAsync(DrawingAnnotationCommands.Delete(f.Sheet,placed.Id));
        Assert.Empty(f.Session.Snapshot.DrawingSheets[f.Sheet].WeldSymbols);
        // Only weld beads carry weld symbols.
        var plateFace=await f.Reference(bodyId:plate,plane:true);var before=f.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(DrawingAnnotationCommands.PutWeldSymbol(f.Sheet,
            new DrawingWeldSymbol(Guid.NewGuid(),f.View,plateFace,new(150,40),1,false))));
        Assert.Same(before,f.Session.Snapshot);
    }
}
