using MessagePack;
namespace Cadoryx.IO.Sections;

// Persisted field numbers are part of the file format: never reorder, recycle, or renumber keys.
[MessagePackObject]
public sealed record PackDocument(
    [property: Key(0)] Guid Id,
    [property: Key(1)] Guid StateId,
    [property: Key(2)] string Name,
    [property: Key(3)] Guid Root,
    [property: Key(4)] int Unit,
    [property: Key(5)] int Decimals,
    [property: Key(6)] double LinearTolerance,
    [property: Key(7)] double AngularTolerance,
    [property: Key(8)] bool GridVisible,
    [property: Key(9)] double GridSpacingMm,
    [property: Key(10)] bool GridSnap,
    [property: Key(11)] uint BackgroundTopArgb,
    [property: Key(12)] uint BackgroundBottomArgb,
    [property: Key(13)] bool OriginVisible,
    [property: Key(14)] int OriginStyle,
    [property: Key(15)] double OriginSizeMm,
    [property: Key(16)] int WorkPlaneKind = 0,
    [property: Key(17)] double WorkPlaneOffsetMm = 0,
    [property: Key(18)] PackAssemblyConstraint[]? AssemblyConstraints = null,
    [property: Key(19)] PackTransform? CustomWorkPlane = null);

[MessagePackObject]
public sealed record PackAssemblyConstraint(
    [property:Key(0)] Guid Id,[property:Key(1)] string Name,[property:Key(2)] int Kind,
    [property:Key(3)] Guid[] PrimarySlots,[property:Key(4)] Guid PrimaryDefinition,
    [property:Key(5)] Guid[]? SecondarySlots,[property:Key(6)] Guid? SecondaryDefinition,
    [property:Key(7)] double[] PrimaryPoint,[property:Key(8)] double[] SecondaryPoint,
    [property:Key(9)] double DistanceMm,[property:Key(10)] PackTransform? FixedWorld,
    [property:Key(11)] PackTopologyReference? PrimaryTopology,
    [property:Key(12)] PackTopologyReference? SecondaryTopology,
    [property:Key(13)] bool Enabled,[property:Key(14)] int Version,
    [property:Key(15)] double[]? PrimaryAxis=null,[property:Key(16)] double[]? SecondaryAxis=null,
    [property:Key(17)] double TargetAngleRad=0,
    [property:Key(18)] PackAssemblyDatum? PrimaryDatum=null,
    [property:Key(19)] PackAssemblyDatum? SecondaryDatum=null,
    [property:Key(20)] double OffsetMm=0,[property:Key(21)] int Alignment=0);

[MessagePackObject]
public sealed record PackAssemblyDatum(
    [property:Key(0)] Guid[] Slots,[property:Key(1)] Guid Definition,
    [property:Key(2)] Guid Body,[property:Key(3)] Guid? Feature,
    [property:Key(4)] Guid Revision,[property:Key(5)] string Asset,
    [property:Key(6)] string Fingerprint,[property:Key(7)] int Index,
    [property:Key(8)] int Geometry,[property:Key(9)] double[] Point,
    [property:Key(10)] double[] Axis,[property:Key(11)] double Radius,
    [property:Key(12)] int Version,[property:Key(13)] double HalfAngle=0,[property:Key(14)] double MinorRadius=0);

[MessagePackObject]
public sealed record PackStructure(
    [property: Key(0)] PackDefinition[] Definitions,
    [property: Key(1)] PackBody[] Bodies);

[MessagePackObject]
public sealed record PackFeatures(
    [property: Key(0)] PackFeature[] Features);

[MessagePackObject]
public sealed record PackPresentation(
    [property: Key(0)] PackLayer[] Layers,
    [property: Key(1)] PackMaterial[] Materials);

[MessagePackObject]
public sealed record PackDefinition(
    [property: Key(0)] Guid Id,
    [property: Key(1)] string Name,
    [property: Key(2)] bool Assembly,
    [property: Key(3)] Guid[] Bodies,
    [property: Key(4)] Guid[] Features,
    [property: Key(5)] PackSlot[] Children);

