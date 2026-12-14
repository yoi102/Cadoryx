using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.Agent.Mcp;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Pdm;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Json;

/// <summary>
/// The JSON options of the shared projects are chosen through <see cref="CadJsonMetadata"/> and written and read through the
/// <see cref="JsonTypeInfo{T}"/> overloads, so that a NativeAOT publish has nothing to warn about. With the JIT (the WPF interface, the
/// command line) nothing they write may change: each options instance is read-only from the start, with the reflection-based resolver its
/// first use through the options overloads gave it before, and its metadata writes the text those overloads wrote with the options made as
/// they were made before. With CADORYX_JSON_SOURCE_GENERATION_ONLY=1 the chosen options are the generated ones, which must write that
/// same text too.
/// </summary>
public sealed class JsonMetadataEquivalenceTests
{
    private const string Hash="0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>
    /// An options instance of the production code, the options it was before this change with the JIT (made fresh, as the code made them,
    /// and given their resolver by the options overloads on first use), and a value it writes.
    /// </summary>
    private sealed record Case(Func<JsonSerializerOptions> Chosen,Func<JsonSerializerOptions> Before,Func<JsonSerializerOptions,string> WithTypeInfo,
        Func<JsonSerializerOptions,string> WithOptions);
    private static Case Of<T>(Func<JsonSerializerOptions> chosen,Func<JsonSerializerOptions> before,T value)=>
        new(chosen,before,options=>JsonSerializer.Serialize(value,options.TypeInfo<T>()),options=>JsonSerializer.Serialize(value,options));

