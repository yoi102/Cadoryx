using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

/// <summary>Optional required partition, written only when the document carries joints or relations.</summary>
public static class MechanismSectionStorage
{
    public const string Kind="mechanisms",Capability="cadoryx.mechanisms.1";
    public static SectionFormat Format {get;}=new(Kind,1,"json");
    public static byte[] Encode(DocumentSnapshot snapshot)
    {
        if(snapshot.Mechanisms.IsEmpty)throw new InvalidDataException("Mechanism partition requires joints or relations.");
        snapshot.Mechanisms.ValidateStructure(snapshot.Id);
        var book=snapshot.Mechanisms;
        var data=new MechanismData(book.Joints.Select(j=>new JointData(j.Id,j.Name,j.Kind,j.Path.Slots.Select(s=>s.Value).ToArray(),j.Origin,j.Axis,j.Min,j.Max)).ToArray(),
            book.Relations.Select(r=>new RelationData(r.Id,r.Name,r.Kind,r.Driver,r.Follower,r.Ratio,r.Cam.ToArray())).ToArray());
        return JsonSerializer.SerializeToUtf8Bytes(data,CadJson.Options);
    }
    public static MechanismBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version!=1||encoding!="json")throw new NotSupportedException("Unsupported mechanism partition.");
        var data=JsonSerializer.Deserialize<MechanismData>(bytes.Span,CadJson.Options);
        if(data?.Joints is null||data.Relations is null||data.Joints.Any(j=>j?.Slots is null)||data.Relations.Any(r=>r?.Cam is null))
            throw new InvalidDataException("Malformed mechanism partition.");
        var book=new MechanismBook(data.Joints.Select(j=>new MechanismJoint(j.Id,j.Name,j.Kind,
                new OccurrencePath(document,j.Slots.Select(s=>new ComponentSlotId(s)).ToImmutableArray()),j.Origin,j.Axis,j.Min,j.Max)).ToImmutableArray(),
            data.Relations.Select(r=>new MechanismRelation(r.Id,r.Name,r.Kind,r.Driver,r.Follower,r.Ratio,[..r.Cam])).ToImmutableArray());
        if(book.IsEmpty)throw new InvalidDataException("Empty mechanism partition.");
        book.ValidateStructure(document);return book;
    }
}

internal sealed record JointData(Guid Id,string Name,MechanismJointKind Kind,Guid[] Slots,Vector3d Origin,Vector3d Axis,double Min,double Max);
internal sealed record RelationData(Guid Id,string Name,MechanismRelationKind Kind,Guid Driver,Guid Follower,double Ratio,CamPoint[] Cam);
internal sealed record MechanismData(JointData[] Joints,RelationData[] Relations);

/// <summary>Reader capability for primitives, surface edits, sheet metal and up-to-next/vertex extrusion terms.</summary>
public static class ExtendedModelingCapability
{
    public const string Name="cadoryx.extended-modeling.1";
    /// <summary>Capability declared when any drawing sheet carries weld symbols.</summary>
    public const string WeldSymbols="cadoryx.drawing-weld-symbols.1";
    /// <summary>Capability declared when any drawing sheet carries surface finish (ISO 1302) symbols.</summary>
    public const string SurfaceFinishSymbols="cadoryx.drawing-surface-finish.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>Uses(f.Recipe));
    public static bool Uses(GeometryRecipe recipe)=>recipe is SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or SurfaceEditRecipe or SheetMetalRecipe or FaceOffsetRecipe or StructuralMemberRecipe or FilletWeldRecipe or Sketch3DRecipe or PipeRecipe||
        recipe is ExtrudeRecipe {Options.Termination:ExtrusionTermination.Next or ExtrusionTermination.Vertex}||
        recipe is ExtrudeRecipe {Options.BackwardTermination:not ExtrusionTermination.Distance}||
        recipe is ExtrusionPatternRecipe pattern&&Uses(pattern.Template);
}