[MessagePackObject]
public sealed record PackSlot(
    [property: Key(0)] Guid Id,
    [property: Key(1)] Guid DefinitionId,
    [property: Key(2)] string Name,
    [property: Key(3)] PackTransform Transform,
    [property: Key(4)] bool Visible,
    [property: Key(5)] PackAppearance? Appearance,
    [property: Key(6)] bool Suppressed = false);

[MessagePackObject]
public sealed record PackTransform(
    [property: Key(0)] double X,
    [property: Key(1)] double Y,
    [property: Key(2)] double Z,
    [property: Key(3)] double Qx,
    [property: Key(4)] double Qy,
    [property: Key(5)] double Qz,
    [property: Key(6)] double Qw);

[MessagePackObject]
public sealed record PackGeometry(
    [property: Key(0)] string Hash,
    [property: Key(1)] Guid Revision,
    [property: Key(2)] int Kind,
    [property: Key(3)] double[] Min,
    [property: Key(4)] double[] Max,
    [property: Key(5)] double Volume,
    [property: Key(6)] string? ContextHash,
    [property: Key(7)] string? Entry,
    [property: Key(8)] PackSerializedGeometryReferences? SerializedReferences=null,
    [property: Key(9)] PackPresentationBounds? PresentationBounds=null);

[MessagePackObject]
public sealed record PackPresentationBounds([property:Key(0)] double[]? Min,
    [property:Key(1)] double[]? Max,[property:Key(2)] bool HasUnboundedExtents);

[MessagePackObject]
public sealed record PackSerializedGeometryReferences([property:Key(0)] string TableHash,[property:Key(1)] int SchemaVersion);

[MessagePackObject]
public sealed record PackAppearance(
    [property: Key(0)] uint Argb,
    [property: Key(1)] bool ByLayer,
    [property: Key(2)] bool PreserveSourceStyles = false);

[MessagePackObject]
public sealed record PackBody(
    [property: Key(0)] Guid Id,
    [property: Key(1)] Guid Part,
    [property: Key(2)] string Name,
    [property: Key(3)] PackGeometry Geometry,
    [property: Key(4)] Guid? Producer,
    [property: Key(5)] Guid Layer,
    [property: Key(6)] PackAppearance Appearance,
    [property: Key(7)] bool Visible,
    [property: Key(8)] Guid? Material);

[MessagePackObject]
public sealed record PackFeature(
    [property: Key(0)] Guid Id,
    [property: Key(1)] Guid Part,
    [property: Key(2)] string Name,
    [property: Key(3)] PackRecipe Recipe,
    [property: Key(4)] Guid[] Inputs,
    [property: Key(5)] Guid Output,
    [property: Key(6)] PackGeometry Result,
    [property: Key(7)] int Version,
    [property: Key(8)] PackOutputMetadata? OutputMetadata=null);

[MessagePackObject]
public sealed record PackOutputMetadata(
    [property: Key(0)] string Name,
    [property: Key(1)] Guid Layer,
    [property: Key(2)] PackAppearance Appearance,
    [property: Key(3)] bool Visible,
    [property: Key(4)] Guid? Material);

