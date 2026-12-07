using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using MessagePack;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

[MessagePackObject]
public sealed record PackSketchExpressionSection([property:Key(0),JsonRequired] int SchemaVersion,
    [property:Key(1),JsonRequired] PackSketchExpressionTable[] Sketches);
[MessagePackObject]
public sealed record PackSketchExpressionTable([property:Key(0),JsonRequired] Guid Sketch,
    [property:Key(1),JsonRequired] PackSketchExpressionEntity[] Curves,
    [property:Key(2),JsonRequired] PackSketchExpressionContact[]? Contacts=null);
[MessagePackObject]
public sealed record PackSketchExpressionContact([property:Key(0),JsonRequired] int Position,
    [property:Key(1),JsonRequired] PackSketchExpressionContactConstraint Constraint);
[MessagePackObject]
public sealed record PackSketchExpressionContactConstraint([property:Key(0),JsonRequired] Guid Id,
    [property:Key(1),JsonRequired] string Kind,[property:Key(2),JsonRequired] Guid[] Targets,
    [property:Key(3),JsonRequired] double[] Values,[property:Key(4),JsonRequired] bool Enabled)
{
    internal static PackSketchExpressionContactConstraint From(PackSketchConstraint c)=>new(c.Id,c.Kind,c.Targets,c.Values,c.Enabled);
    internal PackSketchConstraint ToConstraint()=>new(Id,Kind,Targets,Values,Enabled);
}
[MessagePackObject]
public sealed record PackLegacySketchExpressionSection([property:Key(0),JsonRequired] int SchemaVersion,
    [property:Key(1),JsonRequired] PackLegacySketchExpressionTable[] Sketches);
[MessagePackObject]
public sealed record PackLegacySketchExpressionTable([property:Key(0),JsonRequired] Guid Sketch,
    [property:Key(1),JsonRequired] PackLegacySketchExpressionEntity[] Curves);
[MessagePackObject]
public sealed record PackLegacySketchExpressionEntity([property:Key(0),JsonRequired] Guid Id,
    [property:Key(1),JsonRequired] PackSketchCurveExpression Geometry,[property:Key(2),JsonRequired] PackSketchExpressionSource? Source,
    [property:Key(3),JsonRequired] bool IsConstruction);
[MessagePackObject]
public sealed record PackLegacySketchExpressionContactSection([property:Key(0),JsonRequired] int SchemaVersion,
    [property:Key(1),JsonRequired] PackLegacySketchExpressionContactTable[] Sketches);
[MessagePackObject]
public sealed record PackLegacySketchExpressionContactTable([property:Key(0),JsonRequired] Guid Sketch,
    [property:Key(1),JsonRequired] PackLegacySketchExpressionEntity[] Curves,
    [property:Key(2),JsonRequired] PackSketchExpressionContact[] Contacts);
[MessagePackObject]
public sealed record PackSketchExpressionEntity([property:Key(0),JsonRequired] Guid Id,
    [property:Key(1),JsonRequired] PackSketchCurveExpression Geometry,[property:Key(2),JsonRequired] PackSketchExpressionSource? Source,
    [property:Key(3),JsonRequired] bool IsConstruction,[property:Key(4),JsonRequired] PackSketchExpressionEndpoints? Endpoints=null);
[MessagePackObject]
public sealed record PackSketchExpressionEndpoints([property:Key(0),JsonRequired] Guid Start,[property:Key(1),JsonRequired] Guid End,
    [property:Key(2),JsonRequired] Guid StartEquation,[property:Key(3),JsonRequired] Guid EndEquation);
[MessagePackObject]
public sealed record PackSketchExpressionSource([property:Key(0),JsonRequired] Guid Entity,[property:Key(1),JsonRequired] int Kind,
    [property:Key(2),JsonRequired] PackSketchCurveExpression Geometry,[property:Key(3),JsonRequired] int BasisDepth,
    [property:Key(4),JsonRequired] bool IsFrozen);

