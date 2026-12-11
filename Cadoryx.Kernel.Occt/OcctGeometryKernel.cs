using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot = Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.NativeOcct.Exchange;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.Kernel.Occt;

/// <summary>Serializes native modeling/exchange; no Viewer or UI object enters this queue.</summary>
public sealed partial class OcctGeometryKernel : IGeometryKernel, ITopologyResolver
{
    private static readonly SemaphoreSlim Queue=new(1,1);
    private readonly IMetricThreadExecutor? threadExecutor;
    private readonly INativeDrawingExecutor? drawingExecutor;
    public OcctGeometryKernel():this(null,null){}
    public OcctGeometryKernel(IMetricThreadExecutor? threadExecutor):this(threadExecutor,null){}
    public OcctGeometryKernel(IMetricThreadExecutor? threadExecutor,INativeDrawingExecutor? drawingExecutor)
        :this(threadExecutor,drawingExecutor,GuidedDocumentEvidencePolicy.LegacyMembers){}
    public OcctGeometryKernel(IMetricThreadExecutor? threadExecutor,INativeDrawingExecutor? drawingExecutor,
        GuidedDocumentEvidencePolicy guidedDocumentEvidence)
    {
        if(!Enum.IsDefined(guidedDocumentEvidence))throw new ArgumentOutOfRangeException(nameof(guidedDocumentEvidence));
        this.threadExecutor=threadExecutor;this.drawingExecutor=drawingExecutor;GuidedDocumentEvidence=guidedDocumentEvidence;
    }
    public GuidedDocumentEvidencePolicy GuidedDocumentEvidence {get;}
    /// <summary>One line of the import profile (CADORYX_IMPORT_PROFILE), written with these exact names in this order.</summary>
    internal sealed record ImportProfile(string path,bool quickHealing,double nativeReadMs,double contextSaveMs,double contextStageMs,double transferMs,
        double shapeStoreMs,double colorMs,int partCount,double topologyMs,double validityMs,double boundsMs,double volumeMs,double writeMs,double stageMs,
        double validateAndLeaseMs,DateTimeOffset utc);
    public string Version=>"OCCT.CSharp.Wrapper "+System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(OcctGeometryKernel).Assembly)
        .Single(a=>a.Key=="OcctWrapperPackageVersion").Value;
    public bool Supports(GeometryRecipe recipe)=>(recipe is not ExtrudeRecipe{Options:{} options}||SupportsFiniteSurfaceAuthor(options))&&
        recipe is SheetMetalFormRecipe or HelixRecipe or SpringRecipe or FaceFilletRecipe or FullRoundFilletRecipe or ThreadFeatureRecipe or SheetMetalSketchedBendRecipe or CurvePatternRecipe or RibRecipe or ScaleRecipe or SplitRecipe or SideDraftRecipe or ThinWallRecipe or ThickenRecipe or SurfaceEditRecipe or SheetMetalRecipe or SheetMetalEdgeFlangeRecipe or SheetMetalConversionRecipe or StructuralMemberRecipe or FilletWeldRecipe or Sketch3DRecipe or PipeRecipe or FaceOffsetRecipe or BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or ImportedRecipe or BooleanRecipe or TransformRecipe or RepetitionRecipe or HolePatternRecipe or ExtrusionPatternRecipe or FeaturePatternRecipe or HoleRecipe or ShellRecipe or DraftRecipe or SolidOffsetRecipe or ContourLocalRecipe or PlanarPushPullRecipe or DefeatureRecipe or ExtrudeRecipe or SweepRecipe or LoftRecipe or RevolveRecipe or LocalFeatureRecipe or HistoryFilletRecipe or HistoryChamferRecipe;
    private static async Task<T> Run<T>(Func<T> action,CancellationToken token)
    {
        await Queue.WaitAsync(token).ConfigureAwait(false);
        try{return await Task.Run(()=>{token.ThrowIfCancellationRequested();OCCT.OcctRuntime.Initialize();return action();},token).ConfigureAwait(false);}
        finally{Queue.Release();}
    }
    public Task<GeometryResult> EvaluateAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)
        =>EvaluateCore(recipe,assets,false,cancellationToken);
    public Task<GeometryResult> EvaluateForDocumentAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken cancellationToken=default)
        =>EvaluateCore(recipe,assets,true,cancellationToken);
    private Task<GeometryResult> EvaluateCore(GeometryRecipe recipe,IAssetStore assets,bool retainReferences,CancellationToken cancellationToken)
    {
        recipe.Validate();
        if(recipe is ExtrudeRecipe{Options:{} extrusionOptions})
        {
            if(extrusionOptions.FromSurface is not null)cancellationToken.ThrowIfCancellationRequested();
            RequireSupportedFiniteSurfaceAuthor(extrusionOptions);
        }
        // Dispatch out-of-process thread workers outside Queue so they neither block other OCCT calls nor deadlock on re-entry.
        if(threadExecutor is {} executor)
        {
            if(recipe is HoleRecipe {Thread.Representation:ThreadHoleRepresentation.Modeled} modeledHole)
                return executor.EvaluateAsync(modeledHole,assets,cancellationToken);
            if(recipe is HolePatternRecipe {Template.Thread.Representation:ThreadHoleRepresentation.Modeled} modeledHolePattern)
                return executor.EvaluateAsync(modeledHolePattern,assets,cancellationToken);
            if(recipe is ThreadFeatureRecipe {Thread.Representation:ThreadHoleRepresentation.Modeled} modeledThread)
                return executor.EvaluateAsync(modeledThread,assets,cancellationToken);
        }
        return Run(()=>
        {
            if(recipe is SweepRecipe or LoftRecipe)
                return retainReferences&&GuidedDocumentEvidence==GuidedDocumentEvidencePolicy.PreferCurrentOccurrences
                    ?EvaluateGuidedWithReport(recipe,assets,cancellationToken,false,preferOccurrences:true)
                    :EvaluateGuidedWithReport(recipe,assets,cancellationToken,retainReferences);
            if(recipe is RepetitionRecipe repetition)return EvaluateRepetition(repetition,assets,cancellationToken);
            if(recipe is ImportedRecipe {Source.Source:not null} imported)return EvaluateStyledImport(imported,assets,cancellationToken);
            if(recipe is HoleRecipe hole)return EvaluateHole(hole,assets,cancellationToken);
            if(recipe is ThreadFeatureRecipe threadFeature)return EvaluateThreadFeature(threadFeature,assets,cancellationToken);
            if(recipe is SheetMetalFormRecipe sheetMetalForm)return EvaluateSheetMetalForm(sheetMetalForm,assets,cancellationToken);
            if(recipe is HolePatternRecipe holePattern)return EvaluateHolePattern(holePattern,assets,cancellationToken);
            if(recipe is ExtrusionPatternRecipe extrusionPattern)return EvaluateExtrusionPattern(extrusionPattern,assets,cancellationToken);
            if(recipe is FeaturePatternRecipe featurePattern)return EvaluateFeaturePattern(featurePattern,assets,cancellationToken);
            if(recipe is ShellRecipe shell)return EvaluateShell(shell,assets,cancellationToken);
            if(recipe is DraftRecipe draft)return EvaluateDraft(draft,assets,cancellationToken);
            if(recipe is SolidOffsetRecipe offset)return EvaluateSolidOffset(offset,assets,cancellationToken);
            if(recipe is SurfaceEditRecipe surfaceEdit)return EvaluateSurfaceEdit(surfaceEdit,assets,cancellationToken);
            if(recipe is StructuralMemberRecipe member)return EvaluateStructuralMember(member,assets,cancellationToken);
            if(recipe is FilletWeldRecipe weld)return EvaluateFilletWeld(weld,assets,cancellationToken);
            if(recipe is Sketch3DRecipe sketch3D)return EvaluateSketch3D(sketch3D,assets,cancellationToken);
            if(recipe is PipeRecipe pipe)return EvaluatePipe(pipe,assets,cancellationToken);
            if(recipe is HelixRecipe helix)return EvaluateHelix(helix,assets,cancellationToken);
            if(recipe is SpringRecipe spring)return EvaluateSpring(spring,assets,cancellationToken);
            if(recipe is FaceFilletRecipe faceFillet)return EvaluateFaceFillet(faceFillet,assets,cancellationToken);
            if(recipe is FullRoundFilletRecipe fullRound)return EvaluateFullRound(fullRound,assets,cancellationToken);
            if(recipe is SheetMetalRecipe sheetMetal)return EvaluateSheetMetal(sheetMetal,assets,cancellationToken);
            if(recipe is SheetMetalConversionRecipe conversion)return EvaluateSheetMetalConversion(conversion,assets,cancellationToken);
            if(recipe is SheetMetalSketchedBendRecipe sketchedBend)return EvaluateSheetMetalSketchedBend(sketchedBend,assets,cancellationToken);
            if(recipe is SheetMetalEdgeFlangeRecipe edgeFlange)return EvaluateSheetMetalEdgeFlange(edgeFlange,assets,cancellationToken);
            if(recipe is ContourLocalRecipe contour)return EvaluateContourLocal(contour,assets,cancellationToken);
            if(recipe is PlanarPushPullRecipe pushPull)return EvaluatePlanarPushPull(pushPull,assets,cancellationToken);
            if(recipe is DefeatureRecipe defeature)return EvaluateDefeature(defeature,assets,cancellationToken);
            if(recipe is ScaleRecipe scale&&EvaluateScale(scale,assets,cancellationToken) is {} scaled)return scaled;
            if(recipe is TransformRecipe move&&EvaluateMove(move,assets,cancellationToken) is {} moved)return moved;
            if(recipe is ThinWallRecipe thinWall&&EvaluateThinWall(thinWall,assets,cancellationToken) is {} thinned)return thinned;
            if(recipe is SideDraftRecipe sideDraft&&EvaluateSideDraft(sideDraft,assets,cancellationToken) is {} drafted)return drafted;
            if(recipe is RibRecipe rib&&EvaluateRib(rib,assets,cancellationToken) is {} ribbed)return ribbed;
            if(recipe is CurvePatternRecipe curvePattern&&EvaluateCurvePattern(curvePattern,assets,cancellationToken) is {} patterned)return patterned;
            if(recipe is ThickenRecipe thicken&&EvaluateThicken(thicken,assets,cancellationToken) is {} thickened)return thickened;
            if(recipe is SplitRecipe split&&EvaluateSplit(split,assets,cancellationToken) is {} cut)return cut;
            if(recipe is FaceOffsetRecipe faceOffset)return EvaluateFaceOffset(faceOffset,assets,cancellationToken);
            if(recipe is ExtrudeRecipe {Options:not null} extrusion)return EvaluateExtrusion(extrusion,assets,cancellationToken);
            if(recipe is LocalFeatureRecipe local)
            {
                return EvaluateLocal(local,assets,cancellationToken);
            }
            if(recipe is HistoryFilletRecipe bound)
            {
                return EvaluateHistoryFillet(bound,assets,cancellationToken);
            }
            if(recipe is HistoryChamferRecipe chamfer)
            {
                return EvaluateHistoryChamfer(chamfer,assets,cancellationToken);
            }
            if(recipe is BooleanRecipe boolean)
            {
                if(boolean.Inputs.Length<=256&&boolean.Inputs.All(i=>i.Kind!=BodyKind.Empty))
                    return EvaluateBoolean(boolean,assets,cancellationToken);
                var shapes=new List<Shape>();
                try
                {
                    foreach(var input in boolean.Inputs)shapes.Add(OcctGeometryBridge.ReadShape(input,assets));
                    using var operation=NativeFeatureModeling.Boolean((FeatureBooleanOperation)boolean.Operation,[shapes[0]],shapes.Skip(1).ToArray(),
                        new FeatureModelingOptions{NonDestructive=true,RunParallel=false});
                    cancellationToken.ThrowIfCancellationRequested();
                    return OcctGeometryBridge.StoreShape(operation.RequireShape(),assets);
                }
                finally{foreach(var shape in shapes)shape?.Dispose();}
            }
            if(recipe is RevolveRecipe {Operation:not ExtrusionOperation.NewBody} joined)return EvaluateJoinedRevolve(joined,assets,cancellationToken);
            using var result=Create(recipe,assets,cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if(recipe is RevolveRecipe&&(!result.GetValidationReport(geometryChecks:true,exact:true).IsValid||
                !result.GetSelfInterferenceReport().IsClear))
                throw CadMessage.Failure("Kernel.RevolutionInvalidGeometry","Revolution produced invalid or self-interfering exact geometry.");
            bool adaptiveVolume=recipe switch
            {
                ExtrudeRecipe prism=>prism.Profile.RequiresExactRegionInspection,
                RevolveRecipe revolution=>revolution.Profile.RequiresExactRegionInspection,
                _=>false
            };
            var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:adaptiveVolume);
            if(recipe is RevolveRecipe&&stored.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound))
            {
                stored?.Dispose();throw CadMessage.Failure("Kernel.RevolutionMustMakeSolids","Revolution must produce valid solid material regions.");
            }
            return stored;
        },cancellationToken);
    }
    private static Shape Create(GeometryRecipe recipe,IAssetStore assets,CancellationToken token=default,bool canonicalExpressions=false)
    {
        static Shape Place(Shape source,RigidTransform3d placement)
        {
            using(source)using(var transform=OcctGeometryBridge.ToNative(placement))return source.Transformed(transform);
        }
        switch(recipe)
        {
            case BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe:
                return Place(OcctPrimitiveShapes.Create(recipe),PrimitiveRecipes.Placement(recipe));
            case ImportedRecipe i:return OcctGeometryBridge.ReadShape(i.Source,assets);
            case TransformRecipe t:return Place(OcctGeometryBridge.ReadShape(t.Source,assets),t.Transform);
            case ScaleRecipe scale:return OcctBodyEdits.Scale(OcctGeometryBridge.ReadShape(scale.Source,assets),scale.Factor,scale.Center);
            case SplitRecipe split:return OcctBodyEdits.Split(OcctGeometryBridge.ReadShape(split.Source,assets),split.Plane,split.KeepPositive);
            case SideDraftRecipe {Steps.IsEmpty:false} stepped:return OcctWallEdits.SteppedDraft(OcctGeometryBridge.ReadShape(stepped.Source,assets),stepped,token);
            case SideDraftRecipe draft:return OcctWallEdits.SideDraft(OcctGeometryBridge.ReadShape(draft.Source,assets),draft.NeutralPlane,draft.AngleRadians);
            case ThinWallRecipe thin:return OcctWallEdits.ThinWall(OcctGeometryBridge.ReadShape(thin.Source,assets),thin.Plane,thin.Thickness);
            case ThickenRecipe thicken:return OcctWallEdits.Thicken(OcctGeometryBridge.ReadShape(thicken.Source,assets),thicken.Thickness);
            case CurvePatternRecipe curvePattern:return BuildCurvePattern(curvePattern,OcctGeometryBridge.ReadShape(curvePattern.Source,assets),token);
            case RibRecipe rib:return BuildRib(rib,OcctGeometryBridge.ReadShape(rib.Source,assets),token);
            case SweepRecipe sweep:return BuildSweep(sweep,token);
            case LoftRecipe loft:return BuildLoft(loft,token);
            case ExtrudeRecipe e:
                if(e.Profile.RequiresExactRegionInspection)
                    ValidatePlanarRegion(OuterBoundary(e.Profile),HoleBoundaries(e.Profile).ToArray(),
                        e.Profile.Islands.Select(i=>OuterBoundary(i.Profile)).ToArray(),token);
                using(var face=OcctSketchProfileGeometry.CreateFace(e.Profile,false,canonicalExpressions))using(var direction=new global::OCCT.gp_Vec(0,0,e.Distance))
                {
                    Shape current=face.Extrude(direction);
                    bool currentOwnedByPieces=false;
                    try
                    {
                        foreach(var hole in e.Profile.Holes.IsDefault?ImmutableArray<CircularSketchRegion>.Empty:e.Profile.Holes)
                        {
                            double margin=Math.Max(1e-5,Math.Min(1,e.Distance*.1));
                            using var holeCenter=new global::OCCT.gp_Pnt(hole.Center.X,hole.Center.Y,-margin);
                            using var holeNormal=new global::OCCT.gp_Dir(0,0,1);
                            using var holeAxis=new global::OCCT.gp_Ax2(holeCenter,holeNormal);
                            using var holeCurve=new global::OCCT.gp_Circ(holeAxis,hole.Radius);
                            using var holeEdgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(holeCurve);
                            using var edge=holeEdgeMaker.Edge();
                            using var holeWireMaker=new global::OCCT.BRepBuilderAPI_MakeWire(edge);
                            using var wire=holeWireMaker.Wire();
                            using var holeFaceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                            using var holeFace=holeFaceMaker.Face();
                            using var holeDirection=new global::OCCT.gp_Vec(0,0,e.Distance+2*margin);
                            using var cutter=holeFace.Extrude(holeDirection);
                            var next=current.Cut(cutter);current?.Dispose();current=next;
                        }
                        foreach(var hole in e.Profile.PolygonHoles)
                        {
                            double margin=Math.Max(1e-5,Math.Min(1,e.Distance*.1));
                            using var holeWireMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                            foreach(var point in hole)
                            {
                                using var nativePoint=new global::OCCT.gp_Pnt(point.X,point.Y,-margin);
                                holeWireMaker.Add(nativePoint);
                            }
                            holeWireMaker.Close();using var wire=holeWireMaker.Wire();
                            using var holeFaceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                            using var holeFace=holeFaceMaker.Face();
                            using var holeDirection=new global::OCCT.gp_Vec(0,0,e.Distance+2*margin);
                            using var cutter=holeFace.Extrude(holeDirection);
                            var next=current.Cut(cutter);current?.Dispose();current=next;
                        }
                        foreach(var hole in e.Profile.MixedHoles)
                        {
                            double margin=Math.Max(1e-5,Math.Min(1,e.Distance*.1));
                            using var holeFace=Place(OcctSketchProfileGeometry.CreateFace(new SketchProfile([]){BoundaryCurves=hole},false,canonicalExpressions),
                                RigidTransform3d.Translate(0,0,-margin));
                            using var holeDirection=new global::OCCT.gp_Vec(0,0,e.Distance+2*margin);
                            using var cutter=holeFace.Extrude(holeDirection);
                            var next=current.Cut(cutter);current?.Dispose();current=next;
                        }
                        foreach(var hole in e.Profile.SplineHoles)
                        {
                            double margin=Math.Max(1e-5,Math.Min(1,e.Distance*.1));
                            using var holeFace=Place(OcctSketchProfileGeometry.CreateFace(new SketchProfile([]){Spline=hole},false),
                                RigidTransform3d.Translate(0,0,-margin));
                            using var holeDirection=new global::OCCT.gp_Vec(0,0,e.Distance+2*margin);
                            using var cutter=holeFace.Extrude(holeDirection);
                            var next=current.Cut(cutter);current?.Dispose();current=next;
                        }
                        if(e.Profile.Islands.IsEmpty){currentOwnedByPieces=true;return Place(current,e.Placement);}
                        var pieces=new List<Shape>{current};
                        currentOwnedByPieces=true;
                        try
                        {
                            foreach(var island in e.Profile.Islands)
                            {
                                pieces.Add(Create(new ExtrudeRecipe(island.Profile,e.Distance,RigidTransform3d.Identity),assets,token,canonicalExpressions));
                            }
                            IReadOnlyList<Shape> construction108_1Inputs=pieces;
                            ArgumentNullException.ThrowIfNull(construction108_1Inputs);
                            if(construction108_1Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
                            using var construction108_1Value=new global::OCCT.TopoDS_Compound();
                            using var construction108_1Builder=new global::OCCT.TopoDS_Builder();
                            construction108_1Builder.MakeCompound(construction108_1Value);
                            using var construction108_1Alias=new global::OCCT.TopoDS_Shape(construction108_1Value);
                            foreach(var construction108_1Child in construction108_1Inputs)
                            {
                                if(construction108_1Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                                construction108_1Builder.Add(construction108_1Alias,construction108_1Child);
                            }
                            using var compound=new global::OCCT.TopoDS_Shape(construction108_1Value);
                            construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
                            return Place(compound,e.Placement);
                        }
                        finally{foreach(var piece in pieces)piece?.Dispose();}
                    }
                    catch {if(!currentOwnedByPieces)current?.Dispose();throw;}
                }
            case RevolveRecipe r:
                return BuildRevolve(r,token,canonicalExpressions);
            default:throw new NotSupportedException("Unsupported geometry recipe.");
        }
    }
    public Task<LoadedDocument> ImportAsync(string path,IAssetStore assets,CancellationToken cancellationToken=default)=>Run(()=>
    {
        if(Path.GetExtension(path).Equals(".stl",StringComparison.OrdinalIgnoreCase))return ImportStl(path,assets,cancellationToken);
        // A STEP file is first read without the healing step that compares every edge of a wire with every other edge of it
        // (2026-12-04: 26 of the 37 s the transfer of a 14 MB board took). Every part is checked for validity below anyway; if
        // one is not valid, the file is read again with the step, as it always was, and that reading decides.
        if(Path.GetExtension(path).ToUpperInvariant() is ".STEP" or ".STP")
            try{return ImportExchange(path,assets,quickHealing:true,cancellationToken);}
            catch(FullHealingNeeded){Interlocked.Increment(ref fullHealingImports);}
        return ImportExchange(path,assets,quickHealing:false,cancellationToken);
    },cancellationToken);
    /// <summary>How many STEP imports were read a second time with the full healing because a part of the first reading was not valid.</summary>
    public static int FullHealingImports=>Volatile.Read(ref fullHealingImports);
    private static int fullHealingImports;
    private sealed class FullHealingNeeded:Exception;
    private static LoadedDocument ImportExchange(string path,IAssetStore assets,bool quickHealing,CancellationToken cancellationToken)
    {
        var clock=Stopwatch.StartNew();
        using var native=XdeDocument.ReadExchange(Path.GetFullPath(path),step:new XdeStepReadOptions(FixNonAdjacentIntersections:!quickHealing));
        double nativeReadMs=clock.Elapsed.TotalMilliseconds;clock.Restart();
        using var files=new KernelFiles();
        var contextPath=files.PathFor("import.xbf");native.Save(contextPath);
        double contextSaveMs=clock.Elapsed.TotalMilliseconds;clock.Restart();
        var leases=new List<IAssetLease>();var results=new List<GeometryResult>();
        try
        {
            var context=assets.Stage(KernelFiles.Read(contextPath));leases.Add(context);
            double contextStageMs=clock.Elapsed.TotalMilliseconds;clock.Restart();
            double shapeStoreMs=0,colorMs=0;int partCount=0;
            double topologyMs=0,validityMs=0,boundsMs=0,volumeMs=0,writeMs=0,stageMs=0;
            var doc=DocumentSnapshot.Create(Path.GetFileNameWithoutExtension(path));
            var definitions=doc.Definitions.ToBuilder();var bodies=doc.Bodies.ToBuilder();var features=doc.Features.ToBuilder();
            var materials=doc.Materials.ToBuilder();var materialIds=new Dictionary<(string,string,double),MaterialId>();
            MaterialId? ReadMaterial(XdeLabel label)
            {
                if(label.Material is not {} m||string.IsNullOrWhiteSpace(m.Name)||!double.IsFinite(m.Density)||m.Density<=0)return null;
                if(materialIds.TryGetValue((m.Name,m.Description,m.Density),out var known))return known;
                string name=m.Name.Trim(),unique=name;for(int n=2;materials.Values.Any(v=>string.Equals(v.Name,unique,StringComparison.OrdinalIgnoreCase));n++)unique=$"{name} {n}";
                var id=MaterialId.New();materials.Add(id,new CadMaterial(id,unique,m.Density/1e6){Engineering=MaterialEngineering.FromDescription(m.Description)});
                materialIds.Add((m.Name,m.Description,m.Density),id);return id;
            }
            var mapped=new Dictionary<string,DefinitionId>(StringComparer.Ordinal);var active=new HashSet<string>();
            DefinitionId ReadDefinition(XdeLabel label,int depth)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if(depth>128||definitions.Count>100000)throw CadMessage.Failure("Kernel.ImportGraphExceedsLimits","Import graph exceeds limits.");
                if(active.Contains(label.Entry))throw CadMessage.Failure("Kernel.CyclicSourceAssembly","Cyclic source assembly.");
                if(mapped.TryGetValue(label.Entry,out var known))return known;
                var id=DefinitionId.New();mapped.Add(label.Entry,id);active.Add(label.Entry);
                string name=string.IsNullOrWhiteSpace(label.Name)?"Unnamed":label.Name;
                if(label.IsAssembly)
                {
                    var children=ImmutableArray.CreateBuilder<ComponentSlot>();
                    foreach(var component in label.GetComponents())
                    {
                        using var location=component.Location;using var transform=location.Transformation();
                        var child=ReadDefinition(component.ReferredShape,depth+1);
                        children.Add(new(ComponentSlotId.New(),child,string.IsNullOrWhiteSpace(component.Name)?definitions[child].Name:component.Name,
                            OcctGeometryBridge.FromNative(transform),true,component.Color is {} color?new CadAppearance(OcctGeometryBridge.ToArgb(color)):null));
                    }
                    definitions.Add(id,new AssemblyDefinition(id,name,children.ToImmutable()));
                }
                else
                {
                    using var original=label.Shape;using var identity=new global::OCCT.TopLoc_Location();using var local=original.Located(identity);
                    long shapeStart=Stopwatch.GetTimestamp();
                    GeometryResult stored;
                    try
                    {
                        stored=OcctGeometryBridge.StoreShape(local,assets,t=>
                        {topologyMs+=t.TopologyMs;validityMs+=t.ValidityMs;boundsMs+=t.BoundsMs;
                         volumeMs+=t.VolumeMs;writeMs+=t.WriteMs;stageMs+=t.StageMs;});
                    }
                    catch(CadValidationException error)
                    {
                        if(quickHealing)throw new FullHealingNeeded();
                        throw CadMessage.Failure("Kernel.ExchangePartInvalidBRep",$"Exchange part '{name}' ({label.Entry}) failed exact BRep validation: {error.Message}",name,label.Entry,error.Data[CadMessage.DataKey] as CadMessage??(object)error.Message);
                    }
                    results.Add(stored);
                    shapeStoreMs+=Stopwatch.GetElapsedTime(shapeStart).TotalMilliseconds;partCount++;
                    var geometry=stored.Geometry with {Source=new(context.Id,label.Entry,AssetFormatPolicy.CurrentXde)};
                    var bodyId=BodyId.New();var featureId=FeatureId.New();
                    long colorStart=Stopwatch.GetTimestamp();var color=OverallColor(label);
                    colorMs+=Stopwatch.GetElapsedTime(colorStart).TotalMilliseconds;
                    var body=new CadBody(bodyId,id,name,geometry,featureId,doc.Layers.Keys.First(),new(color is {} c?OcctGeometryBridge.ToArgb(c):0xFF86ACC5,PreserveSourceStyles:true),MaterialId:ReadMaterial(label));
                    bodies.Add(bodyId,body);
                    features.Add(featureId,new(featureId,id,"Import",new ImportedRecipe(geometry),[],bodyId,geometry));
                    definitions.Add(id,new PartDefinition(id,name,[bodyId],[featureId]));
                }
                active.Remove(label.Entry);return id;
            }
            var roots=ImmutableArray.CreateBuilder<ComponentSlot>();
            foreach(var label in native.GetFreeShapes())
            {
                var id=ReadDefinition(label,0);using var location=label.Location;using var transform=location.Transformation();
                roots.Add(new(ComponentSlotId.New(),id,definitions[id].Name,OcctGeometryBridge.FromNative(transform)));
            }
            if(roots.Count==0)throw CadMessage.Failure("Kernel.ExchangeFileNoModel","The exchange file contains no transferable model.");
            var pmi=native.GetPmi();
            definitions[doc.RootAssemblyId]=new AssemblyDefinition(doc.RootAssemblyId,doc.Name,roots.ToImmutable());
            doc=doc with {Definitions=definitions.ToImmutable(),Bodies=bodies.ToImmutable(),Features=features.ToImmutable(),Materials=materials.ToImmutable()};
            double transferMs=clock.Elapsed.TotalMilliseconds;clock.Restart();
            doc.Validate();
            foreach(var id in doc.ReferencedAssets())leases.Add(assets.Acquire(id));
            double validateAndLeaseMs=clock.Elapsed.TotalMilliseconds;
            if(Environment.GetEnvironmentVariable("CADORYX_IMPORT_PROFILE") is {Length:>0} profilePath)
                try{File.AppendAllText(profilePath,JsonSerializer.Serialize(new ImportProfile(Path.GetFullPath(path),quickHealing,nativeReadMs,
                    contextSaveMs,contextStageMs,transferMs,shapeStoreMs,colorMs,partCount,
                    topologyMs,validityMs,boundsMs,volumeMs,writeMs,stageMs,
                    validateAndLeaseMs,DateTimeOffset.UtcNow),KernelOcctJson.Default.TypeInfo<ImportProfile>())+Environment.NewLine);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            var loaded=new LoadedDocument(doc,leases,[new("IMPORT.UNITS","OCCT exchange uses its transferred millimeter geometry; no second unit scale is applied."),
                new("IMPORT.METADATA","XDE source context is embedded for supported display styles. CAD business projection currently includes definitions, placements, names and overall colors."),..pmi.IsEmpty?[]:new[]{new CadDiagnostic("IMPORT.PMI",$"The file carries {pmi.Length} semantic PMI items; they stay with the imported model and are listed here, but are not placed on drawing sheets: "+string.Join("; ",pmi.Take(50)))}]);
            leases.Clear();return loaded;
        }
        finally{foreach(var result in results)result?.Dispose();foreach(var lease in leases)lease?.Dispose();}
    }
    private static XdeColor? OverallColor(XdeLabel label)
    {
        if((label.Color??label.VisualMaterial?.BaseColor) is {} direct)return direct;
        // IGES commonly attaches color to every face instead of the enclosing group.
        var styles=label.GetPresentationStyles();
        try
        {
            var colors=styles.Select(s=>s.EffectiveColor).Distinct().ToArray();
            return colors.Length==1?colors[0]:null;
        }
        finally{foreach(var style in styles)style?.Dispose();}
    }
    public Task ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CancellationToken cancellationToken=default)=>ExportAsync(snapshot,assets,path,new CadExportOptions(),cancellationToken);
    public Task<CadExportReport> ExportAsync(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken cancellationToken=default)=>Run(()=>
    {
        snapshot.Validate();options.Validate();string extension=Path.GetExtension(path).ToLowerInvariant();
        var suppressionBlocked=FeatureSuppression.Blocked(snapshot);
        if(snapshot.Features.Values.Any(f=>f.IsStale&&!suppressionBlocked.Contains(f.Id)))
            throw CadMessage.Failure("Kernel.ReselectStaleBindingsBeforeExport","Reselect stale feature bindings before export.");
        if(extension is not (".step" or ".stp" or ".iges" or ".igs" or ".stl" or ".obj" or ".3mf"))throw new CadMessage("Kernel.ExportFormatsSupported","Export supports STEP, IGES, STL, OBJ and 3MF.").On(new NotSupportedException("Export supports STEP, IGES, STL, OBJ and 3MF."));
        if(extension is ".obj" or ".3mf")return ExportMesh(snapshot,assets,path,options,cancellationToken);
        if(extension==".stl")return ExportStl(snapshot,assets,path,options,cancellationToken);
        using var native=XdeDocument.Create();using var sourceContexts=new ExportStyleContexts(assets);
        using var unstyled=XdeDocument.Create();using var unstyledTransaction=unstyled.BeginTransaction("Inspect body root locations");
        var labels=new Dictionary<DefinitionId,XdeLabel>();var expressionConversions=ImmutableArray.CreateBuilder<CadDiagnostic>();
        bool stepFile=extension is ".step" or ".stp";var bodyLabels=new Dictionary<BodyId,XdeLabel>();
        var pmiPlan=stepFile&&options.IncludePmi?ExchangePmi.Collect(snapshot):new([],[]);var pmiSkipped=ImmutableArray.CreateBuilder<string>();pmiSkipped.AddRange(pmiPlan.Skipped);ImmutableArray<XdePmi> pmiWritten=[];
        XdeLabel BodyLabel(CadBody body,string name)
        {
            var label=UnmarkedBodyLabel(body,name);bodyLabels[body.Id]=label;
            // STEP carries a name, a density and a text; the engineering values go into the text. XDE densities are g/cm3.
            if(stepFile&&body.MaterialId is {} id&&snapshot.Materials.TryGetValue(id,out var material))
                label.Material=new(material.Name,material.Engineering?.ToDescription()??"",material.DensityKgPerMm3*1e6,"density measure","POSITIVE_RATIO_MEASURE");
            return label;
        }
        XdeLabel UnmarkedBodyLabel(CadBody body,string name)
        {
            if(body.Appearance.PreserveSourceStyles&&!body.Appearance.ByLayer&&body.Geometry.Source is {} source)
            {
                var original=sourceContexts.Get(source).GetLabel(source.DefinitionEntry);
                using var location=original.Location;using var transform=location.Transformation();using var inverse=transform.Inverted();
                return native.CopyTransformedDefinition(original,inverse,name);
            }
            using var shape=ExchangeExpressionShape(snapshot,body,assets,expressionConversions,cancellationToken,exactOffsetStep:extension is ".step" or ".stp");
            // XCAF represents a located shape as a reference plus an unlocated
            // definition. Passing that reference as a reusable component can
            // export both the original placement and an unwanted origin copy.
            // Keep those temporary labels in a separate document, then bake the
            // exact root location through the existing transformation history.
            var temporary=unstyled.AddShape(shape,name);using var rootLocation=temporary.Location;XdeLabel label;
            if(!rootLocation.IsIdentity())
            {
                using var placement=rootLocation.Transformation();
                label=native.CopyTransformedDefinition(temporary.ReferredShape,placement,name);
            }
            else label=native.AddShape(shape,name);
            label.Color=OcctGeometryBridge.ToXdeColor(body.Appearance.ByLayer?snapshot.Layers[body.LayerId].Argb:body.Appearance.Argb);
            return label;
        }
        bool IncludeBody(BodyId id)
        {
            var b=snapshot.Bodies[id];return b.Geometry.Kind!=BodyKind.Empty&&(!options.VisibleOnly||(b.IsVisible&&snapshot.Layers[b.LayerId].IsVisible));
        }
        var included=new Dictionary<DefinitionId,bool>();
        bool IncludeDefinition(DefinitionId id)
        {
            if(included.TryGetValue(id,out bool cached))return cached;
            bool include=snapshot.Definitions[id] switch
            {
                PartDefinition part=>part.Bodies.Any(IncludeBody),
                AssemblyDefinition assembly=>assembly.Children.Any(s=>(!options.VisibleOnly||s.IsVisible)&&IncludeDefinition(s.DefinitionId)),
                _=>false
            };
            included[id]=include;return include;
        }
        if(!IncludeDefinition(snapshot.RootAssemblyId))throw CadMessage.Failure("Kernel.NoGeometryToExport","There is no geometry to export.");
        XdeLabel Define(DefinitionId id)
        {
            cancellationToken.ThrowIfCancellationRequested();if(labels.TryGetValue(id,out var existing))return existing;
            var definition=snapshot.Definitions[id];XdeLabel label;
            var bodyIds=definition is PartDefinition p?p.Bodies.Where(IncludeBody).ToArray():[];
            if(definition is PartDefinition && bodyIds.Length==1)
            {
                label=BodyLabel(snapshot.Bodies[bodyIds[0]],definition.Name);
            }
            else
            {
                label=native.AddAssembly(definition.Name);labels.Add(id,label);
                if(definition is AssemblyDefinition a)
                    foreach(var slot in a.Children)
                    {
                        if(options.VisibleOnly&&!slot.IsVisible||!IncludeDefinition(slot.DefinitionId))continue;
                        using var t=OcctGeometryBridge.ToNative(slot.LocalTransform);using var location=new global::OCCT.TopLoc_Location(t);
                        var occurrence=native.AddComponent(label,Define(slot.DefinitionId),location);occurrence.Name=slot.Name;
                        if(slot.AppearanceOverride is {} c)occurrence.Color=OcctGeometryBridge.ToXdeColor(c.Argb);
                    }
                else if(definition is PartDefinition part)
                    foreach(var bodyId in bodyIds)
                    {
                        var body=snapshot.Bodies[bodyId];var child=BodyLabel(body,body.Name);
                        using var identity=new global::OCCT.TopLoc_Location();native.AddComponent(label,child,identity);
                    }
                return label;
            }
            labels.Add(id,label);return label;
        }
        using(var transaction=native.BeginTransaction("Export Cadoryx assembly"))
        {
            Define(snapshot.RootAssemblyId);
            if(!pmiPlan.Items.IsEmpty)pmiWritten=ExchangePmi.Write(native,snapshot,assets,pmiPlan,bodyLabels,pmiSkipped);
            transaction.Commit();
        }
        unstyledTransaction.Commit();
        string fullPath=Path.GetFullPath(path);string? directory=Path.GetDirectoryName(fullPath);Directory.CreateDirectory(directory!);
        string temp=Path.Combine(directory!,"."+Guid.NewGuid().ToString("N")+Path.GetExtension(path));
        try
        {
            if(Path.GetExtension(path).ToLowerInvariant() is ".igs" or ".iges")native.WriteIges(temp);
            // Semantic PMI needs AP242; without any the usual AP214 is kept.
            else if(pmiWritten.IsEmpty)native.WriteStep(temp);else 
            {
                native.WriteStep(temp,new XdeStepWriteOptions(Schema:XdeStepSchema.Ap242));
                // What another reader would see must be what the drawings say.
                using var reread=XdeDocument.ReadStep(temp);var read=reread.GetPmi().Select(p=>p.ToString()).ToArray();var meant=pmiWritten.Select(p=>p.ToString()).Order(StringComparer.Ordinal).ToArray();
                if(!read.Order(StringComparer.Ordinal).SequenceEqual(meant))
                    throw CadMessage.Failure("Kernel.StepPmiReadBackMismatch","The STEP file does not read back with the PMI of the drawings (missing: "+string.Join("; ",meant.Except(read).Take(10))+"; extra: "+string.Join("; ",read.Except(meant).Take(10))+"). Export without PMI.",string.Join("; ",meant.Except(read).Take(10)),string.Join("; ",read.Except(meant).Take(10)));
            }
            cancellationToken.ThrowIfCancellationRequested();File.Move(temp,fullPath,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
        var diagnostics=ImmutableArray.CreateBuilder<CadDiagnostic>();
        diagnostics.AddRange(expressionConversions);
        if(!pmiWritten.IsEmpty||pmiSkipped.Count>0)
            diagnostics.Add(new("EXPORT.PMI",$"AP242 semantic PMI written: {pmiWritten.Length} (dimensions {pmiWritten.Count(p=>p.Kind is not (XdePmiKind.Datum or XdePmiKind.GeometricTolerance))}, tolerances {pmiWritten.Count(p=>p.Kind==XdePmiKind.GeometricTolerance)}, datums {pmiWritten.Count(p=>p.Kind==XdePmiKind.Datum)})."+
                (pmiSkipped.Count==0?"":" Not written: "+string.Join("; ",pmiSkipped.Take(50))+(pmiSkipped.Count>50?$"; and {pmiSkipped.Count-50} more":""))));
        diagnostics.Add(new("EXPORT.METADATA","Exports definitions, placements, names, overall colors and preserved source subshape colors through exact transformation history. Cadoryx feature history and unsupported source PMI are not transferred."));
        diagnostics.Add(new("EXPORT.PRESENTATION_LIMITS","Source layers, per-face visibility and physical/PBR materials require separate receiver verification. Preserved surface colors do not prove those attributes survived exchange."));
        if(HasThreadIntent(snapshot))diagnostics.Add(ThreadExchangeLoss());
        if(HasExpressionIntent(snapshot))diagnostics.Add(ExpressionExchangeLoss());
        bool iges=extension is ".igs" or ".iges";
        if(iges)diagnostics.Add(new("EXPORT.IGES_SURFACES","The current IGES writer transfers surfaces; a closed solid may reopen as faces without solid volume, and assembly sharing may be flattened. Use STEP or Cadoryx when those semantics must be retained."));
        return new CadExportReport(fullPath,iges?"IGES":"STEP",diagnostics.ToImmutable());
    },cancellationToken);
    private static CadExportReport ExportStl(DocumentSnapshot snapshot,IAssetStore assets,string path,CadExportOptions options,CancellationToken token)
    {
        var shapes=new List<Shape>();string full=Path.GetFullPath(path);string directory=Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);string temp=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".stl");
        try
        {
            foreach(var occurrence in snapshot.EnumerateOccurrences())
            {
                token.ThrowIfCancellationRequested();
                if(options.VisibleOnly&&!occurrence.IsVisible||snapshot.Definitions[occurrence.DefinitionId] is not PartDefinition part)continue;
                foreach(var bodyId in part.Bodies)
                {
                    var body=snapshot.Bodies[bodyId];
                    if(body.Geometry.Kind==BodyKind.Empty||options.VisibleOnly&&(!body.IsVisible||!snapshot.Layers[body.LayerId].IsVisible))continue;
                    using var local=OcctGeometryBridge.ReadShape(body.Geometry,assets);using var transform=OcctGeometryBridge.ToNative(occurrence.WorldTransform);
                    shapes.Add(local.Transformed(transform));
                }
            }
            if(shapes.Count==0)throw CadMessage.Failure("Kernel.NoGeometryToExport","There is no geometry to export.");
            IReadOnlyList<Shape> construction108_2Inputs=shapes;
            ArgumentNullException.ThrowIfNull(construction108_2Inputs);
            if(construction108_2Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
            using var construction108_2Value=new global::OCCT.TopoDS_Compound();
            using var construction108_2Builder=new global::OCCT.TopoDS_Builder();
            construction108_2Builder.MakeCompound(construction108_2Value);
            using var construction108_2Alias=new global::OCCT.TopoDS_Shape(construction108_2Value);
            foreach(var construction108_2Child in construction108_2Inputs)
            {
                if(construction108_2Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                construction108_2Builder.Add(construction108_2Alias,construction108_2Child);
            }
            using var compound=new global::OCCT.TopoDS_Shape(construction108_2Value);
            construction108_2Alias?.Dispose();construction108_2Value?.Dispose();construction108_2Builder?.Dispose();
            NativeShapeExchange.WriteStl(compound,temp,new StlWriteOptions(options.LinearDeflectionMm,options.AngularDeflectionRad,options.BinaryStl));
            token.ThrowIfCancellationRequested();File.Move(temp,full,true);
            var diagnostics=ImmutableArray.CreateBuilder<CadDiagnostic>();
            diagnostics.Add(new("EXPORT.STL_SEMANTICS","STL contains a triangulated surface in millimeter coordinates; it has no intrinsic units, assembly names, colors, constraints or feature history."));
            if(HasThreadIntent(snapshot))diagnostics.Add(ThreadExchangeLoss());
            if(HasExpressionIntent(snapshot))diagnostics.Add(ExpressionExchangeLoss());
            return new(full,"STL",diagnostics.ToImmutable());
        }
        finally{foreach(var shape in shapes)shape?.Dispose();if(File.Exists(temp))File.Delete(temp);}
    }
    private static bool HasThreadIntent(DocumentSnapshot document)=>document.Features.Values.Any(f=>
        f.Recipe is HoleRecipe {Thread:not null} or HolePatternRecipe {Template.Thread:not null});
    private static CadDiagnostic ThreadExchangeLoss()=>new("EXPORT.THREAD_INTENT",
        "Thread designation, pitch, hand, profile identity and effective depth are not written as author semantics in this exchange format. Symbolic authoring contains only pilot geometry; modeled authoring contains tooth geometry, triangulated for STL. Save Cadoryx to retain thread intent.");
}