[MessagePackObject]
public sealed record PackRecipe(
    [property: Key(0)] string Kind,
    [property: Key(1)] double[] Numbers,
    [property: Key(2)] PackTransform? Placement,
    [property: Key(3)] PackGeometry[] Sources,
    [property: Key(4)] double[][] Profile,
    [property: Key(5)] int Operation,
    [property: Key(6)] PackCircularHole[]? Holes=null,
    [property: Key(7)] PackPolygonHole[]? PolygonHoles=null,
    [property: Key(8)] PackMixedCurve[]? MixedCurves=null,
    [property: Key(9)] PackMixedCurve[][]? MixedHoles=null,
    [property: Key(10)] PackIsland[]? Islands=null,
    [property: Key(11)] double[][]? SplineControls=null,
    [property: Key(12)] double[][][]? SplineHoles=null,
    [property: Key(13)] PackRepetition? Repetition=null,
    [property: Key(14)] PackHole? Hole=null,
    [property: Key(15)] PackExtrusion? Extrusion=null,
    [property: Key(16)] PackGuidedAuthoring? Guided=null,[property: Key(17)] PackFaceFeature? FaceFeature=null,
    [property: Key(18)] PackRevolveAxis? RevolveAxis=null,[property:Key(19)] PackHolePattern? HolePattern=null,
    [property:Key(20)] PackExtrusionPattern? ExtrusionPattern=null,
    [property:Key(21)] PackSplineKnots? SplineKnots=null,[property:Key(22)] PackSplineKnots?[]? SplineHoleKnots=null,
    [property:Key(23)] PackContourLocal? ContourLocal=null,[property:Key(24)] PackFaceEdit? FaceEdit=null,
    [property:Key(25)] PackSketchPathReference? PathSource=null,
    [property:Key(26)] PackFeaturePattern? FeaturePattern=null,
    // 2026-12-09: a thread feature (kind "thread", docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2).
    [property:Key(27)] PackMetricThread? ThreadFeature=null,
    [property:Key(30)] PackPartBasics? PartBasics=null,
    // 2026-12-10: an edge flange (kind "sheet-metal-edge-flange", step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5); key 31 stays free.
    [property:Key(32)] PackSheetMetalEdgeFlange? EdgeFlange=null,
    // 2026-12-10: a sketched bend (kind "sheet-metal-sketched-bend", docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 4).
    [property:Key(33)] PackSheetMetalSketchedBend? SketchedBend=null,
    // 2026-12-10: a solid converted to sheet metal (kind "sheet-metal-conversion", docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 4).
    [property:Key(34)] PackSheetMetalConversion? SheetMetalConversion=null,
    // 2026-12-10: a forming tool (kind "sheet-metal-form", docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 4).
    [property:Key(35)] PackSheetMetalForm? SheetMetalForm=null);

[MessagePackObject]
public sealed record PackExtrusionPattern([property:Key(0)] Guid Seed,[property:Key(1)] PackRepetition Layout,
    [property:Key(2)] PackRecipe Template);

[MessagePackObject]
public sealed record PackHolePattern([property:Key(0)] Guid Seed,[property:Key(1)] PackRepetition Layout,
    [property:Key(2)] PackHole Hole,[property:Key(3)] PackTransform HoleFrame);

[MessagePackObject]
public sealed record PackRevolveAxis([property:Key(0)] double[] Point,[property:Key(1)] double[] Direction,
    [property:Key(2)] Guid? Datum,[property:Key(3)] Guid? DatumRevision);

[MessagePackObject]
public sealed record PackGuidedAuthoring([property:Key(0)] PackSweep? Sweep=null,[property:Key(1)] PackLoft? Loft=null);
[MessagePackObject]
public sealed record PackSweep([property:Key(0)] PackRecipe Section,[property:Key(1)] PackTransform Frame,
    [property:Key(2)] PackMixedCurve[] Path,[property:Key(3)] PackTransform PathFrame,
    [property:Key(4)] int Output,[property:Key(5)] int Corner,
    [property:Key(6)] PackSketchProfileReference? SectionSource=null,[property:Key(7)] PackSketchPathReference? PathSource=null,
    [property:Key(8)] PackSweepOptions? Options=null);
[MessagePackObject]
public sealed record PackSweepOptions([property:Key(0)] int Orientation,[property:Key(1)] double EndScale,[property:Key(2)] double TwistAngle,
    [property:Key(3)] PackMixedCurve[]? Guide,[property:Key(4)] PackTransform? GuideFrame,[property:Key(5)] PackSketchPathReference? GuideSource,
    [property:Key(6)] bool GuideScales,[property:Key(7)] PackSweepStation[] Stations,[property:Key(8)] PackSweepSupport? Support=null);
