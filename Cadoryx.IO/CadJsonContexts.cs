using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.IO.Drawings;
using Cadoryx.IO.Exchange;
using Cadoryx.IO.Sections;

namespace Cadoryx.IO;

// Source-generated metadata for every JSON options instance of Cadoryx.IO (see CadJsonMetadata). Each context repeats the settings of the
// reflection-based options it stands in for, so that both write the same text; enums are strings exactly where a JsonStringEnumConverter was.

/// <summary>The shapes <see cref="CadJson.Options"/> writes and reads: the manifest, the JSON sections and the JSON embedded in MessagePack sections.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,MaxDepth=128,
    UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,UseStringEnumConverter=true)]
[JsonSerializable(typeof(CadManifest))]
[JsonSerializable(typeof(DocumentSection))]
[JsonSerializable(typeof(StructureSection))]
[JsonSerializable(typeof(FeaturesSection))]
[JsonSerializable(typeof(PresentationSection))]
[JsonSerializable(typeof(FeatureDefinition))]
[JsonSerializable(typeof(GeometryRecipe))]
[JsonSerializable(typeof(GuidedModelingReport))]
[JsonSerializable(typeof(GuidedModelingReportEntry[]))]
[JsonSerializable(typeof(CadMaterialAppearance))]
[JsonSerializable(typeof(CamBook))]
[JsonSerializable(typeof(ConfigurationTableData))]
[JsonSerializable(typeof(ExplodedViewBookData))]
[JsonSerializable(typeof(DrawingManufacturingSection.ManufacturingData))]
[JsonSerializable(typeof(DrawingManufacturingSection.PathData))]
[JsonSerializable(typeof(DrawingWorkflowSection.WorkflowData))]
[JsonSerializable(typeof(DrawingModelItemSection.ModelItemsData))]
[JsonSerializable(typeof(FeatureBranchesData))]
[JsonSerializable(typeof(MaterialEngineeringTable))]
[JsonSerializable(typeof(MechanismData))]
[JsonSerializable(typeof(StaticStudiesData))]
[JsonSerializable(typeof(PackSketchCurveExpression))]
[JsonSerializable(typeof(PackSketchExpressionSection))]
[JsonSerializable(typeof(PackLegacySketchExpressionSection))]
[JsonSerializable(typeof(PackLegacySketchExpressionContactSection))]
[JsonSerializable(typeof(PackSketchRegionSection))]
[JsonSerializable(typeof(LegacyPackSketchRegionSection))]
[JsonSerializable(typeof(SketchRegionCornerSection.CornerData[]))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class CadIoJsonContext:JsonSerializerContext;

/// <summary>The recovery metadata beside each recovery snapshot.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,MaxDepth=16)]
[JsonSerializable(typeof(CadRecoveryStore.RecoveryRecord))]
internal sealed partial class CadRecoveryJsonContext:JsonSerializerContext;

/// <summary>The JSON files of a delivery package and of an exchange measurement archive.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DeliveryManifest))]
[JsonSerializable(typeof(BillOfMaterials))]
[JsonSerializable(typeof(ExchangeLossReport))]
[JsonSerializable(typeof(ExchangeMeasuredReport))]
internal sealed partial class CadDeliveryJsonContext:JsonSerializerContext;

/// <summary>A detached drawing template file.</summary>
[JsonSourceGenerationOptions(WriteIndented=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=16)]
[JsonSerializable(typeof(DrawingTemplateFile.Envelope))]
internal sealed partial class DrawingTemplateJsonContext:JsonSerializerContext;
