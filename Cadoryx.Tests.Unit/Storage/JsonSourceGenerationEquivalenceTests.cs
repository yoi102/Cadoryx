using System.Collections;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Xunit;

namespace Cadoryx.Tests.Storage;

/// <summary>
/// The Avalonia interface (NativeAOT) writes and reads JSON through the source-generated contexts of Cadoryx.IO and Cadoryx.Db, the WPF
/// interface through the reflection-based options, and a document written by one is read by the other with unmapped members disallowed.
/// So for each root type of each context both must write the same text and read what the other wrote. The reflection-based options are
/// built here as the production code builds them, whatever CADORYX_JSON_SOURCE_GENERATION_ONLY says.
/// </summary>
public sealed class JsonSourceGenerationEquivalenceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Assembly Io=typeof(CadJson).Assembly,Db=typeof(GuidedModelingReport).Assembly;
    private static readonly JsonSerializerOptions CadReflection=new()
    {
        TypeInfoResolver=new DefaultJsonTypeInfoResolver(),PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true,MaxDepth=128,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,Converters={new JsonStringEnumConverter()}
    };
    private static readonly JsonSerializerOptions RecoveryReflection=new()
        {TypeInfoResolver=new DefaultJsonTypeInfoResolver(),PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=16};
    private static readonly JsonSerializerOptions DeliveryReflection=new()
        {TypeInfoResolver=new DefaultJsonTypeInfoResolver(),WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    private static readonly JsonSerializerOptions TemplateReflection=new()
        {TypeInfoResolver=new DefaultJsonTypeInfoResolver(),WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=16};

    private static Type ContextType(string name)=>(name.StartsWith("Cadoryx.Db.",StringComparison.Ordinal)?Db:Io).GetType(name,true)!;
    private static JsonSerializerOptions Generated(string name)=>
        ((JsonSerializerContext)ContextType(name).GetProperty("Default",BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!).Options;
    private static readonly JsonSerializerOptions CadGenerated=Generated("Cadoryx.IO.CadIoJsonContext"),
        GuidedGenerated=Generated("Cadoryx.Db.Features.GuidedModelingJsonContext");
    private static JsonSerializerOptions ReflectionFor(string name)=>name switch
    {
        "Cadoryx.IO.CadRecoveryJsonContext"=>RecoveryReflection,"Cadoryx.IO.CadDeliveryJsonContext"=>DeliveryReflection,
        "Cadoryx.IO.DrawingTemplateJsonContext"=>TemplateReflection,_=>CadReflection
    };
    public static TheoryData<string> Contexts()=>new(){"Cadoryx.IO.CadIoJsonContext","Cadoryx.IO.CadRecoveryJsonContext","Cadoryx.IO.CadDeliveryJsonContext",
        "Cadoryx.IO.DrawingTemplateJsonContext","Cadoryx.Db.Features.GuidedModelingJsonContext"};

    [Fact]
    public void OptionsUseTheGeneratedContextsExactlyWhenOnlyGeneratedMetadataMayBeUsed()
    {
        Assert.Equal(CadJsonMetadata.SourceGenerationOnly,CadJson.Options.TypeInfoResolver is JsonSerializerContext);
        Assert.Equal(CadJsonMetadata.SourceGenerationOnly,GuidedModelingReport.JsonOptions.TypeInfoResolver is JsonSerializerContext);
        foreach(var options in new[]{CadGenerated,GuidedGenerated})
        {
            Assert.Equal(JsonNamingPolicy.CamelCase,options.PropertyNamingPolicy);Assert.True(options.WriteIndented);Assert.Equal(128,options.MaxDepth);
            Assert.Equal(JsonUnmappedMemberHandling.Disallow,options.UnmappedMemberHandling);
        }
    }

    /// <summary>Every [JsonSerializable] root of every context, and every derived type of the polymorphic hierarchies, with two generated samples each.</summary>
    [Theory][MemberData(nameof(Contexts))]
    public void EveryRootTypeWritesTheSameTextAndReadsTheOthers(string name)
    {
        var reflection=ReflectionFor(name);var generated=Generated(name);
        var roots=ContextType(name).GetCustomAttributesData().Where(a=>a.AttributeType==typeof(JsonSerializableAttribute))
            .Select(a=>(Type)a.ConstructorArguments[0].Value!).ToList();
        Assert.NotEmpty(roots);
        var bases=new List<Type>(roots);
        if(name=="Cadoryx.IO.CadIoJsonContext")bases.AddRange([typeof(ContourRadiusLaw),typeof(CadDefinition)]);
        int written=0,samples=0;var refused=new List<string>();
        foreach(var type in bases)
        foreach(int seed in new[]{1,1000})
        {
            var derived=type.GetCustomAttributes<JsonDerivedTypeAttribute>(false).Select(a=>a.DerivedType).ToArray();
            foreach(var concrete in derived.Length==0?[type]:derived)
            {
                samples++;
                if(Same(type,new Sampler(seed).Make(concrete),reflection,generated,false))written++;else refused.Add(concrete.Name);
            }
        }
        // Samples whose own validation refuses the arbitrary values fail alike in both and are counted as not written.
        output.WriteLine($"{name}: {roots.Count} roots, {written} of {samples} samples written alike; refused alike: {string.Join(", ",refused.Distinct())}");
        Assert.True(written*2>samples,$"{name}: only {written} of {samples} samples could be written.");
    }

    /// <summary>The drawing manufacturing partition writes its occurrence paths through its own converter over CadJson.Options.</summary>
    [Fact]
    public void ManufacturingPartitionWritesOccurrencePathsAlike()
    {
        var section=Io.GetType("Cadoryx.IO.Sections.DrawingManufacturingSection",true)!;
        var converter=(JsonConverter)Activator.CreateInstance(section.GetNestedType("PathConverter",BindingFlags.NonPublic)!,nonPublic:true)!;
        var reflection=new JsonSerializerOptions(CadReflection){Converters={converter}};var generated=new JsonSerializerOptions(CadGenerated){Converters={converter}};
        var data=section.GetNestedType("ManufacturingData",BindingFlags.NonPublic)!;int written=0;
        foreach(int seed in new[]{1,1000,5000})
        {
            var value=new Sampler(seed).Make(data);
            if(Same(data,value,reflection,generated,false))written++;
            Assert.Contains("\"document\": \"",JsonSerializer.Serialize(value,data,generated));
        }
        Assert.Equal(3,written);
    }

    public static TheoryData<string> Documents()=>new(){"v1-box","v2-box","v2-colored-assembly","m3v-colored","m4s1-sketches","m4s2-linked",
        "m4t1-topology","m4t1h1-history","m4t1h2a-history","m4t2-local"};

    /// <summary>Documents with bodies, features, sketches, layers, materials and settings: their manifest, legacy JSON sections and current sections.</summary>
    [Theory][MemberData(nameof(Documents))]
    public async Task FixtureDocumentsWriteTheSameSectionsBothWays(string name)
    {
        string path=Path.Combine(AppContext.BaseDirectory,"Fixtures","Storage",name+".cadoryx");
        using(var zip=ZipFile.OpenRead(path))
        {
            Same(Read<CadManifest>(zip,"manifest.json"));
            // Legacy JSON sections lack later members (a missing array stays default until the migration), so only reading is compared strictly.
            foreach(var (kind,type) in new[]{("document","DocumentSection"),("structure","StructureSection"),("features","FeaturesSection"),("presentation","PresentationSection")})
                if(zip.GetEntry("sections/"+kind+".json") is {} entry)
                {
                    using var stream=entry.Open();using var copy=new MemoryStream();stream.CopyTo(copy);
                    Same(copy.ToArray(),Io.GetType("Cadoryx.IO."+type,true)!,real:false);
                }
        }
        var assets=new MemoryAssetStore();
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);var d=loaded.Snapshot;
        Same(Section("DocumentSection",d.Id,d.StateId,d.Name,d.RootAssemblyId,d.Settings,d.AssemblyConstraints.Values.ToImmutableArray()));
        Same(Section("StructureSection",d.Definitions.Values.ToImmutableArray(),d.Bodies.Values.ToImmutableArray()));
        Same(Section("FeaturesSection",d.Features.Values.ToImmutableArray()));
        Same(Section("PresentationSection",d.Layers.Values.ToImmutableArray(),d.Materials.Values.ToImmutableArray()));
        Same(d.Settings with{DisplayUnit=LengthUnit.Inch,DecimalPlaces=5,BackgroundTopArgb=0xFF102030});
        foreach(var feature in d.Features.Values){Same(feature);Same<GeometryRecipe>(feature.Recipe);SameHash(feature.Recipe);}
        Same(SketchExpressionSectionStorage.EncodeJson(d.Sketches.Values),typeof(PackSketchExpressionSection));
        Same(SketchRegionSectionStorage.EncodeJson(d.Sketches.Values),typeof(PackSketchRegionSection));
        // A saved copy: its manifest as CadJson.Options wrote it, and the delivery reports of the document.
        using var files=new TestFiles();string saved=files.PathFor("saved.cadoryx");
        await new CadDocumentStorage().SaveAsync(d,assets,saved);
        using(var zip=ZipFile.OpenRead(saved))
        {
            using var stream=zip.GetEntry("manifest.json")!.Open();using var copy=new MemoryStream();stream.CopyTo(copy);
            Same(copy.ToArray(),typeof(CadManifest));
        }
        var bom=BillOfMaterials.Create(d);
        Same(typeof(BillOfMaterials),bom,DeliveryReflection,Generated("Cadoryx.IO.CadDeliveryJsonContext"),true);
        var options=new DeliveryOptions(IncludeStep:true,IncludeStl:true);
        Same(typeof(Cadoryx.IO.Exchange.ExchangeLossReport),Cadoryx.IO.Exchange.ExchangeLossReport.Create(d,options),DeliveryReflection,Generated("Cadoryx.IO.CadDeliveryJsonContext"),true);
        Same(typeof(DeliveryManifest),new DeliveryManifest(2,d.Id.ToString(),d.StateId.ToString(),d.Name,DateTimeOffset.UnixEpoch,options,"kernel",
            [new("model.cadoryx",12,new string('a',64))],[new("DELIVERY.SCOPE","Scope.")]),DeliveryReflection,Generated("Cadoryx.IO.CadDeliveryJsonContext"),true);
        var record=Io.GetType("Cadoryx.IO.CadRecoveryStore+RecoveryRecord",true)!;
        Same(record,Activator.CreateInstance(record,1,2L,Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),d.Id,d.StateId,d.Name,@"C:\a b\c.cadoryx",DateTimeOffset.UnixEpoch),
            RecoveryReflection,Generated("Cadoryx.IO.CadRecoveryJsonContext"),true);
    }

    /// <summary>Recipes of many kinds, including the polymorphic radius laws inside them, and the recipe hash, which must not change.</summary>
    [Fact]
    public void RecipesOfManyKindsWriteTheSameTextAndHash()
    {
        var geometry=new GeometryAssetRef(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(1,2,3)),6);
        var other=geometry with{AssetId=new(new string('b',64)),Revision=GeometryRevisionId.New()};
        var doc=DocumentId.New();var feature=FeatureId.New();
        var face=new ExactTopologySelection(doc,feature,geometry.Revision,geometry.AssetId,new string('c',64),3,HistoryShapeKind.Face,"data-only");
        var pose=new RigidTransform3d(new(11,-7,3),Quaterniond.FromEulerDegrees(23,41,17));
        var square=new SketchProfile([new(0,0),new(1,0),new(1,1),new(0,1)]);var circle=SketchProfile.FromCircle(new(0,0),1);
        GeometryRecipe[] recipes=
        [
            new BoxRecipe(1,2,3,pose),new CylinderRecipe(1,2,RigidTransform3d.Identity),new SphereRecipe(2,pose),new ConeRecipe(2,1,3,pose),
            new TorusRecipe(5,1,pose),new WedgeRecipe(1,2,3,.5,pose),new ImportedRecipe(geometry),new TransformRecipe(geometry,pose),
            new BooleanRecipe(BooleanOperation.Cut,[geometry,other]),new PipeRecipe(geometry,10,1),
            new RepetitionRecipe(geometry,RepetitionKind.Linear,pose,3,5,[Guid.NewGuid(),Guid.NewGuid()]),
            new HoleRecipe(geometry,pose,new(1,2),5,Through:false,Depth:4,Head:HoleHead.Counterbore,HeadDiameter:8,HeadDepth:2),
            new LocalFeatureRecipe(geometry,new BoxRecipe(1,2,3,pose),BoxBoundary.XMax,BoxBoundary.YMax,LocalFeatureOperation.Chamfer,.2,SecondDistance:.3),
            new ExtrudeRecipe(square,5,pose),
            new ExtrudeRecipe(square,0,RigidTransform3d.Identity,new ExtrusionOptions(Operation:ExtrusionOperation.Fuse,Source:geometry,
                Termination:ExtrusionTermination.FiniteSurface,LimitFace:face,LimitGeometry:other,SupportFace:face,SurfaceBranch:ExtrusionSurfaceBranch.Near,
                FromSurface:new(face,geometry,ExtrusionSurfaceBranch.Far))),
            new RevolveRecipe(circle,Math.PI,pose),
            new SweepRecipe(new(circle,pose),new([new(new(0,0),new(0,5)),new(new(0,5),new(3,8),new(1,7))],pose*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0)))),
            new LoftRecipe([pose,pose*RigidTransform3d.Translate(0,0,5)],[new(Guid.NewGuid(),null,[circle,square])],GuidedOutput.Sheet,Ruled:true),
            new ExtrusionPatternRecipe(feature,new ExtrudeRecipe(square,2,pose),new RepetitionRecipe(geometry,RepetitionKind.Circular,pose,4,Math.PI/2,
                [Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()],FullCircle:true)),
            new SheetMetalRecipe([new(0,0),new(20,0),new(20,10),new(0,10)],1,1.5,.4,[new(0,5),new(2,4,-45,SheetMetalBendDirection.Down)],pose)
                {Bulges=[0,.2,0,0],RoundCutouts=[new(new(5,5),1)],CloseCorners=true},
            // 2026-12-10: a sketched bend (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), with its bend lines.
            new SheetMetalSketchedBendRecipe(geometry,SketchId.New(),pose,[new(Cadoryx.Db.Sketches.SketchEntityId.New(),new(0,0),new(0,10)),new(Cadoryx.Db.Sketches.SketchEntityId.New(),new(5,0),new(5,10))],
                new(-3,4),72.5,SheetMetalBendDirection.Down,SheetMetalBendPosition.MaterialOutside,1.25,.38),
            // 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a forming tool.
            new SheetMetalFormRecipe(geometry,pose,[new(1,2),new(30,4)],SheetMetalFormTool.Louver,SheetMetalBendDirection.Down,.3,0,4,0,0,0,30,12,1,.44),
        ];
        Assert.True(recipes.Select(r=>r.GetType()).Distinct().Count()>=19);
        foreach(var recipe in recipes)
        {
            Same<GeometryRecipe>(recipe);SameHash(recipe);
            Same(new FeatureDefinition(feature,DefinitionId.New(),recipe.GetType().Name,recipe,[],BodyId.New(),geometry));
        }
        ContourRadiusLaw[] laws=[new ConstantContourRadius(1),new LinearContourRadius(1,2),new SmoothContourRadius(1,2,.1,-.1),
            new SampledContourRadius([new(Guid.NewGuid(),0,1),new(Guid.NewGuid(),.5,1.5),new(Guid.NewGuid(),1,2)]),
            new SplineContourRadius([new(Guid.NewGuid(),1),new(Guid.NewGuid(),2)],[0,1],[2,2],1)];
        foreach(var law in laws)Same<ContourRadiusLaw>(law);
    }

    /// <summary>A guided modeling report, alone (GuidedModelingReport.JsonOptions) and as the report section holds it (CadJson.Options).</summary>
    [Fact]
    public void GuidedModelingReportsWriteTheSameTextBothWays()
    {
        var pose=RigidTransform3d.Identity;var circle=SketchProfile.FromCircle(new(0,0),1);
        var recipe=new SweepRecipe(new(circle,pose),new([new(new(0,0),new(0,5))],new RigidTransform3d(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0))));
        var stage=new GuidedModelingStage(GuidedModelingOperation.Sweep,"sweep",Guid.NewGuid(),3,[new string('a',64),new string('b',64)],new string('c',64),
            1e-6,1e-5,1e-3,64,11,1e-8,true,true,true,0,2,"Done.","{\"tolerance3d\":1E-06,\"toleranceBoundary\":1E-05,\"toleranceAngular\":0.001}");
        var prism=new GuidedModelingStage(GuidedModelingOperation.Prism,"prism",null,null,[new string('d',64)],new string('e',64),
            null,null,null,null,null,null,null,null,null,null,null,null,null);
        var report=new GuidedModelingReport(1,GuidedModelingReport.CurrentAdapterVersion,"sdk 1","runtime 2","bridge 3","abi 4","occt 8",recipe,
            GuidedModelingReport.RecipeHash(recipe),GeometryRevisionId.New(),new(new string('f',64)),[stage,prism]);
        Same(typeof(GuidedModelingReport),report,CadReflection,GuidedGenerated,true);
        Same(report);
        Same(new[]{new GuidedModelingReportEntry(FeatureId.New(),report)});
    }

    /// <summary>The JSON sketch partitions: curve expressions, and region joints of the legacy fixtures.</summary>
    [Fact]
    public void SketchPartitionsWriteTheSameTextBothWays()
    {
        var ellipse=new SketchEllipseGeometry(new(2,-3),new(7,1.5),new(-.8,2.6),.2,1.8);
        foreach(var boundary in new[]{new SketchBoundaryCurve(new(0,0),new(8,4)),new SketchBoundaryCurve(new(4,0),new(-4,0),new(0,4)),
            new SketchBoundaryCurve(ellipse.At(0),ellipse.At(1)){Ellipse=ellipse}})
        {
            var expression=SketchCurveExpressionGeometry.FromBoundary(boundary);
            Same(SketchCurveExpressionStorage.EncodeJson(expression),typeof(PackSketchCurveExpression));
            Same(SketchCurveExpressionStorage.EncodeJson(expression.Offset(.075).Reverse().Offset(-.025).Trim(.1,.9)),typeof(PackSketchCurveExpression));
        }
        var sketches=new[]{SketchTestData.Rectangle(),SketchTestData.Empty()};
        Same(SketchExpressionSectionStorage.EncodeJson(sketches),typeof(PackSketchExpressionSection));
        Same(SketchRegionSectionStorage.EncodeJson(sketches),typeof(PackSketchRegionSection));
        var legacy=Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"Fixtures","Storage","RegionConnectionsLegacy"),"*.json")
            .Where(f=>Path.GetFileName(f)!="manifest.json").ToArray();
        Assert.NotEmpty(legacy);
        foreach(var file in legacy)Same(File.ReadAllBytes(file),typeof(LegacyPackSketchRegionSection));
    }

    // ---- comparisons

    private static void Same<T>(T value)=>Same(typeof(T),value,CadReflection,CadGenerated,true);
    private static void Same(Type type,object? value)=>Same(type,value,CadReflection,CadGenerated,true);
    private static void Same((Type Type,object Value) section)=>Same(section.Type,section.Value);
    /// <summary>Stored text: both read it into values that write alike (or fail to write alike), and what reflection read compares as in <see cref="Same(Type,object?,JsonSerializerOptions,JsonSerializerOptions,bool)"/>.</summary>
    private static void Same(byte[] json,Type type,bool real=true)
    {
        var value=JsonSerializer.Deserialize(json,type,CadReflection);
        Same(type,value,CadReflection,CadGenerated,real);
        string Write(object? read){try{return JsonSerializer.Serialize(read,type,CadReflection);}catch(Exception error) when(!real){return error.GetType().FullName!;}}
        Text(type,"read generated",Write(value),Write(JsonSerializer.Deserialize(json,type,CadGenerated)));
    }
    private static void SameHash(GeometryRecipe recipe)
    {
        string Hash(JsonSerializerOptions options)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(recipe,options))));
        Assert.Equal(Hash(CadReflection),Hash(GuidedGenerated));Assert.Equal(Hash(CadReflection),GuidedModelingReport.RecipeHash(recipe));
    }
    private static T Read<T>(ZipArchive zip,string entry)=>(T)Read(zip.GetEntry(entry)!,typeof(T));
    private static object Read(ZipArchiveEntry entry,Type type)
    {using var stream=entry.Open();return JsonSerializer.Deserialize(stream,type,CadReflection)!;}
    private static (Type,object) Section(string name,params object[] values)
    {var type=Io.GetType("Cadoryx.IO."+name,true)!;return(type,Activator.CreateInstance(type,values)!);}

    /// <summary>
    /// Both options write the same text, the same UTF-8 bytes, and read back alike. With <paramref name="real"/> the value is real data
    /// and must also read back to the same text; arbitrary samples may be refused by their own validation, then by both alike.
    /// </summary>
    private static bool Same(Type type,object? value,JsonSerializerOptions reflection,JsonSerializerOptions generated,bool real)
    {
        string expected;
        try{expected=JsonSerializer.Serialize(value,type,reflection);}
        catch(Exception error) when(!real)
        {
            // A value neither can write (such as a default ImmutableArray, which reflection refuses with InvalidOperationException and the
            // generated code with NullReferenceException) must be refused by both; the exception types may differ.
            var other=Record.Exception(()=>JsonSerializer.Serialize(value,type,generated));
            Assert.True(other is not null,$"{type}: reflection threw {error.GetType().Name} ({error.Message}), generated wrote it");
            return false;
        }
        Text(type,"write",expected,JsonSerializer.Serialize(value,type,generated));
        Assert.True(Encoding.UTF8.GetBytes(expected).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value,type,generated)),$"{type}: UTF-8 bytes differ.");
        object? byReflection=null,byGenerated=null;
        var reflectionError=Record.Exception(()=>byReflection=JsonSerializer.Deserialize(expected,type,reflection));
        var generatedError=Record.Exception(()=>byGenerated=JsonSerializer.Deserialize(expected,type,generated));
        if(real)
        {
            Assert.True(reflectionError is null,$"{type}: reflection cannot read its own text: {reflectionError}");
            Assert.True(generatedError is null,$"{type}: generated cannot read the reflection text: {generatedError}");
            Text(type,"reread",expected,JsonSerializer.Serialize(byGenerated,type,generated));
        }
        Assert.True(reflectionError?.GetType()==generatedError?.GetType(),$"{type}: reading gave {reflectionError?.GetType().Name??"a value"} by reflection, "+
            $"{generatedError?.GetType().Name??"a value"} generated: {reflectionError?.Message} | {generatedError?.Message}");
        if(reflectionError is null)Text(type,"read",JsonSerializer.Serialize(byReflection,type,reflection),JsonSerializer.Serialize(byGenerated,type,generated));
        return true;
    }
    private static void Text(Type type,string step,string expected,string actual)
    {
        if(expected==actual)return;
        int i=0;while(i<expected.Length&&i<actual.Length&&expected[i]==actual[i])i++;
        static string Around(string text,int at)=>text[Math.Max(0,at-200)..Math.Min(text.Length,at+200)];
        Assert.Fail($"{type} ({step}): the texts differ at {i} of {expected.Length}/{actual.Length}.\n--- reflection\n{Around(expected,i)}\n--- generated\n{Around(actual,i)}");
    }

    /// <summary>Arbitrary but deterministic values for any record graph: one element per collection, a bounded number of objects.</summary>
    private sealed class Sampler(int seed)
    {
        private const int Depth=12,Budget=3000;
        private int next=seed,made;
        private static readonly Dictionary<Type,Type> Factories=new()
        {
            [typeof(ImmutableArray<>)]=typeof(ImmutableArray),[typeof(ImmutableList<>)]=typeof(ImmutableList),[typeof(IImmutableList<>)]=typeof(ImmutableList),
            [typeof(ImmutableHashSet<>)]=typeof(ImmutableHashSet),[typeof(IImmutableSet<>)]=typeof(ImmutableHashSet),[typeof(ImmutableSortedSet<>)]=typeof(ImmutableSortedSet),
            [typeof(ImmutableDictionary<,>)]=typeof(ImmutableDictionary),[typeof(IImmutableDictionary<,>)]=typeof(ImmutableDictionary),
            [typeof(ImmutableSortedDictionary<,>)]=typeof(ImmutableSortedDictionary),
        };
        public object? Make(Type type,int depth=0)
        {
            if(Nullable.GetUnderlyingType(type) is {} inner)return Make(inner,depth);
            bool small=depth>Depth||made>Budget;
            if(type==typeof(string))return "s"+next++;
            if(type==typeof(bool))return next++%2==0;
            if(type==typeof(int))return next++%7+1;
            if(type==typeof(long))return (long)next++;
            if(type==typeof(uint))return 0xFF000000u|(uint)(next++&0xFFFFFF);
            if(type==typeof(ulong))return (ulong)next++;
            if(type==typeof(short))return (short)(next++%100);
            if(type==typeof(ushort))return (ushort)(next++%100);
            if(type==typeof(byte))return (byte)(next++%200);
            if(type==typeof(double))return .5+.25*(next++%400);
            if(type==typeof(float))return .5f+.25f*(next++%400);
            if(type==typeof(decimal))return .5m+.25m*(next++%400);
            if(type==typeof(Guid)){var bytes=new byte[16];BitConverter.TryWriteBytes(bytes,next++);bytes[15]=1;return new Guid(bytes);}
            if(type==typeof(DateTimeOffset))return new DateTimeOffset(2026,12,6,10,0,next++%60,TimeSpan.Zero);
            if(type==typeof(DateTime))return new DateTime(2026,12,6,10,0,next++%60,DateTimeKind.Utc);
            if(type==typeof(TimeSpan))return TimeSpan.FromSeconds(next++);
            if(type==typeof(JsonElement)){using var json=JsonDocument.Parse("{\"value\":"+next++ +"}");return json.RootElement.Clone();}
            if(type==typeof(object))return null;
            if(type.IsEnum){var values=Enum.GetValues(type);return values.GetValue(values.Length>1?1+next++%(values.Length-1):0);}
            made++;
            if(type.IsArray)
            {
                var element=type.GetElementType()!;var array=Array.CreateInstance(element,small?0:1);
                if(array.Length>0)array.SetValue(Make(element,depth+1),0);
                return array;
            }
            if(type.IsGenericType)
            {
                var definition=type.GetGenericTypeDefinition();var arguments=type.GetGenericArguments();
                if(arguments.Length==2&&(Factories.ContainsKey(definition)||definition==typeof(Dictionary<,>)||definition==typeof(IDictionary<,>)||
                    definition==typeof(IReadOnlyDictionary<,>)))
                {
                    var dictionary=(IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(arguments))!;
                    if(!small&&Make(arguments[0],depth+1) is {} key)dictionary.Add(key,Make(arguments[1],depth+1));
                    return Factories.TryGetValue(definition,out var dictionaries)?CreateRange(dictionaries,arguments,dictionary):dictionary;
                }
                if(arguments.Length==1)
                {
                    var items=Make(arguments[0].MakeArrayType(),small?Depth+1:depth);
                    if(Factories.TryGetValue(definition,out var factory))return CreateRange(factory,arguments,items!);
                    if(type.IsInterface&&type.IsAssignableFrom(arguments[0].MakeArrayType()))return items;
                    if(definition==typeof(List<>))return Activator.CreateInstance(type,items);
                }
            }
            if(type.IsInterface)return null;
            if(type.IsAbstract)
            {
                var derived=type.GetCustomAttributes<JsonDerivedTypeAttribute>(false).Select(a=>a.DerivedType).ToArray();
                return small||derived.Length==0?null:Make(derived[next++%derived.Length],depth);
            }
            if(small&&!type.IsValueType)return null;
            var constructor=type.GetConstructors().OrderByDescending(c=>c.GetParameters().Length).FirstOrDefault();
            if(constructor is null)return type.IsValueType?Activator.CreateInstance(type):null;
            var parameters=constructor.GetParameters();object? value;
            try{value=constructor.Invoke([..parameters.Select(p=>Make(p.ParameterType,depth+1))]);}
            catch(TargetInvocationException)
            {
                try{value=constructor.Invoke([..parameters.Select(p=>p.HasDefaultValue?p.DefaultValue:Make(p.ParameterType,Depth+1))]);}
                catch(TargetInvocationException){return type.IsValueType?Activator.CreateInstance(type):null;}
            }
            var names=parameters.Select(p=>p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var property in type.GetProperties(BindingFlags.Public|BindingFlags.Instance))
                if(property.SetMethod is {IsPublic:true}&&property.GetIndexParameters().Length==0&&!names.Contains(property.Name))
                    try{property.SetValue(value,Make(property.PropertyType,depth+1));}
                    catch(TargetInvocationException){}
            return value;
        }
        private static object CreateRange(Type factory,Type[] arguments,object items)=>factory.GetMethods(BindingFlags.Public|BindingFlags.Static)
            .Single(m=>m.Name=="CreateRange"&&m.GetGenericArguments().Length==arguments.Length&&m.GetParameters() is [{ParameterType.IsGenericType:true} p]&&
                p.ParameterType.GetGenericTypeDefinition()==typeof(IEnumerable<>))
            .MakeGenericMethod(arguments).Invoke(null,[items])!;
    }
}