[MessagePackObject]
public sealed record PackSweepSupport([property:Key(0)] int Kind,[property:Key(1)] PackTransform Frame,[property:Key(2)] double Radius,[property:Key(3)] double HalfAngle,[property:Key(4)] PackSupportSurface? Surface=null);
[MessagePackObject]
public sealed record PackSupportSurface([property:Key(0)] int UDegree,[property:Key(1)] int VDegree,[property:Key(2)] double[] UKnots,[property:Key(3)] int[] UMultiplicities,
    [property:Key(4)] double[] VKnots,[property:Key(5)] int[] VMultiplicities,[property:Key(6)] int UCount,[property:Key(7)] double[] Poles,[property:Key(8)] double[]? Weights=null);
[MessagePackObject]
public sealed record PackSweepStation([property:Key(0)] int AfterEdge,[property:Key(1)] PackRecipe Section,[property:Key(2)] PackTransform Frame,[property:Key(3)] PackSketchProfileReference? Source=null);
[MessagePackObject]
public sealed record PackLoftOptions([property:Key(0)] double[]? Start,[property:Key(1)] double[]? End,[property:Key(2)] int Spacing,
    [property:Key(3)] double[]? StartTangent=null,[property:Key(4)] double[]? EndTangent=null,[property:Key(5)] int Continuity=0,[property:Key(6)] PackLoftGuide[]? Guides=null);
[MessagePackObject]
public sealed record PackLoftGuide([property:Key(0)] PackMixedCurve[] Curves,[property:Key(1)] PackTransform Frame,[property:Key(2)] PackSketchPathReference? Source=null);
[MessagePackObject]
public sealed record PackLoft([property:Key(0)] PackTransform[] Stations,[property:Key(1)] PackLoftChannel[] Channels,
    [property:Key(2)] int Output,[property:Key(3)] bool Ruled,[property:Key(4)] PackLoftOptions? Options=null);
[MessagePackObject]
public sealed record PackLoftChannel([property:Key(0)] Guid Id,[property:Key(1)] Guid? Parent,[property:Key(2)] PackRecipe[] Profiles,
    [property:Key(3)] PackSketchProfileReference?[]? Sources=null);
[MessagePackObject]
public sealed record PackSketchPathReference([property:Key(0)] Guid Sketch,[property:Key(1)] Guid Revision,[property:Key(2)] Guid[] Entities,[property:Key(3)] bool[] Reverse);

[MessagePackObject]
public sealed record PackExtrusion([property:Key(0)] int Side,[property:Key(1)] double Backward,
    [property:Key(2)] int Operation,[property:Key(3)] int Termination,[property:Key(4)] PackTransform? Plane,
    [property:Key(5)] Guid? Datum,[property:Key(6)] Guid? DatumRevision,[property:Key(7)] PackExactTopologySelection? Face,
    [property:Key(8)] PackExactTopologySelection? Support=null,[property:Key(9)] int? SurfaceBranch=null,
    [property:Key(10)] PackFiniteSurfaceReference? From=null,
    [property:Key(11)] int? BackwardTermination=null,[property:Key(12)] PackTransform? BackwardLimit=null);

[MessagePackObject]
public sealed record PackFiniteSurfaceReference([property:Key(0)] PackExactTopologySelection Face,
    [property:Key(1)] int Branch,[property:Key(2)] int SchemaVersion=1);

