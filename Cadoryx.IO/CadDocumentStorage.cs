using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.IO.Sections;

namespace Cadoryx.IO;

/// <summary>Versioned ZIP container. Metadata reads never initialize OCCT.</summary>
public sealed partial class CadDocumentStorage(CadSectionMigrationRegistry? migrations=null,StorageLimits? limits=null,bool deferGeometryAssets=false,IDatumGeometryResolver? datumResolver=null,ISketchEdgeProjector? edgeProjector=null,IDrawingHoleResolver? holeResolver=null,IDrawingSizeResolver? sizeResolver=null,IDrawingTopologyHistoryResolver? drawingHistoryResolver=null,IDrawingPlanarSizeResolver? planarSizeResolver=null,IContourLocalResolver? contourResolver=null,IFaceEditResolver? faceEditResolver=null,IRepetitionPresentationVerifier? repetitionVerifier=null,IMetricThreadVerifier? threadVerifier=null,IFiniteSurfaceExtrusionResolver? surfaceExtrusionResolver=null,ISketchExpressionRegionVerifier? regionVerifier=null) : IDocumentStorage
{
    /// <summary>The newest application version written into a file (older ones are written when the content allows it).</summary>
    public const string NewestWriterVersion=ExtendedModelingCapability.SheetMetalFeaturesVersion;
    private readonly CadSectionMigrationRegistry registry=migrations??new();
    private readonly StorageLimits limits=limits??new();
    private static readonly HashSet<string> KnownSections=CadSectionMigrationRegistry.CurrentFormats.Keys.Append(GuidedModelingReportStorage.Kind).Append(OccurrenceReferenceSectionStorage.Kind).Append(MaterialAppearanceSectionStorage.Kind).Append(MechanismSectionStorage.Kind).Append(CamSectionStorage.Kind).Append(FeatureBranchSectionStorage.Kind).Append(StaticStudySectionStorage.Kind).Append(DrawingManufacturingSection.Kind).Append(DrawingWorkflowSection.Kind).Append(DrawingModelItemSection.Kind).Append(MaterialEngineeringSectionStorage.Kind).Append(SketchRegionCornerSection.Kind).Append(ConfigurationSectionStorage.Kind).Append(ExplodedViewSectionStorage.Kind).Append(PartPropertySection.Kind).ToHashSet();
    private static readonly string[] Capabilities=["cadoryx.core.1","occt.brep.1","cadoryx.geometry-table.1","cadoryx.asset-catalog.1","cadoryx.sketches.1","cadoryx.sketch-point-origins.1","cadoryx.sketch-association.1","cadoryx.topology-references.1","cadoryx.local-box-edge.1","cadoryx.local-chamfer-two-distances.1","cadoryx.local-multi-edge.1","cadoryx.local-variable-radius.1","cadoryx.bound-variable-radius.1","cadoryx.topology-history.1","cadoryx.topology-history.2","cadoryx.topology-history.3","cadoryx.multicopy-history.1","cadoryx.multicopy-presentation.1","cadoryx.composed-drilling-history.1","cadoryx.history-queries.1","cadoryx.feature-bindings.1","cadoryx.exact-local-selection.1","cadoryx.bound-local-chamfer.1","cadoryx.circular-sketch-profile.1","cadoryx.circular-sketch-holes.1","cadoryx.sketch-angular-constraints.1","cadoryx.polygon-sketch-holes.1","cadoryx.assembly-constraints.1","cadoryx.external-parts.1","cadoryx.engineering-review.1","cadoryx.technical-drawings.1","cadoryx.analytical-revolve.1","cadoryx.sketch-projection.1","cadoryx.sketch-basic-relations.1","cadoryx.sketch-endpoint-tangency.1","cadoryx.sketch-parametric-tangency.1","cadoryx.sketch-arc-radius.1","cadoryx.sketch-circular-contact.1","cadoryx.sketch-endpoint-curvature.1","cadoryx.sketch-finite-parametric-contact.1","cadoryx.sketch-mixed-finite-continuity.1","cadoryx.sketch-sliding-contact-parameters.1","cadoryx.document-parameters.1","cadoryx.associated-datums.1","cadoryx.result-repetition.1","cadoryx.standard-holes.1","cadoryx.thread-hole-intent.1","cadoryx.metric-thread-solid.1","cadoryx.metric-thread-proof.1","cadoryx.advanced-extrusion.1","cadoryx.finite-surface-extrusion.1","cadoryx.guided-authoring.1","cadoryx.face-features.1","cadoryx.solid-offset.1","cadoryx.contour-local.1","cadoryx.face-editing.1","cadoryx.extended-datums.1","cadoryx.revolve-axis.1","cadoryx.hole-replay.1","cadoryx.extrusion-replay.1","cadoryx.assembly-patterns.1","cadoryx.assembly-mirrors.1","cadoryx.curved-region-revolve.1","cadoryx.exact-sketch-conics.1","cadoryx.native-edge-projection.1","cadoryx.exact-sketch-freeforms.1","cadoryx.exact-sketch-endpoints.1","cadoryx.exact-curve-parameters.1","cadoryx.periodic-native-intervals.1","cadoryx.section-hatching.1","cadoryx.section-hatch-rules.1","cadoryx.manufacturing-templates.1","cadoryx.manufacturing-annotations.1","cadoryx.drawing-template-library.1","cadoryx.current-hole-tables.1","cadoryx.hole-datum-coordinates.1","cadoryx.typed-manufacturing-datums.1","cadoryx.original-attachment-history.1","cadoryx.planar-manufacturing-sizes.1"];
    public const string FiniteSurfaceNewBodyCapability="cadoryx.finite-surface-new-body.1";
    private static readonly string[] CurrentCapabilities=[..Capabilities,"cadoryx.exact-sketch-expressions.1","cadoryx.exact-expression-profiles.1","cadoryx.exact-expression-contacts.1","cadoryx.associative-expression-endpoints.1","cadoryx.associative-expression-regions.1","cadoryx.region-offset-parameters.1","cadoryx.region-offset-connections.1",GuidedModelingReportStorage.Capability,"cadoryx.native-reference-tables.1",OccurrenceReferenceSectionStorage.Capability,MaterialAppearanceSectionStorage.Capability,FiniteSurfaceNewBodyCapability,MechanismSectionStorage.Capability,ExtendedModelingCapability.Name,ConfigurationSectionStorage.Capability,ExtendedModelingCapability.WeldSymbols,ExtendedModelingCapability.SurfaceFinishSymbols,ExtendedModelingCapability.BodyFeatures,ExtendedModelingCapability.TangentMates,ExtendedModelingCapability.DrawingViewKinds,ExtendedModelingCapability.RoundDatums,ExtendedModelingCapability.DimensionCallouts,ExtendedModelingCapability.PointContacts,ExtendedModelingCapability.SketchRelations,SketchRegionCornerSection.Capability,ExtendedModelingCapability.GuidedOptions,ExtendedModelingCapability.ExtendedHistory,FeatureBranchSectionStorage.Capability,ExtendedModelingCapability.MechanismJoints,MaterialEngineeringSectionStorage.Capability,DrawingManufacturingSection.Capability,ExtendedModelingCapability.FaceMoves,ExtendedModelingCapability.Sketch3DRelations,ExtendedModelingCapability.FlangeRadii,StaticStudySectionStorage.Capability,ExtendedModelingCapability.GuidedSurfaces,ExtendedModelingCapability.SurfaceHistory,CamSectionStorage.Capability,ExtendedModelingCapability.GuidedSurfaces2,ExtendedModelingCapability.LaterSurfaceHistory,DrawingWorkflowSection.Capability,ExtendedModelingCapability.ProjectedViews,ExtendedModelingCapability.ArcLengths,ExtendedModelingCapability.MateOptions,DrawingModelItemSection.Capability,ExtendedModelingCapability.SketchReferenceDimensions,ExtendedModelingCapability.DatumReferenceConstructions,ExtendedModelingCapability.FeaturePatterns,ExtendedModelingCapability.HoleStandards,PartBasicsCapability.Name,DrawingLeaderNotesCapability.Name,DrawingSectionPathCapability.Name,PartPropertySection.Capability,SheetMetalFlatViewCapability.Name,SheetMetalConversionCapability.Name,SheetMetalSketchedBendCapability.Name,SheetMetalEdgeFlangeCapability.Name,SheetMetalFormCapability.Name,ExplodedViewSectionStorage.Capability];
    public async Task SaveAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        snapshot.Validate();using var hold=new DocumentAssetLease(snapshot,assets);
        ConfirmExpressionRegions(snapshot,cancellationToken);
        await ConfirmRepetitionPresentationAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmContoursAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmFaceEditsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmModeledThreadsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmFiniteSurfaceExtrusionsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmDatumsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmHoleTablesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmDrawingSizesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmDrawingPlanarSizesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        await ConfirmDrawingHistoryAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
        var full=Path.GetFullPath(path);var directory=Path.GetDirectoryName(full)!;Directory.CreateDirectory(directory);
        var temp=Path.Combine(directory,"."+Path.GetFileName(full)+"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            await WriteAsync(snapshot,assets,temp,cancellationToken).ConfigureAwait(false);
            // Verify every recorded entry before replacing the old document.
            using(var stream=File.OpenRead(temp))using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                var entries=ValidateEntries(zip);
                var manifest=await ManifestAsync(entries,cancellationToken).ConfigureAwait(false);
                foreach(var section in manifest.Sections)await ReadVerified(entries,section.Path,section.Length,section.Sha256,limits.MaxJsonBytes,cancellationToken).ConfigureAwait(false);
                foreach(var asset in manifest.Assets)await VerifyStream(entries,asset.Path,asset.Length,asset.Sha256,limits.MaxAssetBytes,cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if(File.Exists(full))
            {
                try{File.Replace(temp,full,null);}
                catch(FileNotFoundException){File.Move(temp,full,overwrite:true);}
            }
            else File.Move(temp,full,overwrite:true);
        }
        finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private async Task WriteAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken token)
    {
        var sections=ImmutableArray.CreateBuilder<SectionEntry>();var catalog=AssetCatalog.Build(snapshot,assets,token);
        await using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous))
        {
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
            {
                async Task Section(SectionPayload payload)
                {
                    var bytes=payload.Bytes;var kind=payload.Format.Kind;
                    string entry="sections/"+kind+".msgpack";await WriteEntry(zip,entry,bytes,token);
                    sections.Add(new(kind,entry,payload.Format.Version,true,bytes.Length,Hash(bytes.Span),payload.Format.Encoding));
                }
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["document"],MessagePackSections.Encode("document",new DocumentSection(snapshot.Id,snapshot.StateId,snapshot.Name,snapshot.RootAssemblyId,snapshot.Settings,snapshot.AssemblyConstraints.Values.ToImmutableArray()))));
                foreach(var payload in MessagePackSections.SplitGeometry(new(snapshot.Definitions.Values.ToImmutableArray(),snapshot.Bodies.Values.ToImmutableArray()),new(snapshot.Features.Values.ToImmutableArray()),
                    datumGeometries:DatumConstructions.ExactSources(snapshot.Datums).Select(e=>e.Source).Concat(snapshot.Sketches.Values.SelectMany(s=>s.NativeProjections.Select(p=>p.Source)))))await Section(payload);
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["presentation"],MessagePackSections.Encode("presentation",new PresentationSection(snapshot.Layers.Values.ToImmutableArray(),snapshot.Materials.Values.ToImmutableArray()))));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["sketches"],MessagePackSections.EncodeSketches(snapshot.Sketches.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["sketch-expressions"],SketchExpressionSectionStorage.EncodeMessagePack(snapshot.Sketches.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["sketch-regions"],SketchRegionSectionStorage.EncodeMessagePack(snapshot.Sketches.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["topology"],MessagePackSections.EncodeTopology(snapshot.TopologyReferences.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["history"],MessagePackSections.EncodeHistories(snapshot.Features.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["history-queries"],MessagePackSections.EncodeHistoryQueries(snapshot.HistoryQueries.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["feature-bindings"],MessagePackSections.EncodeFeatureBindings(snapshot.Features.Values)));
                bool hasMaterialAppearances=snapshot.Materials.Values.Any(m=>m.Appearance is not null);
                if(hasMaterialAppearances)await Section(new(MaterialAppearanceSectionStorage.Format,MaterialAppearanceSectionStorage.Encode(snapshot.Materials.Values)));
                bool hasEngineering=MaterialEngineeringSectionStorage.Uses(snapshot);
                if(hasEngineering)await Section(new(MaterialEngineeringSectionStorage.Format,MaterialEngineeringSectionStorage.Encode(snapshot.Materials.Values)));
                bool hasDrawingDetails=DrawingManufacturingSection.Uses(snapshot);
                if(hasDrawingDetails)await Section(new(DrawingManufacturingSection.Format,DrawingManufacturingSection.Encode(snapshot)));
                bool hasDrawingWorkflow=DrawingWorkflowSection.Uses(snapshot),hasProjectedViews=ExtendedModelingCapability.UsesProjectedViews(snapshot),hasArcLengths=ExtendedModelingCapability.UsesArcLengths(snapshot);
                if(hasDrawingWorkflow)await Section(new(DrawingWorkflowSection.Format,DrawingWorkflowSection.Encode(snapshot)));
                bool hasModelItems=DrawingModelItemSection.Uses(snapshot);
                if(hasModelItems)await Section(new(DrawingModelItemSection.Format,DrawingModelItemSection.Encode(snapshot)));
                bool hasPartProperties=PartPropertySection.Uses(snapshot);
                if(hasPartProperties)await Section(new(PartPropertySection.Format,PartPropertySection.Encode(snapshot)));
                bool hasMechanisms=!snapshot.Mechanisms.IsEmpty,hasExtendedModeling=ExtendedModelingCapability.Uses(snapshot);
                if(hasMechanisms)await Section(new(MechanismSectionStorage.Format,MechanismSectionStorage.Encode(snapshot)));
                bool hasCam=!snapshot.Cam.IsEmpty;
                if(hasCam)await Section(new(CamSectionStorage.FormatFor(snapshot),CamSectionStorage.Encode(snapshot)));
                bool hasBranches=!snapshot.FeatureBranches.IsEmpty;
                if(hasBranches)await Section(new(FeatureBranchSectionStorage.Format,FeatureBranchSectionStorage.Encode(snapshot)));
                bool hasStudies=!snapshot.StaticStudies.IsEmpty;
                if(hasStudies)await Section(new(StaticStudySectionStorage.Format,StaticStudySectionStorage.Encode(snapshot)));
                bool hasConfigurations=!snapshot.Configurations.IsEmpty;
                bool hasWeldSymbols=snapshot.DrawingSheets.Values.Any(s=>!s.WeldSymbols.IsEmpty);
                bool hasSurfaceFinishes=snapshot.DrawingSheets.Values.Any(s=>!s.SurfaceFinishSymbols.IsEmpty);
                bool hasBodyFeatures=ExtendedModelingCapability.UsesBodyFeatures(snapshot),hasTangentMates=ExtendedModelingCapability.UsesTangentMates(snapshot),
                    hasViewKinds=ExtendedModelingCapability.UsesDrawingViewKinds(snapshot),hasRoundDatums=ExtendedModelingCapability.UsesRoundDatums(snapshot),hasCallouts=ExtendedModelingCapability.UsesDimensionCallouts(snapshot),hasPointContacts=ExtendedModelingCapability.UsesPointContacts(snapshot),
                    hasSketchRelations=ExtendedModelingCapability.UsesSketchRelations(snapshot),hasGuidedOptions=ExtendedModelingCapability.UsesGuidedOptions(snapshot),hasExtendedHistory=ExtendedModelingCapability.UsesExtendedHistory(snapshot),hasMechanismJoints=ExtendedModelingCapability.UsesMechanismJoints(snapshot),hasFaceMoves=ExtendedModelingCapability.UsesFaceMoves(snapshot),hasFlangeRadii=ExtendedModelingCapability.UsesFlangeRadii(snapshot),hasSketch3DRelations=ExtendedModelingCapability.UsesSketch3DRelations(snapshot),hasGuidedSurfaces=ExtendedModelingCapability.UsesGuidedSurfaces(snapshot),hasGuidedSurfaces2=ExtendedModelingCapability.UsesGuidedSurfaces2(snapshot),hasSurfaceHistory=ExtendedModelingCapability.UsesSurfaceHistory(snapshot),hasLaterSurfaceHistory=ExtendedModelingCapability.UsesLaterSurfaceHistory(snapshot),hasMateOptions=ExtendedModelingCapability.UsesMateOptions(snapshot),hasSketchReferences=ExtendedModelingCapability.UsesSketchReferenceDimensions(snapshot),
                    hasDatumConstructions=ExtendedModelingCapability.UsesDatumReferenceConstructions(snapshot);
                bool hasFeaturePatterns=ExtendedModelingCapability.UsesFeaturePatterns(snapshot);
                bool hasHoleStandards=ExtendedModelingCapability.UsesHoleStandards(snapshot);
                bool hasCornerJoins=snapshot.Sketches.Values.Any(SketchRegionCornerSection.Uses);
                if(hasCornerJoins)await Section(new(SketchRegionCornerSection.Format,SketchRegionCornerSection.Encode(snapshot.Sketches.Values)));
                if(hasConfigurations)await Section(new(ConfigurationSectionStorage.Format,ConfigurationSectionStorage.Encode(snapshot)));
                bool hasExplodedViews=!snapshot.ExplodedViews.IsEmpty;
                if(hasExplodedViews)await Section(new(ExplodedViewSectionStorage.Format,ExplodedViewSectionStorage.Encode(snapshot)));
                bool hasGuidedReports=snapshot.Features.Values.Any(f=>f.GuidedModelingReport is not null);
                bool hasReferenceTables=snapshot.ReferencedGeometry().Any(g=>g.SerializedReferences is not null);
                bool hasOccurrenceTables=snapshot.ReferencedGeometry().Any(g=>g.SerializedOccurrences is not null);
                if(hasOccurrenceTables)await Section(new(OccurrenceReferenceSectionStorage.Format,OccurrenceReferenceSectionStorage.Encode(snapshot)));
                if(hasGuidedReports)await Section(new(GuidedModelingReportStorage.Format,GuidedModelingReportStorage.EncodeMessagePack(snapshot.Features.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["external-parts"],
                    MessagePackSections.EncodeExternalParts(snapshot.ExternalParts.Values)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["engineering-review"],MessagePackSections.EncodeEngineeringReview(snapshot)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["drawings"],MessagePackSections.EncodeDrawings(snapshot)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["parameters"],MessagePackSections.EncodeParameters(snapshot.Parameters)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["datums"],MessagePackSections.EncodeDatums(snapshot.Datums)));
                await Section(new(CadSectionMigrationRegistry.CurrentFormats["assembly-patterns"],MessagePackSections.EncodeAssemblyPatterns(snapshot.AssemblyPatterns.Values)));
                if(!snapshot.Extensions.IsDefault)
                    foreach(var extension in snapshot.Extensions)
                    {
                        if(KnownSections.Contains(extension.Kind))throw new CadMessage("IO.ExtensionCollidesCoreSection","Extension collides with a core section.").Corrupt();
                        using var lease=assets.Acquire(extension.PayloadAssetId);var bytes=lease.Content;
                        string entry="extensions/"+sections.Count+".bin";await WriteEntry(zip,entry,bytes,token);
                        sections.Add(new(extension.Kind,entry,extension.SchemaVersion,false,bytes.Length,Hash(bytes.Span),extension.Encoding));
                    }
                foreach(var asset in catalog)
                {
                    using var lease=assets.Acquire(asset.Id);await WriteEntry(zip,asset.Path,lease.Content,token);
                }
                bool hasFiniteNewBody=snapshot.Features.Values.Any(f=>f.Recipe is ExtrudeRecipe {Options:{Termination:ExtrusionTermination.FiniteSurface,Operation:ExtrusionOperation.NewBody}});
                bool hasPartBasics=PartBasicsCapability.Uses(snapshot);
                bool hasLeaderNotes=DrawingLeaderNotesCapability.Uses(snapshot);
                bool hasSectionPaths=DrawingSectionPathCapability.Uses(snapshot);
                bool hasFlatViews=SheetMetalFlatViewCapability.Uses(snapshot);
                bool hasSheetMetalConversion=SheetMetalConversionCapability.Uses(snapshot);
                bool hasSketchedBends=SheetMetalSketchedBendCapability.Uses(snapshot);
                bool hasEdgeFlanges=SheetMetalEdgeFlangeCapability.Uses(snapshot);
                bool hasForms=SheetMetalFormCapability.Uses(snapshot);
                var manifest=new CadManifest("Cadoryx",1,snapshot.Id,snapshot.StateId,hasSheetMetalConversion||hasSketchedBends||hasEdgeFlanges||hasForms?ExtendedModelingCapability.SheetMetalFeaturesVersion:hasLeaderNotes||hasSectionPaths||hasPartProperties||hasFlatViews?ExtendedModelingCapability.DrawingDataVersion:hasSketchReferences||hasDatumConstructions||hasFeaturePatterns||hasHoleStandards||hasPartBasics?ExtendedModelingCapability.PartBasicsVersion:hasModelItems?ExtendedModelingCapability.DrawingModelItemsVersion:hasDrawingWorkflow||hasProjectedViews||hasArcLengths||hasMateOptions?ExtendedModelingCapability.DrawingWorkflowVersion:hasGuidedSurfaces2||hasLaterSurfaceHistory?ExtendedModelingCapability.GuidedSurfaces2Version:hasStudies?StaticStudySectionStorage.Version:hasCam||hasGuidedSurfaces||hasSurfaceHistory?ExtendedModelingCapability.GuidedSurfacesVersion:hasFaceMoves||hasSketch3DRelations||hasFlangeRadii?ExtendedModelingCapability.FaceMovesVersion:hasDrawingDetails?DrawingManufacturingSection.Version:hasEngineering?MaterialEngineeringSectionStorage.Version:hasMechanismJoints?ExtendedModelingCapability.MechanismJointsVersion:hasExtendedHistory||hasBranches?ExtendedModelingCapability.ExtendedHistoryVersion:hasGuidedOptions?ExtendedModelingCapability.GuidedOptionsVersion:hasSketchRelations||hasCornerJoins?ExtendedModelingCapability.SketchRelationsVersion:hasPointContacts?ExtendedModelingCapability.PointContactsVersion:hasBodyFeatures||hasTangentMates||hasViewKinds||hasRoundDatums||hasCallouts?ExtendedModelingCapability.StrictDeclarationsVersion:hasMechanisms||hasExtendedModeling||hasConfigurations?"0.7.12":hasFiniteNewBody?"0.7.11":hasMaterialAppearances?"0.7.10":hasOccurrenceTables?"0.7.9":"0.7.8",sections.ToImmutable(),catalog.ToImmutableArray(),
                    [..CurrentCapabilities.Where(c=>(c!=GuidedModelingReportStorage.Capability||hasGuidedReports)&&
                        (c!="cadoryx.native-reference-tables.1"||hasReferenceTables)&&
                        (c!=OccurrenceReferenceSectionStorage.Capability||hasOccurrenceTables)&&
                        (c!=MaterialAppearanceSectionStorage.Capability||hasMaterialAppearances)&&
                        (c!=FiniteSurfaceNewBodyCapability||hasFiniteNewBody)&&
                        (c!=MechanismSectionStorage.Capability||hasMechanisms)&&(c!=CamSectionStorage.Capability||hasCam)&&(c!=FeatureBranchSectionStorage.Capability||hasBranches)&&(c!=StaticStudySectionStorage.Capability||hasStudies)&&(c!=DrawingManufacturingSection.Capability||hasDrawingDetails)&&(c!=DrawingWorkflowSection.Capability||hasDrawingWorkflow)&&(c!=DrawingModelItemSection.Capability||hasModelItems)&&(c!=ExtendedModelingCapability.ProjectedViews||hasProjectedViews)&&(c!=ExtendedModelingCapability.ArcLengths||hasArcLengths)&&(c!=MaterialEngineeringSectionStorage.Capability||hasEngineering)&&(c!=ExtendedModelingCapability.Name||hasExtendedModeling)&&(c!=ConfigurationSectionStorage.Capability||hasConfigurations)&&(c!=ExtendedModelingCapability.WeldSymbols||hasWeldSymbols)&&
                        (c!=ExtendedModelingCapability.SurfaceFinishSymbols||hasSurfaceFinishes)&&(c!=ExtendedModelingCapability.BodyFeatures||hasBodyFeatures)&&
                        (c!=ExtendedModelingCapability.TangentMates||hasTangentMates)&&(c!=ExtendedModelingCapability.DrawingViewKinds||hasViewKinds)&&(c!=ExtendedModelingCapability.RoundDatums||hasRoundDatums)&&(c!=ExtendedModelingCapability.DimensionCallouts||hasCallouts)&&(c!=ExtendedModelingCapability.PointContacts||hasPointContacts)&&(c!=ExtendedModelingCapability.SketchRelations||hasSketchRelations)&&(c!=SketchRegionCornerSection.Capability||hasCornerJoins)&&(c!=ExtendedModelingCapability.GuidedOptions||hasGuidedOptions)&&(c!=ExtendedModelingCapability.ExtendedHistory||hasExtendedHistory)&&(c!=ExtendedModelingCapability.MechanismJoints||hasMechanismJoints)&&(c!=ExtendedModelingCapability.FaceMoves||hasFaceMoves)&&(c!=ExtendedModelingCapability.Sketch3DRelations||hasSketch3DRelations)&&(c!=ExtendedModelingCapability.FlangeRadii||hasFlangeRadii)&&(c!=ExtendedModelingCapability.GuidedSurfaces||hasGuidedSurfaces)&&(c!=ExtendedModelingCapability.GuidedSurfaces2||hasGuidedSurfaces2)&&(c!=ExtendedModelingCapability.SurfaceHistory||hasSurfaceHistory)&&(c!=ExtendedModelingCapability.LaterSurfaceHistory||hasLaterSurfaceHistory)&&(c!=ExtendedModelingCapability.MateOptions||hasMateOptions)&&(c!=ExtendedModelingCapability.SketchReferenceDimensions||hasSketchReferences)&&(c!=ExtendedModelingCapability.DatumReferenceConstructions||hasDatumConstructions)&&(c!=ExtendedModelingCapability.FeaturePatterns||hasFeaturePatterns)&&(c!=ExtendedModelingCapability.HoleStandards||hasHoleStandards)&&(c!=PartBasicsCapability.Name||hasPartBasics)&&(c!=DrawingLeaderNotesCapability.Name||hasLeaderNotes)&&(c!=DrawingSectionPathCapability.Name||hasSectionPaths)&&(c!=PartPropertySection.Capability||hasPartProperties)&&(c!=SheetMetalFlatViewCapability.Name||hasFlatViews)&&(c!=SheetMetalConversionCapability.Name||hasSheetMetalConversion)&&(c!=SheetMetalSketchedBendCapability.Name||hasSketchedBends)&&(c!=SheetMetalEdgeFlangeCapability.Name||hasEdgeFlanges)&&(c!=SheetMetalFormCapability.Name||hasForms)&&(c!=ExplodedViewSectionStorage.Capability||hasExplodedViews))],1);
                await WriteEntry(zip,"manifest.json",JsonSerializer.SerializeToUtf8Bytes(manifest,CadJson.Options.TypeInfo<CadManifest>()),token);
            }
            await stream.FlushAsync(token);stream.Flush(true);
        }
    }
    public async Task<LoadedDocument> LoadAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)
    {
        using var archive=deferGeometryAssets&&assets is IDeferredAssetStore deferred?
            await Task.Run(()=>deferred.StageFile(path,cancellationToken),cancellationToken).ConfigureAwait(false):null;
        using var stream=archive?.OpenRead()??File.OpenRead(path);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        var entries=ValidateEntries(zip);var manifest=await ManifestAsync(entries,cancellationToken).ConfigureAwait(false);
        var sectionValues=new Dictionary<string,(SectionEntry Entry,byte[] Bytes)>(StringComparer.Ordinal);
        foreach(var section in manifest.Sections)
        {
            if(!KnownSections.Contains(section.Kind)&&section.Required)throw new CadMessage("IO.RequiredSectionUnsupported",$"Required section {section.Kind} is unsupported.",section.Kind).Unsupported();
            sectionValues.Add(section.Kind,(section,await ReadVerified(entries,section.Path,section.Length,section.Sha256,limits.MaxJsonBytes,cancellationToken).ConfigureAwait(false)));
        }
        if(sectionValues.TryGetValue("sketches",out var sketchSection)&&sketchSection.Entry.Encoding=="messagepack"&&
           MessagePackSections.HasSlidingContact(sketchSection.Bytes)&&
           (!sectionValues.TryGetValue("document",out var authorDocument)||authorDocument.Entry.SchemaVersion<52))
            throw new CadMessage("IO.AutomaticContactAuthorsCannotAppear","Automatic contact authors cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.ContainsKey("sketch-expressions")&&
           (!sectionValues.TryGetValue("document",out var expressionDocument)||expressionDocument.Entry.SchemaVersion<53))
            throw new CadMessage("IO.ExactExpressionAuthorsCannotAppear","Exact expression authors cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.TryGetValue("sketch-expressions",out var expressionSection)&&
           (!sectionValues.TryGetValue("document",out var contactDocument)||contactDocument.Entry.SchemaVersion<55)&&
           SketchExpressionSectionStorage.HasContacts(expressionSection.Bytes,expressionSection.Entry.Encoding,expressionSection.Entry.SchemaVersion))
            throw new CadMessage("IO.ExactExpressionContactsCannotAppear","Exact expression contacts cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.TryGetValue("sketch-expressions",out var endpointSection)&&
           (!sectionValues.TryGetValue("document",out var endpointDocument)||endpointDocument.Entry.SchemaVersion<56)&&
           SketchExpressionSectionStorage.HasEndpoints(endpointSection.Bytes,endpointSection.Entry.Encoding,endpointSection.Entry.SchemaVersion))
            throw new CadMessage("IO.AssociativeExpressionEndpointsCannotAppear","Associative expression endpoints cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.TryGetValue("sketches",out var originSection)&&originSection.Entry.SchemaVersion>=22&&
           (!sectionValues.TryGetValue("document",out var originDocument)||originDocument.Entry.SchemaVersion<57))
            throw new CadMessage("IO.PointOriginsCannotAppearUnder","Point origins cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.ContainsKey("sketch-regions")&&
           (!sectionValues.TryGetValue("document",out var regionDocument)||regionDocument.Entry.SchemaVersion<58))
            throw new CadMessage("IO.RegionAuthorGroupsCannotAppear","Region author groups cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.TryGetValue("sketch-regions",out var connectionSection)&&
           (!sectionValues.TryGetValue("document",out var connectionDocument)||connectionDocument.Entry.SchemaVersion<60)&&
           SketchRegionSectionStorage.HasRecordedConnections(connectionSection.Bytes,connectionSection.Entry.Encoding,connectionSection.Entry.SchemaVersion))
            throw new CadMessage("IO.RecordedRegionConnectionAuthorsCannot","Recorded region connection authors cannot appear under a legacy document schema.").Corrupt();
        if(sectionValues.TryGetValue("parameters",out var regionParameters)&&
           (!sectionValues.TryGetValue("document",out var parameterDocument)||parameterDocument.Entry.SchemaVersion<59)&&
           Malformed(()=>MessagePackSections.HasRegionParameterTargets(regionParameters.Bytes)))
            throw new CadMessage("IO.WholeRegionDistanceParameterTargets","Whole-region distance parameter targets cannot appear under a legacy document schema.").Corrupt();
        bool declaresGuidedReports=manifest.RequiredCapabilities.Contains(GuidedModelingReportStorage.Capability);
        bool includesGuidedReports=sectionValues.TryGetValue(GuidedModelingReportStorage.Kind,out var guidedReports);
        if(declaresGuidedReports!=includesGuidedReports||includesGuidedReports&&
            (!guidedReports.Entry.Required||!sectionValues.TryGetValue("document",out var reportDocument)||reportDocument.Entry.SchemaVersion<60))
            throw new CadMessage("IO.GuidedModelingReportsRequireDeclared","Guided modeling reports require their declared capability, required section and supported author-document context.").Corrupt();
        bool hasReferenceDeclarations=sectionValues.TryGetValue("geometry",out var referenceGeometry)&&referenceGeometry.Entry.SchemaVersion>=2&&
            Malformed(()=>MessagePackSections.HasGeometryReferences(referenceGeometry.Bytes));
        if(hasReferenceDeclarations&&!manifest.RequiredCapabilities.Contains("cadoryx.native-reference-tables.1"))
            throw new CadMessage("IO.NativeReferenceTablesRequireDeclared","Native reference tables require their declared reader capability.").Corrupt();
        bool declaresOccurrences=manifest.RequiredCapabilities.Contains(OccurrenceReferenceSectionStorage.Capability);
        bool includesOccurrences=sectionValues.TryGetValue(OccurrenceReferenceSectionStorage.Kind,out var occurrenceSection);
        if(declaresOccurrences!=includesOccurrences||includesOccurrences&&(!occurrenceSection.Entry.Required||
            !sectionValues.TryGetValue("document",out var occurrenceDocument)||occurrenceDocument.Entry.SchemaVersion<60||referenceGeometry.Entry is null||referenceGeometry.Entry.SchemaVersion<2))
            throw new CadMessage("IO.CompleteOccurrenceTablesRequireCapability","Complete occurrence tables require their capability, required section and supported geometry/document context.").Corrupt();
        var occurrenceDeclarations=includesOccurrences?Malformed(()=>OccurrenceReferenceSectionStorage.Read(occurrenceSection.Bytes,occurrenceSection.Entry.Encoding,occurrenceSection.Entry.SchemaVersion)):[];
        bool declaresMaterials=manifest.RequiredCapabilities.Contains(MaterialAppearanceSectionStorage.Capability);
        bool includesMaterials=sectionValues.TryGetValue(MaterialAppearanceSectionStorage.Kind,out var materialSection);
        if(declaresMaterials!=includesMaterials||includesMaterials&&!materialSection.Entry.Required)
            throw new CadMessage("IO.MaterialAppearancesRequireDeclaredCapability","Material appearances require their declared capability and required section.").Corrupt();
        bool declaresMechanisms=manifest.RequiredCapabilities.Contains(MechanismSectionStorage.Capability);
        bool includesMechanisms=sectionValues.TryGetValue(MechanismSectionStorage.Kind,out var mechanismSection);
        if(declaresMechanisms!=includesMechanisms||includesMechanisms&&!mechanismSection.Entry.Required)
            throw new CadMessage("IO.MechanismsRequireDeclaredCapabilityRequired","Mechanisms require their declared capability and required section.").Corrupt();
        bool includesEngineering=sectionValues.TryGetValue(MaterialEngineeringSectionStorage.Kind,out var engineeringSection);
        if(manifest.RequiredCapabilities.Contains(MaterialEngineeringSectionStorage.Capability)!=includesEngineering||includesEngineering&&!engineeringSection.Entry.Required)
            throw new CadMessage("IO.MaterialEngineeringPropertiesRequireDeclared","Material engineering properties require their declared capability and required section.").Corrupt();
        bool includesDrawingDetails=sectionValues.TryGetValue(DrawingManufacturingSection.Kind,out var drawingDetailSection);
        if(manifest.RequiredCapabilities.Contains(DrawingManufacturingSection.Capability)!=includesDrawingDetails||includesDrawingDetails&&!drawingDetailSection.Entry.Required)
            throw new CadMessage("IO.DrawingManufacturingDataRequiresDeclared","Drawing manufacturing data requires its declared capability and required section.").Corrupt();
        bool includesDrawingWorkflow=sectionValues.TryGetValue(DrawingWorkflowSection.Kind,out var drawingWorkflowSection);
        if(manifest.RequiredCapabilities.Contains(DrawingWorkflowSection.Capability)!=includesDrawingWorkflow||includesDrawingWorkflow&&!drawingWorkflowSection.Entry.Required)
            throw new CadMessage("IO.DrawingWorkflowDataRequiresDeclared","Drawing workflow data requires its declared capability and required section.").Corrupt();
        bool includesPartProperties=sectionValues.TryGetValue(PartPropertySection.Kind,out var partPropertySection);
        if(manifest.RequiredCapabilities.Contains(PartPropertySection.Capability)!=includesPartProperties||includesPartProperties&&!partPropertySection.Entry.Required)
            throw new CadMessage("IO.PartPropertiesRequireDeclared","Part properties require their declared capability and required section.").Corrupt();
        bool includesModelItems=sectionValues.TryGetValue(DrawingModelItemSection.Kind,out var modelItemSection);
        if(manifest.RequiredCapabilities.Contains(DrawingModelItemSection.Capability)!=includesModelItems||includesModelItems&&!modelItemSection.Entry.Required)
            throw new CadMessage("IO.DrawingModelItemsRequireDeclared","Drawing model items require their declared capability and required section.").Corrupt();
        bool includesCam=sectionValues.TryGetValue(CamSectionStorage.Kind,out var camSection);
        if(manifest.RequiredCapabilities.Contains(CamSectionStorage.Capability)!=includesCam||includesCam&&!camSection.Entry.Required)
            throw new CadMessage("IO.MachiningSetupsRequireDeclaredCapability","Machining setups require their declared capability and required section.").Corrupt();
        bool includesBranches=sectionValues.TryGetValue(FeatureBranchSectionStorage.Kind,out var branchSection);
        if(manifest.RequiredCapabilities.Contains(FeatureBranchSectionStorage.Capability)!=includesBranches||includesBranches&&!branchSection.Entry.Required)
            throw new CadMessage("IO.FeatureBranchesRequireDeclaredCapability","Feature branches require their declared capability and required section.").Corrupt();
        bool includesStudies=sectionValues.TryGetValue(StaticStudySectionStorage.Kind,out var studySection);
        if(manifest.RequiredCapabilities.Contains(StaticStudySectionStorage.Capability)!=includesStudies||includesStudies&&!studySection.Entry.Required)
            throw new CadMessage("IO.StaticStudiesRequireDeclaredCapability","Static studies require their declared capability and required section.").Corrupt();
        bool includesCorners=sectionValues.TryGetValue(SketchRegionCornerSection.Kind,out var cornerSection);
        if(manifest.RequiredCapabilities.Contains(SketchRegionCornerSection.Capability)!=includesCorners||includesCorners&&!cornerSection.Entry.Required)
            throw new CadMessage("IO.RegionCornerConnectionsRequireDeclared","Region corner connections require their declared capability and required section.").Corrupt();
        bool declaresConfigurations=manifest.RequiredCapabilities.Contains(ConfigurationSectionStorage.Capability);
        bool includesConfigurations=sectionValues.TryGetValue(ConfigurationSectionStorage.Kind,out var configurationSection);
        if(declaresConfigurations!=includesConfigurations||includesConfigurations&&!configurationSection.Entry.Required)
            throw new CadMessage("IO.ConfigurationsRequireDeclaredCapabilityRequired","Configurations require their declared capability and required section.").Corrupt();
        bool declaresExplodedViews=manifest.RequiredCapabilities.Contains(ExplodedViewSectionStorage.Capability);
        bool includesExplodedViews=sectionValues.TryGetValue(ExplodedViewSectionStorage.Kind,out var explodedViewSection);
        if(declaresExplodedViews!=includesExplodedViews||includesExplodedViews&&!explodedViewSection.Entry.Required)
            throw new CadMessage("IO.ConfigurationsRequireDeclaredCapabilityRequired","Exploded views require their declared capability and required section.").Corrupt();
        var materialDeclarations=includesMaterials?Malformed(()=>MaterialAppearanceSectionStorage.Read(materialSection.Bytes,materialSection.Entry.Encoding,materialSection.Entry.SchemaVersion)):[];
        var core=Migrate(sectionValues.Values.Where(v=>CadSectionMigrationRegistry.CurrentFormats.ContainsKey(v.Entry.Kind)).Select(v=>Payload(v.Entry,v.Bytes)),CadSectionMigrationRegistry.CurrentFormats,cancellationToken);
        if(Malformed(()=>MessagePackSections.HasGeometryReferences(core["geometry"].Bytes))&&
            (!hasReferenceDeclarations||!manifest.RequiredCapabilities.Contains("cadoryx.native-reference-tables.1")))
            throw new CadMessage("IO.LegacySectionsCannotManufactureStored","Legacy sections cannot manufacture stored native reference evidence.").Corrupt();
        var document=Decode<DocumentSection>(core["document"]);var presentation=Decode<PresentationSection>(core["presentation"]);
        if(document.Id!=manifest.DocumentId||document.StateId!=manifest.StateId)throw new CadMessage("IO.ManifestDocumentIdentityMismatch","Manifest/document identity mismatch.").Corrupt();
        var drawings=Malformed(()=>MessagePackSections.AttachDrawings(core["drawings"].Bytes,DocumentSnapshot.Create("Reading drawing assets") with{Id=document.Id}));
        if(includesDrawingDetails)drawings=drawings with{DrawingSheets=Malformed(()=>DrawingManufacturingSection.Attach(drawingDetailSection.Bytes,drawingDetailSection.Entry.Encoding,drawingDetailSection.Entry.SchemaVersion,drawings.DrawingSheets))};
        if(DrawingManufacturingSection.Uses(drawings)!=includesDrawingDetails)throw new CadMessage("IO.DrawingManufacturingDataNotMatch","Drawing manufacturing data does not match its declaration.").Corrupt();
        if(includesDrawingWorkflow)drawings=drawings with{DrawingSheets=Malformed(()=>DrawingWorkflowSection.Attach(drawingWorkflowSection.Bytes,drawingWorkflowSection.Entry.Encoding,drawingWorkflowSection.Entry.SchemaVersion,drawings.DrawingSheets))};
        if(DrawingWorkflowSection.Uses(drawings)!=includesDrawingWorkflow)throw new CadMessage("IO.DrawingWorkflowDataNotMatch","Drawing workflow data does not match its declaration.").Corrupt();
        if(includesModelItems)drawings=drawings with{DrawingSheets=Malformed(()=>DrawingModelItemSection.Attach(modelItemSection.Bytes,modelItemSection.Entry.Encoding,modelItemSection.Entry.SchemaVersion,document.Id,drawings.DrawingSheets))};
        var roles=new Dictionary<AssetId,string>(Malformed(()=>MessagePackSections.RequiredAssetRoles(core["geometry"])));
        if(includesMaterials)Malformed(()=>{MaterialAppearanceSectionStorage.AddAssetRoles(materialDeclarations,roles);return true;});
        if(includesOccurrences)Malformed(()=>{OccurrenceReferenceSectionStorage.AddAssetRoles(occurrenceDeclarations,core["geometry"].Bytes,roles);return true;});
        foreach(var id in drawings.DrawingHistoryAssets())
        {
            id.Validate();
            if(roles.TryGetValue(id,out var role)&&role!=AssetFormat.BRepMediaType)throw new CadMessage("IO.ConflictingManufacturingHistoryAssetRole","Conflicting manufacturing history asset role.").Corrupt();
            roles[id]=AssetFormat.BRepMediaType;
        }
        bool hasExtensions=sectionValues.Keys.Any(k=>!KnownSections.Contains(k));
        if(!hasExtensions&&manifest.Assets.Any(a=>!roles.ContainsKey(a.Id)))throw new CadMessage("IO.UnreferencedAssetWithoutExtensionSection","Unreferenced asset without an extension section.").Corrupt();
        var leases=new List<IAssetLease>();
        var formats=new Dictionary<AssetId,AssetFormat>();
        try
        {
            foreach(var asset in manifest.Assets)
            {
                if(archive is not null&&asset.Format is {} knownFormat&&roles.TryGetValue(asset.Id,out var knownRole))
                {
                    AssetFormatPolicy.RequireRole(knownFormat,knownRole);
                    if(asset.Length<=0||asset.Length>limits.MaxAssetBytes||entries[asset.Path].Length!=asset.Length)
                        throw new CadMessage("IO.InvalidDeferredPayloadLength","Invalid deferred payload length.").Corrupt();
                    cancellationToken.ThrowIfCancellationRequested();
                    var backing=(IAssetFileLease)assets.Acquire(archive.Id);
                    try
                    {
                        var deferredLease=((IDeferredAssetStore)assets).StageDeferred(asset.Id,asset.Length,()=>
                        {
                            using var ownedStream=backing.OpenRead();using var ownedZip=new ZipArchive(ownedStream,ZipArchiveMode.Read);
                            var ownedEntry=ownedZip.GetEntry(asset.Path)??ownedZip.Entries.FirstOrDefault(e=>e.FullName.Equals(asset.Path,StringComparison.OrdinalIgnoreCase))??throw new CadMessage("IO.DeferredPayloadMissing","Deferred payload missing.").Corrupt();
                            var bytes=ReadVerified(new(StringComparer.OrdinalIgnoreCase){{asset.Path,ownedEntry}},asset.Path,asset.Length,asset.Sha256,limits.MaxAssetBytes,CancellationToken.None).GetAwaiter().GetResult();
                            AssetFormatPolicy.VerifyPayload(knownFormat,bytes);return bytes;
                        },backing);
                        leases.Add(deferredLease);formats.Add(asset.Id,knownFormat);
                    }
                    catch{backing.Dispose();throw;}
                    continue;
                }
                var bytes=await ReadVerified(entries,asset.Path,asset.Length,asset.Sha256,limits.MaxAssetBytes,cancellationToken).ConfigureAwait(false);
                bool required=roles.TryGetValue(asset.Id,out var role);
                var format=asset.Format??(required?AssetFormatPolicy.Inspect(bytes):AssetFormat.Opaque);
                if(required)
                {
                    AssetFormatPolicy.RequireRole(format,role!);
                    AssetFormatPolicy.VerifyPayload(format,bytes);
                }
                formats.Add(asset.Id,format);
                var lease=assets.Stage(bytes);leases.Add(lease);
                if(lease.Id!=asset.Id)throw new CadMessage("IO.AssetIdentityMismatch","Asset identity mismatch.").Corrupt();
            }
            var (structure,features)=Join(core,formats);
            var extensions=ImmutableArray.CreateBuilder<PreservedSection>();
            foreach(var (kind,value) in sectionValues.Where(x=>!KnownSections.Contains(x.Key)))
            {
                var lease=assets.Stage(value.Bytes);leases.Add(lease);extensions.Add(new(kind,value.Entry.SchemaVersion,lease.Id,value.Entry.Encoding));
            }
            var snapshot=new DocumentSnapshot(document.Id,document.StateId,document.Name,document.RootAssemblyId,document.Settings,
                structure.Definitions.ToImmutableDictionary(x=>x.Id),structure.Bodies.ToImmutableDictionary(x=>x.Id),
                Malformed(()=>MessagePackSections.AttachFeatureBindings(core["feature-bindings"].Bytes,
                    MessagePackSections.AttachHistories(core["history"].Bytes,features.Features.ToImmutableDictionary(x=>x.Id)),document.Id)),presentation.Layers.ToImmutableDictionary(x=>x.Id),
                presentation.Materials.ToImmutableDictionary(x=>x.Id),extensions.ToImmutable(),extensions.Count>0?manifest.Assets.Select(x=>x.Id).ToImmutableArray():[],extensions.Count>0?formats.ToImmutableDictionary():null)
                {Parameters=Malformed(()=>MessagePackSections.DecodeParameters(core["parameters"].Bytes)),
                 Datums=Malformed(()=>MessagePackSections.DecodeDatums(core["datums"].Bytes,document.Id,formats)),
                 AssemblyPatterns=Malformed(()=>MessagePackSections.DecodeAssemblyPatterns(core["assembly-patterns"].Bytes)),
                 Sketches=Malformed(()=>SketchRegionSectionStorage.AttachMessagePack(core["sketch-regions"].Bytes,
                     SketchExpressionSectionStorage.AttachMessagePack(core["sketch-expressions"].Bytes,
                     MessagePackSections.DecodeSketches(core["sketches"].Bytes,formats)))),
                 TopologyReferences=Malformed(()=>MessagePackSections.DecodeTopology(core["topology"].Bytes)),
                 HistoryQueries=Malformed(()=>MessagePackSections.DecodeHistoryQueries(core["history-queries"].Bytes,document.Id)),
                 ExternalParts=Malformed(()=>MessagePackSections.DecodeExternalParts(core["external-parts"].Bytes)),
                 AssemblyConstraints=Malformed(()=>(document.AssemblyConstraints.IsDefault?[]:document.AssemblyConstraints)
                     .ToImmutableDictionary(c=>c.Id))};
            if(includesCorners)snapshot=snapshot with{Sketches=Malformed(()=>SketchRegionCornerSection.Attach(cornerSection.Bytes,cornerSection.Entry.Encoding,cornerSection.Entry.SchemaVersion,snapshot.Sketches))};
            if(includesBranches)snapshot=snapshot with{FeatureBranches=Malformed(()=>FeatureBranchSectionStorage.Read(branchSection.Bytes,branchSection.Entry.Encoding,branchSection.Entry.SchemaVersion,snapshot))};
            if(includesCam)snapshot=snapshot with{Cam=Malformed(()=>CamSectionStorage.Read(camSection.Bytes,camSection.Entry.Encoding,camSection.Entry.SchemaVersion,snapshot.Id))};
            if(includesStudies)snapshot=snapshot with{StaticStudies=Malformed(()=>StaticStudySectionStorage.Read(studySection.Bytes,studySection.Entry.Encoding,studySection.Entry.SchemaVersion,snapshot.Id))};
            if(includesMechanisms)snapshot=snapshot with{Mechanisms=Malformed(()=>MechanismSectionStorage.Read(mechanismSection.Bytes,mechanismSection.Entry.Encoding,mechanismSection.Entry.SchemaVersion,snapshot.Id))};
            if(includesConfigurations)snapshot=snapshot with{Configurations=Malformed(()=>ConfigurationSectionStorage.Read(configurationSection.Bytes,configurationSection.Entry.Encoding,configurationSection.Entry.SchemaVersion,snapshot.Parameters))};
            if(includesExplodedViews)snapshot=snapshot with{ExplodedViews=Malformed(()=>ExplodedViewSectionStorage.Read(explodedViewSection.Bytes,explodedViewSection.Entry.Encoding,explodedViewSection.Entry.SchemaVersion))};
            if(ExtendedModelingCapability.Uses(snapshot)&&!manifest.RequiredCapabilities.Contains(ExtendedModelingCapability.Name))
                throw new CadMessage("IO.ExtendedModelingFeaturesRequireExplicit","Extended modeling features require their explicit capability declaration.").Corrupt();
            if(drawings.DrawingSheets.Values.Any(s=>!s.WeldSymbols.IsEmpty)!=manifest.RequiredCapabilities.Contains(ExtendedModelingCapability.WeldSymbols))
                throw new CadMessage("IO.DrawingWeldSymbolsRequireExplicit","Drawing weld symbols require their explicit capability declaration.").Corrupt();
            if(drawings.DrawingSheets.Values.Any(s=>!s.SurfaceFinishSymbols.IsEmpty)!=manifest.RequiredCapabilities.Contains(ExtendedModelingCapability.SurfaceFinishSymbols))
                throw new CadMessage("IO.DrawingSurfaceFinishSymbolsRequire","Drawing surface finish symbols require their explicit capability declaration.").Corrupt();
            if(includesEngineering)snapshot=snapshot with{Materials=Malformed(()=>MaterialEngineeringSectionStorage.Attach(engineeringSection.Bytes,engineeringSection.Entry.Encoding,engineeringSection.Entry.SchemaVersion,snapshot.Materials))};
            if(includesMaterials)snapshot=snapshot with{Materials=Malformed(()=>MaterialAppearanceSectionStorage.Attach(materialDeclarations,snapshot.Materials,formats,assets))};
            if(includesGuidedReports)snapshot=snapshot with{Features=Malformed(()=>GuidedModelingReportStorage.Attach(guidedReports.Bytes,guidedReports.Entry.Encoding,guidedReports.Entry.SchemaVersion,snapshot.Features))};
            snapshot=Malformed(()=>MessagePackSections.AttachEngineeringReview(core["engineering-review"].Bytes,snapshot));
            snapshot=snapshot with{DrawingSheets=drawings.DrawingSheets,DrawingTemplates=drawings.DrawingTemplates};
            if(includesPartProperties)snapshot=Malformed(()=>PartPropertySection.Attach(partPropertySection.Bytes,partPropertySection.Entry.Encoding,partPropertySection.Entry.SchemaVersion,snapshot));
            if(PartPropertySection.Uses(snapshot)!=includesPartProperties)throw new CadMessage("IO.PartPropertiesNotMatch","Part properties do not match their declaration.").Corrupt();
            ExtendedModelingCapability.VerifyDeclarations(snapshot,manifest.ApplicationVersion,manifest.RequiredCapabilities);
            if(includesOccurrences)snapshot=Malformed(()=>OccurrenceReferenceSectionStorage.Attach(snapshot,occurrenceDeclarations,formats));
            if(snapshot.Features.Values.Any(f=>f.Recipe is ExtrudeRecipe {Options:{Termination:ExtrusionTermination.FiniteSurface,Operation:ExtrusionOperation.NewBody}})&&
                !manifest.RequiredCapabilities.Contains(FiniteSurfaceNewBodyCapability))
                throw new CadMessage("IO.FiniteSurfaceNewBodyAuthor","Finite surface new-body author requires its explicit capability declaration.").Corrupt();
            Malformed(()=>{snapshot.Validate();return true;});using var verify=new DocumentAssetLease(snapshot,assets);
            foreach(var geometry in snapshot.ReferencedGeometry().DistinctBy(g=>g.Revision))
            {
                SerializedReferenceAssetPolicy.VerifyGeometry(geometry,assets);
                SerializedOccurrenceAssetPolicy.VerifyGeometry(geometry,assets);
            }
            try
            {
                ConfirmExpressionRegions(snapshot,cancellationToken);
                await ConfirmRepetitionPresentationAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmContoursAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmFaceEditsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmModeledThreadsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmFiniteSurfaceExtrusionsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmDatumsAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmHoleTablesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmDrawingSizesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmDrawingPlanarSizesAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
                await ConfirmDrawingHistoryAsync(snapshot,assets,cancellationToken).ConfigureAwait(false);
            }
            catch(CadValidationException ex){throw new CadMessage("IO.ExactContourDatumEdgeProjection","Exact contour, datum, edge projection or manufacturing cache differs from its stored native asset.").Corrupt(ex);}
            var diagnostics=ImmutableArray.CreateBuilder<CadDiagnostic>();
            if(snapshot.Features.Values.Any(f=>f.Recipe is SweepRecipe or LoftRecipe&&f.GuidedModelingReport is null))
                diagnostics.Add(new("IO.GUIDED_REPORT_UNKNOWN","One or more stored guided results have no per-result native modeling observations. Current SDK controls are not substituted for their unknown historical modeling errors."));
            if(archive is not null)diagnostics.Add(new("IO.DEFERRED_GEOMETRY","Ordinary geometry payloads are decompressed and hash-verified on first use; structural sections and stored reference/BRep integrity envelopes were verified at open."));
            if(extensions.Count>0)diagnostics.Add(new("IO.READ_ONLY","Unknown optional sections and their asset formats are preserved; editing is disabled."));
            if(manifest.AssetCatalogVersion==0)diagnostics.Add(new("IO.LEGACY_ASSET_FORMAT","Legacy asset formats were recognized from their headers. Original kernel and writer versions are unknown."));
            if(manifest.Sections.Any(s=>CadSectionMigrationRegistry.CurrentFormats.ContainsKey(s.Kind)&&new SectionFormat(s.Kind,s.SchemaVersion,s.Encoding)!=CadSectionMigrationRegistry.CurrentFormats[s.Kind]))
                diagnostics.Add(new("IO.MIGRATED","Document sections were migrated in memory; IDs, state and geometry bytes are retained. Save writes the current format."));
            var loaded=new LoadedDocument(snapshot,leases,diagnostics.ToImmutable());
            leases.Clear();return loaded;
        }
        finally{foreach(var lease in leases)lease.Dispose();}
    }
    private void ConfirmExpressionRegions(DocumentSnapshot snapshot,CancellationToken token)
    {
        foreach(var sketch in snapshot.Sketches.Values.Where(s=>!s.RegionOffsets.IsEmpty))
        {
            token.ThrowIfCancellationRequested();
            var verifier=regionVerifier??datumResolver as ISketchExpressionRegionVerifier??
                throw new CadMessage("IO.OpeningSavingRegionAuthorGroups","Opening or saving region author groups requires exact native replay verification.").Unsupported();
            verifier.ConfirmExpressionRegions(sketch,token);
        }
    }
    private async Task ConfirmFiniteSurfaceExtrusionsAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var features=snapshot.Features.Values.Where(f=>f.Recipe is ExtrudeRecipe {Options.Termination:ExtrusionTermination.FiniteSurface}).ToArray();
        if(features.Length==0)return;
        var resolver=surfaceExtrusionResolver??datumResolver as IFiniteSurfaceExtrusionResolver??
            throw new CadMessage("IO.OpeningSavingFiniteSurfaceExtrusions","Opening or saving finite surface extrusions requires exact native author replay verification.").Unsupported();
        foreach(var feature in features)await resolver.ConfirmFiniteSurfaceExtrusionAsync((ExtrudeRecipe)feature.Recipe,feature.Result,assets,token).ConfigureAwait(false);
    }
    private async Task ConfirmModeledThreadsAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var features=snapshot.Features.Values.Where(f=>!f.IsStale&&f.Result.Kind!=BodyKind.Empty&&
            (f.Recipe is HoleRecipe {Thread.Representation:ThreadHoleRepresentation.Modeled} or
                HolePatternRecipe {Template.Thread.Representation:ThreadHoleRepresentation.Modeled} or
                ThreadFeatureRecipe {Thread.Representation:ThreadHoleRepresentation.Modeled})).ToArray();
        if(features.Length==0)return;
        var resolver=threadVerifier??datumResolver as IMetricThreadVerifier??holeResolver as IMetricThreadVerifier??
            throw new CadMessage("IO.OpeningSavingModeledThreadResults","Opening or saving modeled thread results requires native author replay verification.").Unsupported();
        foreach(var feature in features)await resolver.ConfirmModeledThreadAsync(feature.Recipe,feature.Result,assets,token).ConfigureAwait(false);
    }
    private async Task ConfirmFaceEditsAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var recipes=snapshot.Features.Values.Select(f=>f.Recipe).Where(r=>r is PlanarPushPullRecipe or DefeatureRecipe).ToArray();
        if(recipes.Length==0)return;
        var resolver=faceEditResolver??datumResolver as IFaceEditResolver??throw new CadMessage("IO.OpeningSavingFaceEditFeatures","Opening or saving face-edit features requires an exact face resolver.").Unsupported();
        foreach(var recipe in recipes)await resolver.ConfirmFaceEditRecipeAsync(recipe,assets,token).ConfigureAwait(false);
    }
    private async Task ConfirmContoursAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var recipes=snapshot.Features.Values.Select(f=>f.Recipe).OfType<ContourLocalRecipe>().ToArray();
        if(recipes.Length==0)return;
        var resolver=contourResolver??datumResolver as IContourLocalResolver??throw new CadMessage("IO.OpeningSavingContourFeaturesRequires","Opening or saving contour features requires an exact contour resolver.").Unsupported();
        // Frozen and suppressed recipes still bind their retained historical source, never today's indices.
        foreach(var recipe in recipes)await resolver.ConfirmContourRecipeAsync(recipe,assets,token).ConfigureAwait(false);
    }
    private async Task ConfirmDatumsAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var projections=snapshot.Sketches.Values.SelectMany(s=>s.NativeProjections.Select(p=>(Sketch:s,Projection:p))).ToArray();
        if(projections.Length>0)
        {
            var projector=edgeProjector??datumResolver as ISketchEdgeProjector??throw new CadMessage("IO.OpeningSavingNativeSketchProjections","Opening or saving native sketch projections requires an exact edge projector.").Unsupported();
            foreach(var (sketch,p) in projections)
            {
                token.ThrowIfCancellationRequested();ExactSketchCurve curve;
                if(sketch.Freeforms.SingleOrDefault(e=>e.Id==p.TargetEntity) is {} freeform)
                    curve=new(freeform.Geometry.At(0),freeform.Geometry.At(1),Freeform:freeform.Geometry);
                else if(sketch.Ellipses.SingleOrDefault(e=>e.Id==p.TargetEntity) is {} ellipse)
                    curve=new(ellipse.Geometry.At(0),ellipse.Geometry.At(1),Ellipse:ellipse.Geometry);
                else
                {
                    var line=sketch.Lines.Single(l=>l.Id==p.TargetEntity);
                    curve=new(sketch.Points.Single(v=>v.Id==line.Start).Position,sketch.Points.Single(v=>v.Id==line.End).Position);
                }
                // A frozen source is checked against its retained original BRep, without reattaching it.
                await projector.ConfirmEdgeProjectionAsync(new(sketch.PartId,p.Selection,p.Source,p.TargetPlane,curve),assets,token).ConfigureAwait(false);
            }
        }
        var evidence=DatumConstructions.ExactSources(snapshot.Datums).ToArray();if(evidence.Length==0)return;
        if(datumResolver is null)throw new CadMessage("IO.OpeningSavingExactDatumSources","Opening or saving exact datum sources requires an analytic geometry resolver.").Unsupported();
        foreach(var source in evidence)await datumResolver.ConfirmDatumGeometryAsync(source,assets,token).ConfigureAwait(false);
        // 2026-12-09: the kept native answers of datums built on freeform or bounded model topology are checked against their assets.
        var natives=DatumReferences.Constructions(snapshot.Datums).Where(DatumReferences.NeedsNative).ToArray();if(natives.Length==0)return;
        if(datumResolver is not IDatumReferenceResolver references)throw new CadMessage("IO.OpeningSavingDatumConstructions","Opening or saving datums built on freeform model geometry requires an exact datum reference resolver.").Unsupported();
        foreach(var construction in natives)await references.ConfirmDatumConstructionAsync(construction,assets,token).ConfigureAwait(false);
    }
    private async Task ConfirmHoleTablesAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        // Hole table rows and hole callouts on dimensions are both checked against the current solid.
        var current=snapshot.DrawingSheets.Values.SelectMany(s=>s.HoleTables.Where(t=>t.StaleReason is null)
            .SelectMany(t=>t.Rows.Where(r=>r.StaleReason is null)).Select(r=>r.Evidence)
            .Concat(s.Dimensions.Where(d=>d.StaleReason is null).Select(d=>d.Hole).OfType<DrawingHoleEvidence>())).ToArray();
        if(current.Length==0)return;
        var resolver=holeResolver??datumResolver as IDrawingHoleResolver??
            throw new CadMessage("IO.OpeningSavingCurrentManufacturingHole","Opening or saving current manufacturing hole tables requires an exact hole resolver.").Unsupported();
        foreach(var evidence in current)
        {
            token.ThrowIfCancellationRequested();
            var actual=await resolver.ResolveDrawingHoleAsync(snapshot,evidence.Source,assets,token).ConfigureAwait(false);
            if(!evidence.SameProof(actual))throw CadMessage.Failure("IO.StoredHoleDimensionsOriginalTopology","Stored hole dimensions or original topology proof differ from the current solid.");
        }
    }
    private async Task ConfirmDrawingSizesAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var current=snapshot.DrawingSheets.Values.SelectMany(s=>s.DatumSymbols.Where(d=>d.StaleReason is null).Select(d=>d.SizeEvidence)
            .Concat(s.ControlFrames.Where(f=>f.StaleReason is null).Select(f=>f.SizeEvidence))).OfType<DrawingCylinderSizeEvidence>().ToArray();
        if(current.Length==0)return;
        var resolver=sizeResolver??datumResolver as IDrawingSizeResolver??holeResolver as IDrawingSizeResolver??
            throw new CadMessage("IO.OpeningSavingCurrentCylindricalManufacturing","Opening or saving current cylindrical manufacturing annotations requires an original size resolver.").Unsupported();
        foreach(var evidence in current)
        {
            token.ThrowIfCancellationRequested();
            var actual=await resolver.ResolveDrawingCylinderSizeAsync(snapshot,evidence.Source,assets,token).ConfigureAwait(false);
            if(!evidence.SameProof(actual))throw CadMessage.Failure("IO.StoredManufacturingSizeDimensionsOriginal","Stored manufacturing size dimensions or original rings differ from the current solid.");
        }
    }
    private async Task ConfirmDrawingPlanarSizesAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var current=snapshot.DrawingSheets.Values.SelectMany(s=>s.DatumSymbols.Where(d=>d.StaleReason is null).Select(d=>d.PlanarSizeEvidence)
            .Concat(s.ControlFrames.Where(f=>f.StaleReason is null).Select(f=>f.PlanarSizeEvidence))).OfType<DrawingPlanarSizeEvidence>().ToArray();
        if(current.Length==0)return;
        var resolver=planarSizeResolver??datumResolver as IDrawingPlanarSizeResolver??sizeResolver as IDrawingPlanarSizeResolver??holeResolver as IDrawingPlanarSizeResolver??
            throw new CadMessage("IO.OpeningSavingCurrentPlanarManufacturing","Opening or saving current planar manufacturing annotations requires an original two-face size resolver.").Unsupported();
        foreach(var evidence in current)
        {
            token.ThrowIfCancellationRequested();
            var actual=await resolver.ResolveDrawingPlanarSizeAsync(snapshot,evidence.Source,evidence.OppositeSource,evidence.Internal,assets,token).ConfigureAwait(false);
            if(!evidence.SameProof(actual))throw CadMessage.Failure("IO.StoredPlanarWidthEitherFinite","Stored planar width or either finite original domain differs from the current solid.");
        }
    }
    private async Task ConfirmRepetitionPresentationAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var features=snapshot.Features.Values.Where(f=>f.RepetitionPresentation is not null).ToArray();
        if(features.Length==0)return;
        var resolver=repetitionVerifier??datumResolver as IRepetitionPresentationVerifier??
            throw new CadMessage("IO.OpeningSavingRepetitionPresentationRequires","Opening or saving repetition presentation requires complete native replay verification.").Unsupported();
        foreach(var feature in features)
        {
            token.ThrowIfCancellationRequested();
            await resolver.ConfirmRepetitionPresentationAsync(feature,assets,token).ConfigureAwait(false);
        }
    }
    private async Task ConfirmDrawingHistoryAsync(DocumentSnapshot snapshot,IAssetStore assets,CancellationToken token)
    {
        var current=snapshot.DrawingSheets.Values.SelectMany(s=>s.DatumSymbols.Where(d=>d.StaleReason is null).Select(d=>(d.ViewId,d.Source))
            .Concat(s.ControlFrames.Where(f=>f.StaleReason is null).Select(f=>(f.ViewId,f.Source)))
            .Concat(s.DatumSymbols.Where(d=>d.StaleReason is null&&d.PlanarSizeEvidence is not null).Select(d=>(d.ViewId,Source:d.PlanarSizeEvidence!.OppositeSource)))
            .Concat(s.ControlFrames.Where(f=>f.StaleReason is null&&f.PlanarSizeEvidence is not null).Select(f=>(f.ViewId,Source:f.PlanarSizeEvidence!.OppositeSource)))
            .Concat(s.Balloons.Where(b=>b.StaleReason is null).Select(b=>(b.ViewId,b.Source)))
            .Concat(s.WeldSymbols.Where(w=>w.StaleReason is null).Select(w=>(w.ViewId,w.Source)))
            .Concat(s.SurfaceFinishSymbols.Where(f=>f.StaleReason is null).Select(f=>(f.ViewId,f.Source)))
            .Concat(s.HoleTables.Where(t=>t.StaleReason is null).SelectMany(t=>t.Rows.Where(r=>r.StaleReason is null).Select(r=>(t.ViewId,Source:r.Evidence.Source))))
            .Where(p=>p.Source.HistoryOrigin is not null).Select(p=>(Sheet:s,Reference:p))).ToArray();
        if(current.Length==0)return;
        var resolver=drawingHistoryResolver??datumResolver as IDrawingTopologyHistoryResolver??holeResolver as IDrawingTopologyHistoryResolver??sizeResolver as IDrawingTopologyHistoryResolver??
            throw new CadMessage("IO.OpeningSavingContinuedManufacturingAttachments","Opening or saving continued manufacturing attachments requires original native history verification.").Unsupported();
        foreach(var (sheet,reference) in current)
        {
            token.ThrowIfCancellationRequested();
            var source=reference.Source;var target=sheet.Views.Single(v=>v.Id==reference.ViewId).Sources.Single(s=>s.Path.Equals(source.Path)&&s.Body==source.BodyId);
            var result=await resolver.ResolveDrawingHistoryAsync(snapshot,source.HistoryOrigin!,target,assets,token).ConfigureAwait(false);
            if(result.History.Status!=HistoryResolutionStatus.Resolved||result.Current!=source with{HistoryOrigin=null})
                throw CadMessage.Failure("IO.StoredManufacturingAttachmentNoLonger","Stored manufacturing attachment no longer has one proven original native history chain.");
        }
    }
    public async Task<DocumentSettings> ReadSettingsAsync(string path,CancellationToken cancellationToken=default)
    {
        using var stream=File.OpenRead(path);using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        var entries=ValidateEntries(zip);var manifest=await ManifestAsync(entries,cancellationToken).ConfigureAwait(false);
        var section=manifest.Sections.SingleOrDefault(x=>x.Kind=="document")??throw new CadMessage("IO.MissingDocumentSection","Missing document section.").Corrupt();
        var bytes=await ReadVerified(entries,section.Path,section.Length,section.Sha256,limits.MaxJsonBytes,cancellationToken).ConfigureAwait(false);
        var targets=new Dictionary<string,SectionFormat>{{"document",CadSectionMigrationRegistry.CurrentFormats["document"]}};
        var migrated=Migrate([Payload(section,bytes)],targets,cancellationToken);
        var dto=Decode<DocumentSection>(migrated["document"]);dto.Settings.Validate();return dto.Settings;
    }
    private static SectionPayload Payload(SectionEntry entry,byte[] bytes)=>new(new(entry.Kind,entry.SchemaVersion,entry.Encoding),bytes);
    private IReadOnlyDictionary<string,SectionPayload> Migrate(IEnumerable<SectionPayload> sections,IReadOnlyDictionary<string,SectionFormat> targets,CancellationToken token)
        =>Malformed(()=>registry.Migrate(sections,targets,limits.MaxJsonBytes,limits.MaxTotalBytes,token));
    private static T Decode<T>(SectionPayload payload)=>Malformed(()=>MessagePackSections.Decode<T>(payload.Format.Kind,payload.Bytes));
    private static (StructureSection Structure,FeaturesSection Features) Join(IReadOnlyDictionary<string,SectionPayload> sections,IReadOnlyDictionary<AssetId,AssetFormat> formats)
        =>Malformed(()=>MessagePackSections.JoinGeometry(sections,formats));
    private static T Malformed<T>(Func<T> read)
    {
        try{return read();}
        catch(Exception ex) when(ex is MessagePack.MessagePackSerializationException or NullReferenceException or ArgumentException or JsonException)
        {throw new CadMessage("IO.MalformedDocumentSections","Malformed document sections.").Corrupt(ex);}
    }
    private Dictionary<string,ZipArchiveEntry> ValidateEntries(ZipArchive zip)
    {
        if(zip.Entries.Count>limits.MaxEntries)throw new CadMessage("IO.TooManyZIPEntries","Too many ZIP entries.").Corrupt();
        var result=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);long total=0;
        foreach(var entry in zip.Entries)
        {
            var name=entry.FullName;
            if(string.IsNullOrWhiteSpace(name)||name.StartsWith('/')||name.Contains('\\')||name.Contains(':')||
                name.Split('/').Any(x=>x is "" or "." or "..")||!result.TryAdd(name,entry))
                throw new CadMessage("IO.UnsafeDuplicateArchivePath","Unsafe or duplicate archive path.").Corrupt();
            // Unix symlink file mode.
            if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new CadMessage("IO.SymbolicLinksNotSupported","Symbolic links are not supported.").Corrupt();
            if(entry.Length<0||entry.Length>limits.MaxAssetBytes)throw new CadMessage("IO.EntryExceedsLimit","Entry exceeds limit.").Corrupt();
            total=checked(total+entry.Length);if(total>limits.MaxTotalBytes)throw new CadMessage("IO.ArchiveExceedsSizeLimit","Archive exceeds size limit.").Corrupt();
        }
        return result;
    }
    private async Task<CadManifest> ManifestAsync(Dictionary<string,ZipArchiveEntry> entries,CancellationToken token)
    {
        if(!entries.TryGetValue("manifest.json",out var entry))throw new CadMessage("IO.MissingManifest","Missing manifest.").Corrupt();
        var bytes=await ReadBounded(entry,limits.MaxManifestBytes,token).ConfigureAwait(false);
        var manifest=JsonSerializer.Deserialize<CadManifest>(bytes,CadJson.Options.TypeInfo<CadManifest>())??throw new CadMessage("IO.NullManifest","Null manifest.").Corrupt();
        if(manifest.Format!="Cadoryx"||manifest.ContainerVersion!=1)throw new CadMessage("IO.UnsupportedDocumentContainer","Unsupported document container.").Unsupported();
        CadGuard.Id(manifest.DocumentId);CadGuard.Id(manifest.StateId);
        if(manifest.AssetCatalogVersion is <0 or >1)throw new CadMessage("IO.UnsupportedAssetCatalogVersion","Unsupported asset catalog version.").Unsupported();
        if(manifest.RequiredCapabilities.IsDefault||manifest.RequiredCapabilities.Except(CurrentCapabilities).Any())throw new CadMessage("IO.RequiredCapabilitiesUnsupported","Required capabilities are unsupported.").Unsupported();
        if(manifest.Sections.IsDefault||manifest.Assets.IsDefault)throw new CadMessage("IO.MissingManifestTables","Missing manifest tables.").Corrupt();
        if(manifest.Sections.Select(x=>x.Kind).Distinct().Count()!=manifest.Sections.Length||
            manifest.Assets.Select(x=>x.Id).Distinct().Count()!=manifest.Assets.Length)throw new CadMessage("IO.DuplicateManifestIdentity","Duplicate manifest identity.").Corrupt();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"manifest.json"};
        foreach(var section in manifest.Sections)
        {
            if(section.SchemaVersion<1||string.IsNullOrWhiteSpace(section.Kind)||!paths.Add(section.Path)||!entries.ContainsKey(section.Path))throw new CadMessage("IO.InvalidSectionDescriptor","Invalid section descriptor.").Corrupt();
        }
        foreach(var asset in manifest.Assets)
        {
            if(manifest.AssetCatalogVersion==1&&asset.Format is null)throw new CadMessage("IO.MissingAssetFormatDescriptor","Missing asset format descriptor.").Corrupt();
            asset.Format?.Validate();
            asset.Id.Validate();if(asset.Id.Sha256!=asset.Sha256||!paths.Add(asset.Path)||!entries.ContainsKey(asset.Path))throw new CadMessage("IO.InvalidAssetDescriptor","Invalid asset descriptor.").Corrupt();
        }
        if(paths.Count!=entries.Count)throw new CadMessage("IO.ArchiveContainsUnlistedPayloads","Archive contains unlisted payloads.").Corrupt();
        return manifest;
    }
    private static async Task<byte[]> ReadVerified(Dictionary<string,ZipArchiveEntry> entries,string path,long length,string hash,long limit,CancellationToken token)
    {
        if(!entries.TryGetValue(path,out var entry)||entry.Length!=length)throw new CadMessage("IO.EntryLengthMismatch","Entry length mismatch.").Corrupt();
        var bytes=await ReadBounded(entry,limit,token).ConfigureAwait(false);
        if(Hash(bytes)!=hash)throw new CadMessage("IO.EntrySha256Mismatch","Entry SHA-256 mismatch: "+path,path).Corrupt();
        return bytes;
    }
    private static async Task<byte[]> ReadBounded(ZipArchiveEntry entry,long limit,CancellationToken token)
    {
        if(entry.Length<0||entry.Length>limit||entry.Length>int.MaxValue)throw new CadMessage("IO.EntryExceedsReadLimit","Entry exceeds read limit.").Corrupt();
        int declared=(int)entry.Length;
        using var source=entry.Open();
        using var output=new MemoryStream(Math.Min(declared,65536));
        var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long total=0;int count;
            while((count=await source.ReadAsync(buffer,token).ConfigureAwait(false))!=0)
            {
                total+=count;
                if(total>declared)throw new CadMessage("IO.ExpandedEntryExceedsDeclaredLength","Expanded entry exceeds declared length.").Corrupt();
                output.Write(buffer,0,count);
            }
            if(total<declared)throw new CadMessage("IO.TruncatedEntry","Truncated entry.").Corrupt();
            return output.ToArray();
        }
        finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
    }
    private static async Task VerifyStream(Dictionary<string,ZipArchiveEntry> entries,string path,long length,string expected,long limit,CancellationToken token)
    {
        if(length<0||length>limit||!entries.TryGetValue(path,out var entry)||entry.Length!=length)throw new CadMessage("IO.InvalidAssetLength","Invalid asset length.").Corrupt();
        using var source=entry.Open();using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(65536);long total=0;
        try
        {
            int count;while((count=await source.ReadAsync(buffer,token).ConfigureAwait(false))!=0)
            {
                total+=count;if(total>length)throw new CadMessage("IO.ExpandedAssetExceedsDeclaredLength","Expanded asset exceeds declared length.").Corrupt();hash.AppendData(buffer,0,count);
            }
            if(total!=length||Convert.ToHexStringLower(hash.GetHashAndReset())!=expected)throw new CadMessage("IO.AssetIntegrityCheckFailed","Asset integrity check failed: "+path,path).Corrupt();
        }
        finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
    }
    private static async Task WriteEntry(ZipArchive zip,string name,ReadOnlyMemory<byte> bytes,CancellationToken token)
    {
        var entry=zip.CreateEntry(name,CompressionLevel.Fastest);await using var output=entry.Open();await output.WriteAsync(bytes,token).ConfigureAwait(false);
    }
    private static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
}
