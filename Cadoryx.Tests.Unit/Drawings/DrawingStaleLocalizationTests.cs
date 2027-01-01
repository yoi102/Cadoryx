using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Xunit;

namespace Cadoryx.Tests.Drawings;

public sealed class DrawingStaleLocalizationTests
{
    [Theory]
    [InlineData(DrawingCaptionLanguage.English,"[STALE]")]
    [InlineData(DrawingCaptionLanguage.Chinese,"[过期]")]
    [InlineData(DrawingCaptionLanguage.Japanese,"[期限切れ]")]
    public void StaleTagsFollowSheetCaptionLanguageAcrossViewsDimensionsAndTables(DrawingCaptionLanguage language,string expectedTag)
    {
        Assert.Equal(expectedTag,DrawingCaptions.StaleTag(language));
        var doc=DocumentSnapshot.Create("Localized stale");
        var stroke=new DrawingStroke(DrawingLineKind.Sharp,true,[new(0,0),new(20,0),new(20,10),new(0,10)]);
        var view=new TechnicalDrawingView(Guid.NewGuid(),"Front",DrawingViewKind.FlatPattern,null,new(120,100),1,[],[stroke],StaleReason:"Deferred")
        {
            FlatPattern=SheetMetalFlatViewTests.Blank()
        };
        var partId=DefinitionId.New();var path=new OccurrencePath(doc.Id,[]);
        var datum=new AssemblyDatumReference(path,partId,BodyId.New(),FeatureId.New(),GeometryRevisionId.New(),new AssetId(new string('b',64)),new string('a',64),1,AssemblyDatumGeometry.PlaneFace,Vector3d.Zero,new Vector3d(1,0,0),0);
        var dimension=new TechnicalDrawingDimension(Guid.NewGuid(),view.Id,DrawingMeasureKind.Length,datum,datum,new(140,120),25,StaleReason:"Deferred");
        var bendTable=new DrawingBendTable(Guid.NewGuid(),view.Id,"Bends",new(20,90));
        var sheet=DrawingSheetTemplate.Create("Sheet 1",language:language) with
        {
            Views=[view],Dimensions=[dimension],BendTables=[bendTable]
        };
        Assert.Equal(expectedTag,DrawingCaptions.StaleTag(sheet));
        var labels=DrawingPageLayout.Create(doc,sheet,1,1).Labels.Select(l=>l.Text).ToArray();
        Assert.Contains(labels,t=>t.StartsWith("Front ",StringComparison.Ordinal)&&t.EndsWith(expectedTag,StringComparison.Ordinal));
        Assert.Contains(labels,t=>t.Contains("25",StringComparison.Ordinal)&&t.EndsWith(expectedTag,StringComparison.Ordinal));
        Assert.Contains(labels,t=>t.StartsWith("Bends",StringComparison.Ordinal)&&t.EndsWith(expectedTag,StringComparison.Ordinal));
        if(language!=DrawingCaptionLanguage.English)
            Assert.DoesNotContain(labels,t=>t.Contains("[STALE]",StringComparison.Ordinal));
    }
}