[MessagePackObject]
public sealed record PackHole([property:Key(0)] double U,[property:Key(1)] double V,[property:Key(2)] double Diameter,
    [property:Key(3)] bool Through,[property:Key(4)] double Depth,[property:Key(5)] int Head,
    [property:Key(6)] double HeadDiameter,[property:Key(7)] double HeadDepth,[property:Key(8)] double HeadAngle,
    [property:Key(9)] int? NominalMm,[property:Key(10)] int? Fit,[property:Key(11)] string? Catalog,
    [property:Key(12)] Guid? Datum,[property:Key(13)] Guid? DatumRevision,[property:Key(14)] PackMetricThread? Thread=null,
    // 2026-12-09 (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2): the size of a newer clearance catalog (named by Catalog, NominalMm 0),
    // the fastener seat [catalog, fastener, size] and a slot.
    [property:Key(15)] string? ClearanceSize=null,[property:Key(16)] string[]? Seat=null,[property:Key(17)] double SlotLength=0,[property:Key(18)] double SlotAngle=0,
    [property:Key(19)] double[][]? AdditionalPositions=null);

[MessagePackObject]
public sealed record PackMetricThread([property:Key(0)] string Catalog,[property:Key(1)] int NominalMm,
    [property:Key(2)] double PitchMm,[property:Key(3)] int Hand,[property:Key(4)] bool Through,
    [property:Key(5)] double DepthMm,[property:Key(6)] int Representation,[property:Key(7)] string? Profile=null,
    // 2026-12-09: the size in a newer thread catalog (named by Catalog, NominalMm 0).
    [property:Key(8)] string? Size=null);

[MessagePackObject]
public sealed record PackRepetition([property:Key(0)] int Kind,[property:Key(1)] int Count,[property:Key(2)] double Step,
    [property:Key(3)] Guid[] CopyIds,[property:Key(4)] int Output,[property:Key(5)] bool IncludeSource,
    [property:Key(6)] bool FullCircle,[property:Key(7)] Guid? Datum,[property:Key(8)] Guid? DatumRevision,
    [property:Key(9)] int? StylePolicy=null);

[MessagePackObject]
public sealed record PackCircularHole([property:Key(0)] double X,[property:Key(1)] double Y,[property:Key(2)] double Radius);
[MessagePackObject]
public sealed record PackPolygonHole([property:Key(0)] double[][] Vertices);
[MessagePackObject]
public sealed record PackMixedCurve([property:Key(0)] double[] Start,[property:Key(1)] double[] End,
    [property:Key(2)] double[]? Middle,[property:Key(3)] double[]? BezierControl=null,
    [property:Key(4)] double[][]? SplineControls=null,[property:Key(5)] PackSplineKnots? SplineKnots=null,
    [property:Key(6)] PackEllipseGeometry? Ellipse=null,[property:Key(7)] PackFreeformGeometry? Freeform=null,
    [property:Key(8)] PackSketchCurveExpression? Expression=null);
[MessagePackObject]
public sealed record PackIsland([property:Key(0)] double[][] Points,[property:Key(1)] PackCircularHole? Circle=null,
    [property:Key(2)] PackMixedCurve[]? MixedCurves=null,
    [property:Key(3)] double[][]? SplineControls=null,
    [property:Key(4)] PackCircularHole[]? Holes=null,
    [property:Key(5)] PackPolygonHole[]? PolygonHoles=null,
    [property:Key(6)] PackMixedCurve[][]? MixedHoles=null,
    [property:Key(7)] double[][][]? SplineHoles=null,
    [property:Key(8)] PackIsland[]? Islands=null,[property:Key(9)] PackSplineKnots? SplineKnots=null,
    [property:Key(10)] PackSplineKnots?[]? SplineHoleKnots=null);

[MessagePackObject]
public sealed record PackSplineKnots([property:Key(0)] double[] Knots,[property:Key(1)] int[] Multiplicities);

[MessagePackObject]
public sealed record PackLayer(
    [property: Key(0)] Guid Id,
    [property: Key(1)] string Name,
    [property: Key(2)] uint Argb,
    [property: Key(3)] bool Visible,
    [property: Key(4)] bool Locked);

[MessagePackObject]
public sealed record PackMaterial(
    [property: Key(0)] Guid Id,
    [property: Key(1)] string Name,
    [property: Key(2)] double Density);
