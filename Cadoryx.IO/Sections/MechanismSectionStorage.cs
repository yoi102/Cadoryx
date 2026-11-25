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
    /// <summary>
    /// Capability declared when the document carries body features (scale, split, draft, thin wall, thicken, curve pattern, rib):
    /// older readers refuse the file up front instead of failing on an unknown recipe. Files written before it existed still load.
    /// </summary>
    public const string BodyFeatures="cadoryx.body-features.1";
    /// <summary>Capability declared when the document carries tangent assembly mates.</summary>
    public const string TangentMates="cadoryx.tangent-mates.1";
    /// <summary>Capability declared when a drawing sheet carries auxiliary or broken-out section views.</summary>
    public const string DrawingViewKinds="cadoryx.drawing-view-kinds.1";
    public static bool UsesBodyFeatures(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is ScaleRecipe or SplitRecipe or SideDraftRecipe or ThinWallRecipe or ThickenRecipe or CurvePatternRecipe or RibRecipe);
    /// <summary>Capability declared when a drawing dimension carries a hole callout or a chamfer length.</summary>
    public const string DimensionCallouts="cadoryx.dimension-callouts.1";
    public static bool UsesDimensionCallouts(DocumentSnapshot snapshot)=>
        snapshot.DrawingSheets.Values.Any(s=>s.Dimensions.Any(d=>d.Hole is not null||d.Chamfer));
    /// <summary>Capability declared when a relation or drawing dimension uses a sphere, cone or torus datum.</summary>
    public const string RoundDatums="cadoryx.round-datums.1";
    public static bool UsesRoundDatums(DocumentSnapshot snapshot)
    {
        static bool Round(Cadoryx.Db.Assemblies.AssemblyDatumReference? d)=>d?.Geometry is Cadoryx.Db.Assemblies.AssemblyDatumGeometry.SphereFace or Cadoryx.Db.Assemblies.AssemblyDatumGeometry.ConeFace or Cadoryx.Db.Assemblies.AssemblyDatumGeometry.TorusFace;
        return snapshot.AssemblyConstraints.Values.Any(c=>Round(c.PrimaryDatum)||Round(c.SecondaryDatum))||
            snapshot.DrawingSheets.Values.Any(s=>s.Dimensions.Any(d=>Round(d.First)||Round(d.Second)));
    }
    public static bool UsesTangentMates(DocumentSnapshot snapshot)=>snapshot.AssemblyConstraints.Values.Any(c=>c.Kind==AssemblyConstraintKind.Tangent);
    /// <summary>Capability declared when a tangent mate touches at a point (a sphere or torus with a cone, a sphere with a torus,
    /// two tori, or a torus leaning on a cylinder); written with <see cref="PointContactsVersion"/>.</summary>
    public const string PointContacts="cadoryx.point-contacts.1";
    public const string PointContactsVersion="0.7.14";
    public static bool UsesPointContacts(DocumentSnapshot snapshot)=>snapshot.AssemblyConstraints.Values.Any(c=>
        c.Contact is {} contact&&Cadoryx.Db.Assemblies.AssemblyPointContact.Covers(contact,c.TargetDistanceMm));
    /// <summary>Capability declared when a sketch carries one of the relations of <see cref="SketchGeometricRelations"/>.</summary>
    public const string SketchRelations="cadoryx.sketch-relations.1";
    public const string SketchRelationsVersion="0.7.15";
    public static bool UsesSketchRelations(DocumentSnapshot snapshot)=>snapshot.Sketches.Values.Any(s=>s.Constraints.Any(SketchGeometricRelations.Is));
    /// <summary>Capability declared when a sweep, loft, shell or solid offset uses one of its options beyond the first form.</summary>
    public const string GuidedOptions="cadoryx.guided-options.1";
    public const string GuidedOptionsVersion="0.7.16";
    public static bool UsesGuidedOptions(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SweepRecipe {Options:{IsDefault:false}} or LoftRecipe {Options:{IsDefault:false}} or
        ShellRecipe {SharpCorners:true} or ShellRecipe {FaceThicknesses.IsEmpty:false} or SolidOffsetRecipe {SharpCorners:true} or SolidOffsetRecipe {Hollow:true});
    /// <summary>Capability declared when an extrusion, shell, offset, scale or split carries topology history (older readers know none for them).</summary>
    public const string ExtendedHistory="cadoryx.extended-topology-history.1";
    public const string ExtendedHistoryVersion="0.7.17";
    public static bool UsesExtendedHistory(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.TopologyHistory is not null&&Cadoryx.Db.History.TopologyHistory.IsExtended(f.Recipe));
    public static bool UsesDrawingViewKinds(DocumentSnapshot snapshot)=>
        snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>v.Kind is Cadoryx.Db.Drawings.DrawingViewKind.Auxiliary or Cadoryx.Db.Drawings.DrawingViewKind.BrokenOut));
    /// <summary>
    /// Application version written whenever body features, tangent mates, auxiliary/broken-out views, round datums or dimension
    /// callouts are present. From this version on every one of those capabilities must be declared exactly when it is used.
    /// </summary>
    public const string StrictDeclarationsVersion="0.7.13";
    /// <summary>
    /// Refuses a file whose declarations of the five capabilities above do not match what it carries: a declaration without the
    /// content is always refused, and so is content without its declaration, except that files written before
    /// <see cref="StrictDeclarationsVersion"/> may carry body features, plane-cylinder tangent mates and circular broken-out or
    /// auxiliary views undeclared (those existed one build before their declarations did). Everything that arrived together with
    /// its declaration (round datums, callouts, other tangent contacts, polygon break outlines) is required at every version.
    /// </summary>
    public static void VerifyDeclarations(DocumentSnapshot snapshot,string? applicationVersion,ImmutableArray<string> declared)
    {
        bool legacy=Version.TryParse(applicationVersion,out var version)&&version<Version.Parse(StrictDeclarationsVersion);
        void Check(string capability,bool uses,bool usesNewContent)
        {
            bool has=declared.Contains(capability);
            if(has&&!uses)throw new InvalidDataException($"The capability {capability} is declared but nothing in the file uses it.");
            if(uses&&!has&&(!legacy||usesNewContent))throw new InvalidDataException($"The file uses {capability} without declaring it.");
        }
        Check(BodyFeatures,UsesBodyFeatures(snapshot),false);
        Check(TangentMates,UsesTangentMates(snapshot),
            snapshot.AssemblyConstraints.Values.Any(c=>c.Kind==AssemblyConstraintKind.Tangent&&c.Contact!=TangentContact.PlaneCylinder));
        Check(DrawingViewKinds,UsesDrawingViewKinds(snapshot),
            snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>!v.BreakBoundary.IsDefaultOrEmpty)));
        Check(RoundDatums,UsesRoundDatums(snapshot),true);
        Check(DimensionCallouts,UsesDimensionCallouts(snapshot),true);
        Check(PointContacts,UsesPointContacts(snapshot),true);
        Check(ExtendedHistory,UsesExtendedHistory(snapshot),true);
        Check(GuidedOptions,UsesGuidedOptions(snapshot),true);
        Check(SketchRelations,UsesSketchRelations(snapshot),true);
    }
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>Uses(f.Recipe));
    public static bool Uses(GeometryRecipe recipe)=>recipe is SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or SurfaceEditRecipe or SheetMetalRecipe or FaceOffsetRecipe or StructuralMemberRecipe or FilletWeldRecipe or Sketch3DRecipe or PipeRecipe||
        recipe is ExtrudeRecipe {Options.Termination:ExtrusionTermination.Next or ExtrusionTermination.Vertex}||
        recipe is ExtrudeRecipe {Options.BackwardTermination:not ExtrusionTermination.Distance}||
        recipe is ExtrusionPatternRecipe pattern&&Uses(pattern.Template);
}
