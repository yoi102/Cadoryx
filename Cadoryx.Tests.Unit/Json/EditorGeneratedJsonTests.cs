using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Editor.Cam;
using Xunit;

namespace Cadoryx.Tests.Json;

/// <summary>
/// The editor's and the command line's generated JSON (NativeAOT, or CADORYX_JSON_SOURCE_GENERATION_ONLY=1) writes what the reflection-based
/// options wrote, including the anonymous objects the records replaced: material receipts and contract, the material appearance (enumerations
/// by name only, integers refused), the inputs a CAM path hash is taken over, and the DATUM requests.
/// </summary>
public sealed class EditorGeneratedJsonTests
{
    private static JsonSerializerOptions AppearanceReflection()=>new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=32,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)}
    };
    private static readonly JsonSerializerOptions DefaultReflection=new();
    private static CadMaterialAppearance Appearance()=>new()
    {
        Front=new(0xFF336699,.75,.25,.4,1.45,2),Back=new(),Shading=CadMaterialShading.Phong,Culling=CadMaterialCulling.Back,
        AlphaMode=CadMaterialAlphaMode.MaskBlend,AlphaCutoff=.25,OverrideSourceStyles=true,
        Texture=new(new AssetId(new string('a',64)),16,8,AssetFormat.Opaque),
        Mapping=new(){Planar=true,ScaleS=2,RotationDegrees=12.5,Repeat=true,Filter=CadTextureFilter.Trilinear,Anisotropy=CadTextureAnisotropy.Quality}
    };
    private static readonly MaterialEngineering Engineering=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=250};

    [Fact]
    public void MaterialAuthoringHasTheReflectionContract()
    {
        var generated=EditorMaterialJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(AppearanceReflection(),generated);
        var types=SourceGeneratedJson.AssertSameContracts(AppearanceReflection(),generated,typeof(CadMaterialAppearance),
            typeof(CadMaterialAuthoringService.BodyPage),typeof(CadMaterialAuthoringService.MaterialPage),typeof(CadMaterialAuthoringService.ContractReceipt));
        // Every enumeration a material carries is listed in the context's converters (names only, integers refused).
        Assert.Equal(new[]{"CadMaterialAlphaMode","CadMaterialCulling","CadMaterialShading","CadTextureAnisotropy","CadTextureFilter"},
            types.Where(t=>t.IsEnum).Select(t=>t.Name).Order(StringComparer.Ordinal));
        Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<CadMaterialAppearance>("""{"shading":1}""",generated));
        SourceGeneratedJson.AssertSameSettings(DefaultReflection,EditorJsonContext.Default.Options);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(),EditorJsonContext.Default.Options,
            typeof(CadMaterialAuthoringService.EditReceipt),typeof(CamService.CamInputs));
    }

    [Fact]
    public void MaterialReceiptsAreWrittenAsTheAnonymousObjectsWere()
    {
        var reflection=AppearanceReflection();var generated=EditorMaterialJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameText(Appearance(),reflection,generated);
        SourceGeneratedJson.AssertSameText(new CadMaterialAppearance(),reflection,generated);
        var bodies=new[]{("b1","Body é \"1\"","r1",(string?)"m1",true),("b2","<Body 2>","r2",(string?)null,false)};
        Assert.Equal(JsonSerializer.Serialize(new{success=true,documentId="d",stateId="s",collection="bodies",total=2,offset=1,
                bodies=bodies.Select(b=>new{id=b.Item1,Name=b.Item2,revision=b.Item3,materialId=b.Item4,IsVisible=b.Item5})},reflection),
            SourceGeneratedJson.AssertSameText(new CadMaterialAuthoringService.BodyPage(true,"d","s","bodies",2,1,
                bodies.Select(b=>new CadMaterialAuthoringService.BodyRow(b.Item1,b.Item2,b.Item3,b.Item4,b.Item5))),reflection,generated));
        var materials=new[]{("m1","Steel",7850.0,(CadMaterialAppearance?)Appearance(),(MaterialEngineering?)Engineering),("m2","Air",1.2,null,null)};
        Assert.Equal(JsonSerializer.Serialize(new{success=true,documentId="d",stateId="s",collection="materials",total=5,offset=0,
                materials=materials.Select(m=>new{id=m.Item1,Name=m.Item2,densityKgPerM3=m.Item3,appearance=m.Item4,engineering=m.Item5})},reflection),
            SourceGeneratedJson.AssertSameText(new CadMaterialAuthoringService.MaterialPage(true,"d","s","materials",5,0,
                materials.Select(m=>new CadMaterialAuthoringService.MaterialRow(m.Item1,m.Item2,m.Item3,m.Item4,m.Item5))),reflection,generated));
        foreach(var (id,created) in new[]{((string?)"m3",true),(null,false)})
            Assert.Equal(JsonSerializer.Serialize(new{success=true,action="set",id,documentId="d",stateId="s",changed=created,
                    createdIds=created?new[]{id!}:Array.Empty<string>()}),
                SourceGeneratedJson.AssertSameText(new CadMaterialAuthoringService.EditReceipt(true,"set",id,"d","s",created,created?[id!]:[]),
                    DefaultReflection,EditorJsonContext.Default.Options));
    }

    [Fact]
    public void TheMaterialContractIsTheOneReflectionWrote()
    {
        string expected=JsonSerializer.Serialize(new
        {
            success = true, actions = new[] { "inspect", "set", "delete", "assign", "texture_pixels" },
            identity = "Mutations require exact documentId/stateId. assign also requires bodyId/current revision. New set omits id; existing set keeps id.",
            inspection = "inspect defaults to collection materials. collection bodies supplies each body id, current revision and materialId. offset/limit page either collection; optional id filters it. Inspection never changes the document.",
            appearance = new CadMaterialAppearance(), densityUnit = "kg/m3", color = "Opaque sRGB uint ARGB; Alpha is separate. Named enum strings only.",
            texture = "Copy complete descriptors only from this document's inspect. texture_pixels uses top-down unpremultiplied RGBA8 and width/height; max 12000 base64 characters. The material appearance must already be enabled. GUI PNG/JPEG import supports the full pixel budget.",
            replacement = "Omitted appearance preserves existing values; explicit null clears. A supplied appearance replaces the complete profile. Imported face styles remain unless OverrideSourceStyles is true. Instance color overrides take priority."
        },AppearanceReflection());
        Assert.Equal(expected,CadMaterialAuthoringService.Contract());
        var receipt=JsonSerializer.Deserialize<CadMaterialAuthoringService.ContractReceipt>(expected,EditorMaterialJsonContext.Default.Options)!;
        Assert.Equal(expected,JsonSerializer.Serialize(receipt,EditorMaterialJsonContext.Default.Options));
    }

    [Fact]
    public void TheCamInputHashIsTakenOverTheSameText()
    {
        var document=new DocumentId(Guid.Parse("4a1c1b8a-07c4-4b0f-9b6e-2cc1f8ee7d10"));
        var face=new CamFaceReference(new ExactTopologySelection(document,new FeatureId(Guid.Parse("e2c8b1f4-3a9d-4c11-8f20-5a3b1d9e6c77")),
            new GeometryRevisionId(Guid.Parse("7b0e4f2c-9d51-4e83-a6c2-1f9d0b3e5a48")),new AssetId(new string('c',64)),"fp",4,HistoryShapeKind.Face,"adapter"));
        var operation=new CamOperation(Guid.Parse("11111111-2222-3333-4444-555555555555"),"-",CamOperationKind.Pocket,Guid.Parse("66666666-7777-8888-9999-000000000000"),
            [face],new CamHeight(CamHeightKind.Face,-1.5,face),new CamHeight(CamHeightKind.StockBottom))
            {Side=CamSide.Inside,StepDown=1.25,Entry=CamEntry.Plunge,Climb=false};
        var tool=new CamTool(Guid.Parse("66666666-7777-8888-9999-000000000000"),"-",1,CamToolKind.EndMill,6,20,118,12000,800,300);
        var frame=new RigidTransform3d(new(1,2,3),new(0,0,.5,Math.Sqrt(.75)));
        foreach(var (asset,revision,camTool) in new[]{((AssetId?)new AssetId(new string('d',64)),(GeometryRevisionId?)new GeometryRevisionId(Guid.NewGuid()),(CamTool?)tool),
            (null,null,null)})
        {
            string expected=JsonSerializer.Serialize(new{Algorithm="cadoryx-cam-2",Body=new BodyId(Guid.Parse("99999999-8888-7777-6666-555555555555")),
                Frame=frame,Stock=new CamStock(1,2,3,4),SafeHeight=10.0,RetractHeight=2.5,AssetId=asset,Revision=revision,Tool=camTool,Operation=operation});
            Assert.Equal(expected,SourceGeneratedJson.AssertSameText(new CamService.CamInputs("cadoryx-cam-2",new BodyId(Guid.Parse("99999999-8888-7777-6666-555555555555")),
                frame,new CamStock(1,2,3,4),10,2.5,asset,revision,camTool,operation),DefaultReflection,EditorJsonContext.Default.Options));
        }
    }

    [Fact]
    public void DatumRequestsAreWrittenAsTheAnonymousObjectsWere()
    {
        var generated=CommandLineJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(DefaultReflection,generated);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(),generated,typeof(CadCommandLineService.DatumTarget),
            typeof(CadCommandLineService.DatumSketchBinding),typeof(CadCommandLineService.DatumWorkplaneBinding),typeof(CadCommandLineService.DatumSourcesPage));
        Guid a=Guid.NewGuid(),b=Guid.NewGuid(),c=Guid.NewGuid(),d=Guid.NewGuid();
        Assert.Equal(JsonSerializer.Serialize(new{action="delete",id=a,revision=b}),
            SourceGeneratedJson.AssertSameText(new CadCommandLineService.DatumTarget("delete",a,b),DefaultReflection,generated));
        Assert.Equal(JsonSerializer.Serialize(new{action="bind_sketch",sketchId=a,sketchRevision=b,datumId=c,datumRevision=d}),
            SourceGeneratedJson.AssertSameText(new CadCommandLineService.DatumSketchBinding("bind_sketch",a,b,c,d),DefaultReflection,generated));
        Assert.Equal(JsonSerializer.Serialize(new{action="bind_workplane",datumId=c,datumRevision=d,path="/0/é\"1\""}),
            SourceGeneratedJson.AssertSameText(new CadCommandLineService.DatumWorkplaneBinding("bind_workplane",c,d,"/0/é\"1\""),DefaultReflection,generated));
        Assert.Equal(JsonSerializer.Serialize(new{action="inspect_sources",featureId=a,revision=b,offset=20,limit=5}),
            SourceGeneratedJson.AssertSameText(new CadCommandLineService.DatumSourcesPage("inspect_sources",a,b,20,5),DefaultReflection,generated));
    }
}