/// <summary>The independent JSON3/MessagePack4 section attaches exact author entities and their
/// contact relations atomically. Geometry bytes alone are never source/native proof.</summary>
public static class SketchExpressionSectionStorage
{
    public const int JsonSchemaVersion=3;
    public const int SchemaVersion=4;
    public const int MaximumBytes=32*1024*1024;
    public static byte[] EncodeJson(IEnumerable<CadSketch> sketches)=>Check(JsonSerializer.SerializeToUtf8Bytes(Pack(sketches) with{SchemaVersion=JsonSchemaVersion},CadJson.Options.TypeInfo<PackSketchExpressionSection>()));
    public static byte[] EncodeMessagePack(IEnumerable<CadSketch> sketches)=>Check(MessagePackSerializer.Serialize(Pack(sketches)));
    public static ImmutableDictionary<SketchId,CadSketch> AttachJson(ReadOnlyMemory<byte> bytes,ImmutableDictionary<SketchId,CadSketch> sketches)=>
        Decode(()=>Attach(JsonSerializer.Deserialize<PackSketchExpressionSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackSketchExpressionSection>())??
            throw new CadMessage("IO.NullExpressionSection","Null expression section.").Corrupt(),sketches,JsonSchemaVersion));
    public static ImmutableDictionary<SketchId,CadSketch> AttachMessagePack(ReadOnlyMemory<byte> bytes,ImmutableDictionary<SketchId,CadSketch> sketches)=>Decode(()=>
    {
        CheckShape(Check(bytes));return Attach(MessagePackSerializer.Deserialize<PackSketchExpressionSection>(bytes,
            MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData)),sketches);
    });
    internal static byte[] JsonToMessagePack(ReadOnlyMemory<byte> bytes,int version=JsonSchemaVersion)=>Decode(()=>
    {
        var value=version==1?UpgradeLegacy(JsonSerializer.Deserialize<PackLegacySketchExpressionSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackLegacySketchExpressionSection>())!,1):
            version==2?UpgradeLegacyContacts(JsonSerializer.Deserialize<PackLegacySketchExpressionContactSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackLegacySketchExpressionContactSection>())!,2):
            JsonSerializer.Deserialize<PackSketchExpressionSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackSketchExpressionSection>())??throw new CadMessage("IO.NullExpressionSection","Null expression section.").Corrupt();
        _=Read(value,version<=2?SchemaVersion:JsonSchemaVersion);return Check(MessagePackSerializer.Serialize(value with{SchemaVersion=SchemaVersion}));
    });
    internal static byte[] UpgradeMessagePack(ReadOnlyMemory<byte> bytes,int version=2)=>Decode(()=>
    {
        CheckShape(Check(bytes),version);
        var options=MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData);
        var value=version==2?UpgradeLegacy(MessagePackSerializer.Deserialize<PackLegacySketchExpressionSection>(bytes,options),2):
            UpgradeLegacyContacts(MessagePackSerializer.Deserialize<PackLegacySketchExpressionContactSection>(bytes,options),3);
        _=Read(value);return Check(MessagePackSerializer.Serialize(value));
    });
    private static PackSketchExpressionEntity UpgradeEntity(PackLegacySketchExpressionEntity c)=>c is null?
        throw new CadMessage("IO.NullLegacyExpressionEntity","Null legacy expression entity.").Corrupt():new(c.Id,c.Geometry,c.Source,c.IsConstruction,null);
    private static PackSketchExpressionSection UpgradeLegacy(PackLegacySketchExpressionSection value,int version)
    {
        if(value is null||value.SchemaVersion!=version||value.Sketches is null)throw new CadMessage("IO.InvalidLegacyExpressionSection","Invalid legacy expression section.").Corrupt();
        return new(SchemaVersion,value.Sketches.Select(t=>t is null?throw new CadMessage("IO.NullLegacyExpressionTable","Null legacy expression table.").Corrupt():
            new PackSketchExpressionTable(t.Sketch,t.Curves.Select(UpgradeEntity).ToArray(),[])).ToArray());
    }
    private static PackSketchExpressionSection UpgradeLegacyContacts(PackLegacySketchExpressionContactSection value,int version)
    {
        if(value is null||value.SchemaVersion!=version||value.Sketches is null)throw new CadMessage("IO.InvalidLegacyExpressionContactSection","Invalid legacy expression contact section.").Corrupt();
        return new(SchemaVersion,value.Sketches.Select(t=>
        {
            if(t is null||t.Curves is null||t.Contacts is null||t.Contacts.Any(c=>c is null||c.Constraint is null||
                c.Constraint.Kind is not ("finite-parametric-contact" or "finite-parametric-curvature" or "sliding-parametric-contact")))
                throw new CadMessage("IO.EndpointRelationsCannotAppearLegacy","Endpoint relations cannot appear in a legacy expression-contact table.").Corrupt();
            return new PackSketchExpressionTable(t.Sketch,t.Curves.Select(UpgradeEntity).ToArray(),t.Contacts);
        }).ToArray());
    }
    internal static bool HasContacts(ReadOnlyMemory<byte> bytes,string encoding,int version)=>Decode(()=>
    {
        if(encoding=="messagepack"&&version==3)
        {CheckShape(Check(bytes),3);return Read(UpgradeLegacyContacts(MessagePackSerializer.Deserialize<PackLegacySketchExpressionContactSection>(bytes,
            MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData)),3)).Values.Any(t=>!t.Contacts.IsEmpty);}
        if(encoding=="json"&&version==2)
            return Read(UpgradeLegacyContacts(JsonSerializer.Deserialize<PackLegacySketchExpressionContactSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackLegacySketchExpressionContactSection>())!,2)).Values.Any(t=>!t.Contacts.IsEmpty);
        if(encoding=="messagepack"&&version==SchemaVersion)
        {CheckShape(Check(bytes));return Read(MessagePackSerializer.Deserialize<PackSketchExpressionSection>(bytes,
            MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData))).Values.Any(t=>!t.Contacts.IsEmpty);}
        if(encoding=="json"&&version==JsonSchemaVersion)
            return Read(JsonSerializer.Deserialize<PackSketchExpressionSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackSketchExpressionSection>())!,JsonSchemaVersion).Values.Any(t=>!t.Contacts.IsEmpty);
        return false;
    });
    internal static bool HasEndpoints(ReadOnlyMemory<byte> bytes,string encoding,int version)=>Decode(()=>
    {
        PackSketchExpressionSection? value=null;
        if(encoding=="messagepack"&&version==SchemaVersion)
        {CheckShape(Check(bytes));value=MessagePackSerializer.Deserialize<PackSketchExpressionSection>(bytes,MessagePackSerializerOptions.Standard.WithSecurity(MessagePackSecurity.UntrustedData));}
        else if(encoding=="json"&&version==JsonSchemaVersion)value=JsonSerializer.Deserialize<PackSketchExpressionSection>(Check(bytes).Span,CadJson.Options.TypeInfo<PackSketchExpressionSection>());
        return value is not null&&Read(value,encoding=="json"?JsonSchemaVersion:SchemaVersion).Values.Any(t=>
            t.Curves.Any(c=>c.Endpoints is not null)||t.Contacts.Any(c=>c.Constraint is EndpointTangentConstraint or EndpointCurvatureConstraint));
    });
    private static PackSketchExpressionSection Pack(IEnumerable<CadSketch> sketches)
    {
        var all=sketches.ToArray();foreach(var sketch in all)sketch.Validate();
        if(all.Select(s=>s.Id).Distinct().Count()!=all.Length)throw new CadMessage("IO.DuplicateSketchRegistryIdentity","Duplicate sketch registry identity.").Corrupt();
        return new(SchemaVersion,all.Where(s=>!s.ExpressionCurves.IsEmpty).OrderBy(s=>s.Id.Value).Select(s=>new PackSketchExpressionTable(s.Id.Value,
            s.ExpressionCurves.Select(c=>new PackSketchExpressionEntity(c.Id.Value,MessagePackSections.PackExpression(c.Geometry),
                c.Source is {} source?new(source.Entity.Value,(int)source.Kind,MessagePackSections.PackExpression(source.Geometry),source.BasisDepth,source.IsFrozen):null,
                c.IsConstruction,c.Endpoints is {} e?new(e.Start.Value,e.End.Value,e.StartEquation.Value,e.EndEquation.Value):null)).ToArray(),
                s.Constraints.Select((c,i)=>(c,i)).Where(p=>SketchFiniteParametricContact.UsesExpression(s,p.c))
                    .Select(p=>new PackSketchExpressionContact(p.i,PackSketchExpressionContactConstraint.From(MessagePackSections.SketchConstraint(p.c)))).ToArray())).ToArray());
    }
    private sealed record AuthorTable(ImmutableArray<SketchExpressionCurve> Curves,ImmutableArray<(int Position,SketchConstraint Constraint)> Contacts);
    private static ImmutableDictionary<SketchId,AuthorTable> Read(PackSketchExpressionSection value,int version=SchemaVersion)
    {
        if(value is null||value.SchemaVersion!=version||value.Sketches is null||value.Sketches.Length>10000)
            throw new CadMessage("IO.UnsupportedIncompleteExpressionEntitySection","Unsupported or incomplete expression entity section.").Corrupt();
        var result=ImmutableDictionary.CreateBuilder<SketchId,AuthorTable>();
        foreach(var table in value.Sketches)
        {
            if(table is null||table.Sketch==Guid.Empty||table.Curves is not {Length:>0 and <=10000}||table.Contacts is null||table.Contacts.Length>10000)
                throw new CadMessage("IO.ExpressionSectionRequiresNonemptyBounded","Expression section requires nonempty bounded sketch tables.").Corrupt();
            var curves=table.Curves.Select(c=>c is null?throw new CadMessage("IO.NullExpressionEntity","Null expression entity.").Corrupt():
                new SketchExpressionCurve(new(c.Id),MessagePackSections.ReadExpression(c.Geometry),c.Source is {} source?
                    new(new(source.Entity),(SketchExpressionSourceKind)source.Kind,MessagePackSections.ReadExpression(source.Geometry),source.BasisDepth,source.IsFrozen):null,c.IsConstruction)
                    {Endpoints=c.Endpoints is {} e?new(new(e.Start),new(e.End),new(e.StartEquation),new(e.EndEquation)):null}).ToImmutableArray();
            var ids=curves.Select(c=>c.Id).ToHashSet();
            var contacts=table.Contacts.Select(c=>
            {
                if(c is null||c.Position is <0 or >=10000||c.Constraint is null||c.Constraint.Kind is not
                    ("finite-parametric-contact" or "finite-parametric-curvature" or "sliding-parametric-contact" or "endpoint-tangent-curves" or "endpoint-curvature-curves" or "point-on-curve"))
                    throw new CadMessage("IO.InvalidExpressionContactRecord","Invalid expression contact record.").Corrupt();
                var constraint=MessagePackSections.SketchConstraint(c.Constraint.ToConstraint());
                var pair=constraint switch{FiniteParametricContactConstraint p=>(p.A,p.B),EndpointTangentConstraint p=>(p.A,p.B),EndpointCurvatureConstraint p=>(p.A,p.B),PointOnCurveConstraint p=>(p.Curve,default),_=>throw new CadMessage("IO.InvalidExpressionRelationship","Invalid expression relationship.").Corrupt()};
                if(!ids.Contains(pair.Item1)&&!ids.Contains(pair.Item2))
                    throw new CadMessage("IO.ExpressionContactsRequireTargetSame","Expression contacts require a target in the same owned expression table.").Corrupt();
                return(c.Position,constraint);
            }).ToImmutableArray();
            if(contacts.Select(c=>c.Position).Distinct().Count()!=contacts.Length)throw new CadMessage("IO.DuplicateExpressionContactPosition","Duplicate expression contact position.").Corrupt();
            if(!result.TryAdd(new(table.Sketch),new(curves,contacts)))throw new CadMessage("IO.DuplicateExpressionSketchTable","Duplicate expression sketch table.").Corrupt();
        }
        return result.ToImmutable();
    }
    private static ImmutableDictionary<SketchId,CadSketch> Attach(PackSketchExpressionSection value,ImmutableDictionary<SketchId,CadSketch> sketches,int version=SchemaVersion)
    {
        if(sketches.Values.Any(s=>!s.ExpressionCurves.IsEmpty))throw new CadMessage("IO.ExpressionEntityTableAttachedExactly","Expression entity table must be attached exactly once.").Corrupt();
        var next=sketches;
        foreach(var(id,table) in Read(value,version))
        {
            if(!next.TryGetValue(id,out var sketch))throw new CadMessage("IO.ExpressionTableNamesMissingSketch","Expression table names a missing sketch owner.").Corrupt();
            int count=sketch.Constraints.Length+table.Contacts.Length;
            if(count>10000||table.Contacts.Any(c=>c.Position>=count))throw new CadMessage("IO.ExpressionContactPositionExceedsCombined","Expression contact position exceeds the combined constraint table.").Corrupt();
            var contacts=table.Contacts.ToDictionary(c=>c.Position,c=>c.Constraint);var constraints=ImmutableArray.CreateBuilder<SketchConstraint>(count);int basic=0;
            for(int i=0;i<count;i++)constraints.Add(contacts.TryGetValue(i,out var contact)?contact:sketch.Constraints[basic++]);
            sketch=sketch with{ExpressionCurves=table.Curves,Constraints=constraints.ToImmutable()};sketch.Validate();next=next.SetItem(id,sketch);
        }
        return next;
    }
    private static T Decode<T>(Func<T> read)
    {
        try{return read();}
        catch(Exception ex) when(ex is ArgumentException or JsonException or MessagePackSerializationException or NullReferenceException)
        {throw new CadMessage("IO.MalformedExactExpressionEntitySection","Malformed exact expression entity section.").Corrupt(ex);}
    }
    private static byte[] Check(byte[] bytes){Check((ReadOnlyMemory<byte>)bytes);return bytes;}
    private static ReadOnlyMemory<byte> Check(ReadOnlyMemory<byte> bytes)=>bytes.Length is >0 and <=MaximumBytes?bytes:
        throw new CadMessage("IO.ExpressionEntitySectionExceedsByte","Expression entity section exceeds its byte budget.").Corrupt();
    private static void Record(ref MessagePackReader reader,int count)
    {if(reader.ReadArrayHeader()!=count)throw new CadMessage("IO.UnexpectedExpressionEntitySectionFields","Unexpected expression entity section fields.").Corrupt();}
    private static void CheckShape(ReadOnlyMemory<byte> bytes,int version=SchemaVersion)
    {
        var reader=new MessagePackReader(bytes);Record(ref reader,2);
        if(reader.ReadInt32()!=version)throw new CadMessage("IO.UnsupportedExpressionEntitySchema","Unsupported expression entity schema.").Corrupt();
        int sketches=reader.ReadArrayHeader();if(sketches>10000)throw new CadMessage("IO.ExpressionSketchTableBudgetExceeded","Expression sketch table budget exceeded.").Corrupt();
        for(int i=0;i<sketches;i++)
        {
            Record(ref reader,version==2?2:3);reader.Skip();int curves=reader.ReadArrayHeader();
            if(curves is <1 or >10000)throw new CadMessage("IO.ExpressionEntityTableBudgetExceeded","Expression entity table budget exceeded.").Corrupt();
            for(int j=0;j<curves;j++)
            {
                Record(ref reader,version==SchemaVersion?5:4);reader.Skip();SketchCurveExpressionStorage.CheckMessagePackValue(ref reader);
                if(!reader.TryReadNil())
                {Record(ref reader,5);reader.Skip();reader.ReadInt32();SketchCurveExpressionStorage.CheckMessagePackValue(ref reader);reader.ReadInt32();reader.ReadBoolean();}
                reader.ReadBoolean();
                if(version==SchemaVersion&&!reader.TryReadNil())
                {Record(ref reader,4);reader.Skip();reader.Skip();reader.Skip();reader.Skip();}
            }
            if(version>=3)
            {
                int contacts=reader.ReadArrayHeader();if(contacts>10000)throw new CadMessage("IO.ExpressionContactBudgetExceeded","Expression contact budget exceeded.").Corrupt();
                for(int j=0;j<contacts;j++)
                {
                    Record(ref reader,2);reader.ReadInt32();Record(ref reader,5);reader.Skip();reader.ReadString();
                    int targets=reader.ReadArrayHeader();if(targets is not (2 or 3)||version<SchemaVersion&&targets!=2)throw new CadMessage("IO.InvalidExpressionContactTargets","Invalid expression contact targets.").Corrupt();
                    for(int k=0;k<targets;k++)reader.Skip();int values=reader.ReadArrayHeader();
                    if(values is not (1 or 3 or 11)||version<SchemaVersion&&values==1)throw new CadMessage("IO.InvalidExpressionContactValues","Invalid expression contact values.").Corrupt();
                    for(int k=0;k<values;k++)reader.ReadDouble();reader.ReadBoolean();
                }
            }
        }
        if(!reader.End)throw new CadMessage("IO.TrailingExpressionEntitySectionData","Trailing expression entity section data.").Corrupt();
    }
}
