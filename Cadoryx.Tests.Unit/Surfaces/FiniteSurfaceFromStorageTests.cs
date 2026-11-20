using System.Reflection;
using System.Runtime.ExceptionServices;
using Cadoryx.Db;
using Cadoryx.IO;
using MessagePack;
using Xunit;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.IO.Sections;
namespace Cadoryx.Tests.Surfaces;
public sealed class FiniteSurfaceFromStorageTests
{
    static object Invoke(string name,Type parameter,object value)
    {
        var type=typeof(CadDocumentStorage).Assembly.GetType("Cadoryx.IO.Sections.MessagePackSections",true)!;
        try{return type.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static,null,[parameter],null)!.Invoke(null,[value])!;}
        catch(TargetInvocationException e) when(e.InnerException is not null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    static PackRecipe Pack(ExtrudeRecipe r)=>(PackRecipe)Invoke("R",typeof(GeometryRecipe),r);
    static ExtrudeRecipe Read(PackRecipe r)=>(ExtrudeRecipe)Invoke("R",typeof(PackRecipe),r);
    static ExtrudeRecipe Fixture(int operation,bool shared,bool far)
    {
        var doc=DocumentId.New();var id=FeatureId.New();
        var geometry=new GeometryAssetRef(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
        var other=shared?geometry:geometry with{AssetId=new(new string('b',64)),Revision=GeometryRevisionId.New()};
        var first=new ExactTopologySelection(doc,id,geometry.Revision,geometry.AssetId,new string('a',64),1,HistoryShapeKind.Face,"data-only");
        var last=new ExactTopologySelection(doc,shared?id:FeatureId.New(),other.Revision,other.AssetId,new string('b',64),2,HistoryShapeKind.Face,"data-only");
        var options=new ExtrusionOptions(Operation:(ExtrusionOperation)operation,Source:operation==0?null:geometry,
            Termination:ExtrusionTermination.FiniteSurface,LimitFace:last,LimitGeometry:other,
            SupportFace:operation==0?null:first,SurfaceBranch:ExtrusionSurfaceBranch.Near,
            FromSurface:new(first,geometry,far?ExtrusionSurfaceBranch.Far:ExtrusionSurfaceBranch.Near));
        return new(new SketchProfile([new(0,0),new(1,0),new(1,1),new(0,1)]),0,RigidTransform3d.Identity,options);
    }
    public static IEnumerable<object[]> Roles()=>from operation in new[]{0,1,2} from shared in new[]{false,true} from far in new[]{false,true} select new object[]{operation,shared,far};
    [Theory][MemberData(nameof(Roles))]
    public void SerializedRecipePreservesBothFaceRolesEvenWithSharedGeometry(int operation,bool shared,bool far)
    {
        var original=Fixture(operation,shared,far);var packed=Pack(original);
        var bytes=MessagePackSerializer.Serialize(packed);var restored=Read(MessagePackSerializer.Deserialize<PackRecipe>(bytes));
        Assert.Equal(original.Options,restored.Options);Assert.Equal(original.Distance,restored.Distance);
        Assert.Equal(original.Options!.AssetInputs,restored.Options!.AssetInputs);
        Assert.Equal(operation==0?2:3,packed.Sources.Length);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void ActualRevisionTableRebuildPreservesFromAndUntilRoles(bool shared)
    {
        var recipe=Fixture(0,shared,true);
        var result=recipe.Options!.LimitGeometry! with{Revision=GeometryRevisionId.New(),AssetId=new(new string('c',64))};
        var feature=new FeatureDefinition(FeatureId.New(),DefinitionId.New(),"Span",recipe,[],BodyId.New(),result);
        var assembly=typeof(CadDocumentStorage).Assembly;
        var structureType=assembly.GetType("Cadoryx.IO.StructureSection",true)!;
        var featuresType=assembly.GetType("Cadoryx.IO.FeaturesSection",true)!;
        var structure=Activator.CreateInstance(structureType,System.Collections.Immutable.ImmutableArray<CadDefinition>.Empty,System.Collections.Immutable.ImmutableArray<CadBody>.Empty)!;
        var features=Activator.CreateInstance(featuresType,System.Collections.Immutable.ImmutableArray.Create(feature))!;
        var sectionsType=assembly.GetType("Cadoryx.IO.Sections.MessagePackSections",true)!;
        var split=(SectionPayload[])sectionsType.GetMethod("SplitGeometry",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[structure,features,null,null])!;
        var sections=split.ToDictionary(x=>x.Format.Kind);
        var format=Cadoryx.Kernel.Abstractions.Assets.AssetFormatPolicy.CurrentBRep;
        var formats=recipe.AssetInputs.Append(result).DistinctBy(g=>g.AssetId).ToDictionary(g=>g.AssetId,_=>format);
        var joined=sectionsType.GetMethod("JoinGeometry",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[sections,formats])!;
        var restoredFeatures=joined.GetType().GetField("Item2")!.GetValue(joined)!;
        var restored=(System.Collections.Immutable.ImmutableArray<FeatureDefinition>)featuresType.GetProperty("Features")!.GetValue(restoredFeatures)!;
        var options=((ExtrudeRecipe)Assert.Single(restored).Recipe).Options!;
        Assert.Equal(recipe.Options.FromSurface!.Selection,options.FromSurface!.Selection);
        Assert.Equal(recipe.Options.FromSurface.Geometry.AssetId,options.FromSurface.Geometry.AssetId);
        Assert.Equal(recipe.Options.LimitGeometry.AssetId,options.LimitGeometry!.AssetId);
        Assert.Equal(recipe.Options.FromSurface.Branch,options.FromSurface.Branch);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void OrdinaryUntilAndDistanceNeverAcquireFrom(bool until)
    {
        var r=Fixture(0,false,false);r=r with{Distance=until?0:2,Options=until?r.Options! with{FromSurface=null}:new()};
        Assert.Equal(r.Options,Read(MessagePackSerializer.Deserialize<PackRecipe>(MessagePackSerializer.Serialize(Pack(r)))).Options);
    }
    [Theory][InlineData("schema")][InlineData("branch")][InlineData("missing")][InlineData("asset")]
    public void MalformedFromPayloadIsRejected(string fault)
    {
        var r=Pack(Fixture(0,false,false));var e=r.Extrusion!;
        r=fault switch{
            "schema"=>r with{Extrusion=e with{From=e.From! with{SchemaVersion=2}}},
            "branch"=>r with{Extrusion=e with{From=e.From! with{Branch=99}}},
            "missing"=>r with{Sources=r.Sources[..^1]},
            _=>r with{Sources=[r.Sources[0],r.Sources[0]]}};
        Assert.ThrowsAny<Exception>(()=>Read(r));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void Legacy43UpgradePreservesOldBytesAndRejectsForgedFrom(bool from)
    {
        var r=Pack(Fixture(0,false,false));
        var recipe=new PackRecipeV3(r.Kind,r.Numbers,r.Placement,[],r.Profile,r.Operation,Extrusion:from?r.Extrusion:r.Extrusion! with{From=null});
        var data=MessagePackSerializer.Serialize(new PackFeaturesV3([new(Guid.NewGuid(),Guid.NewGuid(),"Author",recipe,[],Guid.NewGuid(),Guid.NewGuid(),1,null)]));
        var registry=new CadSectionMigrationRegistry();
        var input=new SectionPayload(new("features",43,"messagepack"),data);
        var targets=new Dictionary<string,SectionFormat>{{"features",CadSectionMigrationRegistry.CurrentFormats["features"]}};
        if(from)Assert.Throws<InvalidDataException>(()=>registry.Migrate([input],targets));
        else{var migrated=registry.Migrate([input],targets);Assert.Equal(44,migrated["features"].Format.Version);Assert.Equal(data,migrated["features"].Bytes.ToArray());}
    }
}
