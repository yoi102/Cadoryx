using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Xde;

namespace Cadoryx.Rendering.Occt;

public sealed record LocalTopologyPick((BoxBoundary First,BoxBoundary? Second)? Box,ExactTopologySelection? Exact);
/// <summary>An exact face or edge picked in the view; the clicked point is given in the view's (world) coordinates and in the body's own.</summary>
public sealed record AssemblyDatumPick(OccurrencePath Path,BodyId Body,int FullTopologyIndex,
    string Fingerprint,TopologyKind Kind,Vector3d? WorldPoint=null,Vector3d? LocalPoint=null,bool Vertex=false);
public sealed record SceneSubmissionProfile(double ResourceMs,double DisplayMs,double TransformMs,double DisplayModeMs,double RedrawMs,double SourceMs=0);

/// <summary>UI-thread-owned OCCT scene adapter. Its source geometry is independent of worker inputs.</summary>
public sealed partial class OcctViewport : ICadViewport
{
    private readonly NativeViewer viewer;
    public CadCamera? LastKnownCamera {get;private set;}
    public bool HasObservedValidGraphicsContext {get;private set;}
    private readonly IAssetStore assets;
    private readonly Dictionary<(OccurrencePath,BodyId),Entry> entries=[];
    // A revision identifies a modeling result; identical BRep bytes in different parts can share one native shape.
    private readonly Dictionary<(AssetId Asset,XdeSourceRef? Source,AssetFormat? Format,SerializedGeometryReferences? Members,SerializedGeometryOccurrences? Occurrences),GeometryResource> geometry=[];
    private readonly Dictionary<(AssetId Asset,AssetFormat? Format),XdeContextResource> xdeContexts=[];
    private CadScene? progressiveScene;
    private int progressiveCount;
    private long progressiveResourceTicks,progressiveDisplayTicks,progressiveTransformTicks,progressiveModeTicks,progressiveRedrawTicks,progressiveSourceTicks;
    public SceneSubmissionProfile SubmissionProfile=>new(
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveResourceTicks).TotalMilliseconds,
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveDisplayTicks).TotalMilliseconds,
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveTransformTicks).TotalMilliseconds,
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveModeTicks).TotalMilliseconds,
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveRedrawTicks).TotalMilliseconds,
        System.Diagnostics.Stopwatch.GetElapsedTime(0,progressiveSourceTicks).TotalMilliseconds);
    private HashSet<(OccurrencePath,BodyId)> highlighted=[];
    private int pressedButtons;
    private int lastX,lastY;
    private int pressX,pressY;
    private bool selectionClick;
    private bool selectionDragAllowed;
    private bool cubeClick;
    private bool cubeHovered;
    private ViewerPresentation? preview;
    private Shape? previewShape;
    private ViewerPresentation? workGrid;
    private Shape? workGridShape;
    private bool gridVisible;
    private double gridSpacingMm=10;
    private double gridDisplaySpacingMm;
    private DocumentWorkPlaneSettings gridPlane=new();
    public double DisplayGridSpacingMm=>gridDisplaySpacingMm;
    private readonly List<(Shape Shape,ViewerColor Color)> originShapes=[];
    private readonly List<ViewerPresentation> originPresentations=[];
    private ViewerPresentation? constructionGhost;
    private Shape? constructionShape;
    private bool constructing;
    private CadDisplayMode mode;
    private bool disposed;
    private readonly List<ViewerClipPlane> clipPlanes=[];
    public int SectionPlaneCount=>clipPlanes.Count;
    public int VisibleBodyCount=>entries.Count;
    public int NativeGeometryCount=>geometry.Count;
    /// <summary>How many shapes this view meshed for display itself (2026-12-04): a body is meshed once, however often it is shown.</summary>
    public int TessellatedShapeCount=>viewer.TessellationCount;
    /// <summary>How many faces the first mesher left without a mesh and the standard one was asked for.</summary>
    public int RetriedFaceCount=>viewer.RetriedFaceCount;
    /// <summary>How many faces no mesher could mesh; they are not drawn.</summary>
    public int UnmeshedFaceCount=>viewer.UnmeshedFaceCount;
    /// <summary>How often what was under the pointer was lit up; it stays as it is while the hover highlight is off.</summary>
    public int HoverHighlightCount=>viewer.DetectedHighlightCount;
    public int NativeXdeContextCount=>xdeContexts.Count;
    public int NativeSourceCount=>geometry.Values.Count(resource=>resource.HasSharedSource);
    public void SetSection(SectionView section)=>SetSections([section],section,false);
    public void SetSections(IReadOnlyList<SectionView> sections,SectionView active,bool showPlanes)
    {
        if(sectionClipRecoveryRequired)
            throw CadMessage.Failure("Ui.SectionClippingNeedsRecovery","Section clipping state requires viewport recovery.");
        if(sections.Count>3||sections.Select(section=>section.Axis).Distinct().Count()!=sections.Count)
            throw CadMessage.Failure("Ui.OneSectionPlanePerAxis","Use at most one section plane per X/Y/Z axis.");
        active.Validate();
        double modelSize=SceneEnvelope.Measure(entries.Values.Select(entry=>entry.Item)) is {} extent?(extent.Max-extent.Min).Length:100;
        var desired=sections.SelectMany(section=>section.Planes().Select(plane=>
            (Equation:new ViewerPlaneEquation(plane.Normal.X,plane.Normal.Y,plane.Normal.Z,plane.D),Cap:SectionCapping(section,modelSize)))).ToArray();
        // Allocate application state before any native mutation; publishing it is one reference assignment.
        var nextCaps=desired.Select(value=>value.Cap).ToList();
        var nextVisibleSections=sections.ToArray();
        if(clipPlanes.Count!=appliedSectionCaps.Count)
            throw new InvalidOperationException("Section plane and application appearance state are inconsistent.");
        if(clipPlanes.Count==desired.Length)
        {
            var changes=clipPlanes.Select((plane,index)=>new SectionClipChange(new SectionClipTarget(plane),
                desired[index].Equation,appliedSectionCaps[index],desired[index].Cap)).ToArray();
            try
            {
                SectionClipTransaction.Apply(changes);
                appliedSectionCaps=nextCaps;
            }
            catch(Exception failure)
            {
                if(failure.Data["Cadoryx.SectionClipStateRequiresRecovery"] is true)sectionClipRecoveryRequired=true;
                PreserveGraphicsFailure(failure);Exception? retained=failure;
                RunCleanup(viewer.Redraw,ref retained);
                if(failure.Data.Contains(CleanupFailureDataKey))sectionClipRecoveryRequired=true;
                PreserveGraphicsFailure(failure);throw;
            }
        }
        else
        {
            // Prepare all managed containers before disabling or allocating native planes.
            var previous=clipPlanes.ToArray();
            var enabled=previous.Select(plane=>plane.IsOn()).ToArray();
            clipPlanes.EnsureCapacity(desired.Length);
            var staged=new List<ViewerClipPlane>(desired.Length);
            try
            {
                foreach(var plane in clipPlanes)if(plane.IsOn())plane.SetOn(false);
                foreach(var value in desired)
                {
                    var plane=viewer.CreateClipPlane(value.Equation);staged.Add(plane);
                    ApplyNativeSectionCapping(plane,value.Cap);
                }
            }
            catch(Exception failure)
            {
                PreserveGraphicsFailure(failure);Exception? retained=failure;
                foreach(var plane in staged)DisposeOwnedResource(plane,ref retained);
                for(int i=0;i<clipPlanes.Count;i++)
                {int index=i;RunCleanup(()=>clipPlanes[index].SetOn(enabled[index]),ref retained);}
                if(failure.Data.Contains(CleanupFailureDataKey))sectionClipRecoveryRequired=true;
                PreserveGraphicsFailure(failure);RunCleanup(viewer.Redraw,ref retained);
                if(failure.Data.Contains(CleanupFailureDataKey))sectionClipRecoveryRequired=true;
                PreserveGraphicsFailure(failure);throw;
            }
            clipPlanes.Clear();clipPlanes.AddRange(staged);
            appliedSectionCaps=nextCaps;
            Exception? cleanup=null;foreach(var plane in previous)DisposeOwnedResource(plane,ref cleanup);
            if(cleanup is not null){sectionClipRecoveryRequired=true;PreserveGraphicsFailure(cleanup);ThrowCleanupFailure(cleanup);}
        }
        try
        {
            currentSection=active;visibleSections=nextVisibleSections;showSectionPlanes=showPlanes;
            RebuildSectionOverlays();viewer.Redraw();
        }
        catch(Exception failure)
        {
            // Native clipping has committed. An overlay/redraw failure needs a fresh viewport;
            // it cannot be reported as a successful rollback of native or application state.
            sectionClipRecoveryRequired=true;PreserveGraphicsFailure(failure);throw;
        }
    }

    public CadCamera CaptureFocusTarget(Bounds3d bounds)=>SceneEnvelope.Fit(CaptureCamera(),bounds);
    // Compute the destination without presenting a fitted frame first (which would flash).
    public CadCamera CaptureFitTarget()=>SceneEnvelope.Measure(progressiveScene?.Items.AsEnumerable()??entries.Values.Select(e=>e.Item)) is {} bounds
        ? CaptureFocusTarget(bounds) : CaptureCamera();
    public ViewportCapabilities Capabilities {get;}=new(false,true,true);
    public event EventHandler<IReadOnlyList<SceneItem>>? SelectionChanged;
    public event EventHandler<AssemblyDatumPick>? AssemblyDatumSelected;
    public event EventHandler<string>? AssemblyDatumPickRejected;
    public event EventHandler<ViewerCubeOrientation>? ViewCubeOrientationRequested;
    public event EventHandler<ViewerCubeTurn>? ViewCubeTurnRequested;
    public event EventHandler<(BoxBoundary First,BoxBoundary? Second)?>? BoxSubshapeSelected;
    public event EventHandler<LocalTopologyPick>? LocalTopologySelected;
    public event EventHandler<(int X,int Y,bool Click)>? ConstructionPointer;
    /// <summary>The left button went down while constructing (the click itself follows on release).</summary>
    public event EventHandler<(int X,int Y)>? ConstructionPressed;
    public event EventHandler? NavigationStarted;
    public void SetConstructionMode(bool enabled){CancelSelectionRectangleGesture();constructing=enabled;if(!enabled)SetConstructionGhost(null);viewer.ClearSelection();}
    /// <summary>
    /// Where the pointer last was in the view, in pixels: at a click's release, the click's own place (2026-12-09: a component inserted by a
    /// click beside the model goes to the work plane under that click).
    /// </summary>
    public (int X,int Y) LastPointer=>(lastX,lastY);
    public bool TryWorkplanePoint(int x,int y,double spacing,bool snap,out Vector3d point) =>
        TryWorkplanePoint(x,y,spacing,snap,new DocumentWorkPlaneSettings(),out point);
    public bool TryWorkplanePoint(int x,int y,double spacing,bool snap,DocumentWorkPlaneSettings plane,out Vector3d point)
    {
        ArgumentNullException.ThrowIfNull(plane);plane.Validate();
        if(snap&&(!double.IsFinite(spacing)||spacing<=0))throw new ArgumentOutOfRangeException(nameof(spacing));
        var ray=viewer.GetPickRay(x,y);point=default;
        var normal=plane.Normal;
        var direction=new Vector3d(ray.Direction.X,ray.Direction.Y,ray.Direction.Z);
        var origin=new Vector3d(ray.Origin.X,ray.Origin.Y,ray.Origin.Z);
        double denominator=normal.Dot(direction);
        if(Math.Abs(denominator)<1e-8)return false;
        double t=normal.Dot(plane.Origin-origin)/denominator;
        if(!double.IsFinite(t)||t<0)return false;
        var local=plane.ToLocal(origin+direction*t);
        double u=local.X,v=local.Y;
        if(snap){u=Math.Round(u/spacing)*spacing;v=Math.Round(v/spacing)*spacing;}
        if(!double.IsFinite(u)||!double.IsFinite(v))return false;
        point=plane.ToWorld(u,v);return true;
    }
    public double PixelsPerMillimeter(Vector3d at)=>PixelsPerMillimeter(at,new DocumentWorkPlaneSettings());
    public double PixelsPerMillimeter(Vector3d at,DocumentWorkPlaneSettings plane)
    {
        var a=WorldToScreen(at);var u=plane.Rotation.Rotate(new Vector3d(10,0,0));var v=plane.Rotation.Rotate(new Vector3d(0,10,0));
        var x=WorldToScreen(at+u);var y=WorldToScreen(at+v);
        return Math.Max(0.01,Math.Max(Math.Sqrt(Math.Pow(x.X-a.X,2)+Math.Pow(x.Y-a.Y,2)),Math.Sqrt(Math.Pow(y.X-a.X,2)+Math.Pow(y.Y-a.Y,2)))/10);
    }
    public void SetBackgroundGradient(uint topArgb,uint bottomArgb)
    {
        if((topArgb&0xFF000000u)!=0xFF000000u)throw new ArgumentOutOfRangeException(nameof(topArgb));
        if((bottomArgb&0xFF000000u)!=0xFF000000u)throw new ArgumentOutOfRangeException(nameof(bottomArgb));
        backgroundTop=ToViewerColor(topArgb);backgroundBottom=ToViewerColor(bottomArgb);
        viewer.SetBackgroundGradient(backgroundTop,backgroundBottom);
        if(ground is not null)RebuildGround(); // The ground's colour follows the background.
        // The hidden line display paints the faces in the background's colour: they follow it.
        if(mode==CadDisplayMode.HiddenLine)
            foreach(var (key,e) in entries)ApplyDisplayAppearance(e.Presentation,e.Item,highlighted.Contains(key),mode);
        viewer.Redraw();
    }
    private static ViewerColor ToViewerColor(uint argb)=>new(
        ToLinear((byte)(argb>>16)),ToLinear((byte)(argb>>8)),ToLinear((byte)argb));
    private static double ToLinear(byte channel)
    {
        double srgb=channel/255.0;
        return srgb<=0.04045?srgb/12.92:Math.Pow((srgb+0.055)/1.055,2.4);
    }
    public void SetWorkGrid(bool visible,double spacing)=>SetWorkGrid(visible,spacing,new DocumentWorkPlaneSettings());
    public void SetWorkGrid(bool visible,double spacing,DocumentWorkPlaneSettings plane)
    {
        ArgumentNullException.ThrowIfNull(plane);plane.Validate();
        if(!double.IsFinite(spacing)||spacing<0.1||spacing>1000)throw new ArgumentOutOfRangeException(nameof(spacing));
        gridVisible=visible;gridSpacingMm=spacing;gridPlane=plane;
        RebuildWorkGrid();
    }
    private void RefreshWorkGridScale()
    {
        if(!gridVisible)return;
        double next=AdaptiveGridScale.Choose(gridSpacingMm,PixelsPerMillimeter(gridPlane.Origin,gridPlane));
        if(Math.Abs(next-gridDisplaySpacingMm)>gridDisplaySpacingMm*1e-9)RebuildWorkGrid();
    }
    private void RebuildWorkGrid()
    {
        workGrid?.Dispose();workGrid=null;workGridShape?.Dispose();workGridShape=null;
        gridDisplaySpacingMm=0;
        if(!gridVisible)return;
        double spacing=AdaptiveGridScale.Choose(gridSpacingMm,PixelsPerMillimeter(gridPlane.Origin,gridPlane));
        var lines=new List<Shape>();
        try
        {
            for(int i=-20;i<=20;i++)
            {
                double p=i*spacing,extent=20*spacing;
                var a=gridPlane.ToWorld(-extent,p);var b=gridPlane.ToWorld(extent,p);
                var c=gridPlane.ToWorld(p,-extent);var d=gridPlane.ToWorld(p,extent);
                using var firstMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(
                    new global::OCCT.gp_Pnt(a.X,a.Y,a.Z),new global::OCCT.gp_Pnt(b.X,b.Y,b.Z));
                lines.Add(firstMaker.Edge());
                using var secondMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(
                    new global::OCCT.gp_Pnt(c.X,c.Y,c.Z),new global::OCCT.gp_Pnt(d.X,d.Y,d.Z));
                lines.Add(secondMaker.Edge());
            }
            IReadOnlyList<Shape> construction108_1Inputs=lines;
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
            workGridShape=new global::OCCT.TopoDS_Shape(construction108_1Value);
            construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
            gridDisplaySpacingMm=spacing;
            ShowWorkGrid();
        }
        catch{workGrid?.Dispose();workGrid=null;workGridShape?.Dispose();workGridShape=null;throw;}
        finally{foreach(var line in lines)line?.Dispose();}
    }
    private void ShowWorkGrid()
    {
        if(workGridShape is null)return;
        workGrid=viewer.Display(workGridShape);
        workGrid.SetColor(new(0.22,0.31,0.40));workGrid.SetDisplayMode(ViewerDisplayMode.Wireframe);
        // Grid topology contains edges only, so face-only selection keeps it out of model picking.
        workGrid.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        viewer.Redraw();
    }
    public void SetOriginAxes(DocumentOriginSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);settings.Validate();
        ClearOriginAxes();
        if(!settings.Visible){viewer.Redraw();return;}
        double size=settings.SizeMm,wing=size*0.12;
        try
        {
            for(int axis=0;axis<3;axis++)
            {
                var edges=new List<Shape>();
                try
                {
                    Shape Edge(Vector3d a,Vector3d b)
                    {
                        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(
                            new global::OCCT.gp_Pnt(a.X,a.Y,a.Z),new global::OCCT.gp_Pnt(b.X,b.Y,b.Z));
                        return maker.Edge();
                    }
                    Vector3d Along(double value)=>axis switch
                    {
                        0=>new(value,0,0),1=>new(0,value,0),_=>new(0,0,value)
                    };
                    Vector3d Wing(double value)=>axis switch
                    {
                        0=>new(0,value,0),1=>new(0,0,value),_=>new(value,0,0)
                    };
                    if(settings.Style==DocumentOriginStyle.OriginMarker)
                        edges.Add(Edge(Along(-size/2),Along(size/2)));
                    else
                    {
                        edges.Add(Edge(Along(-size/2),Along(size)));
                        edges.Add(Edge(Along(size),Along(size-wing)+Wing(wing*0.55)));
                        edges.Add(Edge(Along(size),Along(size-wing)-Wing(wing*0.55)));
                    }
                    IReadOnlyList<Shape> construction108_2Inputs=edges;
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
                    var shape=new global::OCCT.TopoDS_Shape(construction108_2Value);
                    construction108_2Alias?.Dispose();construction108_2Value?.Dispose();construction108_2Builder?.Dispose();
                    var color=settings.Style switch
                    {
                        DocumentOriginStyle.ColorAxes=>axis switch
                        {
                            0=>ViewerColor.FromSrgb(0.95,0.33,0.36),
                            1=>ViewerColor.FromSrgb(0.20,0.75,0.45),
                            _=>ViewerColor.FromSrgb(0.25,0.52,0.98)
                        },
                        DocumentOriginStyle.SubtleAxes=>new ViewerColor(0.68,0.75,0.82),
                        _=>new ViewerColor(0.90,0.72,0.22)
                    };
                    originShapes.Add((shape,color));
                }
                finally{foreach(var edge in edges)edge?.Dispose();}
            }
            ShowOriginAxes();
        }
        catch{ClearOriginAxes();throw;}
    }
    private void ShowOriginAxes()
    {
        foreach(var (shape,color) in originShapes)
        {
            var presentation=viewer.Display(shape);
            originPresentations.Add(presentation);
            presentation.SetColor(color);presentation.SetDisplayMode(ViewerDisplayMode.Wireframe);
            // Axis shapes contain edges only; face selection excludes them from model picking.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        }
        viewer.Redraw();
    }
    private void ClearOriginAxes()
    {
        Exception? failure=null;
        foreach(var presentation in originPresentations)DisposeOwnedResource(presentation,ref failure);originPresentations.Clear();
        foreach(var (shape,_) in originShapes)DisposeOwnedResource(shape,ref failure);originShapes.Clear();
        ThrowCleanupFailure(failure);
    }
    /// <summary>The recipe of the construction ghost now shown, or null.</summary>
    public GeometryRecipe? ConstructionGhostRecipe {get;private set;}
    public void SetConstructionGhost(GeometryRecipe? recipe,RigidTransform3d? occurrence=null)
    {
        recipe?.Validate();ConstructionGhostRecipe=recipe;
        try
        {
            if(recipe is null)
            {
                CommitPreviewResources(ref constructionShape,ref constructionGhost,null,null,viewer.Redraw);
                return;
            }
            var placement=recipe switch
            {
                ExtrudeRecipe e=>e.Placement,RevolveRecipe r=>r.Placement,
                _ when PrimitiveRecipes.IsPrimitive(recipe)=>PrimitiveRecipes.Placement(recipe),
                _=>throw new NotSupportedException()
            };
            using var transform=OcctGeometryBridge.ToNative((occurrence??RigidTransform3d.Identity)*placement);
            var next=PreparePreviewResources<Shape,ViewerPresentation>(()=>
            {
                switch(recipe)
                {
                    case BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe:
                        return Cadoryx.Kernel.Occt.OcctPrimitiveShapes.Create(recipe);
                    case ExtrudeRecipe e:return CreateProfileGhost(e.Profile,e.Distance,null);
                    case RevolveRecipe r:return CreateProfileGhost(r.Profile,null,r.AngleRadians);
                    default:throw new NotSupportedException("Only viewport construction recipes are supported.");
                }
            },shape=>viewer.Display(shape),presentation=>
            {
                presentation.SetTransform(transform);presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
                presentation.SetColor(new(0.1,0.8,0.55));presentation.SetTransparency(0.65);
                presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
            },PreserveGraphicsFailure);
            CommitPreviewResources(ref constructionShape,ref constructionGhost,next.Shape,next.Presentation,viewer.Redraw);
        }
        catch(Exception failure){PreserveGraphicsFailure(failure);throw;}
    }
    private static Shape CreateProfileGhost(SketchProfile profile,double? distance,double? angle)
    {
        using var face=OcctSketchProfileGeometry.CreateFace(profile,angle is not null);
        if(distance is {} length)
        {
            using var direction=new global::OCCT.gp_Vec(0,0,length);
            return face.Extrude(direction);
        }
        using var axis=global::Cadoryx.NativeOcct.NativePlacement.Axis(0,0,0,0,0,1);
        return face.Revolve(axis,angle!.Value);
    }
    private BoxRecipe? selectionBox;
    private TopologyKind? selectionKind;
    private (DocumentId Document,FeatureId Feature)? exactSelectionSource;
    private TopologyKind? assemblyDatumSelection;
    /// <summary>A face pick that also takes the edges under the click (2026-12-09, A5: a hole's rim as well as its wall).</summary>
    private bool assemblyDatumEdgesToo;
    /// <summary>A pick that also takes the vertices under the click (2026-12-09: the references of a datum built from them).</summary>
    private bool assemblyDatumVerticesToo;
    /// <param name="kind">Face or Edge to pick that kind, null to end the pick.</param>
    /// <param name="edgesToo">With Face: an edge under the click is picked too (an edge wins near it, as OCCT ranks them).</param>
    /// <param name="verticesToo">With Face and edgesToo: a vertex under the click is picked too (the pick says so).</param>
    public void SetAssemblyDatumSelection(TopologyKind? kind,bool edgesToo=false,bool verticesToo=false)
    {
        CancelSelectionRectangleGesture();
        bool presentationChanged=exactSelectionSource is null&&(assemblyDatumSelection is null)!=(kind is null);
        assemblyDatumSelection=kind;assemblyDatumEdgesToo=edgesToo&&kind==TopologyKind.Face;assemblyDatumVerticesToo=verticesToo&&assemblyDatumEdgesToo;viewer.ClearSelection();
        if(presentationChanged)
        {
            var replacements=new Dictionary<(OccurrencePath,BodyId),Entry>();
            try
            {
                foreach(var (key,entry) in entries)
                    replacements.Add(key,entry with{Presentation=CreatePresentation(entry.Item,entry.Geometry,
                        highlighted.Contains(key))});
            }
            catch{foreach(var replacement in replacements.Values)replacement.Presentation.Dispose();throw;}
            foreach(var entry in entries.Values)entry.Presentation.Dispose();
            entries.Clear();foreach(var pair in replacements)entries.Add(pair.Key,pair.Value);
        }
        ApplySelectionKinds();
        viewer.ClearSelection();
        viewer.Redraw();
    }
    public void SetExactSelectionSource(DocumentId document,FeatureId feature)
    {
        CancelSelectionRectangleGesture();
        bool changed=exactSelectionSource is null&&assemblyDatumSelection is null;
        exactSelectionSource=(document,feature);if(changed)RefreshExactPresentations();
    }
    public void ClearExactSelectionSource()
    {
        CancelSelectionRectangleGesture();
        bool changed=exactSelectionSource is not null&&assemblyDatumSelection is null;
        exactSelectionSource=null;if(changed)RefreshExactPresentations();
    }
    private void RefreshExactPresentations()
    {
        var replacements=new Dictionary<(OccurrencePath,BodyId),Entry>();
        try
        {
            foreach(var (key,entry) in entries)replacements.Add(key,entry with{Presentation=CreatePresentation(entry.Item,entry.Geometry,highlighted.Contains(key))});
        }
        catch{foreach(var replacement in replacements.Values)replacement.Presentation.Dispose();throw;}
        foreach(var entry in entries.Values)entry.Presentation.Dispose();entries.Clear();foreach(var pair in replacements)entries.Add(pair.Key,pair.Value);
        viewer.ClearSelection();viewer.Redraw();
    }
    public void SetBoxSelection(BoxRecipe? box,TopologyKind? kind)
    {
        CancelSelectionRectangleGesture();
        selectionBox=box;selectionKind=kind;viewer.ClearSelection();
        // Thin curved edges need a usable screen-space target; exact BRep identity is still verified after picking.
        viewer.SetPixelTolerance(kind==TopologyKind.Edge?8:2);
        ApplySelectionKinds();
    }
    public void HighlightBoxSelection(TopologyReference? reference)=>HighlightBoxSelections(reference is null?[]:[reference]);
    public void HighlightBoxSelections(IEnumerable<TopologyReference> references)
    {
        var selected=references.ToArray();
        foreach(var entry in entries.Values)
        {
            entry.Presentation.ClearAllSubshapeOverrides();
            if(selected.Length==0||selectionBox is not {} box)continue;
            var displayShape=exactSelectionSource is not null||assemblyDatumSelection is not null?entry.Geometry.GetBindingShape():entry.Geometry.Shape;
            using var topology=displayShape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            foreach(var reference in selected)
            {
                var parts=reference.Kind==TopologyKind.Face?topology.Ancestors:topology.Items;
                var candidates=parts.Where(s=>BoxTopology.Matches(s,box,reference.Kind,reference.Boundary,reference.SecondBoundary)).ToArray();
                if(candidates.Length==1)
                {
                    entry.Presentation.SetSubshapeColor(candidates[0],new(1,0.65,0));
                    if(reference.Kind==TopologyKind.Edge)entry.Presentation.SetSubshapeWidth(candidates[0],4);
                }
            }
        }
        viewer.Redraw();
    }
    public void HighlightExactSelections(IEnumerable<ExactTopologySelection> selections)
    {
        foreach(var entry in entries.Values)
        {
            var chosen=selections.Where(s=>s.Revision==entry.Item.Geometry.Revision&&s.Asset==entry.Item.Geometry.AssetId).ToArray();
            if(exactSelectionSource is not null&&(selectionBox is null||chosen.Length>0))entry.Presentation.ClearAllSubshapeOverrides();
            if(chosen.Length==0)continue;
            var binding=entry.Geometry.GetBindingShape();
            using var map=TopologySnapshot.Create(binding);
            foreach(var exact in chosen)
            {
                if(entry.Geometry.BindingFingerprint!=exact.Fingerprint||exact.FullTopologyIndex>=map.Topology.Count||
                    exact.FullTopologyIndex>=entry.Geometry.BindingKinds.Length||entry.Geometry.BindingKinds[exact.FullTopologyIndex]!=map.Topology[exact.FullTopologyIndex].Kind)continue;
                var parts=binding.GetSubShapes(exact.Kind==HistoryShapeKind.Edge?global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE:global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
                try
                {
                    foreach(var part in parts.Where(part=>NativeTopologyEditing.FindTopologyIndex(binding,part)==exact.FullTopologyIndex))
                    {
                        entry.Presentation.SetSubshapeColor(part,new(1,0.65,0));
                        if(exact.Kind==HistoryShapeKind.Edge)entry.Presentation.SetSubshapeWidth(part,4);
                    }
                }
                finally{foreach(var part in parts)part?.Dispose();}
            }
        }
        viewer.Redraw();
    }
    public OcctViewport(nint windowHandle,IAssetStore assets)
    {
        this.assets=assets;viewer=NativeViewer.Create(windowHandle);
        try
        {
            SetBackgroundGradient(DocumentSettings.DefaultBackgroundTopArgb,DocumentSettings.DefaultBackgroundBottomArgb);
            viewer.SetProjection(ViewerProjection.Axonometric);
            viewer.ShowTrihedron(ViewerTrihedronPosition.LeftLower,new(0.9,0.9,0.9),0.08);
            viewer.Rendering.SetProfile(new ViewerRenderProfile{Shading=ViewerShading.Phong});
            ApplyLightRig();
        }
        catch{viewer?.Dispose();throw;}
    }
    public void SetScene(CadScene scene)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        CancelSelectionRectangleGesture();
        FinishOccurrenceHandle(false);
        // A body a committed drag moved goes back before the scene keeps its unchanged item; one the scene moved is replaced below.
        RestoreDraggedPoses();
        // The move gizmo is an object of its own: it stays while its part is in the new scene, and the caller places it
        // again. Taking it away here drew the new scene without it, and the gizmo blinked after every move (2026-12-02).
        // The scaling manipulator belongs to the part's presentation, which the new scene may replace, so it goes.
        bool keepGizmo=transformGizmo is not null&&occurrenceManipulator is null&&handleOccurrence is {} target&&
            scene.Items.Any(i=>occurrenceBodyOnly?i.Path.Equals(target)&&i.BodyId==occurrenceFocusBody:OccurrenceDrag.Contains(target,i.Path));
        if(keepGizmo)occurrenceGizmoPresentation=null;else ClearOccurrenceHandles(redraw:false);
        AbortProgressiveScene();
        var staged=new Dictionary<(OccurrencePath,BodyId),Entry>();
        var created=new List<ViewerPresentation>();
        var previousMaterialProfile=viewer.Rendering.GetProfile();
        try
        {
            // PBR must be active before native appearance creation. Keep a current
            // PBR pipeline until its old presentations have been removed.
            if(scene.Items.Any(item=>item.MaterialAppearance?.Shading==CadMaterialShading.Pbr))SetMaterialSceneProfile(scene);
            foreach(var item in scene.Items)
            {
                var key=(item.Path,item.BodyId);
                if(entries.TryGetValue(key,out var existing)&&existing.Item==item){staged.Add(key,existing);continue;}
                var resource=Resource(item.Geometry);
                var presentation=CreatePresentation(item,resource,highlighted.Contains(key));
                created.Add(presentation);staged.Add(key,new(item,presentation,resource));
            }
        }
        catch(Exception failure)
        {
            PreserveGraphicsFailure(failure);
            Exception? retained=failure;
            foreach(var p in created)DisposeOwnedResource(p,ref retained);
            RunCleanup(PruneGeometry,ref retained);
            RunCleanup(()=>viewer.Rendering.SetProfile(previousMaterialProfile),ref retained);
            RunCleanup(viewer.Redraw,ref retained);throw;
        }
        foreach(var (key,entry) in entries)if(!staged.TryGetValue(key,out var replacement)||!ReferenceEquals(entry,replacement))entry.Presentation.Dispose();
        entries.Clear();foreach(var pair in staged)entries.Add(pair.Key,pair.Value);
        SetMaterialSceneProfile(scene);PruneGeometry();SetDimensions(scene);RebuildGround();RebuildSelectionBounds();viewer.Redraw();CacheGraphicsState();
    }
    /// <summary>Starts an initial large scene on the owning UI thread. Later batches may yield to input and paint.</summary>
    public void BeginProgressiveScene(CadScene scene)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        CancelSelectionRectangleGesture();
        FinishOccurrenceHandle(false);ClearOccurrenceHandles();
        ArgumentNullException.ThrowIfNull(scene);
        AbortProgressiveScene();
        if(entries.Count!=0)throw new InvalidOperationException("Progressive scene loading requires an empty viewport.");
        var previousMaterialProfile=viewer.Rendering.GetProfile();SetMaterialSceneProfile(scene);
        progressiveOriginalMaterialProfile=previousMaterialProfile;
        progressiveScene=scene;progressiveCount=0;
        progressiveResourceTicks=progressiveDisplayTicks=progressiveTransformTicks=progressiveModeTicks=progressiveRedrawTicks=progressiveSourceTicks=0;
    }
    /// <summary>Adds at most maxItems or one time budget worth of objects; returns the committed count.</summary>
    public int AppendProgressiveScene(int maxItems,TimeSpan budget,bool redraw)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(progressiveScene is not {} scene)throw new InvalidOperationException("No progressive scene is active.");
        if(maxItems<=0||budget<=TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(maxItems));
        var clock=System.Diagnostics.Stopwatch.StartNew();int added=0;
        try
        {
            while(progressiveCount<scene.Items.Length&&added<maxItems&&(added==0||clock.Elapsed<budget))
            {
                var item=scene.Items[progressiveCount];var key=(item.Path,item.BodyId);
                if(entries.ContainsKey(key))throw new InvalidOperationException("Duplicate scene item in progressive load.");
                long resourceStart=System.Diagnostics.Stopwatch.GetTimestamp();
                var resource=Resource(item.Geometry);
                progressiveResourceTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-resourceStart;
                var presentation=CreatePresentation(item,resource,highlighted.Contains(key));
                entries.Add(key,new(item,presentation,resource));progressiveCount++;added++;
            }
            if(redraw&&added>0)
            {
                long redrawStart=System.Diagnostics.Stopwatch.GetTimestamp();viewer.Redraw();CacheGraphicsState();
                progressiveRedrawTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-redrawStart;
            }
            return progressiveCount;
        }
        catch(Exception failure){AbortAfterFailure(failure);throw;}
    }
    public void CompleteProgressiveScene()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(progressiveScene is not {} scene||progressiveCount!=scene.Items.Length)
            throw new InvalidOperationException("The progressive scene is incomplete.");
        try{SetDimensions(scene);RebuildGround();RebuildSelectionBounds();viewer.Redraw();CacheGraphicsState();progressiveScene=null;progressiveCount=0;progressiveOriginalMaterialProfile=null;}
        catch(Exception failure){AbortAfterFailure(failure);throw;}
    }
    public void AbortProgressiveScene()
    {
        if(progressiveScene is null)return;
        progressiveScene=null;progressiveCount=0;
        Exception? failure=null;
        foreach(var entry in entries.Values)DisposeOwnedResource(entry.Presentation,ref failure);
        entries.Clear();
        RunCleanup(PruneGeometry,ref failure);RunCleanup(ClearDimensions,ref failure);RunCleanup(ClearGround,ref failure);
        var materialProfile=progressiveOriginalMaterialProfile;progressiveOriginalMaterialProfile=null;
        if(!disposed)
        {
            if(materialProfile is {} profile)RunCleanup(()=>viewer.Rendering.SetProfile(profile),ref failure);
            RunCleanup(viewer.Redraw,ref failure);
        }
        ThrowCleanupFailure(failure);
    }
    private void PruneGeometry()
    {
        Exception? failure=null;
        RunCleanup(PruneMaterialTextures,ref failure);
        var used=entries.Values.Select(e=>e.Geometry).ToHashSet();
        foreach(var key in geometry.Keys.Where(k=>!used.Contains(geometry[k])).ToArray())
        {DisposeOwnedResource(geometry[key],ref failure);geometry.Remove(key);}
        var usedContexts=geometry.Values.Where(g=>g.SourceContext is not null).Select(g=>g.SourceContext!).ToHashSet();
        foreach(var key in xdeContexts.Keys.Where(k=>!usedContexts.Contains(xdeContexts[k])).ToArray())
        {DisposeOwnedResource(xdeContexts[key],ref failure);xdeContexts.Remove(key);}
        ThrowCleanupFailure(failure);
    }
    private GeometryResource Resource(GeometryAssetRef reference)
    {
        reference.Validate();
        var key=(reference.AssetId,reference.Source,reference.Format,reference.SerializedReferences,reference.SerializedOccurrences);
        if(geometry.TryGetValue(key,out var resource))return resource;
        resource=new(reference,assets,Context);geometry.Add(key,resource);return resource;
    }
    private XdeContextResource Context(XdeSourceRef source)
    {
        var key=(source.ContextAssetId,source.Format);
        if(xdeContexts.TryGetValue(key,out var resource))return resource;
        resource=new(source,assets);xdeContexts.Add(key,resource);return resource;
    }
    // Shaded bodies show their edges as thin dark lines (2026-12-03, "加上边线"), as most CAD programs draw them.
    internal static readonly ViewerEdgeStyle BodyEdges=new(ViewerColor.FromSrgb(0.10,0.13,0.17),1.0);
    private ViewerPresentation CreatePresentation(SceneItem item,GeometryResource resource,bool selected)
    {
        bool binding=assemblyDatumSelection is not null||exactSelectionSource is not null||UsesMeasurementBinding;
        bool sourceStyles=item.PreserveSourceStyles&&!selected&&resource.Label is not null&&!binding;
        long transformStart=System.Diagnostics.Stopwatch.GetTimestamp();
        using var transform=OcctGeometryBridge.ToNative(!binding&&resource.Label is not null?
            item.WorldTransform*resource.SourceLocationInverse:item.WorldTransform);
        if(progressiveScene is not null)progressiveTransformTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-transformStart;
        ViewerSource? sharedSource=null;
        if(sourceStyles)
        {
            long sourceStart=System.Diagnostics.Stopwatch.GetTimestamp();
            sharedSource=resource.GetSharedSource(viewer);
            if(progressiveScene is not null)progressiveSourceTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-sourceStart;
        }
        long modeStart=System.Diagnostics.Stopwatch.GetTimestamp();
        var initialMode=mode==CadDisplayMode.Wireframe?ViewerDisplayMode.Wireframe:ViewerDisplayMode.Shaded;
        if(progressiveScene is not null)progressiveModeTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-modeStart;
        long displayStart=System.Diagnostics.Stopwatch.GetTimestamp();
        // The body's own shape is meshed here, once; the shape used for binding (measuring, datum picks) is left to the viewer.
        if(!binding)resource.EnsureTessellated(viewer,sharedSource);
        var presentation=sharedSource is not null?viewer.DisplayInMode(sharedSource,transform,initialMode,BodyEdges,tessellated:true):viewer.DisplayInMode(
            binding?resource.GetBindingShape():resource.Shape,initialMode,BodyEdges,tessellated:!binding);
        long displayEnd=System.Diagnostics.Stopwatch.GetTimestamp();
        if(progressiveScene is not null)progressiveDisplayTicks+=displayEnd-displayStart;
        try
        {
            if(!sourceStyles)
            {
                transformStart=System.Diagnostics.Stopwatch.GetTimestamp();
                presentation.SetTransform(transform);
                if(progressiveScene is not null)progressiveTransformTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-transformStart;
                var color=OcctGeometryBridge.ToXdeColor(selected?0xFFFF6B0Au:item.Argb);
                presentation.SetColor(new(color.Red,color.Green,color.Blue));presentation.SetTransparency(1-color.Alpha);
            }
            ApplyDisplayAppearance(presentation,item,selected,ModeFor(item,mode));

            if(MeasuresGeometry||EffectiveSelectionKind is not null)ApplySelectionKind(presentation);
            return presentation;
        }
        catch{presentation?.Dispose();throw;}
    }
    public void Highlight(IEnumerable<(OccurrencePath Path,BodyId Body)> selected)
    {
        var keys=selected.ToHashSet();
        var replacements=new Dictionary<(OccurrencePath,BodyId),Entry>();
        try
        {
            foreach(var (key,entry) in entries)
                if(keys.Contains(key)!=highlighted.Contains(key))
                    replacements.Add(key,new(entry.Item,CreatePresentation(entry.Item,entry.Geometry,keys.Contains(key)),entry.Geometry));
        }
        catch{foreach(var entry in replacements.Values)entry.Presentation.Dispose();throw;}
        // Rebuild only changed highlights. Clearing XCAFPrs custom aspects also erases source face styles.
        foreach(var (key,entry) in replacements){entries[key].Presentation.Dispose();entries[key]=entry;}
        highlighted=keys;RebuildSelectionBounds();
        viewer.Redraw();
    }
    public void SetPreview(GeometryAssetRef? reference)
    {
        try
        {
            if(reference is null||reference.Kind==BodyKind.Empty)
            {
                CommitPreviewResources(ref previewShape,ref preview,null,null,viewer.Redraw);
                return;
            }
            var next=PreparePreviewResources<Shape,ViewerPresentation>(
                ()=>OcctGeometryBridge.ReadShape(reference,assets),shape=>viewer.Display(shape),presentation=>
                {presentation.SetColor(new(0.1,0.8,0.55));presentation.SetTransparency(0.55);},PreserveGraphicsFailure);
            CommitPreviewResources(ref previewShape,ref preview,next.Shape,next.Presentation,viewer.Redraw);
        }
        catch(Exception failure){PreserveGraphicsFailure(failure);throw;}
    }
    public void FitAll()
    {
        CancelSelectionRectangleGesture();
        workGrid?.Dispose();workGrid=null;
        ClearGround(); // Fitting all fits the model, not the ground under it.
        foreach(var presentation in originPresentations)presentation?.Dispose();originPresentations.Clear();
        constructionGhost?.Dispose();constructionGhost=null;
        var visible=entries.Values.Select(e=>e.Item).ToArray();
        bool hasUnbounded=visible.Any(i=>i.Geometry.PresentationBounds?.HasUnboundedExtents==true);
        if(hasUnbounded)
        {
            if(SceneEnvelope.Measure(visible) is not null)
                RestoreCamera(SceneEnvelope.FitVisible(CaptureCamera(),visible));
        }
        else viewer.FitAll();
        ShowWorkGrid();ShowOriginAxes();RefreshWorkGridScale();RebuildGround();if(ground is not null)viewer.Redraw();
        if(hasUnbounded)viewer.Redraw();
        RefreshHandlesForCamera();CacheGraphicsState();
    }
    public void SetProjection(CadProjection projection)
    {
        CancelSelectionRectangleGesture();
        // The dimetric and trimetric views are camera rotations of their own.
        if(CadStandardViews.Rotation(projection) is {} rotation){RestoreCamera(CadStandardViews.Look(CaptureCamera(),rotation));RefreshHandlesForCamera();CacheGraphicsState();return;}
        if(AxonometricCorner(projection) is {} corner)viewer.SetCubeOrientation(corner);else viewer.SetProjection(ToViewerProjection(projection));
        RefreshHandlesForCamera();CacheGraphicsState();
    }
    // The three other upper corners of the view cube; the front right one is the viewer's own axonometric projection.
    private static ViewerCubeOrientation? AxonometricCorner(CadProjection projection)=>projection switch
    {
        CadProjection.AxonometricFrontLeft=>ViewerCubeOrientation.XNegativeYNegativeZPositive,
        CadProjection.AxonometricBackRight=>ViewerCubeOrientation.XPositiveYPositiveZPositive,
        CadProjection.AxonometricBackLeft=>ViewerCubeOrientation.XNegativeYPositiveZPositive,
        _=>null
    };
    public CadCamera CaptureProjectionTarget(CadProjection projection)
    {
        var current=CaptureCamera();
        if(CadStandardViews.Rotation(projection) is {} rotation)return CadStandardViews.Look(current,rotation);
        var target=AxonometricCorner(projection) is {} corner?viewer.GetCubeTargetCamera(corner):viewer.GetProjectionTargetCamera(ToViewerProjection(projection));
        return current with {Eye=new(target.Eye.X,target.Eye.Y,target.Eye.Z),
            Target=new(target.Target.X,target.Target.Y,target.Target.Z),Up=new(target.Up.X,target.Up.Y,target.Up.Z)};
    }
    public CadCamera CaptureCubeTarget(ViewerCubeOrientation orientation)
    {
        var current=CaptureCamera();
        var target=viewer.GetCubeTargetCamera(orientation);
        return current with {Eye=new(target.Eye.X,target.Eye.Y,target.Eye.Z),
            Target=new(target.Target.X,target.Target.Y,target.Target.Z),Up=new(target.Up.X,target.Up.Y,target.Up.Z)};
    }
    public void SetViewCubeVisible(bool visible)
    {
        if(!visible){cubeHovered=false;viewer.SetViewCubeHovered(false);}
        viewer.SetViewCubeVisible(visible);
    }
    public void SetViewCubeAppearance(ViewerCubeAppearance appearance)=>viewer.SetViewCubeAppearance(appearance);
    /// <summary>The small X/Y/Z axes in the lower left corner.</summary>
    public bool TrihedronVisible {get;private set;}=true;
    public void SetTrihedronVisible(bool visible)
    {
        if(visible==TrihedronVisible)return;
        if(visible)viewer.ShowTrihedron(ViewerTrihedronPosition.LeftLower,new(0.9,0.9,0.9),0.08);else viewer.HideTrihedron();
        TrihedronVisible=visible;
    }
    /// <summary>The camera keeps its place and direction and only changes between parallel and perspective projection.</summary>
    public void SetPerspective(bool perspective)
    {
        var c=viewer.Rendering.GetCamera();if(c.Perspective==perspective)return;
        double near=perspective?Math.Max(c.NearPlane,1e-3):c.NearPlane,far=Math.Max(c.FarPlane,near*2+1);
        viewer.Rendering.SetCamera(c with{Perspective=perspective,NearPlane=near,FarPlane=far,AutoFitDepth=true});
        RefreshWorkGridScale();RefreshHandlesForCamera();CacheGraphicsState();
    }
    /// <summary>Orbit speed and direction and the wheel direction, from the application settings.</summary>
    public void SetNavigation(double orbitSensitivity,bool invertOrbitVertical,bool invertZoom)
    {viewer.Input.OrbitSensitivity=Math.Clamp(orbitSensitivity,0.1,5);viewer.Input.InvertOrbitVertical=invertOrbitVertical;viewer.Input.InvertZoom=invertZoom;}
    public (double OrbitSensitivity,bool InvertOrbitVertical,bool InvertZoom) Navigation=>(viewer.Input.OrbitSensitivity,viewer.Input.InvertOrbitVertical,viewer.Input.InvertZoom);
    public void PointerExited()
    {
        ResetMeasurementCapture();
        if(cubeHovered){cubeHovered=false;viewer.SetViewCubeHovered(false);}
        viewer.MoveTo(-1,-1); // Clear OCCT's detected-face highlight when leaving the HWND directly.
    }
    private void UpdateCubeHover(int x,int y)
    {
        bool hovered=viewer.HitViewCubeControl(x,y) is not null;
        if(hovered!=cubeHovered){cubeHovered=hovered;viewer.SetViewCubeHovered(hovered);}
        if(hovered)viewer.ShowViewCubeHighlight();
    }
    public ViewerCubeOrientation? HitViewCube(int x,int y)=>viewer.HitViewCube(x,y);
    public ViewerCubeHit? HitViewCubeControl(int x,int y)=>viewer.HitViewCubeControl(x,y);
    public CadCamera CaptureCubeTurnTarget(ViewerCubeTurn turn,int degrees)
    {
        if(turn is not (ViewerCubeTurn.Left or ViewerCubeTurn.Right))throw new ArgumentOutOfRangeException(nameof(turn));
        if(degrees is < 1 or > 180)throw new ArgumentOutOfRangeException(nameof(degrees));
        var current=CaptureCamera();
        var target=viewer.GetRolledCamera(turn==ViewerCubeTurn.Left?-degrees:degrees);
        return current with {Up=new(target.Up.X,target.Up.Y,target.Up.Z)};
    }
    private static ViewerProjection ToViewerProjection(CadProjection projection)=>projection switch
    {
        CadProjection.Front=>ViewerProjection.Front,CadProjection.Top=>ViewerProjection.Top,
        CadProjection.Right=>ViewerProjection.Right,CadProjection.Left=>ViewerProjection.Left,
        CadProjection.Back=>ViewerProjection.Back,CadProjection.Bottom=>ViewerProjection.Bottom,_=>ViewerProjection.Axonometric
    };
    public void SetDisplayMode(CadDisplayMode displayMode)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!Enum.IsDefined(displayMode))throw new ArgumentOutOfRangeException(nameof(displayMode));
        var previous=mode;
        try
        {
            foreach(var (key,e) in entries)
            {
                e.Presentation.SetDisplayMode(displayMode==CadDisplayMode.Wireframe?ViewerDisplayMode.Wireframe:ViewerDisplayMode.Shaded);
                if(OverridesAppearance(displayMode)||OverridesAppearance(previous))
                    ApplyDisplayAppearance(e.Presentation,e.Item,highlighted.Contains(key),displayMode);
            }
            // Appearance overrides detach native source instances. Restore the
            // shared presentations as well as their colors when leaving X-Ray or the hidden line display.
            // RefreshStyles retains exact selection owners and review overrides.
            if(OverridesAppearance(previous)&&!OverridesAppearance(displayMode))
                foreach(var resource in entries.Values.Select(e=>e.Geometry).Distinct())
                    resource.RestoreSharedSourceStyles();
            viewer.Redraw();mode=displayMode;
            // See-through bodies take their own appearance again in the shaded display (the styles restored above are the solid ones).
            if(displayMode==CadDisplayMode.Shaded&&seeThrough.Count>0){RemakePresentations(seeThrough);viewer.Redraw();}
            // The ground belongs to the shaded display.
            if(visualEffects.Ground){RebuildGround();viewer.Redraw();}
        }
        catch(Exception failure)
        {
            PreserveGraphicsFailure(failure);
            Exception? retained=failure;
            foreach(var (key,e) in entries)
                RunCleanup(()=>
                {
                    e.Presentation.SetDisplayMode(previous==CadDisplayMode.Wireframe?ViewerDisplayMode.Wireframe:ViewerDisplayMode.Shaded);
                    if(OverridesAppearance(displayMode)||OverridesAppearance(previous))
                        ApplyDisplayAppearance(e.Presentation,e.Item,highlighted.Contains(key),previous);
                },ref retained);
            RunCleanup(viewer.Redraw,ref retained);throw;
        }
    }
    public void Resize(){CancelSelectionRectangleGesture();viewer.Resize();RefreshWorkGridScale();RefreshHandlesForCamera();CacheGraphicsState();}
    private const string GraphicsObservationKey="Cadoryx.Viewport.GraphicsObservation";
    private ViewerRenderingHealth ObserveNativeGraphicsHealth()
    {
        var health=viewer.GetRenderingHealth();
        if((health&(ViewerRenderingHealth.ContextUnavailable|ViewerRenderingHealth.ContextInvalid))==0)
            HasObservedValidGraphicsContext=true;
        return health;
    }
    public bool TryObserveRecoverableGraphicsFault(out CadViewportGraphicsFault observation)
    {
        observation=default;
        if(disposed)return false;
        if(sectionClipRecoveryRequired)
        {observation=new(ViewerRenderingHealth.Healthy,false,HasObservedValidGraphicsContext,ApplicationStateUncertain:true);return true;}
        try
        {
            var health=ObserveNativeGraphicsHealth();
            observation=new(health,false,HasObservedValidGraphicsContext);return observation.RequiresNewViewer;
        }
        catch(ObjectDisposedException failure) when(failure.ObjectName==typeof(NativeViewer).FullName)
        {
            observation=new(ViewerRenderingHealth.Healthy,true,HasObservedValidGraphicsContext);return true;
        }
    }
    public bool TryObserveRecoverableGraphicsFault(Exception failure,out CadViewportGraphicsFault observation)
    {
        // A cleanup redraw may have consumed a native loss flag. Use the exact
        // source viewport observation captured before cleanup, if available.
        if(failure.Data[GraphicsObservationKey] is ValueTuple<OcctViewport,CadViewportGraphicsFault> saved&&
            ReferenceEquals(saved.Item1,this)&&saved.Item2.RequiresNewViewer)
        {observation=saved.Item2;return true;}
        return TryObserveRecoverableGraphicsFault(out observation);
    }
    public void PreserveGraphicsFailure(Exception failure)
    {
        if(failure.Data[GraphicsObservationKey] is ValueTuple<OcctViewport,CadViewportGraphicsFault> saved&&
            ReferenceEquals(saved.Item1,this))return;
        try
        {
            if(TryObserveRecoverableGraphicsFault(out var observation))
                failure.Data[GraphicsObservationKey]=(this,observation);
        }
        catch(Exception observing){Exception? retained=failure;RecordCleanupFailure(ref retained,observing);}
    }
    private void CacheGraphicsState()
    {
        _=CaptureCamera();_=ObserveNativeGraphicsHealth();
    }
    public void Redraw()
    {
        if(TryObserveRecoverableGraphicsFault(out var observation))
        {
            var failure=new CadViewportGraphicsFaultException(observation);
            failure.Data[GraphicsObservationKey]=(this,observation);throw failure;
        }
        viewer.Redraw();CacheGraphicsState();
    }
    public bool HasPointerCapture=>pressedButtons!=0;
    private double handleScale=1;
    /// <summary>
    /// Device pixels per device-independent pixel of the window (1 at 96 dpi). The gizmo, the size balls and their
    /// catch areas are sized in device-independent pixels and drawn at this scale; changing it redraws them.
    /// </summary>
    public double HandleScale
    {
        get=>handleScale;
        set
        {
            if(!double.IsFinite(value)||value<=0)throw new ArgumentOutOfRangeException(nameof(value));
            if(Math.Abs(value-handleScale)<1e-9)return;
            handleScale=value;
            if(dragOccurrence is not null||draggingSolidHandle is not null)return; // Picked up by the next refresh.
            if(solidHandleRecipe is {} recipe)SetSolidHandles(recipe,solidHandleOccurrence);
            if(handleOccurrence is {} path)SetOccurrenceHandles(path,occurrenceFocusBody,occurrenceAllowScale,occurrenceBodyOnly,occurrenceOrientation,occurrenceLimits);
        }
    }
    public void PointerMoved(int x,int y,int buttons,int modifiers)
    {
        lastX=x;lastY=y;
        if(walking){WalkPointerMoved(x,y);return;}
        if(zoomWindowDrag){UpdateZoomRectangle(x,y);return;}
        if(shapeDrag){MoveShapedSelection(x,y);return;}
        if(markupDrag){MoveMarkup(x,y);return;}
        if(IsKeyedTransform){FollowKeyedTransform(x,y,modifiers);return;}
        if(sectionDrag is not null){MoveReviewSection(x,y);return;}
        if(dragOccurrence is not null){MoveOccurrenceHandle(x,y);return;}
        if(draggingSolidHandle is not null){MoveSolidHandle(x,y);return;}
        if(cubeClick){viewer.MoveTo(x,y);UpdateCubeHover(x,y);return;}
        if(constructing&&(buttons&6)==0){ConstructionPointer?.Invoke(this,(x,y,false));UpdateCubeHover(x,y);return;}
        if(Math.Abs(x-pressX)>2||Math.Abs(y-pressY)>2)selectionClick=false;
        // The component Insert component would place follows the pointer (2026-12-09).
        if(buttons==0&&componentPreview.Count>0)ComponentPreviewPointer?.Invoke(this,(x,y));
        if(buttons==0&&(UpdateHandleHover(x,y)|UpdateSectionGizmoHover(x,y)))viewer.Redraw();
        var (navigationButtons,zoomed)=NavigationButtons(buttons&pressedButtons,y);
        if(!zoomed&&(highlightWhileHover||navigationButtons!=0))
            viewer.Input.PointerMoved(x,y,navigationButtons,(ViewerModifierKeys)modifiers);
        if(navigationButtons!=0||zoomed){RefreshHandlesForCamera();CacheGraphicsState();}
        // The selection circle follows the mouse while no button is down, in place of the rectangle.
        if(selectionShape!=CadSelectionShape.Circle)UpdateSelectionRectangle(x,y,buttons);
        else if(buttons==0)ShowScreenOutline(CircleOutline(x,y,circleRadius),CircleColor);
        else if(ClearSelectionRectangle())viewer.Redraw();
        UpdateCubeHover(x,y);
        if(UsesMeasurementBinding&&buttons==0&&!cubeHovered)UpdateMeasurementHover(x,y);
        else if(MeasurementHoverPoint is not null){ClearMeasurementHover();viewer.Redraw();}
    }
    public void PointerPressed(int button,int x,int y,int modifiers)
    {
        // During a walk the left button keeps the view and the right one gives it up; nothing is pressed, selected or dragged.
        if(walking){lastX=x;lastY=y;if(button==0)WalkFinished?.Invoke(this,true);else if(button==2)WalkFinished?.Invoke(this,false);return;}
        NavigationStarted?.Invoke(this,EventArgs.Empty);
        if(ClearSelectionRectangle())viewer.Redraw();
        lastX=x;lastY=y;pressedButtons|=1<<button;
        if(zoomWindowDrag||markupDrag||shapeDrag)return; // Another button pressed while the zoom window, a mark, a lasso or the circle is dragged does nothing.
        // During a keyed move or turn the left button confirms it; the buttons do nothing else until it is over.
        if(IsKeyedTransform){keyedButtons|=1<<button;if(button==0)KeyedTransformClicked?.Invoke(this,EventArgs.Empty);return;}
        selectionDragAllowed=button==0&&pressedButtons==1;
        if(button==0&&viewer.HitViewCubeControl(x,y) is not null)
        {cubeClick=true;pressX=x;pressY=y;selectionClick=true;return;}
        // An armed zoom window takes the left drag before the handles, the tools and the selection do.
        if(button==0&&zoomWindow&&pressedButtons==1)
        {zoomWindowDrag=true;pressX=x;pressY=y;selectionClick=false;return;}
        // An armed lasso or circle takes the left drag likewise, but not from a mode that picks with the click (measuring, a datum, a
        // face or an edge for a tool): there the click is that mode's.
        if(button==0&&selectionShape!=CadSelectionShape.None&&pressedButtons==1&&!constructing&&!reviewMeasurementInteraction&&assemblyDatumSelection is null&&selectionKind is null)
        {StartShapedSelection(x,y,modifiers);return;}
        // A markup tool draws with the left button, likewise before the handles, the tools and the selection.
        if(button==0&&pressedButtons==1&&TryStartMarkup(x,y))return;
        if(button==0&&reviewSectionInteraction&&modifiers==0&&TryStartReviewSection(x,y))
        {selectionClick=false;return;}
        // A size ball under the mouse, then a gizmo part, then the ball's wider catch area (see HandleAt).
        if(button==0&&!constructing&&!reviewMeasurementInteraction&&modifiers==0&&
            (TryStartSolidHandle(x,y,true)||TryStartOccurrenceHandle(x,y)||TryStartSolidHandle(x,y,false)))
        {selectionClick=false;return;}
        if(constructing&&button==0){ConstructionPressed?.Invoke(this,(x,y));return;}
        pressX=x;pressY=y;selectionClick=button==0;
        if(button==0)viewer.Input.PointerPressed(ViewerPointerButton.Left,x,y,(ViewerModifierKeys)modifiers);
        else StartNavigation(button,x,y,modifiers);
        SuppressHover();CacheGraphicsState();
    }
    public void PointerReleased(int button,int x,int y,int modifiers)
    {
        if((pressedButtons&(1<<button))==0)return; // Late release after capture loss must not clear model selection.
        bool rectangleSelection=button==0&&selectionDragAllowed&&pressedButtons==1&&!constructing&&!cubeClick&&!selectionClick&&!shapeDrag&&
            Math.Abs(x-pressX)>2&&Math.Abs(y-pressY)>2;
        if(button==0)selectionDragAllowed=false;
        if(ClearSelectionRectangle())viewer.Redraw();
        pressedButtons&=~(1<<button);lastX=x;lastY=y;
        if(button==0&&zoomWindowDrag)
        {
            zoomWindowDrag=false;
            // A click, or a sliver, is not a window: the zoom stays armed for the next drag.
            if(Math.Abs(x-pressX)>4&&Math.Abs(y-pressY)>4)
            {zoomWindow=false;ZoomWindowCompleted?.Invoke(this,CaptureWindowTarget(pressX,pressY,x,y));}
            return;
        }
        if(button==0&&markupDrag){FinishMarkup(x,y);return;}
        // The release of a button pressed during a keyed transform ends nothing and selects nothing, also when the press ended it.
        if((keyedButtons&(1<<button))!=0){keyedButtons&=~(1<<button);return;}
        if(button==0&&sectionDrag is not null){MoveReviewSection(x,y);sectionDrag=null;return;}
        if(button==0&&dragOccurrence is not null)
        {MoveOccurrenceHandle(x,y);FinishOccurrenceHandle(true);return;}
        if(button==0&&draggingSolidHandle is not null)
        {MoveSolidHandle(x,y);FinishSolidHandle(true);return;}
        if(button==0&&cubeClick)
        {
            cubeClick=false;
            if(selectionClick&&Math.Abs(x-pressX)<=2&&Math.Abs(y-pressY)<=2&&viewer.HitViewCubeControl(x,y) is {} cubeHit)
            {
                if(cubeHit.Orientation is {} orientation)ViewCubeOrientationRequested?.Invoke(this,orientation);
                else if(cubeHit.Turn!=ViewerCubeTurn.None)ViewCubeTurnRequested?.Invoke(this,cubeHit.Turn);
            }
            selectionClick=false;return;
        }
        if(constructing&&button==0){ConstructionPointer?.Invoke(this,(x,y,true));return;}
        IReadOnlyList<ViewerPresentation> selected=[];bool shaped=false;
        // A lasso or a circle stroke ends: what it surrounds or touches is the selection of this gesture.
        if(button==0&&shapeDrag)
        {
            if(FinishShapedSelection(x,y,ref modifiers) is not {} outlined){SuppressHover();return;}
            selected=outlined;shaped=true;
        }
        else
        {
            if(button==0)selected=viewer.Input.PointerReleased(ViewerPointerButton.Left,x,y);
            else EndNavigation(button,x,y);
            if(rectangleSelection)selected=viewer.SelectRectangle(pressX,pressY,x,y);
        }
        SuppressHover();
        RefreshWorkGridScale();
        RefreshHandlesForCamera();CacheGraphicsState();
        bool selectionGesture=button==0&&(selectionClick||rectangleSelection||shaped);selectionClick=false;
        if(!selectionGesture)return;
        if(!rectangleSelection&&!shaped&&!reviewMeasurementInteraction&&TryPickControlPoint(x,y))return;
        if(reviewMeasurementInteraction)
        {
            if(pointMeasurementMode==ViewportMeasurementMode.Geometry){PickMeasurementGeometry(selected);return;}
            if(pointMeasurementMode!=ViewportMeasurementMode.Body){PickMeasurementPoint(selected,x,y);return;}
            SelectionChanged?.Invoke(this,entries.Values.Where(entry=>selected.Contains(entry.Presentation)).Select(entry=>entry.Item).ToArray());
            return;
        }
        if(assemblyDatumSelection is {} datumKind)
        {
            var picked=viewer.GetSelectedItems();
            try
            {
                var matches=entries.Where(e=>selected.Contains(e.Value.Presentation)).ToArray();
                if(picked.Count!=1||matches.Length!=1)
                {
                    AssemblyDatumPickRejected?.Invoke(this,
                        $"Pick one visible model face or edge (subshapes: {picked.Count}, instances: {matches.Length}).");
                    return;
                }
                if(picked.Count==1&&matches.Length==1)
                {
                    var entry=matches[0];
                    var binding=entry.Value.Geometry.GetBindingShape();
                    using var map=TopologySnapshot.Create(binding);
                    int index=NativeTopologyEditing.FindTopologyIndex(binding,picked[0].Shape);
                    if(index<0)index=NativeTopologyEditing.FindTopologyPartnerIndex(binding,picked[0].Shape);
                    var expected=datumKind==TopologyKind.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
                    // A face pick that takes edges too (2026-12-09) reports the kind that was under the click.
                    if(assemblyDatumEdgesToo&&index>=0&&index<map.Topology.Count&&map.Topology[index].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)
                    {expected=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;datumKind=TopologyKind.Edge;}
                    bool vertex=assemblyDatumVerticesToo&&index>=0&&index<map.Topology.Count&&map.Topology[index].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX;
                    if(vertex){expected=global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX;datumKind=TopologyKind.Edge;}
                    if(index>=0&&index<map.Topology.Count&&index<entry.Value.Geometry.BindingKinds.Length&&
                       map.Topology[index].Kind==expected&&entry.Value.Geometry.BindingKinds[index]==expected)
                    {
                        // The point on the face or edge under the click; the binding presentation carries only the instance transform.
                        Vector3d? world=viewer.PointUnderCursor(x,y) is {} p?new Vector3d(p.X,p.Y,p.Z):null;SuppressHover();
                        AssemblyDatumSelected?.Invoke(this,new(entry.Key.Item1,entry.Key.Item2,index,
                            entry.Value.Geometry.BindingFingerprint,datumKind,world,world is {} w?entry.Value.Item.WorldTransform.Inverse().Apply(w):null,vertex));
                    }
                    else AssemblyDatumPickRejected?.Invoke(this,
                        $"The picked subshape is not in this body's exact BRep map (index {index}, kind {picked[0].Shape.Kind}, picked X {picked[0].Shape.GetBoundingBox().Minimum.X:G4}, body X {binding.GetBoundingBox().Minimum.X:G4}, instance X {entry.Value.Item.WorldTransform.Translation.X:G4}).");
                }
            }
            finally {foreach(var item in picked)item?.Dispose();}
            return;
        }
        if(selectionKind is {} kind&&(selectionBox is not null||exactSelectionSource is not null))
        {
            var pickedItems=viewer.GetSelectedItems();
            try
            {
                (BoxBoundary First,BoxBoundary? Second)? value=null;
                if(pickedItems.Count==1)
                {
                    if(selectionBox is {} box)
                    {
                        var candidates=BoxTopology.Classify(pickedItems[0].Shape,box,kind);
                        if(candidates.Count==1)value=candidates[0];
                    }
                }
                ExactTopologySelection? exact=null;
                if(exactSelectionSource is {} owner&&pickedItems.Count==1&&entries.Count==1)
                {
                    var entry=entries.Values.Single();
                    var binding=entry.Geometry.GetBindingShape();
                    using var map=TopologySnapshot.Create(binding);
                    int index=NativeTopologyEditing.FindTopologyIndex(binding,pickedItems[0].Shape);
                    if(index<0)System.Diagnostics.Trace.WriteLine($"Exact topology pick rejected: binding={binding.Kind}, selected={pickedItems[0].Shape.Kind}, index={index}.");
                    if(index>=0&&index<map.Topology.Count&&index<entry.Geometry.BindingKinds.Length&&
                        map.Topology[index].Kind==pickedItems[0].Shape.Kind&&entry.Geometry.BindingKinds[index]==pickedItems[0].Shape.Kind)
                        exact=new(owner.Document,owner.Feature,entry.Item.Geometry.Revision,entry.Item.Geometry.AssetId,
                            entry.Geometry.BindingFingerprint,index,kind==TopologyKind.Edge?HistoryShapeKind.Edge:HistoryShapeKind.Face,
                            OcctGeometryKernel.HistoryAdapterVersion);
                }
                if(exactSelectionSource is not null)
                {
                    if(exact is null)System.Diagnostics.Trace.WriteLine($"Exact topology selection unavailable: items={pickedItems.Count}, entries={entries.Count}, requested={kind}.");
                    LocalTopologySelected?.Invoke(this,new(value,exact));
                }
                else BoxSubshapeSelected?.Invoke(this,value);
            }
            finally{foreach(var item in pickedItems)item?.Dispose();}
            return;
        }
        if(reviewSelectionLevel!=CadSelectionLevel.Entity)
        {
            var picked=viewer.GetSelectedItems();
            try{GeometrySelectionChanged?.Invoke(this,(reviewSelectionLevel,picked.Count));}
            finally{foreach(var item in picked)item?.Dispose();}
            return;
        }
        var hit=entries.Where(e=>selected.Contains(e.Value.Presentation)).Select(e=>e.Key).ToHashSet();
        var keys=new HashSet<(OccurrencePath,BodyId)>(highlighted);
        // A plain click or window replaces the selection; Ctrl toggles, Alt removes and Shift adds (2026-12-04: no setting changes this).
        if((modifiers&2)!=0)keys.SymmetricExceptWith(hit);
        else if((modifiers&4)!=0)keys.ExceptWith(hit);
        else if((modifiers&1)!=0)keys.UnionWith(hit);
        else keys=hit;
        var items=entries.Where(e=>keys.Contains(e.Key)).Select(e=>e.Value.Item).ToArray();
        SelectionChanged?.Invoke(this,items);
    }
    /// <param name="keepKeyedTransform">A keyed move or turn goes on: it holds no button, so the mouse capture ending is not its end.</param>
    public void CancelInput(bool keepKeyedTransform=false)
    {
        ResetMeasurementCapture();
        if(sectionDrag is {} drag){sectionDrag=null;SectionPlaneRequested?.Invoke(this,drag.Initial);}
        bool rectangleShown=ClearSelectionRectangle();
        if(!(keepKeyedTransform&&IsKeyedTransform))FinishOccurrenceHandle(false);
        FinishSolidHandle(false);
        var released=(pressedButtons&4)!=0?ViewerPointerButton.Right:ViewerPointerButton.Middle;
        pressedButtons=0;keyedButtons=0;selectionClick=false;selectionDragAllowed=false;cubeClick=false;zoomWindowDrag=false;shapeDrag=false;lasso.Clear();strokeHit.Clear();navigation=null;CancelMarkupDrag();
        // preview.26 clears any pressed button on release. Neither navigation button selects.
        viewer.Input.PointerReleased(released,lastX,lastY);
        if(rectangleShown)viewer.Redraw();
    }
    public void ClearSelection()=>viewer.ClearSelection();
    public void MouseWheel(int delta,int x,int y,int modifiers)
    {
        // During a walk the wheel sets its speed.
        if(walking){WalkSpeedFactor=Math.Clamp(WalkSpeedFactor*Math.Pow(1.25,Math.Sign(delta)),MinWalkSpeedFactor,MaxWalkSpeedFactor);return;}
        // With the selection circle armed the wheel alone changes its size (Blender's circle select); with a modifier key it zooms as ever.
        if(selectionShape==CadSelectionShape.Circle&&modifiers==0&&!shapeDrag){lastX=x;lastY=y;ResizeSelectionCircle(Math.Sign(delta));return;}
        NavigationStarted?.Invoke(this,EventArgs.Empty);
        CancelSelectionRectangleGesture();
        viewer.Input.MouseWheel(delta,x,y,(ViewerModifierKeys)modifiers);
        SuppressHover();
        RefreshWorkGridScale();
        RefreshHandlesForCamera();CacheGraphicsState();
        RebaseKeyedFollow();
    }
    public CadCamera CaptureCamera()
    {
        var c=viewer.Rendering.GetCamera();return LastKnownCamera=new(new(c.Eye.X,c.Eye.Y,c.Eye.Z),new(c.Target.X,c.Target.Y,c.Target.Z),new(c.Up.X,c.Up.Y,c.Up.Z),
            c.Aspect,c.Scale,c.FieldOfViewY,c.NearPlane,c.FarPlane,c.Perspective,c.AutoFitDepth);
    }
    public void RestoreCamera(CadCamera c)
    {
        CancelSelectionRectangleGesture();
        viewer.Rendering.SetCamera(new(new(c.Eye.X,c.Eye.Y,c.Eye.Z),new(c.Target.X,c.Target.Y,c.Target.Z),new(c.Up.X,c.Up.Y,c.Up.Z),
            c.Aspect,c.Scale,c.FieldOfViewY,c.NearPlane,c.FarPlane,c.Perspective,c.AutoFitDepth));
        RefreshWorkGridScale();
        RefreshHandlesForCamera();CacheGraphicsState();
    }
    private void RefreshHandlesForCamera()
    {
        // Handle_AIS_Manipulator uses zoom persistence; keep its native presentation
        // attached while the camera moves instead of recreating it per frame.
        if(draggingSolidHandle is null&&solidHandleRecipe is {} recipe)
            SetSolidHandles(recipe,solidHandleOccurrence);
        if(showSectionPlanes&&sectionDrag is null)RebuildSectionOverlays();
        if(measurementOverlayPoints.Length>0)RebuildMeasurementOverlays();
        if(controlPoints.Length>0)RebuildControlPointOverlays();
    }
    public void SaveScreenshot(string path)=>viewer.SaveScreenshot(path,overwrite:true);
    public (int X,int Y) WorldToScreen(Vector3d point)
    {
        var pixel=viewer.WorldToScreen(new(point.X,point.Y,point.Z));return(pixel.X,pixel.Y);
    }
    public void Dispose()
    {
        if(disposed)return;
        // Closing is final before callbacks or cleanup; no teardown redraw is useful.
        disposed=true;
        Exception? failure=null;
        RunCleanup(()=>{ClearSelectionRectangle();},ref failure);
        RunCleanup(()=>FinishOccurrenceHandle(false),ref failure);RunCleanup(()=>ClearOccurrenceHandles(),ref failure);
        RunCleanup(()=>RestoreDraggedPoses(),ref failure);
        RunCleanup(()=>FinishSolidHandle(false),ref failure);RunCleanup(()=>ClearSolidHandles(),ref failure);
        RunCleanup(AbortProgressiveScene,ref failure);RunCleanup(ClearDimensions,ref failure);
        progressiveOriginalMaterialProfile=null;
        foreach(var plane in clipPlanes)DisposeOwnedResource(plane,ref failure);clipPlanes.Clear();appliedSectionCaps.Clear();
        RunCleanup(ClearGround,ref failure);RunCleanup(ClearSelectionBounds,ref failure);
        RunCleanup(ClearSectionOverlays,ref failure);RunCleanup(ClearSectionGizmo,ref failure);
        RunCleanup(ClearMeasurementOverlays,ref failure);
        RunCleanup(ClearControlPointOverlays,ref failure);
        RunCleanup(ClearSketchOverlays,ref failure);RunCleanup(ClearDatumGlyphs,ref failure);
        RunCleanup(()=>{ClearMarkups(markupPreview);ClearMarkups(markupLines);ClearMarkupTexts();},ref failure);
        RunCleanup(ResetMeasurementCapture,ref failure);
        DisposeOwnedResource(preview,ref failure);preview=null;DisposeOwnedResource(previewShape,ref failure);previewShape=null;
        DisposeOwnedResource(constructionGhost,ref failure);constructionGhost=null;DisposeOwnedResource(constructionShape,ref failure);constructionShape=null;
        RunCleanup(ClearComponentPreview,ref failure);
        DisposeOwnedResource(workGrid,ref failure);workGrid=null;DisposeOwnedResource(workGridShape,ref failure);workGridShape=null;
        RunCleanup(ClearOriginAxes,ref failure);
        foreach(var e in entries.Values)DisposeOwnedResource(e.Presentation,ref failure);entries.Clear();
        foreach(var texture in materialTextures.Values)DisposeOwnedResource(texture,ref failure);materialTextures.Clear();
        DisposeOwnedResource(viewer,ref failure);
        foreach(var g in geometry.Values)DisposeOwnedResource(g,ref failure);geometry.Clear();
        foreach(var context in xdeContexts.Values)DisposeOwnedResource(context,ref failure);xdeContexts.Clear();
        ThrowCleanupFailure(failure);
    }
    private sealed record Entry(SceneItem Item,ViewerPresentation Presentation,GeometryResource Geometry);
    private sealed class GeometryResource : IDisposable
    {
        private readonly IAssetLease lease;
        private readonly GeometryAssetRef reference;
        private readonly IAssetStore assets;
        private Shape? bindingShape;
        private ViewerSource? sharedSource;
        public bool HasSharedSource=>sharedSource is not null;
        public XdeContextResource? SourceContext {get;}
        public Shape Shape {get;}
        public string BindingFingerprint {get;private set;}="";
        public global::OCCT.TopAbs_ShapeEnum[] BindingKinds {get;private set;}=[];
        public XdeLabel? Label {get;}
        public RigidTransform3d SourceLocationInverse {get;}=RigidTransform3d.Identity;
        public GeometryResource(GeometryAssetRef reference,IAssetStore assets,Func<XdeSourceRef,XdeContextResource> context)
        {
            this.reference=reference;this.assets=assets;
            lease=GeometryAssetLease.Acquire(reference,assets);
            try
            {
                if(reference.Source is {} source)
                {
                    // Source styling does not excuse invalid declared boundary evidence.
                    // Validate actual native decoding before constructing the XDE presentation.
                    if(reference.SerializedReferences is not null||reference.SerializedOccurrences is not null)
                    {using var checkedBoundary=OcctGeometryBridge.ReadShape(reference,assets);}
                    SourceContext=context(source);Label=SourceContext.Document.GetLabel(source.DefinitionEntry);
                    Shape=Label.Shape;using var location=Label.Location;using var t=location.Transformation();
                    SourceLocationInverse=OcctGeometryBridge.FromNative(t).Inverse();
                }
                else Shape=OcctGeometryBridge.ReadShape(reference,assets);
            }
            catch{Shape?.Dispose();lease?.Dispose();throw;}
        }
        public Shape GetBindingShape()
        {
            if(bindingShape is not null)return bindingShape;
            var created=OcctGeometryBridge.ReadShape(reference,assets);
            try
            {
                using var map=TopologySnapshot.Create(created);
                BindingFingerprint=map.Fingerprint;
                BindingKinds=map.Topology.Select(t=>t.Kind).ToArray();
                bindingShape=created;return created;
            }
            catch{created?.Dispose();throw;}
        }
        // The cache includes declared member/occurrence descriptors as well as immutable
        // BRep/XDE assets; resource ownership retains every boundary asset until pruning.
        // Meshed once for display, on all processors, before the first presentation of the body is made (2026-12-04, see
        // NativeViewer.Tessellate). The shape of a presentation made from a shared source is the source's own.
        private bool tessellated,sourceTessellated;
        public void EnsureTessellated(NativeViewer owner,ViewerSource? source)
        {
            if(source is not null){if(!sourceTessellated){owner.Tessellate(source.Shape);sourceTessellated=true;}}
            else if(!tessellated){owner.Tessellate(Shape);tessellated=true;}
        }
        private SubshapeTable? displaySubshapes,bindingSubshapes;
        /// <summary>The topology map of the shown shape (or of the binding shape), made once, for the faces and edges selected in the view.</summary>
        public SubshapeTable Subshapes(bool binding)=>binding?bindingSubshapes??=new(GetBindingShape()):displaySubshapes??=new(Shape);
        public ViewerSource GetSharedSource(NativeViewer owner)
            =>sharedSource??=Label is {} label?owner.CreateSource(label):owner.CreateSource(Shape);
        public void RestoreSharedSourceStyles()
        {
            if(sharedSource is {} source&&Label is {} label)source.RefreshStyles(label);
        }
        public void Dispose()
        {
            Exception? failure=null;
            DisposeOwnedResource(sharedSource,ref failure);sharedSource=null;
            DisposeOwnedResource(displaySubshapes,ref failure);displaySubshapes=null;DisposeOwnedResource(bindingSubshapes,ref failure);bindingSubshapes=null;
            DisposeOwnedResource(bindingShape,ref failure);bindingShape=null;
            DisposeOwnedResource(Shape,ref failure);DisposeOwnedResource(lease,ref failure);
            ThrowCleanupFailure(failure);
        }
    }
    private sealed class XdeContextResource : IDisposable
    {
        private readonly IAssetLease lease;
        public XdeDocument Document {get;}
        public XdeContextResource(XdeSourceRef source,IAssetStore assets)
        {
            lease=assets.Acquire(source.ContextAssetId);
            try{Document=OcctGeometryBridge.ReadContext(source.ContextAssetId,assets,source.Format);}
            catch{lease?.Dispose();throw;}
        }
        public void Dispose()
        {
            Exception? failure=null;DisposeOwnedResource(Document,ref failure);DisposeOwnedResource(lease,ref failure);
            ThrowCleanupFailure(failure);
        }
    }
}
