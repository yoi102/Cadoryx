using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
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
        if(snapshot.Mechanisms.IsEmpty)throw new CadMessage("IO.MechanismPartitionRequiresJointsRelations","Mechanism partition requires joints or relations.").Corrupt();
        snapshot.Mechanisms.ValidateStructure(snapshot.Id);
        var book=snapshot.Mechanisms;
        var data=new MechanismData(book.Joints.Select(j=>new JointData(j.Id,j.Name,j.Kind,j.Path.Slots.Select(s=>s.Value).ToArray(),j.Origin,j.Axis,j.Min,j.Max,
                j.Base?.Slots.Select(s=>s.Value).ToArray(),j.Passive,j.Pitch,j.Direction,j.More.IsEmpty?null:j.More.Select(c=>new CoordinateData(c.Id,c.Min,c.Max,c.Passive)).ToArray())).ToArray(),
            book.Relations.Select(r=>new RelationData(r.Id,r.Name,r.Kind,r.Driver,r.Follower,r.Ratio,r.Cam.ToArray())).ToArray(),
            book.Loops.IsEmpty?null:book.Loops.Select(l=>new LoopData(l.Id,l.Name,l.Kind,l.First.Slots.Select(s=>s.Value).ToArray(),l.Second?.Slots.Select(s=>s.Value).ToArray(),l.Origin,l.Axis)).ToArray());
        return JsonSerializer.SerializeToUtf8Bytes(data,CadJson.Options.TypeInfo<MechanismData>());
    }
    public static MechanismBook Read(ReadOnlyMemory<byte> bytes,string encoding,int version,DocumentId document)
    {
        if(version!=1||encoding!="json")throw new CadMessage("IO.UnsupportedMechanismPartition","Unsupported mechanism partition.").Unsupported();
        var data=JsonSerializer.Deserialize<MechanismData>(bytes.Span,CadJson.Options.TypeInfo<MechanismData>());
        if(data?.Joints is null||data.Relations is null||data.Joints.Any(j=>j?.Slots is null)||data.Relations.Any(r=>r?.Cam is null)||
            data.Joints.Any(j=>j.More is {} more&&(more.Length==0||more.Any(c=>c is null)))||data.Loops is {Length:0}||data.Loops?.Any(l=>l?.First is null)==true)
            throw new CadMessage("IO.MalformedMechanismPartition","Malformed mechanism partition.").Corrupt();
        OccurrencePath Path(Guid[] slots)=>new(document,slots.Select(s=>new ComponentSlotId(s)).ToImmutableArray());
        var book=new MechanismBook(data.Joints.Select(j=>new MechanismJoint(j.Id,j.Name,j.Kind,Path(j.Slots),j.Origin,j.Axis,j.Min,j.Max)
            {Base=j.Base is {} carrier?Path(carrier):null,Passive=j.Passive,Pitch=j.Pitch,Direction=j.Direction,More=[..(j.More??[]).Select(c=>new MechanismCoordinate(c.Id,c.Min,c.Max,c.Passive))]}).ToImmutableArray(),
            data.Relations.Select(r=>new MechanismRelation(r.Id,r.Name,r.Kind,r.Driver,r.Follower,r.Ratio,[..r.Cam])).ToImmutableArray())
            {Loops=[..(data.Loops??[]).Select(l=>new MechanismLoop(l.Id,l.Name,l.Kind,Path(l.First),l.Second is {} second?Path(second):null,l.Origin,l.Axis))]};
        if(book.IsEmpty)throw new CadMessage("IO.EmptyMechanismPartition","Empty mechanism partition.").Corrupt();
        book.ValidateStructure(document);return book;
    }
}