    private static readonly Dictionary<string,Case> Cases=new(StringComparer.Ordinal)
    {
        ["CadJson"]=Of(()=>CadJson.Options,CadBefore,new GuidedModelingStage(GuidedModelingOperation.Sweep,"path é",Guid.Parse("8d3f0c5e-6a51-4d4f-9a0e-1b2c3d4e5f60"),2,
            [Hash],Hash,1e-6,1e-5,0.01,64,8,3.5e-8,true,true,true,0,2,"done <\"ok\">","{\"tolerance3d\":1e-6}")),
        ["CadJsonSection"]=Of(()=>CadJson.Options,CadBefore,new SectionEntry("features","sections/features.json",3,true,42,Hash)),
        // A setup with a control and a program number (2026-12-14): the enum as its name, the program number written only when there is one.
        ["CadJsonCam"]=Of(()=>CadJson.Options,CadBefore,new Cadoryx.Db.Cam.CamBook([],[new Cadoryx.Db.Cam.CamSetup(Guid.Parse("11111111-2222-3333-4444-555555555555"),"Setup é",
            new BodyId(Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa")),RigidTransform3d.Identity,new(1,2,3,4),5,2,[]){PostProcessor=Cadoryx.Db.Cam.CamPostProcessor.Haas,ProgramNumber=42},
            new Cadoryx.Db.Cam.CamSetup(Guid.Parse("8d3f0c5e-6a51-4d4f-9a0e-1b2c3d4e5f60"),"Plain",new BodyId(Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa")),
            RigidTransform3d.Identity,new(0,0,0,0),5,2,[])])),
        ["GuidedModelingReport"]=Of<GeometryRecipe>(()=>GuidedModelingReport.JsonOptions,CadBefore,new BoxRecipe(40,30.5,-2e-9,RigidTransform3d.Identity)),
        ["VaultRecords"]=Of(()=>VaultRecords.Json,()=>new JsonSerializerOptions
        {
            PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
            Converters={new JsonStringEnumConverter(null,allowIntegerValues:false)}
        },VaultChange("yo é","text \"q\"")),
        ["MaterialAppearance"]=Of(()=>CadMaterialAuthoringService.AppearanceJson,()=>new JsonSerializerOptions
        {
            PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=32,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            Converters={new JsonStringEnumConverter(allowIntegerValues:false)}
        },new CadMaterialAppearance()),
        ["EditorJson"]=Of(()=>EditorJson.Default,()=>JsonSerializerOptions.Default,
            new CadMaterialAuthoringService.EditReceipt(true,"set","m","d","s",true,["a","b"])),
        ["AgentJson"]=Of(()=>AgentJson.Default,()=>JsonSerializerOptions.Default,new McpToolServer.ToolFailure(false,"Failed: é <\"x\">")),
        ["AgentJsonPage"]=Of(()=>AgentJson.Default,()=>JsonSerializerOptions.Default,new Dictionary<string,object>(StringComparer.Ordinal)
            {["success"]=JsonDocument.Parse("true").RootElement.Clone(),["count"]=3,["message"]="rows",["items"]=new[]{JsonDocument.Parse("{\"n\":1.50}").RootElement.Clone()}}),
        ["Codex"]=Of<object>(()=>CodexAppServerClient.JsonOptions,()=>new JsonSerializerOptions(JsonSerializerDefaults.Web),new CodexEmptyObject()),
        ["AiAssistantSettings"]=Of(()=>JsonAiAssistantSettingsStore.SerializerOptions,()=>new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true},
            new AiAssistantSettings{Model="qwen é",Temperature=0.35}),
        ["LmStudioNodes"]=Of(()=>LmStudioJson.Nodes,()=>JsonSerializerOptions.Default,
            JsonNode.Parse("{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"number\",\"minimum\":-1.5}},\"required\":[\"a\"]}")!.AsObject()),
        ["CommandLine"]=Of(()=>CommandLineJson.Default,()=>JsonSerializerOptions.Default,
            new CadCommandLineService.DatumTarget("delete",Guid.Parse("11111111-2222-3333-4444-555555555555"),Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa"))),
        ["CadAgentPlain"]=Of(()=>CadAgentJson.Plain,()=>JsonSerializerOptions.Default,
            new CadWorkspaceAuthoring.DocumentIdentityJson(Guid.Parse("11111111-2222-3333-4444-555555555555"),"d","s","Part é",null,true,false,false)),
        ["CadAgentWeb"]=Of(()=>CadAgentJson.Web(),()=>new JsonSerializerOptions(JsonSerializerDefaults.Web),
            new CadAgentDocumentTools.DatumIdentityJson("/0","def","body",null,"rev","asset","F",3,"PlaneFace")),
        ["CadModelJson"]=Of(()=>CadModelJson.Options,CadModelJson.CreateOptions,new SketchPathReference(new(Guid.Parse("11111111-2222-3333-4444-555555555555")),
            Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa"),[new(new(Guid.Parse("8d3f0c5e-6a51-4d4f-9a0e-1b2c3d4e5f60")),true)])),
    };
    /// <summary>A record of a vault's history, written as VaultStore writes it (by its base type, with its discriminator).</summary>
    private static VaultEvent VaultChange(string author,string comment)=>new StateChanged(Guid.Parse("11111111-2222-3333-4444-555555555555"),2,
        VaultVersionState.InWork,VaultVersionState.Released,comment)
        {VaultId=Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa"),Sequence=7,Previous=Hash,TimeUtc=new DateTimeOffset(2026,12,8,1,2,3,TimeSpan.Zero),Author=author};
    private static JsonSerializerOptions CadBefore()=>new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true,MaxDepth=128,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter()}
    };
    public static TheoryData<string> Names()=>new(Cases.Keys);

    [Theory][MemberData(nameof(Names))]
    public void ChosenOptionsAreReadOnlyWithTheResolverOfTheirMode(string name)
    {
        var options=Cases[name].Chosen();
        Assert.True(options.IsReadOnly);
        // The reflection-based resolver the options overloads populated on first use, or generated metadata (a context, or one with a modifier).
        Assert.Equal(CadJsonMetadata.UseReflection,options.TypeInfoResolver is DefaultJsonTypeInfoResolver);
        Assert.Equal(!CadJsonMetadata.SourceGenerationOnly,CadJsonMetadata.UseReflection);
    }

    [Theory][MemberData(nameof(Names))]
    public void TheMetadataWritesWhatTheOptionsWroteBefore(string name)
    {
        var item=Cases[name];var chosen=item.Chosen();
        string before=item.WithOptions(item.Before()),written=item.WithTypeInfo(chosen);
        Assert.Equal(before,written);
        // The options overloads take the same metadata from the chosen options.
        Assert.Equal(written,item.WithOptions(chosen));
    }

    [Fact]
    public void HashedTextIsTheTextHashedBefore()
    {
        GeometryRecipe recipe=new BoxRecipe(40,30.5,-2e-9,RigidTransform3d.Identity);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(recipe,CadBefore())))),GuidedModelingReport.RecipeHash(recipe));
        var entry=VaultChange("yo","released");
        var body=JsonSerializer.SerializeToUtf8Bytes(entry,Cases["VaultRecords"].Before());
        var (bytes,hash)=VaultRecords.Encode(entry);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(body)),hash);
        Assert.Equal([..Encoding.ASCII.GetBytes("{\"sha256\":\""+hash+"\",\"body\":"),..body,(byte)'}'],bytes);
    }

    [Fact]
    public void MetadataOfOptionsNotYetReadOnlyIsWhatTheirFirstUseWouldMake()
    {
        var entry=new SectionEntry("features","sections/features.json",3,true,42,Hash);
        string expected=JsonSerializer.Serialize(entry,new JsonSerializerOptions{WriteIndented=true});
        // Options with a resolver are made read-only as they are.
        var resolved=new JsonSerializerOptions{WriteIndented=true,TypeInfoResolver=new DefaultJsonTypeInfoResolver()};
        Assert.Equal(expected,JsonSerializer.Serialize(entry,resolved.TypeInfo<SectionEntry>()));Assert.True(resolved.IsReadOnly);
        // Options without one get the reflection-based resolver, as the options overloads gave it; where only generated metadata may be
        // used they are refused, as the options overloads refuse them without dynamic code.
        var bare=new JsonSerializerOptions{WriteIndented=true};
        if(CadJsonMetadata.UseReflection)
        {
            Assert.Equal(expected,JsonSerializer.Serialize(entry,bare.TypeInfo<SectionEntry>()));
            Assert.True(bare.IsReadOnly);Assert.IsAssignableFrom<DefaultJsonTypeInfoResolver>(bare.TypeInfoResolver);
        }
        else Assert.Throws<InvalidOperationException>(()=>bare.TypeInfo<SectionEntry>());
    }

    /// <summary>
    /// JsonArray.Add&lt;T&gt; needs reflection: the view markup's camera vectors are made from JsonNode's conversions from double, and the MCP
    /// tool list adds its objects as JsonNode. Both are the same nodes and text as before.
    /// </summary>
    [Fact]
    public void JsonArraysMadeWithoutTheGenericAddAreTheSame()
    {
        foreach(var (x,y,z) in new[]{(1.0,-2.5,3e-7),(0.0,-0.0,1e300),(0.1+0.2,1.0/3,-123456.789)})
        {
            JsonArray before=[x,y,z];
            Assert.Equal(before.ToJsonString(),new JsonArray(x,y,z).ToJsonString());
        }
        var tool=new JsonObject{["name"]="cad_query",["inputSchema"]=JsonNode.Parse("{\"type\":\"object\"}")};var again=tool.DeepClone().AsObject();
        var generic=new JsonArray();generic.Add(tool);
        var node=new JsonArray();node.Add((JsonNode)again);
        Assert.Same(tool,generic[0]);Assert.Same(again,node[0]);
        Assert.Equal(new JsonObject{["tools"]=generic}.ToJsonString(),new JsonObject{["tools"]=node}.ToJsonString());
    }
}
