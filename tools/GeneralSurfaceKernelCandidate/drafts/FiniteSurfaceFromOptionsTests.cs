using System.Collections.Immutable;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Xunit;

namespace Cadoryx.Tests;

// Recipe/business graph checks only. Asset hashes are explicit synthetic data,
// not native BRep fixtures or evidence of a constructed FromUntil feature.
public sealed class FiniteSurfaceFromOptionsTests
{
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void OrdinaryDistanceAndUntilJsonRemainByteEquivalentToActualLegacyAssembly(bool finiteUntil)
    {
        var (_,_,span)=Fixture();var current=finiteUntil?Options(span) with{FromSurface=null}:new ExtrusionOptions();
        var path=Environment.GetEnvironmentVariable("CADORYX_LEGACY_DB16")??throw new InvalidOperationException("Actual frozen legacy assembly required.");
        var context=new AssemblyLoadContext("LegacyDb16-"+Guid.NewGuid(),isCollectible:true);
        try
        {
            var assembly=context.LoadFromAssemblyPath(Path.GetFullPath(path));
            var type=assembly.GetType("Cadoryx.Db.ExtrusionOptions",throwOnError:true)!;
            Assert.Equal(12,Assert.Single(type.GetConstructors()).GetParameters().Length);
            var json=JsonSerializer.Serialize(current);
            var legacy=JsonSerializer.Deserialize(json,type,new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow});
            Assert.NotNull(legacy);Assert.Equal(json,JsonSerializer.Serialize(legacy,type));
            Assert.Equal(current,JsonSerializer.Deserialize<ExtrusionOptions>(json));
        }
        finally{context.Unload();}
    }
    [Fact]
    public void IndependentAuthorLeasesBothLimitsWithoutConsumingEitherSource()
    {
        var (doc,part,span)=Fixture();var options=Options(span);var feature=Feature(part,span,options);
        options.Validate(0);options.ValidateApplied(doc,feature);
        Assert.Equal(span,options.SurfaceSpan);Assert.Empty(feature.Inputs);
        Assert.Equal(new[]{span.Until.Geometry,span.From.Geometry},options.AssetInputs);
        doc=Append(doc,feature);doc.Validate();
        Assert.True(DatumPlanes.FeatureDependencies(doc)[feature.Id].SetEquals(span.FeatureDependencies));
        Assert.Equal(3,doc.Bodies.Count);
    }

    [Theory]
    [InlineData(ExtrusionOperation.NewBody)][InlineData(ExtrusionOperation.Fuse)][InlineData(ExtrusionOperation.Cut)]
    public void BooleanTargetSupportAndFromLimitKeepTheirSeparateRoles(ExtrusionOperation operation)
    {
        var (doc,part,span)=Fixture();var options=Options(span) with{Operation=operation,
            Source=operation==ExtrusionOperation.NewBody?null:span.From.Geometry,
            SupportFace=operation==ExtrusionOperation.NewBody?null:span.From.Selection};
        var feature=Feature(part,span,options);options.Validate(0);options.ValidateApplied(doc,feature);
        Assert.Equal(operation==ExtrusionOperation.NewBody?2:3,options.AssetInputs.Count());
        Assert.Equal(operation==ExtrusionOperation.NewBody?0:1,feature.Inputs.Length);
        Assert.Equal(span.From,options.SurfaceSpan!.From);
        Assert.Equal(span.Until,options.SurfaceSpan.Until);
    }

    [Theory]
    [InlineData(ExtrusionTermination.Distance)][InlineData(ExtrusionTermination.Through)]
    [InlineData(ExtrusionTermination.Plane)][InlineData(ExtrusionTermination.PlanarFace)]
    public void FromReferenceCannotBeSilentlyAttachedToAnotherTermination(ExtrusionTermination termination)
    {
        var (_,_,span)=Fixture();
        var original=termination switch
        {
            ExtrusionTermination.Through=>new ExtrusionOptions(Operation:ExtrusionOperation.Cut,Source:span.From.Geometry,Termination:termination),
            ExtrusionTermination.Plane=>new ExtrusionOptions(Termination:termination,LimitPlane:RigidTransform3d.Identity),
            ExtrusionTermination.PlanarFace=>new ExtrusionOptions(Termination:termination,LimitFace:span.Until.Selection,LimitGeometry:span.Until.Geometry),
            _=>new ExtrusionOptions()
        };
        double distance=termination==ExtrusionTermination.Distance?1:0;
        original.Validate(distance);Assert.Null(original.SurfaceSpan);
        Assert.Throws<CadValidationException>(()=>(original with{FromSurface=span.From}).Validate(distance));
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public void AStaleLimitFreezesTheActualOptionsCurrentSourceCheck(bool until)
    {
        var (doc,part,span)=Fixture();var options=Options(span);var feature=Feature(part,span,options);
        var id=(until?span.Until:span.From).Selection.FeatureId;
        doc=doc with{Features=doc.Features.SetItem(id,doc.Features[id] with{IsStale=true})};
        Assert.False(options.HasCurrentFace(doc));
        Assert.Throws<CadValidationException>(()=>options.ValidateApplied(doc,feature));
    }

    [Fact]
    public void FromSourceParticipatesInCycleDetectionRatherThanOnlyAssetLeasing()
    {
        var (doc,part,span)=Fixture();var feature=Feature(part,span,Options(span));doc=Append(doc,feature);
        var id=span.From.Selection.FeatureId;
        doc=doc with{Features=doc.Features.SetItem(id,doc.Features[id] with{
            Inputs=[feature.Id],Recipe=new TransformRecipe(feature.Result,RigidTransform3d.Identity)})};
        var error=Assert.Throws<CadValidationException>(()=>DatumPlanes.Order(doc));
        Assert.Contains("cycle",error.Message);
    }

    [Fact]
    public void AnOrdinaryUntilDoesNotAcquireAnImplicitFromSurface()
    {
        var (doc,part,span)=Fixture();var options=Options(span) with{FromSurface=null};
        options.Validate(0);options.ValidateApplied(doc,Feature(part,span,options));
        Assert.Null(options.SurfaceSpan);Assert.True(options.HasCurrentFace(doc));
        Assert.Equal(new[]{span.Until.Geometry},options.AssetInputs);
    }

    private static ExtrusionOptions Options(FiniteSurfaceSpanReference span)=>new(Termination:ExtrusionTermination.FiniteSurface,
        LimitFace:span.Until.Selection,LimitGeometry:span.Until.Geometry,SurfaceBranch:span.Until.Branch,FromSurface:span.From);
    private static FeatureDefinition Feature(DefinitionId part,FiniteSurfaceSpanReference span,ExtrusionOptions options)
    {
        var profile=new SketchProfile([new(0,0),new(1,0),new(1,1),new(0,1)]);
        var result=span.From.Geometry with{AssetId=new(new string('f',64)),Revision=GeometryRevisionId.New()};
        return new(FeatureId.New(),part,"Span author",new ExtrudeRecipe(profile,0,RigidTransform3d.Identity,options),
            options.Source is null?[]:[span.From.Selection.FeatureId],BodyId.New(),result);
    }
    private static DocumentSnapshot Append(DocumentSnapshot doc,FeatureDefinition feature)
    {
        var part=(PartDefinition)doc.Definitions[feature.PartId];
        var body=new CadBody(feature.OutputBodyId,part.Id,feature.Name,feature.Result,feature.Id,doc.Layers.Keys.Single(),new());
        return doc with{Features=doc.Features.Add(feature.Id,feature),Bodies=doc.Bodies.Add(body.Id,body),
            Definitions=doc.Definitions.SetItem(part.Id,part with{Features=part.Features.Add(feature.Id),Bodies=part.Bodies.Add(body.Id)})};
    }
    private static (DocumentSnapshot,DefinitionId,FiniteSurfaceSpanReference) Fixture()
    {
        var doc=DocumentSnapshot.Create("From author data");var part=DefinitionId.New();
        var features=new List<FeatureId>();var bodies=new List<BodyId>();var references=new List<FiniteSurfaceReference>();
        foreach(char hash in new[]{'d','e'})
        {
            var geometry=new GeometryAssetRef(new(new string(hash,64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
            var id=FeatureId.New();var body=BodyId.New();features.Add(id);bodies.Add(body);
            var source=new FeatureDefinition(id,part,"Limit "+hash,new ImportedRecipe(geometry),[],body,geometry);
            doc=doc with{Features=doc.Features.Add(id,source),Bodies=doc.Bodies.Add(body,new(body,part,source.Name,geometry,id,doc.Layers.Keys.Single(),new()))};
            references.Add(new(new(doc.Id,id,geometry.Revision,geometry.AssetId,new string(hash,64),1,HistoryShapeKind.Face,"data-only-test"),geometry,ExtrusionSurfaceBranch.Near));
        }
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc=doc with{Definitions=doc.Definitions.Add(part,new PartDefinition(part,"Sources",bodies.ToImmutableArray(),features.ToImmutableArray()))
            .SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),part,"Sources",RigidTransform3d.Identity)]})};
        doc.Validate();return(doc,part,new(references[0],references[1]));
    }
}
