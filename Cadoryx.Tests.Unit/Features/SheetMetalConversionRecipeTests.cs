using System.Reflection;
using System.Runtime.ExceptionServices;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using MessagePack;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>A solid converted to sheet metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): its checks, its parameters and its file record.</summary>
public sealed class SheetMetalConversionRecipeTests
{
    static readonly GeometryAssetRef Body=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(100,60,40)),240000);
    static readonly DocumentId Document=DocumentId.New();static readonly FeatureId Producer=FeatureId.New();
    static ExactTopologySelection Pick(int index,HistoryShapeKind kind)=>new(Document,Producer,Body.Revision,Body.AssetId,new string('b',64),index,kind,"adapter-v1");
    static SheetMetalConversionRecipe Box()=>new(Body,new(Pick(3,HistoryShapeKind.Face),new(50,30,0),new(0,0,-1)),
        [new(Pick(20,HistoryShapeKind.Edge),new(0,0,0),new(100,0,0),new(0,-1,0),new(0,0,-1)),new(Pick(22,HistoryShapeKind.Edge),new(0,60,0),new(100,60,0),new(0,1,0),new(0,0,-1))],
        2,1,.5);
    static string Key(Exception error)=>Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key;

    [Fact] public void ANewConversionTakesTheDefaultsOfANewSheet()
    {
        var recipe=Box();recipe.Validate();
        Assert.Equal((.1,.5,SheetMetalReliefKind.Rectangular,SheetMetalRipCorner.Overlap,false),(recipe.RipGap,recipe.ReliefRatio,recipe.Relief,recipe.Corner,recipe.ReverseThickness));
        Assert.Equal((2.0,1.0,.5),(SheetMetalConversionRecipe.DefaultThickness,SheetMetalConversionRecipe.DefaultBendRadius,SheetMetalConversionRecipe.DefaultKFactor));
        ISheetMetalFeatureRecipe sheet=recipe;Assert.Equal((1.0,.5),(sheet.BendRadius,sheet.KFactor));
        Assert.Equal([Body],recipe.AssetInputs);Assert.Equal(3,recipe.Selections.Count());
    }

    [Theory]
    [InlineData("Db.SheetMetalConversionThickness")][InlineData("Db.SheetMetalConversionBendRadius")][InlineData("Db.SheetMetalConversionKFactor")]
    [InlineData("Db.SheetMetalConversionRipGap")][InlineData("Db.SheetMetalConversionReliefRatio")][InlineData("Db.SheetMetalConversionOptions")]
    [InlineData("Db.SheetMetalConversionEdgeTwice")][InlineData("Db.SheetMetalConversionPickKinds")][InlineData("Db.SheetMetalConversionPicksOfSource")]
    [InlineData("Db.SheetMetalConversionAnchor")][InlineData("Db.SheetMetalConversionNeedsSolid")]
    public void WrongValuesAndPicksAreRefused(string key)
    {
        var recipe=Box();
        var wrong=key switch
        {
            "Db.SheetMetalConversionThickness"=>recipe with{Thickness=0},
            "Db.SheetMetalConversionBendRadius"=>recipe with{BendRadius=double.NaN},
            "Db.SheetMetalConversionKFactor"=>recipe with{KFactor=1.5},
            "Db.SheetMetalConversionRipGap"=>recipe with{RipGap=0},
            "Db.SheetMetalConversionReliefRatio"=>recipe with{ReliefRatio=3},
            "Db.SheetMetalConversionOptions"=>recipe with{Relief=(SheetMetalReliefKind)7},
            "Db.SheetMetalConversionEdgeTwice"=>recipe with{Bends=[recipe.Bends[0],recipe.Bends[0]]},
            "Db.SheetMetalConversionPickKinds"=>recipe with{FixedFace=recipe.FixedFace with{Face=Pick(3,HistoryShapeKind.Edge)}},
            "Db.SheetMetalConversionPicksOfSource"=>recipe with{Bends=[recipe.Bends[0] with{Edge=recipe.Bends[0].Edge with{Revision=GeometryRevisionId.New()}}]},
            "Db.SheetMetalConversionAnchor"=>recipe with{FixedFace=recipe.FixedFace with{Normal=new(0,0,-2)}},
            _=>recipe with{Source=Body with{Kind=BodyKind.Sheet}}
        };
        Assert.Equal(key,Key(Assert.ThrowsAny<Exception>(wrong.Validate)));
    }

    [Fact] public void ThicknessRadiusAndRatiosAreParameters()
    {
        var recipe=Box();
        Assert.Equal(["Thickness","BendRadius","KFactor","RipGap","ReliefRatio"],SheetMetalConversionParameters.Keys);
        Assert.True(SheetMetalConversionParameters.IsScalar("KFactor"));Assert.False(SheetMetalConversionParameters.IsScalar("Thickness"));
        foreach(var (key,value) in new[]{("Thickness",3.0),("BendRadius",2.5),("KFactor",.3),("RipGap",.2),("ReliefRatio",1.0)})
        {
            var written=SheetMetalConversionParameters.Write(recipe,key,value);
            Assert.Equal(value,SheetMetalConversionParameters.Read(written,key));written.Validate();
        }
    }

    [Fact] public void TheFileRecordKeepsEveryValueAndRefusesForgedOnes()
    {
        var recipe=Box() with{ReverseThickness=true,RipGap=.25,Relief=SheetMetalReliefKind.Obround,ReliefRatio=.75,Corner=SheetMetalRipCorner.Underlap};
        var packed=(PackRecipe)Invoke("R",typeof(GeometryRecipe),recipe);
        Assert.Equal("sheet-metal-conversion",packed.Kind);Assert.NotNull(packed.SheetMetalConversion);
        var bytes=MessagePackSerializer.Serialize(packed);
        var read=(SheetMetalConversionRecipe)Invoke("R",typeof(PackRecipe),MessagePackSerializer.Deserialize<PackRecipe>(bytes));
        Assert.Equal(recipe.Source,read.Source);Assert.Equal(recipe.FixedFace,read.FixedFace);Assert.Equal(recipe.Bends.ToArray(),read.Bends.ToArray());
        Assert.Equal((recipe.Thickness,recipe.BendRadius,recipe.KFactor,recipe.RipGap,recipe.ReliefRatio,recipe.Relief,recipe.Corner,recipe.ReverseThickness),
            (read.Thickness,read.BendRadius,read.KFactor,read.RipGap,read.ReliefRatio,read.Relief,read.Corner,read.ReverseThickness));
        var c=packed.SheetMetalConversion!;
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Kind="sheet-metal"}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Numbers=[2,1,.5,.1]}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{SheetMetalConversion=c with{Relief=5}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{SheetMetalConversion=c with{BendAnchors=[c.BendAnchors[0]]}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{SheetMetalConversion=c with{FixedAnchor=[0,0,0,0,0,1,0]}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Numbers=[2,1,1.5,.1,.5]}));
        // The conversion's payload on another kind is refused, not dropped.
        var box=(PackRecipe)Invoke("R",typeof(GeometryRecipe),new BoxRecipe(1,2,3,RigidTransform3d.Identity));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),box with{SheetMetalConversion=c}));
    }

    static object Invoke(string name,Type parameter,object value)
    {
        var type=typeof(CadDocumentStorage).Assembly.GetType("Cadoryx.IO.Sections.MessagePackSections",true)!;
        try{return type.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static,null,[parameter],null)!.Invoke(null,[value])!;}
        catch(TargetInvocationException e) when(e.InnerException is not null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
}
