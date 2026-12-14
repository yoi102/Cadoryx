using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Cadoryx.Db;

// Persisted MessagePack values: append new values; never reorder or reuse a number.
public enum BodyKind { Solid=0, Sheet=1, Wire=2, Compound=3, Mesh=4, Empty=5 }
public sealed record XdeSourceRef(AssetId ContextAssetId,string DefinitionEntry,AssetFormat? Format=null);
/// <summary>Stored native reference bytes. No original-source or composed-history proof is persisted.</summary>
public sealed record SerializedGeometryReferences(AssetId TableAssetId,int SchemaVersion=1,AssetFormat? Format=null)
{
    public void Validate(){TableAssetId.Validate();Format?.Validate();if(SchemaVersion!=1)throw CadMessage.Failure("Db.UnsupportedSerializedGeometryReferenceSchema","Unsupported serialized geometry reference schema.");}
}
/// <summary>Complete current containment paths; stored bytes never prove original capture or composed history.</summary>
public sealed record SerializedGeometryOccurrences(AssetId TableAssetId,int SchemaVersion=1,AssetFormat? Format=null)
{
    public void Validate(){TableAssetId.Validate();Format?.Validate();if(SchemaVersion!=1)throw CadMessage.Failure("Db.UnsupportedSerializedGeometryOccurrenceSchema","Unsupported serialized geometry occurrence schema.");}
}
public sealed record GeometryAssetRef(AssetId AssetId, GeometryRevisionId Revision, BodyKind Kind, Bounds3d Bounds, double VolumeMm3, XdeSourceRef? Source = null,AssetFormat? Format=null,
    SerializedGeometryReferences? SerializedReferences=null,SerializedGeometryOccurrences? SerializedOccurrences=null,
    CadPresentationBounds? PresentationBounds=null)
{
    public void Validate() { AssetId.Validate(); CadGuard.Id(Revision); Bounds.Validate(); CadGuard.Finite(VolumeMm3); Format?.Validate(); SerializedReferences?.Validate(); SerializedOccurrences?.Validate(); PresentationBounds?.Validate(); if(VolumeMm3<0 || !Enum.IsDefined(Kind)) throw CadMessage.Failure("Db.InvalidGeometryMetadata","Invalid geometry metadata."); if(SerializedReferences is not null&&SerializedOccurrences is not null)throw CadMessage.Failure("Db.IndependentNativeReferenceCapturesCannot","Independent native reference captures cannot share one declared BRep."); if(Source is {} s){s.ContextAssetId.Validate();s.Format?.Validate();if(string.IsNullOrWhiteSpace(s.DefinitionEntry))throw CadMessage.Failure("Db.InvalidXDESourceEntry","Invalid XDE source entry.");} }
    public IEnumerable<AssetId> BoundaryAssets()=>SerializedReferences is {} references?[AssetId,references.TableAssetId]:SerializedOccurrences is {} occurrences?[AssetId,occurrences.TableAssetId]:[AssetId];
}
public sealed record CadAppearance(uint Argb = 0xFF86ACC5, bool ByLayer = false, bool PreserveSourceStyles = false);
public sealed record CadLayer(LayerId Id, string Name, uint Argb = 0xFF86ACC5, bool IsVisible = true, bool IsLocked = false);
public sealed record CadMaterial(MaterialId Id, string Name, double DensityKgPerMm3, CadMaterialAppearance? Appearance = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public MaterialEngineering? Engineering { get; init; }
}
public sealed record CadBody(BodyId Id, DefinitionId PartId, string Name, GeometryAssetRef Geometry,
    FeatureId? Producer, LayerId LayerId, CadAppearance Appearance, bool IsVisible = true, MaterialId? MaterialId = null);
/// <summary>
/// One instance in an assembly. <see cref="IsVisible"/> only hides it; <see cref="IsSuppressed"/> (2026-12-14) takes it out of the model:
/// a suppressed instance and everything under it is not drawn, not listed in the bill of materials (hidden ones included), and counts in
/// no mass, volume or interference.
/// </summary>
public sealed record ComponentSlot(ComponentSlotId Id, DefinitionId DefinitionId, string Name,
    RigidTransform3d LocalTransform, bool IsVisible = true, CadAppearance? AppearanceOverride = null, bool IsSuppressed = false);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PartDefinition), "part")]
[JsonDerivedType(typeof(AssemblyDefinition), "assembly")]
public abstract record CadDefinition(DefinitionId Id, string Name);
public sealed record PartDefinition(DefinitionId Id, string Name, ImmutableArray<BodyId> Bodies,
    ImmutableArray<FeatureId> Features) : CadDefinition(Id,Name);
public sealed record AssemblyDefinition(DefinitionId Id, string Name, ImmutableArray<ComponentSlot> Children) : CadDefinition(Id,Name);

public sealed class OccurrencePath : IEquatable<OccurrencePath>
{
    public DocumentId DocumentId { get; }
    public ImmutableArray<ComponentSlotId> Slots { get; }
    public OccurrencePath(DocumentId documentId, IEnumerable<ComponentSlotId> slots)
    {
        CadGuard.Id(documentId); DocumentId=documentId; Slots=slots.ToImmutableArray();
        foreach(var slot in Slots) CadGuard.Id(slot);
    }
    public OccurrencePath Append(ComponentSlotId slot) => new(DocumentId, Slots.Add(slot));
    public bool Equals(OccurrencePath? other) => other is not null && DocumentId==other.DocumentId && Slots.SequenceEqual(other.Slots);
    public override bool Equals(object? obj) => obj is OccurrencePath other && Equals(other);
    public override int GetHashCode() { var hash=new HashCode(); hash.Add(DocumentId); foreach(var id in Slots) hash.Add(id); return hash.ToHashCode(); }
    public override string ToString() => DocumentId + "/" + string.Join("/",Slots);
}
/// <summary>An instance as the assembly places it. A suppressed one (itself or an assembly above it) is never <see cref="IsVisible"/>.</summary>
public sealed record CadOccurrence(OccurrencePath Path, DefinitionId DefinitionId, string Name,
    RigidTransform3d WorldTransform, bool IsVisible, CadAppearance? AppearanceOverride, bool IsSuppressed = false);