internal sealed record JointData(Guid Id,string Name,MechanismJointKind Kind,Guid[] Slots,Vector3d Origin,Vector3d Axis,double Min,double Max,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Guid[]? Base=null,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool Passive=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] double Pitch=0,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] Vector3d? Direction=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] CoordinateData[]? More=null);
internal sealed record CoordinateData(Guid Id,double Min,double Max,bool Passive);
internal sealed record LoopData(Guid Id,string Name,MechanismLoopKind Kind,Guid[] First,Guid[]? Second,Vector3d Origin,Vector3d Axis);
internal sealed record RelationData(Guid Id,string Name,MechanismRelationKind Kind,Guid Driver,Guid Follower,double Ratio,CamPoint[] Cam);
internal sealed record MechanismData(JointData[] Joints,RelationData[] Relations,[property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] LoopData[]? Loops=null);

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
    /// <summary>Capability declared for cylindrical, screw, planar and ball joints, carried joints, belts and closed loops.</summary>
    public const string MechanismJoints="cadoryx.mechanism-joints.1";
    public const string MechanismJointsVersion="0.7.18";
    public static bool UsesMechanismJoints(DocumentSnapshot snapshot)=>snapshot.Mechanisms.IsExtended;
    /// <summary>Written when a material carries engineering properties (see MaterialEngineeringSectionStorage).</summary>
    public const string MaterialEngineeringVersion="0.7.19";
    /// <summary>Written when a sheet carries fits, gaps, centre lines, revisions, axis dimensions or extended weld fields (see DrawingManufacturingSection).</summary>
    public const string DrawingManufacturingVersion="0.7.20";
    /// <summary>Capability declared when picked faces are moved, turned or given a radius.</summary>
    public const string FaceMoves="cadoryx.face-moves.1";
    public const string FaceMovesVersion="0.7.21";
    /// <summary>Written when the document carries machining setups or tools (see CamSectionStorage).</summary>
    public const string CamVersion="0.7.22";
    /// <summary>Written when the document holds static studies (see StaticStudySectionStorage).</summary>
    public const string StaticStudiesVersion="0.7.22";
    /// <summary>Capability declared for sheet metal flanges with their own bend radii (conical bends).</summary>
    public const string FlangeRadii="cadoryx.sheet-metal-flange-radii.1";
    public static bool UsesFlangeRadii(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalRecipe s&&s.Flanges.Any(x=>x.HasRadii));
    /// <summary>Capability declared for plane, distance, equal length, point on line and coplanar constraints of 3D sketches.</summary>
    public const string Sketch3DRelations="cadoryx.sketch3d-relations.1";
    public static bool UsesSketch3DRelations(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is Sketch3DRecipe s&&s.Constraints.Any(c=>c.IsExtended));
    public static bool UsesFaceMoves(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is FaceOffsetRecipe {Move:not null});
    /// <summary>Capability declared for loft end tangents, continuity and guides, sweep supports and stepped drafts.</summary>
    public const string GuidedSurfaces="cadoryx.guided-surfaces.1";
    public const string GuidedSurfacesVersion="0.7.22";
    public static bool UsesGuidedSurfaces(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is LoftRecipe {Options.IsExact:true} or SweepRecipe {Options.Support:not null} or SideDraftRecipe {Steps.IsEmpty:false});
    /// <summary>Capability declared for freeform sweep supports, and loft guides with end tangents or through more than two sections.</summary>
    public const string GuidedSurfaces2="cadoryx.guided-surfaces.2";
    public const string GuidedSurfaces2Version="0.7.23";
    public static bool UsesGuidedSurfaces2(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SweepRecipe {Options.Support.Kind:SweepSupportKind.Freeform}||
        f.Recipe is LoftRecipe {Options:{} options} loft&&options.CombinesGuides(loft));
    /// <summary>
    /// Capability declared when a mate keeps an offset or is flipped (2026-12-09, A2 of the comparison with other CAD): an older
    /// reader would drop both without a word and lay the faces on each other again, so it refuses the file up front.
    /// </summary>
    public const string MateOptions="cadoryx.mate-options.1";
    public const string MateOptionsVersion="0.7.24";
    public static bool UsesMateOptions(DocumentSnapshot snapshot)=>snapshot.AssemblyConstraints.Values.Any(c=>c.HasMateOptions);
    /// <summary>2026-12-09 (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): capability declared when a datum is built from references (three points, tangent to a round face, normal to a curve, a point on a curve...); an older reader would not know how to follow it, so it refuses the file.</summary>
    public const string DatumReferenceConstructions="cadoryx.datum-constructions.1";
    public static bool UsesDatumReferenceConstructions(DocumentSnapshot snapshot)=>Cadoryx.Db.DatumReferences.UsesConstructions(snapshot.Datums);
    /// <summary>Capability declared when an extrusion, shell, offset, scale or split carries topology history (older readers know none for them).</summary>
    public const string ExtendedHistory="cadoryx.extended-topology-history.1";
    public const string ExtendedHistoryVersion="0.7.17";
    /// <summary>Capability declared when a rib, curve pattern, thickened sheet or surface operation carries topology history.</summary>
    public const string SurfaceHistory="cadoryx.surface-topology-history.1";
    public static bool UsesSurfaceHistory(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.TopologyHistory is not null&&Cadoryx.Db.History.TopologyHistory.IsSurfaceOrPath(f.Recipe));
    /// <summary>Capability declared, besides the ones above, when an extended, filled, deformed or sheet-trimmed surface, a replaced face or a stepped draft carries topology history.</summary>
    public const string LaterSurfaceHistory="cadoryx.surface-topology-history.2";
    public const string LaterSurfaceHistoryVersion="0.7.23";
    public static bool UsesLaterSurfaceHistory(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.TopologyHistory is not null&&Cadoryx.Db.History.TopologyHistory.IsLaterSurface(f.Recipe));
    public static bool UsesExtendedHistory(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.TopologyHistory is not null&&Cadoryx.Db.History.TopologyHistory.IsExtended(f.Recipe));
    public static bool UsesDrawingViewKinds(DocumentSnapshot snapshot)=>
        snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>v.Kind is Cadoryx.Db.Drawings.DrawingViewKind.Auxiliary or Cadoryx.Db.Drawings.DrawingViewKind.BrokenOut));
    /// <summary>2026-12-09: capability declared when a drawing sheet carries a left, bottom or back view (older readers know three views of a box).</summary>
    public const string ProjectedViews="cadoryx.drawing-projected-views.1";
    /// <summary>2026-12-09: capability declared when a drawing carries an arc length, a kind of size older readers do not know.</summary>
    public const string ArcLengths="cadoryx.drawing-arc-lengths.1";
    public static bool UsesArcLengths(DocumentSnapshot snapshot)=>
        snapshot.DrawingSheets.Values.Any(s=>s.Dimensions.Any(d=>d.Kind==Cadoryx.Db.Drawings.DrawingMeasureKind.ArcLength));
    /// <summary>Written when a sheet carries left, bottom or back views, aligned projected views, a parts list from the bill of materials (see DrawingWorkflowSection) or arc lengths.</summary>
    public const string DrawingWorkflowVersion="0.7.24";
    /// <summary>2026-12-09: written when a sheet carries model items (see DrawingModelItemSection).</summary>
    public const string DrawingModelItemsVersion="0.7.25";
    /// <summary>2026-12-09: written when a document carries data of step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics).</summary>
    public const string PartBasicsVersion="0.7.26";
    /// <summary>2026-12-10: written when a document carries data of step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (drawings and data).</summary>
    public const string DrawingDataVersion="0.7.27";
    /// <summary>2026-12-10: written when a document carries data of step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (sheet-metal features).</summary>
    public const string SheetMetalFeaturesVersion="0.7.28";
    /// <summary>
    /// 2026-12-09: capability declared when a sketch carries a reference (driven) dimension. An older reader would take it for a
    /// disabled dimension and keep its last value, so it refuses the file instead. Written as <see cref="PartBasicsVersion"/>.
    /// </summary>
    public const string SketchReferenceDimensions="cadoryx.sketch-reference-dimensions.1";
    public static bool UsesSketchReferenceDimensions(DocumentSnapshot snapshot)=>snapshot.Sketches.Values.Any(Cadoryx.Db.Sketches.SketchReferenceDimensions.Uses);
    /// <summary>Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): patterns of features (second direction, any seed, copies left out, sketch, table and fill layouts).</summary>
    public const string FeaturePatterns="cadoryx.feature-patterns.1";
    public static bool UsesFeaturePatterns(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is FeaturePatternRecipe);
    /// <summary>
    /// 2026-12-09: capability declared when a hole or hole table carries a size of the newer thread or clearance tables, a fastener
    /// seat or a slot, or the document carries a thread feature (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): an older reader would
    /// refuse the sizes one by one, so it refuses the file up front.
    /// </summary>
    public const string HoleStandards="cadoryx.hole-standards.1";
    public static bool UsesHoleStandards(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>UsesHoleStandards(f.Recipe))||
        snapshot.DrawingSheets.Values.Any(s=>s.HoleTables.Any(t=>t.Rows.Any(r=>r.Evidence.Standard?.Catalog is not null||r.Evidence.Thread?.Catalog is not null)));
    public static bool UsesHoleStandards(GeometryRecipe recipe)=>recipe switch
    {
        ThreadFeatureRecipe=>true,
        HoleRecipe hole=>hole.Standard?.Catalog is not null||hole.Thread?.Catalog is not null||hole.Seat is not null||hole.SlotLength!=0,
        HolePatternRecipe pattern=>UsesHoleStandards(pattern.Template),
        _=>false
    };
    public static bool UsesProjectedViews(DocumentSnapshot snapshot)=>
        snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>v.Kind is Cadoryx.Db.Drawings.DrawingViewKind.Left or Cadoryx.Db.Drawings.DrawingViewKind.Bottom or Cadoryx.Db.Drawings.DrawingViewKind.Back));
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
            if(has&&!uses)throw new CadMessage("IO.CapabilityDeclaredButNothingFile",$"The capability {capability} is declared but nothing in the file uses it.",capability).Corrupt();
            if(uses&&!has&&(!legacy||usesNewContent))throw new CadMessage("IO.FileUsesWithoutDeclaring",$"The file uses {capability} without declaring it.",capability).Corrupt();
        }
        Check(BodyFeatures,UsesBodyFeatures(snapshot),false);
        Check(TangentMates,UsesTangentMates(snapshot),
            snapshot.AssemblyConstraints.Values.Any(c=>c.Kind==AssemblyConstraintKind.Tangent&&c.Contact!=TangentContact.PlaneCylinder));
        Check(DrawingViewKinds,UsesDrawingViewKinds(snapshot),
            snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>!v.BreakBoundary.IsDefaultOrEmpty)));
        Check(RoundDatums,UsesRoundDatums(snapshot),true);
        Check(ProjectedViews,UsesProjectedViews(snapshot),true);
        Check(ArcLengths,UsesArcLengths(snapshot),true);
        Check(DimensionCallouts,UsesDimensionCallouts(snapshot),true);
        Check(PointContacts,UsesPointContacts(snapshot),true);
        Check(FlangeRadii,UsesFlangeRadii(snapshot),true);
        Check(Sketch3DRelations,UsesSketch3DRelations(snapshot),true);
        Check(FaceMoves,UsesFaceMoves(snapshot),true);
        Check(GuidedSurfaces,UsesGuidedSurfaces(snapshot),true);
        Check(GuidedSurfaces2,UsesGuidedSurfaces2(snapshot),true);
        Check(SurfaceHistory,UsesSurfaceHistory(snapshot),true);
        Check(LaterSurfaceHistory,UsesLaterSurfaceHistory(snapshot),true);
        Check(MechanismJoints,UsesMechanismJoints(snapshot),true);
        Check(ExtendedHistory,UsesExtendedHistory(snapshot),true);
        Check(GuidedOptions,UsesGuidedOptions(snapshot),true);
        Check(SketchRelations,UsesSketchRelations(snapshot),true);
        Check(MateOptions,UsesMateOptions(snapshot),true);
        Check(SketchReferenceDimensions,UsesSketchReferenceDimensions(snapshot),true);
        Check(DatumReferenceConstructions,UsesDatumReferenceConstructions(snapshot),true);
        Check(FeaturePatterns,UsesFeaturePatterns(snapshot),true);
        Check(HoleStandards,UsesHoleStandards(snapshot),true);
        Check(PartBasicsCapability.Name,PartBasicsCapability.Uses(snapshot),true);
        Check(DrawingLeaderNotesCapability.Name,DrawingLeaderNotesCapability.Uses(snapshot),true);
        Check(DrawingSectionPathCapability.Name,DrawingSectionPathCapability.Uses(snapshot),true);
        Check(SheetMetalFlatViewCapability.Name,SheetMetalFlatViewCapability.Uses(snapshot),true);
        Check(SheetMetalConversionCapability.Name,SheetMetalConversionCapability.Uses(snapshot),true);
        Check(SheetMetalSketchedBendCapability.Name,SheetMetalSketchedBendCapability.Uses(snapshot),true);
        Check(SheetMetalEdgeFlangeCapability.Name,SheetMetalEdgeFlangeCapability.Uses(snapshot),true);
        Check(SheetMetalFormCapability.Name,SheetMetalFormCapability.Uses(snapshot),true);
    }
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>Uses(f.Recipe));
    public static bool Uses(GeometryRecipe recipe)=>recipe is SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or SurfaceEditRecipe or SheetMetalRecipe or FaceOffsetRecipe or StructuralMemberRecipe or FilletWeldRecipe or Sketch3DRecipe or PipeRecipe||
        recipe is ExtrudeRecipe {Options.Termination:ExtrusionTermination.Next or ExtrusionTermination.Vertex}||
        recipe is ExtrudeRecipe {Options.BackwardTermination:not ExtrusionTermination.Distance}||
        recipe is ExtrusionPatternRecipe pattern&&Uses(pattern.Template)||
        recipe is FeaturePatternRecipe features&&features.Templates.Any(Uses);
}
