using System.Collections.Immutable;
using Cadoryx.Db;
using Xunit;

namespace Cadoryx.Tests;

// Business-state tests with synthetic asset metadata. No native geometry or
// persisted FromUntil recipe is claimed by these cases.
public sealed class FiniteSurfaceSpanReferenceTests
{
    [Fact]
    public void BothAuthorRolesRetainTheirOwnCurrentFeatureAndAsset()
    {
        var (doc,part,span)=Fixture();doc.Validate();span.ValidateApplied(doc,part);
        Assert.True(span.HasCurrentSources(doc,part));
        Assert.Equal(new[]{span.From.Geometry,span.Until.Geometry},span.AssetInputs);
        Assert.Equal(new[]{span.From.Selection.FeatureId,span.Until.Selection.FeatureId},span.FeatureDependencies);
    }

    [Fact]
    public void SharedAssetAndFeatureDoNotEraseDistinctFaceRoles()
    {
        var (doc,part,span)=Fixture();
        span=span with{Until=span.From with{Selection=span.From.Selection with{FullTopologyIndex=2}}};
        span.ValidateApplied(doc,part);
        Assert.Equal(2,span.AssetInputs.Count());Assert.Single(span.FeatureDependencies);
        Assert.NotEqual(span.From.Selection.FullTopologyIndex,span.Until.Selection.FullTopologyIndex);
    }

    [Fact]
    public void TheSameFaceAndBranchCannotMasqueradeAsTwoLimits()
    {
        var (_,_,span)=Fixture();
        Assert.Throws<CadValidationException>(()=>(span with{Until=span.From}).Validate());
        // Two branches on one original analytic face remain distinct author
        // choices. Their actual finite domains and order are a kernel obligation.
        (span with{Until=span.From with{Branch=ExtrusionSurfaceBranch.Far}}).Validate();
    }

    [Theory]
    [InlineData(false,"stale")][InlineData(true,"stale")]
    [InlineData(false,"suppressed")][InlineData(true,"suppressed")]
    [InlineData(false,"revision")][InlineData(true,"revision")]
    [InlineData(false,"asset")][InlineData(true,"asset")]
    [InlineData(false,"missing")][InlineData(true,"missing")]
    [InlineData(false,"part")][InlineData(true,"part")]
    [InlineData(false,"membership")][InlineData(true,"membership")]
    public void EitherChangedSourceFreezesWithoutRebinding(bool until,string fault)
    {
        var (doc,part,span)=Fixture();var selected=until?span.Until:span.From;
        var feature=doc.Features[selected.Selection.FeatureId];
        var altered=fault switch
        {
            "stale"=>feature with{IsStale=true},
            "suppressed"=>feature with{IsSuppressed=true},
            "revision"=>feature with{Result=feature.Result with{Revision=GeometryRevisionId.New()}},
            "asset"=>feature with{Result=feature.Result with{AssetId=new(new string('c',64))}},
            "part"=>feature with{PartId=DefinitionId.New()},
            _=>feature
        };
        doc=doc with{Features=fault=="missing"?doc.Features.Remove(feature.Id):doc.Features.SetItem(feature.Id,altered)};
        if(fault=="membership")
        {
            var owner=(PartDefinition)doc.Definitions[part];
            doc=doc with{Definitions=doc.Definitions.SetItem(part,owner with{Features=owner.Features.Remove(feature.Id)})};
        }
        var original=span;
        Assert.False(span.HasCurrentSources(doc,part));
        var error=Assert.Throws<CadValidationException>(()=>span.ValidateApplied(doc,part));
        Assert.Contains(until?"Until":"From",error.Message);
        Assert.Equal(original,span);
    }

    [Theory]
    [InlineData("edge")][InlineData("wire")][InlineData("mesh")][InlineData("empty")]
    [InlineData("asset")][InlineData("revision")][InlineData("branch")][InlineData("schema")]
    public void MalformedIdentityAndUnsupportedMetadataNeverBecomeCurrentReferences(string fault)
    {
        var (doc,part,span)=Fixture();var fromReference=span.From;
        fromReference=fault switch
        {
            "edge"=>fromReference with{Selection=fromReference.Selection with{Kind=HistoryShapeKind.Edge}},
            "wire"=>fromReference with{Geometry=fromReference.Geometry with{Kind=BodyKind.Wire}},
            "mesh"=>fromReference with{Geometry=fromReference.Geometry with{Kind=BodyKind.Mesh}},
            "empty"=>fromReference with{Geometry=fromReference.Geometry with{Kind=BodyKind.Empty}},
            "asset"=>fromReference with{Selection=fromReference.Selection with{Asset=new(new string('c',64))}},
            "revision"=>fromReference with{Selection=fromReference.Selection with{Revision=GeometryRevisionId.New()}},
            "branch"=>fromReference with{Branch=(ExtrusionSurfaceBranch)99},
            _=>fromReference
        };
        span=span with{From=fromReference,SchemaVersion=fault=="schema"?2:1};
        Assert.Throws<CadValidationException>(()=>span.ValidateApplied(doc,part));
    }

    [Fact]
    public void ForeignDocumentCannotReuseMatchingAssetAndFeatureNumbers()
    {
        var (doc,part,span)=Fixture();
        var foreign=doc with{Id=DocumentId.New()};
        Assert.False(span.HasCurrentSources(foreign,part));
        Assert.Throws<CadValidationException>(()=>span.ValidateApplied(foreign,part));
        Assert.Throws<CadValidationException>(()=>(span with{From=span.From with{Selection=span.From.Selection with{DocumentId=foreign.Id}}}).Validate());
    }

    [Fact]
    public void CurrentMembershipDoesNotPretendToVerifyANativeFaceFingerprint()
    {
        var (doc,part,span)=Fixture();
        // Data membership cannot query BRep topology. Keep this distinction
        // explicit so the later kernel/command cannot replace ConfirmAsync.
        span=span with{From=span.From with{Selection=span.From.Selection with{Fingerprint=new string('f',64),FullTopologyIndex=99999}}};
        Assert.True(span.HasCurrentSources(doc,part));
    }

    private static (DocumentSnapshot,DefinitionId,FiniteSurfaceSpanReference) Fixture()
    {
        var doc=DocumentSnapshot.Create("Surface span data");var part=DefinitionId.New();
        var features=new List<FeatureId>();var bodies=new List<BodyId>();var references=new List<FiniteSurfaceReference>();
        foreach(char hash in new[]{'a','b'})
        {
            var geometry=new GeometryAssetRef(new(new string(hash,64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,1,1)),1);
            var id=FeatureId.New();var body=BodyId.New();features.Add(id);bodies.Add(body);
            var feature=new FeatureDefinition(id,part,"Surface "+hash,new ImportedRecipe(geometry),[],body,geometry);
            var visible=new CadBody(body,part,feature.Name,geometry,id,doc.Layers.Keys.Single(),new());
            doc=doc with{Features=doc.Features.Add(id,feature),Bodies=doc.Bodies.Add(body,visible)};
            references.Add(new(new(doc.Id,id,geometry.Revision,geometry.AssetId,new string(hash,64),1,HistoryShapeKind.Face,"data-only-test"),geometry,ExtrusionSurfaceBranch.Near));
        }
        var definition=new PartDefinition(part,"Span sources",bodies.ToImmutableArray(),features.ToImmutableArray());
        var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
        doc=doc with{Definitions=doc.Definitions.Add(part,definition).SetItem(root.Id,root with{Children=[new(ComponentSlotId.New(),part,"Sources",RigidTransform3d.Identity)]})};
        return(doc,part,new(references[0],references[1]));
    }
}
