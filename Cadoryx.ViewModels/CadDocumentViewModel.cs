using System.Collections.ObjectModel;
using System.Collections.Immutable;
using System.ComponentModel;
using AvalonDock.Mvvm.CommunityToolkit;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Commands;
using Cadoryx.Editor;
using Cadoryx.Rendering;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel : ObservableDocument
{
    private readonly IGeometryKernel kernel;
    internal IGeometryKernel GeometryKernel=>kernel;
    private readonly ICadMessageLog log;
    private readonly SemaphoreSlim gridEditQueue=new(1,1);
    private readonly CancellationTokenSource detachCancellation=new();
    private DocumentSnapshot observedSnapshot;
    private CadScene? cachedScene;
    private DocumentScaleReport scaleReport;
    private PreparedDocumentEdit? prepared;
    private long preparedGeneration;
    private FeatureCursor? preparedCursor,observedCursor;
    private bool preparedKeepsCursor,preparedSerial;
    private bool isConfirming;
    private long previewSequence;
    private CancellationTokenSource? previewCancellation;
    private bool allowClose;
    private bool refreshingTargets;
    private bool updatingFromViewport;
    private const double MaxConstructionDimensionMm=1_000_000;
    private Quaterniond placementRotation=Quaterniond.Identity;
    private Vector3d constructionAnchor;
    private Vector3d constructionHeightBase;
    // Where the target part sits in the world while drawing. Points come from the world work plane; the recipe is in the
    // part's own coordinates, so they are taken through the inverse of this before they become the position.
    private RigidTransform3d constructionOccurrence=RigidTransform3d.Identity;
    /// <summary>The world placement of the part being drawn into; the viewport draws the construction ghost with it.</summary>
    public RigidTransform3d ConstructionOccurrenceTransform=>constructionOccurrence;
    /// <summary>True while viewport mouse construction is updating the form's live dimensions.</summary>
    public bool IsUpdatingFromViewport=>updatingFromViewport;
    /// <summary>True during the height-drag stage of a 3-click primitive, which uses screen Y rather than a workplane hit.</summary>
    public bool IsConstructionHeightStage=>IsViewportConstructing&&constructionStage==2;
    private int constructionStage,constructionBaseY,constructionStartX;
    private double constructionScale=1;
    public bool GridVisible => Session.Snapshot.Settings.Grid.Visible;
    public double GridSpacingMm => Session.Snapshot.Settings.Grid.SpacingMm;
    public bool SnapToGrid => Session.Snapshot.Settings.Grid.Snap;
    /// <summary>Symbol of the document's display unit, as the status bar shows it.</summary>
    public string DisplayUnitSymbol => Session.Snapshot.Settings.DisplayUnit switch
    { LengthUnit.Centimeter=>"cm", LengthUnit.Meter=>"m", LengthUnit.Inch=>"in", _=>"mm" };
    public DocumentWorkPlaneSettings WorkPlaneSettings => Session.Snapshot.Settings.WorkPlane;
    public uint BackgroundTopArgb => Session.Snapshot.Settings.BackgroundTopArgb;
    public uint BackgroundBottomArgb => Session.Snapshot.Settings.BackgroundBottomArgb;
    public DocumentOriginSettings OriginSettings => Session.Snapshot.Settings.Origin;
    public string ViewportDrawingLabel=>Strings.ResourceManager.GetString("DrawInViewport",Strings.Culture)??"Draw in viewport";
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    /// <summary>Per-tool captions for the four dimension inputs; null hides an input the tool does not use.</summary>
    public string SizeXLabel=>ToolKind switch
    {
        "Box" or "Wedge"=>Label("PrimitiveWidth","Width X"),"Cylinder" or "Sphere"=>Label("PrimitiveRadius","Radius"),
        "Cone"=>Label("PrimitiveBottomRadius","Bottom radius"),"Torus"=>Label("PrimitiveMajorRadius","Major radius"),
        _=>Label("SizeXRadius","Size X / radius")
    };
    public string? SizeYLabel=>ToolKind switch
    {
        "Box" or "Wedge"=>Label("PrimitiveDepth","Depth Y"),"Cone"=>Label("PrimitiveTopRadius","Top radius (0 = apex)"),
        "Torus"=>Label("PrimitiveTubeRadius","Tube radius"),_=>null
    };
    public string? SizeZLabel=>ToolKind switch
    {
        "Box" or "Wedge" or "Cylinder" or "Cone"=>Label("PrimitiveHeight","Height Z"),
        "Extrude"=>ExtrusionEnd=="Symmetric"?Label("ExtrusionTotalDepth","Total depth"):Label("SizeZDistance","Distance"),_=>null
    };
    public string? SizeWLabel=>ToolKind=="Wedge"?Label("PrimitiveTopWidth","Top width (0 = ridge)"):null;
    /// <summary>Only a cone may have a zero second size (its top radius); a box depth or a torus tube must stay positive.</summary>
    public double SizeYMinimum=>ToolKind=="Cone"?0:0.001;
    /// <summary>The tool's name in the interface language, also the default name of what it makes.</summary>
    public static string ToolName(string kind)=>Strings.ResourceManager.GetString(kind switch{"Extrude"=>"PolygonExtrude","Revolve"=>"PolygonRevolve",_=>kind},Strings.Culture)??kind;
    /// <summary>The tools drawn in the viewport: the primitives and the profile tools.</summary>
    public static bool IsDrawingKind(string kind)=>IsPrimitiveKind(kind)||kind is "Extrude" or "Revolve";
    // Each primitive starts from sizes of its own instead of the previous tool's numbers (a box width is no cylinder radius).
    private static (double X,double Y,double Z,double W)? DefaultSizes(string kind)=>kind switch
    {
        "Box"=>(40,30,20,double.NaN),"Cylinder"=>(15,double.NaN,40,double.NaN),"Sphere"=>(20,double.NaN,double.NaN,double.NaN),
        "Cone"=>(20,0,40,double.NaN),"Torus"=>(30,8,double.NaN,double.NaN),"Wedge"=>(40,30,20,0),_=>null
    }; // NaN: a size the tool does not use keeps its value (the extrusion distance is the Z size).
    private string automaticObjectName=ToolName("Box");
    /// <summary>A name the user typed is theirs; the automatic one follows the tool and the language.</summary>
    /// <summary>Extrude and revolve of a sketch profile make an "Extrude" / "Revolve", the polygon tools a "Polygon extrude" / "Polygon revolve".</summary>
    private void SetAutomaticObjectName(){ObjectName=automaticObjectName=UseLinkedSketch&&ToolKind is "Extrude" or "Revolve"?Strings.ResourceManager.GetString(ToolKind,Strings.Culture)??ToolKind:ToolName(ToolKind);}
    private bool HasAutomaticObjectName=>string.IsNullOrWhiteSpace(ObjectName)||ObjectName==automaticObjectName;
    /// <summary>Any Properties-panel tool that takes viewport clicks or keys is currently active.</summary>
    public bool HasActivePanelTool=>IsInsertingComponent||IsDatumToolActive||IsSheetMetalConversionActive||IsEdgeFlangeToolActive||IsSketchedBendActive;
    /// <summary>The selection level (body, face, edge) can change now; measuring, sectioning, drawing, picks, panel tools and feature editing keep it.</summary>
    public bool CanChangeSelectionLevel=>!Review.HasViewportReview&&!IsViewportConstructing&&!IsDrawingDatumPickPending&&!IsSketchFacePickPending&&!IsModelPickPending&&!AssemblyConstraints.IsPickPending&&!HasActivePanelTool&&EditingFeature is null;
    private void OnReviewPropertyChanged(object? sender,PropertyChangedEventArgs e)
    {if(e.PropertyName is null or nameof(DocumentReviewViewModel.HasViewportReview))OnPropertyChanged(nameof(CanChangeSelectionLevel));}
    private void OnAssemblyDatumPickRequested(object? sender,TopologyKind? kind)=>OnPropertyChanged(nameof(CanChangeSelectionLevel));
    /// <summary>Stops every viewport pick and Properties-panel tool except <paramref name="except"/> so two tools never fight for the view.</summary>
    internal void DeactivateOtherPanelTools(object? except=null)
    {
        if(!ReferenceEquals(except,this))
        {
            if(IsViewportSketching)CancelViewportSketch();
            if(ModelingMode!=CadModelingMode.None)CancelModeling();
        }
        AssemblyConstraints.CancelPick();
        CancelSketchFacePick();
        if(!ReferenceEquals(except,componentInsertion)&&IsInsertingComponent)componentInsertion!.Stop();
        if(!ReferenceEquals(except,datumTool)&&IsDatumToolActive)datumTool!.Stop();
        if(!ReferenceEquals(except,sheetMetalConversionTool)&&IsSheetMetalConversionActive)sheetMetalConversionTool!.Stop();
        if(!ReferenceEquals(except,edgeFlangeTool)&&IsEdgeFlangeToolActive)edgeFlangeTool!.Stop();
        if(!ReferenceEquals(except,sketchedBend)&&IsSketchedBendActive)sketchedBend!.Stop();
    }
    /// <summary>Handles unmodified Enter/Esc for whichever Properties-panel tool or viewport pick is currently active.</summary>
    public bool TryHandlePanelToolKey(bool isEnter,bool isEscape,bool focusIsComboBox,bool focusIsTextBox,Action<Action> deferEnter)
    {
        if(!isEnter&&!isEscape)return false;
        if(!focusIsComboBox)
        {
            Func<bool,bool>? handler=
                IsDatumToolActive&&datumTool is {IsActive:true}?datumTool.HandleKey:
                IsSheetMetalConversionActive&&sheetMetalConversionTool is {IsActive:true}?sheetMetalConversionTool.HandleKey:
                IsSketchedBendActive&&sketchedBend is {IsActive:true}?sketchedBend.HandleKey:
                IsEdgeFlangeToolActive&&edgeFlangeTool is {IsActive:true}?edgeFlangeTool.HandleKey:
                null;
            if(handler is not null)
            {
                if(isEscape){handler(false);return true;}
                deferEnter(()=>handler(true));
                return !focusIsTextBox;
            }
        }
        if(!isEscape)return false;
        if(IsInsertingComponent){ComponentInsertion.Stop();return true;}
        if(AssemblyConstraints.IsPickPending){AssemblyConstraints.CancelPick();return true;}
        if(IsSketchFacePickPending){CancelSketchFacePick();return true;}
        return false;
    }
    private static readonly string[] StatusKeys=["ToolStatusHint","ViewportDrawingHint","ViewportSingleStageDrawingHint","ViewportProfileDrawingHint","CalculatingPreview","PreviewReadyStatus",
        "EmptyPreviewStatus","CommittedStatus","CanceledStatus","HistoryCursorHint","LinkedSketchHint","PickProfile","EditingFeatureStatus","HistoryEditRequiresEnd",
        "UnsupportedFeatureEdit","ViewportPlaneUnavailable","ViewportDrawingReadOnly","ViewportDrawingRolledBack"];
    /// <summary>After a language change: the labels, the automatic object name and a status text that came from the resources.</summary>
    public void RefreshLanguage()
    {
        RefreshScaleSummaryLanguage();
        foreach(var name in new[]{nameof(ViewportDrawingLabel),nameof(ViewportDrawingHint),nameof(ModelingHint),nameof(SizeXLabel),nameof(SizeYLabel),nameof(SizeZLabel),nameof(SizeWLabel),nameof(ProfileInputHint),nameof(TargetPartHint)})
            OnPropertyChanged(name);
        // Renaming drops a pending preview, so a name waiting in one keeps the language it was made in.
        if(EditingFeature is null&&!IsWorking&&!HasPreview&&HasAutomaticObjectName)SetAutomaticObjectName();
        foreach(var key in StatusKeys)
            foreach(var culture in new[]{System.Globalization.CultureInfo.InvariantCulture,System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),System.Globalization.CultureInfo.GetCultureInfo("ja-JP")})
                if(Strings.ResourceManager.GetString(key,culture) is {} old&&old==ToolStatus){ToolStatus=Strings.ResourceManager.GetString(key,Strings.Culture)??old;return;}
    }
    public bool HasSizeX=>IsPrimitiveKind(ToolKind);
    public bool HasSizeY=>SizeYLabel is not null;
    public bool HasSizeZ=>SizeZLabel is not null&&UsesExtrusionDistance;
    public bool HasSizeW=>SizeWLabel is not null;
    public string ViewportDrawingHint=>Strings.ResourceManager.GetString(ToolKind is "Extrude" or "Revolve"?"ViewportProfileDrawingHint":ToolKind is "Sphere" or "Torus"?"ViewportSingleStageDrawingHint":"ViewportDrawingHint",Strings.Culture)??"Click to set the dimensions.";
    /// <summary>
    /// What the form says under the tool's name (2026-12-05: it has no buttons, so it says which keys keep and give up): how to
    /// draw while the tool is drawn in the view, else how values typed for a new body or changed in a feature are kept.
    /// </summary>
    public string ModelingHint=>EditingFeature is not null?Strings.ModelingEditHint:IsViewportConstructing?ViewportDrawingHint:Strings.ModelingValuesHint;
    public event EventHandler? ViewportSettingsChanged;
    public async Task SetGridAsync(bool? visible=null,double? spacingMm=null,bool? snap=null,
        CancellationToken cancellationToken=default,DocumentCommandExpectation? expectation=null)
    {
        if(IsDetached||RefuseEdit())return;
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,detachCancellation.Token);
        await gridEditQueue.WaitAsync(linked.Token);
        try
        {
            if(IsDetached)return;
            var grid=Session.Snapshot.Settings.Grid;
            await Session.ExecuteAsync(DocumentEdits.SetGrid(grid with
            { Visible=visible??grid.Visible, SpacingMm=spacingMm??grid.SpacingMm, Snap=snap??grid.Snap }),linked.Token,expectation);
        }
        finally {gridEditQueue.Release();}
    }
    public async Task SetWorkPlaneAsync(DocumentWorkPlaneSettings plane)
    {
        ArgumentNullException.ThrowIfNull(plane);if(RefuseEdit())return;
        await Session.ExecuteAsync(DocumentEdits.SetSettings(Session.Snapshot.Settings with { WorkPlane=plane }));
    }
    public CadDocumentSession Session {get;}
    public SessionHistoryViewModel History {get;}
    public DocumentReviewViewModel Review {get;}
    /// <summary>The red-line marks of this document's review: session data shown over the 3D views, not part of the document.</summary>
    public ViewMarkupViewModel Markup {get;}=new();
    public IDocumentStorage? ExternalPartStorage {get;}
    public IDocumentFileService? FileService {get;}
    public ICadFileDialogs? ExternalPartFiles {get;}
    public SelectionService Selection {get;}=new();
    private bool drawingDatumPickPending;
    private bool drawingTopologyPick;
    private long drawingPickGeneration;
    private CancellationTokenSource? drawingPickCancellation;
    public event EventHandler<TopologyKind?>? DrawingDatumPickRequested;
    public event EventHandler<AssemblyDatumReference>? DrawingDatumPicked;
    public event EventHandler<DrawingTopologyReference>? DrawingTopologyPicked;
    public event EventHandler<string>? DrawingDatumPickFailed;
    public bool IsDrawingDatumPickPending=>drawingDatumPickPending;
    public void RequestDrawingDatumPick(TopologyKind kind)
        =>RequestDrawingPick(kind,false);
    public void RequestDrawingTopologyPick(TopologyKind kind)
        =>RequestDrawingPick(kind,true);
    public async Task<DrawingHoleEvidence> InspectDrawingHoleAsync(DrawingTopologyReference shaft,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        using var capture=Session.Capture();var current=capture.Snapshot;
        var resolver=kernel as IDrawingHoleResolver??throw CadMessage.Failure("Ui.HoleResolverUnavailable","Current manufacturing hole resolver unavailable.");
        var result=await resolver.ResolveDrawingHoleAsync(current,shaft,Session.Assets,token);
        token.ThrowIfCancellationRequested();
        if(IsDetached||Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        return result;
    }
    public async Task<DrawingPlanarSizeEvidence> InspectDrawingPlanarSizeAsync(DrawingTopologyReference firstFace,
        DrawingTopologyReference secondFace,bool internalWidth,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        using var capture=Session.Capture();var current=capture.Snapshot;
        var resolver=kernel as IDrawingPlanarSizeResolver??throw CadMessage.Failure("Ui.PlanarSizeResolverUnavailable","Original two-face planar size resolver unavailable.");
        var result=await resolver.ResolveDrawingPlanarSizeAsync(current,firstFace,secondFace,internalWidth,Session.Assets,token);
        token.ThrowIfCancellationRequested();
        if(IsDetached||Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        return result;
    }
    private void RequestDrawingPick(TopologyKind kind,bool exactTopology)
    {
        if(IsDetached)return;
        if(kind is not (TopologyKind.Face or TopologyKind.Edge))
            throw new ArgumentOutOfRangeException(nameof(kind));
        CancelDrawingDatumPick();CancelModelPick();
        drawingDatumPickPending=true;drawingTopologyPick=exactTopology;OnPropertyChanged(nameof(CanChangeSelectionLevel));
        drawingPickCancellation=new();
        DrawingDatumPickRequested?.Invoke(this,kind);
    }
    public void CancelDrawingDatumPick()
    {
        bool active=drawingDatumPickPending||drawingPickCancellation is not null;
        drawingPickGeneration++;drawingPickCancellation?.Cancel();drawingPickCancellation?.Dispose();drawingPickCancellation=null;
        drawingDatumPickPending=false;OnPropertyChanged(nameof(CanChangeSelectionLevel));
        if(active)DrawingDatumPickRequested?.Invoke(this,null);
    }
    public async Task ReceiveDrawingDatumPickAsync(OccurrencePath path,BodyId body,int index,string fingerprint)
    {
        if(!drawingDatumPickPending||IsDetached)return;
        long generation=drawingPickGeneration;bool topology=drawingTopologyPick;
        var token=drawingPickCancellation?.Token??CancellationToken.None;
        drawingDatumPickPending=false;OnPropertyChanged(nameof(CanChangeSelectionLevel));
        try
        {
            using var capture=Session.Capture();var current=capture.Snapshot;
            if(topology)
            {
                var resolver=kernel as IDrawingTopologyResolver??throw CadMessage.Failure("Ui.DrawingAttachmentResolverUnavailable","Exact drawing attachment resolver unavailable.");
                var reference=await resolver.ResolveDrawingTopologyAsync(current,path,body,index,fingerprint,Session.Assets,token);
                if(IsDetached||generation!=drawingPickGeneration||token.IsCancellationRequested)return;
                if(Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
                DrawingTopologyPicked?.Invoke(this,reference);
            }
            else
            {
                var resolver=kernel as IAssemblyDatumResolver??throw CadMessage.Failure("Ui.AnalyticDatumResolverUnavailable","Analytic datum resolver unavailable.");
                var datum=await resolver.ResolveAssemblyDatumAsync(current,path,body,index,fingerprint,Session.Assets,token);
                if(IsDetached||generation!=drawingPickGeneration||token.IsCancellationRequested)return;
                if(Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
                DrawingDatumPicked?.Invoke(this,datum);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception error){if(!IsDetached&&generation==drawingPickGeneration)DrawingDatumPickFailed?.Invoke(this,CadMessageText.Of(error));}
        finally{if(generation==drawingPickGeneration){drawingPickCancellation?.Dispose();drawingPickCancellation=null;}}
    }
    public void RejectDrawingDatumPick(string message)
    {CancelDrawingDatumPick();if(!IsDetached)DrawingDatumPickFailed?.Invoke(this,message);}
    public InstancePlacementViewModel Placement {get;}
    public AssemblyConstraintsViewModel AssemblyConstraints {get;}
    public ObservableCollection<PartDefinition> TargetParts {get;}=[];
    public ObservableCollection<CadLayer> CreationLayers {get;}=[];
    public ObservableCollection<CadMaterial> CreationMaterials {get;}=[];
    [ObservableProperty] private SketchId? selectedSketchId;
    [ObservableProperty] private SketchProfileChoice? selectedSketchProfile;
    [ObservableProperty] private bool useLinkedSketch;
    public bool IsProfileTool=>ToolKind is "Extrude" or "Revolve";
    public bool IsFrozenProfile=>!UseLinkedSketch||!IsProfileTool;
    public string ProfileInputHint=>UseLinkedSketch?Strings.LinkedSketchHint:preservedCurveProfile is null?Strings.FrozenPolygon:Strings.FrozenCurveProfile;
    public ObservableCollection<SketchProfileChoice> SketchProfiles {get;}=[];
    public ObservableCollection<SketchHoleChoice> SketchHoleChoices {get;}=[];
    public ObservableCollection<SketchPolygonHoleChoice> SketchPolygonHoleChoices {get;}=[];
    public ObservableCollection<SketchPolygonHoleChoice> SketchMixedHoleChoices {get;}=[];
    public ObservableCollection<SketchHoleChoice> SketchSplineHoleChoices {get;}=[];
    private SketchProfileReference? autoNestedSource;
    [ObservableProperty] private string autoNestStatus=string.Empty;
    public ObservableCollection<SketchHoleChoice> SketchIslandCircleChoices {get;}=[];
    public ObservableCollection<SketchPolygonHoleChoice> SketchIslandPolygonChoices {get;}=[];
    public ObservableCollection<SketchPolygonHoleChoice> SketchIslandMixedChoices {get;}=[];
    public bool CanChooseSketchProfile=>UseLinkedSketch&&(EditingFeature is null||
        Session.Snapshot.Features[EditingFeature.Value].Recipe is ExtrudeRecipe);
    public bool CanChooseSketchHoles=>CanChooseSketchProfile&&IsProfileTool&&
        SelectedSketchProfile is {} selected&&selected.Source.ArcId is null&&selected.Source.BezierId is null;
    public bool CanChangeSketchAssociation=>EditingFeature is null;
    [ObservableProperty] private DefinitionId? selectedTargetPart;
    [ObservableProperty] private LayerId? selectedCreationLayer;
    [ObservableProperty] private MaterialId? selectedCreationMaterial;
    public bool IsCreating=>EditingFeature is null;
    public string TargetPartHint=>TargetParts.Count==0?Strings.FirstPartCreatedAutomatically:Strings.SharedPartEditingHint;
    public string ContentId=>Id;
    /// <summary>The current document scene before exploded-view displacement (includes non-destructive sheet-metal flattening).</summary>
    public CadScene AssembledScene
    {
        get
        {
            var current=Session.DisplaySnapshot;
            var assembled=cachedScene is {} cached&&cached.StateId==current.StateId
                ?cached:cachedScene=CadScene.FromDocument(current);
            return ApplySheetMetalFlat(assembled);
        }
    }
    public CadScene Scene
    {
        get
        {
            var shaped=AssembledScene;
            return ExplodeFactor>0?Explode(shaped,ExplodeFactor,Session.DisplaySnapshot.ExplodedViews.ActiveView):shaped;
        }
    }
    public CadScene? PreviewScene {get;private set;}
    public DocumentScaleReport ScaleReport=>scaleReport;
    public string ScaleSummary=>string.Format(Strings.ResourceManager.GetString("DocumentScaleFormat",Strings.Culture)
        ??"{0} definitions · {1} instances · {2} unique assets ({3:F1} MiB)",
        scaleReport.Definitions,scaleReport.Occurrences,scaleReport.UniqueAssets,
        scaleReport.AssetBytes/1048576d);
    public void RefreshScaleSummaryLanguage(){OnPropertyChanged(nameof(ScaleSummary));History.Refresh();Review.RefreshLanguage();}
    public CadCamera? Camera {get;set;}
    public CadDisplayMode CurrentDisplayMode {get;private set;}
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand),nameof(BooleanPreviewCommand),nameof(CombineBodiesCommand),nameof(ConfirmCommand))]
    private bool isClosingRequested;
    public event EventHandler? Activated;
    public event EventHandler<FeatureId>? LocalFeatureEditRequested;
    public event EventHandler<FeatureId>? RepetitionEditRequested;
    public event EventHandler<OccurrencePath>? AssemblyRepetitionEditRequested;
    public event EventHandler<FeatureId>? HoleEditRequested;
    public event EventHandler<FeatureId>? ExtrusionEditRequested;
    public event EventHandler<FeatureId>? GuidedEditRequested;
    public event EventHandler<FeatureId>? FaceFeatureEditRequested;
    /// <summary>Scale, split, thicken, draft, thin wall, curve pattern and rib: their numbers are edited in the body edit dialog.</summary>
    public event EventHandler<FeatureId>? BodyFeatureEditRequested;
    public event EventHandler<FeatureId>? SheetMetalEditRequested;
    public event EventHandler<FeatureId>? WeldmentEditRequested;
    public event EventHandler<FeatureId>? ContourLocalEditRequested;
    public event EventHandler? Detaching;
    public bool IsDetached {get;private set;}
    public event EventHandler? CloseRequested;
    public event EventHandler? SceneChanged;
    public event EventHandler? PreviewChanged;
    public event EventHandler? FitRequested;
    /// <summary>After a commit: shows the new or changed bodies, moving the camera only when they are not in view.</summary>
    public event EventHandler? RevealRequested;
    public event EventHandler<CadProjection>? ProjectionRequested;
    public event EventHandler<CadDisplayMode>? DisplayModeRequested;
    public ObservableCollection<ProfilePointViewModel> ProfilePoints {get;}=[new(0,0),new(30,0),new(30,20),new(0,20)];
    [ObservableProperty] private string toolKind="Box";
    [ObservableProperty] private bool isViewportConstructing;
    /// <summary>
    /// What the Properties panel shows the values of in place of the selection (2026-12-04, "平时不应该显示东西吧，进入绘制模式才
    /// 显示吧，也应该显示在属性的那个View吧"): Tool from the start of a body tool, or of the editing of a feature in the panel, until it
    /// is confirmed or cancelled. (A union, difference or intersection is done at once since 2026-12-05 and has no mode.)
    /// </summary>
    [ObservableProperty] private CadModelingMode modelingMode;
    /// <summary>The name of the tool whose values the panel shows: "Box", or "Edit: Box" for a feature that is being edited.</summary>
    public string ModelingTitle=>EditingFeature is null?ToolTitle:string.Format(Strings.ModelingEditTitleFormat,ToolTitle);
    /// <summary>An extrusion or revolution of a sketch is "Extrude" / "Revolve"; of a shape drawn in the view, "Polygon extrude" / "Polygon revolve".</summary>
    private string ToolTitle=>UseLinkedSketch&&IsProfileTool?Strings.ResourceManager.GetString(ToolKind,Strings.Culture)??ToolKind:ToolName(ToolKind);
    [ObservableProperty] private string objectName=ToolName("Box");
    [ObservableProperty] private double sizeX=40;
    [ObservableProperty] private double sizeY=30;
    [ObservableProperty] private double sizeZ=20;
    /// <summary>Fourth primitive dimension: the top width of a wedge (0 = sharp ridge).</summary>
    [ObservableProperty] private double sizeW;
    public static bool IsPrimitiveKind(string kind)=>kind is "Box" or "Cylinder" or "Sphere" or "Cone" or "Torus" or "Wedge";
    [ObservableProperty] private double positionX;
    [ObservableProperty] private double positionY;
    [ObservableProperty] private double positionZ;
    [ObservableProperty] private double angleDegrees=360;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand),nameof(BooleanPreviewCommand),nameof(CombineBodiesCommand),nameof(ConfirmCommand))]
    private bool isWorking;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool hasPreview;
    [ObservableProperty] private string toolStatus=Strings.ToolStatusHint;
    [ObservableProperty] private GeometryAssetRef? previewGeometry;
    [ObservableProperty] private FeatureId? editingFeature;
    public bool IsReadOnly=>!Session.Snapshot.Extensions.IsDefaultOrEmpty||Session.IsRolledBack;
    /// <summary>Whether the document carries data this version does not know, which keeps it read-only even at the end of its history.</summary>
    public bool IsExtensionReadOnly=>!Session.Snapshot.Extensions.IsDefaultOrEmpty;
    /// <summary>
    /// Whether the feature can be edited now: at the end of the history, or, while it is rolled back, when the feature is above the
    /// cursor (P13). 2026-12-14 audit: the editors' windows were refused by <see cref="IsReadOnly"/> while rolled back, though the
    /// commands support the edit.
    /// </summary>
    public bool CanEditFeatureInHistory(FeatureId id)=>!IsExtensionReadOnly&&Session.Snapshot.Features.ContainsKey(id)&&IsEditableAtCursor(id);
    /// <summary>
    /// Whether the feature is above the cursor while the history is rolled back (always true at its end). The editors list only these
    /// for editing: an edit committed while rolled back keeps the cursor and is not refused for a feature below it.
    /// </summary>
    public bool IsEditableAtCursor(FeatureId id)=>Session.FeatureCursor is not {} cursor||EditFeatureBeforeCursorCommand.CanEdit(Session.Snapshot,cursor,id);
    /// <summary>A command editing <paramref name="edited"/>, made an edit above the cursor while the history is rolled back.</summary>
    public ICadDocumentCommand AtHistoryCursor(ICadDocumentCommand command,FeatureId edited)=>
        Session.FeatureCursor is {} cursor?new EditFeatureBeforeCursorCommand(command,cursor,edited):command;
    /// <summary>
    /// Whether a feature added at the rollback bar goes in series (2026-12-14): the features that built on the one before the bar then
    /// build on the new one. Otherwise it is a branch beside them, which leaves them as they are.
    /// </summary>
    [ObservableProperty] private bool insertsInSeries;
    partial void OnInsertsInSeriesChanged(bool value)=>InvalidatePreview();
    /// <summary>When enabled, unambiguous face/edge topology references are automatically re-matched across parametric rebuilds.</summary>
    public bool AutoRematchTopology
    {
        get=>Session.AutoRematchTopology;
        set{if(Session.AutoRematchTopology!=value){Session.AutoRematchTopology=value;OnPropertyChanged();}}
    }

    public CadDocumentViewModel(CadDocumentSession session,IGeometryKernel kernel,ICadMessageLog log,
        IDocumentStorage? externalPartStorage=null,ICadFileDialogs? externalPartFiles=null,IDocumentFileService? fileService=null)
    {
        Session=session;History=new(this);observedSnapshot=session.Snapshot;scaleReport=DocumentScaleReport.Measure(session.Snapshot,session.Assets);
        this.kernel=kernel;this.log=log;
        Selection.Changed+=RecordSelection;
        Review=new(this,kernel);Review.PropertyChanged+=OnReviewPropertyChanged;
        ExternalPartStorage=externalPartStorage;ExternalPartFiles=externalPartFiles;
        FileService=fileService;
        Id="document."+Guid.NewGuid().ToString("N");Context=this;
        Session.Changed+=OnDocumentChanged;Session.StatusChanged+=OnSessionStatus;
        Session.ObserverFailed+=OnObserverFailed;
        PropertyChanged+=OnPropertiesChanged;
        foreach(var p in ProfilePoints)p.PropertyChanged+=OnProfilePointChanged;
        ProfilePoints.CollectionChanged+=(_,e)=>
        {
            if(e.OldItems is not null)foreach(ProfilePointViewModel p in e.OldItems)p.PropertyChanged-=OnProfilePointChanged;
            if(e.NewItems is not null)foreach(ProfilePointViewModel p in e.NewItems)p.PropertyChanged+=OnProfilePointChanged;
            InvalidatePreview();
        };
        Placement=new(this);AssemblyConstraints=new(this);AssemblyConstraints.DatumPickRequested+=OnAssemblyDatumPickRequested;AssemblyConstraints.PropertyChanged+=OnAssemblyPropertyChanged;RefreshTargets();UpdateTitle();
    }
    public override void OnSelected(){Activated?.Invoke(this,EventArgs.Empty);}
    public override bool OnClose(){if(allowClose)return true;CloseRequested?.Invoke(this,EventArgs.Empty);return false;}
    public void PermitClose()=>allowClose=true;
    public void FitView()=>FitRequested?.Invoke(this,EventArgs.Empty);
    /// <summary>
    /// What a commit asks of the view. Every commit used to fit the whole scene, so the camera jumped each time a body was
    /// drawn or a feature confirmed (2026-11-30); now it keeps the view the user chose unless the result is out of it.
    /// </summary>
    public void RevealResult()=>RevealRequested?.Invoke(this,EventArgs.Empty);
    public void SetView(CadProjection projection)=>ProjectionRequested?.Invoke(this,projection);
    public void SetDisplay(CadDisplayMode mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode));
        CurrentDisplayMode=mode;OnPropertyChanged(nameof(CurrentDisplayMode));DisplayModeRequested?.Invoke(this,mode);
    }
    /// <summary>A view command the 3D views carry out (zoom, zoom window, turn, projection, picture of the view).</summary>
    public event EventHandler<CadViewRequest>? ViewRequested;
    /// <summary>The views draw in perspective; otherwise parallel. A new view starts as the application settings say and reports it here.</summary>
    public bool IsPerspective {get;private set;}
    /// <summary>A move or a turn steered from the keyboard is in progress in a view (2026-12-04); the status bar shows its keys.</summary>
    public bool IsKeyedTransform {get;private set;}
    /// <summary>A view says that its keyed move or turn began or ended.</summary>
    public void ReportKeyedTransform(bool active)
    {
        if(IsKeyedTransform==active)return;
        IsKeyedTransform=active;OnPropertyChanged(nameof(IsKeyedTransform));
    }
    /// <summary>The next left drag in a view zooms to the dragged window instead of selecting.</summary>
    public bool IsZoomWindowPending {get;private set;}
    /// <summary>Switches every view of this document between parallel and perspective projection; the camera keeps its place.</summary>
    public void SetPerspective(bool perspective)
    {
        ReportPerspective(perspective);ViewRequested?.Invoke(this,new CadViewRequest.Projection(perspective));
    }
    /// <summary>What a view shows after it set its own projection (a new view's default, a restored camera): the ribbon's switch follows.</summary>
    public void ReportPerspective(bool perspective)
    {
        if(IsPerspective==perspective)return;
        IsPerspective=perspective;OnPropertyChanged(nameof(IsPerspective));
    }
    /// <summary>Zooms the active view about its centre; a factor above 1 comes closer.</summary>
    public void ZoomView(double factor)
    {
        if(!double.IsFinite(factor)||factor<=0)throw new ArgumentOutOfRangeException(nameof(factor));
        ViewRequested?.Invoke(this,new CadViewRequest.Zoom(factor));
    }
    /// <summary>Turns the active view about its target by a step, in degrees about the vertical and about the view's horizontal.</summary>
    public void OrbitView(double yawDegrees,double pitchDegrees)=>ViewRequested?.Invoke(this,new CadViewRequest.Orbit(yawDegrees,pitchDegrees));
    /// <summary>Turns the picture of the active view about its line of sight; a positive angle turns it counter-clockwise.</summary>
    public void RollView(double degrees)=>ViewRequested?.Invoke(this,new CadViewRequest.Roll(degrees));
    /// <summary>Moves the camera of the active view sideways and up by parts of the height of what it shows.</summary>
    public void PanView(double right,double up)=>ViewRequested?.Invoke(this,new CadViewRequest.Pan(right,up));
    /// <summary>Turns the active view to look straight at the plane through a point with a normal (see <see cref="DocumentReviewViewModel"/>'s facing of a clicked plane).</summary>
    public void AlignViewTo(Vector3d point,Vector3d normal)=>ViewRequested?.Invoke(this,new CadViewRequest.Align(point,normal));
    /// <summary>Asks the active view to start a move along an axis of what its gizmo stands on, as its G key does.</summary>
    public void RequestKeyedMove()=>ViewRequested?.Invoke(this,new CadViewRequest.StartKeyed(Cadoryx.Rendering.KeyedTransformKind.Move));
    /// <summary>The active view turns about the vertical by itself (2026-12-04, FreeCAD's "Turntable").</summary>
    public bool IsTurntable {get;private set;}
    /// <summary>Starts or stops the turning of the active view; a view that stops it by itself (Esc, a mouse button) says so here too.</summary>
    public void SetTurntable(bool turning)
    {
        if(IsTurntable==turning)return;
        IsTurntable=turning;OnPropertyChanged(nameof(IsTurntable));
        ViewRequested?.Invoke(this,new CadViewRequest.Turntable(turning));
    }
    private Cadoryx.Rendering.CadCamera? workingView;
    /// <summary>A view is remembered for <see cref="RecallWorkingView"/>.</summary>
    public bool HasWorkingView=>workingView is not null;
    /// <summary>
    /// Remembers the active view as it is now (2026-12-04, FreeCAD's "Store working view"): one view a document, kept until the
    /// document is closed and not saved with it. False when no view could tell its camera.
    /// </summary>
    public bool StoreWorkingView()
    {
        var capture=new CadViewRequest.Capture();ViewRequested?.Invoke(this,capture);
        if(capture.Camera is null)return false;
        workingView=capture.Camera;OnPropertyChanged(nameof(HasWorkingView));return true;
    }
    /// <summary>Takes the active view back to the remembered one. False when none is remembered.</summary>
    public bool RecallWorkingView()
    {
        if(workingView is null)return false;
        ViewRequested?.Invoke(this,new CadViewRequest.Restore(workingView));return true;
    }
    /// <summary>Arms the zoom window in every view; the first window dragged, or <see cref="EndZoomWindow"/>, ends it.</summary>
    public void BeginZoomWindow()
    {
        EndSelectionShape();
        IsZoomWindowPending=true;OnPropertyChanged(nameof(IsZoomWindowPending));
        ViewRequested?.Invoke(this,new CadViewRequest.ZoomWindow(true));
    }
    /// <summary>Ends an armed zoom window (it was dragged in a view, or cancelled). True when one was armed.</summary>
    public bool EndZoomWindow()
    {
        if(!IsZoomWindowPending)return false;
        IsZoomWindowPending=false;OnPropertyChanged(nameof(IsZoomWindowPending));
        ViewRequested?.Invoke(this,new CadViewRequest.ZoomWindow(false));
        return true;
    }
    /// <summary>A walk through the model is going on in one of the views (2026-12-05).</summary>
    public bool IsWalking {get;private set;}
    /// <summary>
    /// Begins a walk in the view used last. False, and no walk, while a tool draws in the view or a move is steered from the
    /// keyboard, or when no view took it. <see cref="EndWalk"/> ends it.
    /// </summary>
    public bool BeginWalk()
    {
        if(IsWalking)return true;
        if(IsViewportConstructing||IsViewportSketching||IsKeyedTransform)return false;
        EndZoomWindow();EndSelectionShape();
        var request=new CadViewRequest.Walk(true,true);ViewRequested?.Invoke(this,request);
        if(!request.Done)return false;
        IsWalking=true;OnPropertyChanged(nameof(IsWalking));
        return true;
    }
    /// <summary>Ends the walk: the view stays where it is, or goes back to where the walk began. True when one was going on.</summary>
    public bool EndWalk(bool keep)
    {
        if(!IsWalking)return false;
        IsWalking=false;OnPropertyChanged(nameof(IsWalking));
        ViewRequested?.Invoke(this,new CadViewRequest.Walk(false,keep));
        return true;
    }
    /// <summary>The outline the next selection in the views is drawn with: a lasso, the circle, or none (2026-12-05).</summary>
    public Cadoryx.Rendering.CadSelectionShape SelectionShape {get;private set;}
    /// <summary>
    /// Arms the lasso or the circle in every view. False, and nothing armed, while a tool draws in the view or a sketch is drawn:
    /// the left button is theirs. A drawn lasso, or <see cref="EndSelectionShape"/>, ends it.
    /// </summary>
    public bool BeginSelectionShape(Cadoryx.Rendering.CadSelectionShape shape)
    {
        if(shape==Cadoryx.Rendering.CadSelectionShape.None){EndSelectionShape();return true;}
        if(IsViewportConstructing||IsViewportSketching||IsKeyedTransform)return false;
        EndZoomWindow();
        SelectionShape=shape;OnPropertyChanged(nameof(SelectionShape));
        ViewRequested?.Invoke(this,new CadViewRequest.SelectShape(shape));
        return true;
    }
    /// <summary>Ends an armed lasso or circle. True when one was armed.</summary>
    public bool EndSelectionShape()
    {
        if(SelectionShape==Cadoryx.Rendering.CadSelectionShape.None)return false;
        SelectionShape=Cadoryx.Rendering.CadSelectionShape.None;OnPropertyChanged(nameof(SelectionShape));
        ViewRequested?.Invoke(this,new CadViewRequest.SelectShape(Cadoryx.Rendering.CadSelectionShape.None));
        return true;
    }
    /// <summary>
    /// Writes the active view as it is drawn to a PNG, JPEG or BMP file. Returns false when no view took the request (the
    /// document has none open).
    /// </summary>
    public bool SaveViewImage(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var request=new CadViewRequest.SaveImage(path);ViewRequested?.Invoke(this,request);return request.Done;
    }
    /// <summary>Puts the active view as it is drawn on the clipboard. Returns false when no view took the request.</summary>
    public bool CopyViewImage()
    {
        var request=new CadViewRequest.CopyImage();ViewRequested?.Invoke(this,request);return request.Done;
    }
    /// <summary>
    /// Writes the active view, on white, to a one-page PDF. Returns false when no view took the request; a file that could not
    /// be written is thrown.
    /// </summary>
    public bool SaveViewPdf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var request=new CadViewRequest.SavePdf(path,Title);ViewRequested?.Invoke(this,request);
        if(request.Error is {} error)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return request.Done;
    }
    /// <summary>
    /// Prints the active view, on white. Done is false when no view took the request; Printer is the printer the page went to,
    /// null when the user gave up in the printer dialog. A printer's failure is thrown.
    /// </summary>
    public (bool Done,string? Printer) PrintView()
    {
        var request=new CadViewRequest.Print(Title);ViewRequested?.Invoke(this,request);
        if(request.Error is {} error)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return(request.Done,request.Printer);
    }
    public void StartTool(string kind)
    {
        if(RefuseEdit())return;
        if(IsViewportSketching)CancelViewportSketch();
        DeactivateOtherPanelTools(this);
        preservedCurveProfile=null;originalRevolveAngle=null;independentRevolveAxis=null;SelectedRevolveAxis=null;RefreshRevolveAxes();OnPropertyChanged(nameof(CanEditProfilePoints));
        if(ProfilePoints.Count<3){ProfilePoints.Clear();foreach(var p in new[]{new Point2d(0,0),new(30,0),new(30,20),new(0,20)})ProfilePoints.Add(new(p.X,p.Y));}
        IsViewportConstructing=false;InvalidatePreview();EditingFeature=null;UseLinkedSketch=false;SelectedSketchProfile=null;placementRotation=Quaterniond.Identity;bool sameKind=ToolKind==kind;ToolKind=kind;if(sameKind)ApplyDefaultSizes(kind);SetAutomaticObjectName();ToolStatus=Strings.ToolStatusHint;
        if(Selection.Items.FirstOrDefault() is {} selection)SelectedTargetPart=Session.Snapshot.Bodies[selection.BodyId].PartId;
        else if(Selection.Occurrence is {} path&&Session.Snapshot.Definitions[OccurrencePlacement.Resolve(Session.Snapshot,path).Slot.DefinitionId] is PartDefinition part)SelectedTargetPart=part.Id;
        ResetExtrusionEnd();ResetRevolveEnd();ResetHelix();ResetSheetMetalForm();
        BeginViewportConstruction();
        // A document that cannot be changed gets no tool; one whose history is rolled back takes a body typed in at the cursor.
        ModelingMode=IsViewportConstructing||CanPreview()?CadModelingMode.Tool:CadModelingMode.None;
        AdoptToolPrompt();
        ResetParameterLinks(null);IsPreviewWanted=false;
        // 2026-12-10: the forming tool picks its face and places in the main view at once.
        if(IsSheetMetalFormTool&&ModelingMode==CadModelingMode.Tool){ToolStatus=Strings.SheetMetalFormPickFaceHint;StartSheetMetalFormPick();}
    }
    [RelayCommand] public void BeginViewportConstruction()
    {
        if(RefuseEdit())return;
        if(IsReadOnly&&IsDrawingKind(ToolKind))
        {ToolStatus=Strings.ResourceManager.GetString(Session.Snapshot.Extensions.IsDefaultOrEmpty?"ViewportDrawingRolledBack":"ViewportDrawingReadOnly",Strings.Culture)!;return;}
        if(IsReadOnly||EditingFeature is not null||!IsDrawingKind(ToolKind))return;
        InvalidatePreview();constructionStage=0;EndSelectionShape();EndWalk(true);IsViewportConstructing=true;
        ToolStatus=ViewportDrawingHint;
    }
    public void CancelViewportConstruction()
    {constructionStage=0;IsViewportConstructing=false;InvalidatePreview();}
    /// <summary>
    /// A value of the tool was typed in the form while the tool waited to be drawn in the view: the drawing is given up, and the
    /// typed values are the tool's, previewed by themselves and kept by Enter. 2026-12-06: since the form lost its "Calculate
    /// preview" button (12-05) a typed size did nothing until the shape was drawn with the mouse, which then overwrote it; "Box,
    /// type three sizes, Enter" and "Extrude sketch, type the distance, Enter" did not work any more.
    /// </summary>
    public void UseTypedValues()
    {
        if(ModelingMode==CadModelingMode.Tool&&IsViewportConstructing&&ToolKind!=ViewportSketchKind)CancelViewportConstruction();
    }
    public (GeometryRecipe? Ghost,bool PreviewNow) ConstructionPointer(Vector3d point,int x,int y,double pixelsPerMm,bool click)
    {
        if(!IsViewportConstructing||ToolKind==ViewportSketchKind)return(null,false);
        updatingFromViewport=true;
        try
        {
            bool primitive=IsPrimitiveKind(ToolKind);
            bool rectangular=ToolKind is "Box" or "Wedge";
            // Spheres and tori are fully defined by the planar drag; the others still need a height.
            bool singleStage=ToolKind is "Sphere" or "Torus";
            if(constructionStage==0)
            {
                if(!click)return(null,false);
                if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)||!double.IsFinite(point.Z))return(null,false);
                constructionAnchor=point;constructionBaseY=y;constructionStartX=x;constructionScale=pixelsPerMm;constructionStage=1;RefreshProfileOverlay();
                constructionOccurrence=TargetOccurrenceTransform();
                if(!UseLinkedSketch){SetConstructionPosition(point);placementRotation=constructionOccurrence.Rotation.Inverse()*WorkPlaneSettings.Rotation;}
                return(null,false);
            }
            if(constructionStage==1&&primitive)
            {
                var anchor=WorkPlaneSettings.ToLocal(constructionAnchor);
                var local=WorkPlaneSettings.ToLocal(point);
                double dx=local.X-anchor.X,dy=local.Y-anchor.Y;
                if(!double.IsFinite(dx)||!double.IsFinite(dy))return(null,false);
                double rawWidth=Math.Abs(dx),rawDepth=Math.Abs(dy),rawRadius=Math.Sqrt(dx*dx+dy*dy);
                if(!double.IsFinite(rawRadius)||rawWidth>MaxConstructionDimensionMm||rawDepth>MaxConstructionDimensionMm||rawRadius>MaxConstructionDimensionMm)
                    return(null,false);
                double radius=Math.Clamp(rawRadius,0.001,MaxConstructionDimensionMm);
                if(rectangular)
                {
                    var corner=WorkPlaneSettings.ToWorld(Math.Min(local.X,anchor.X),Math.Min(local.Y,anchor.Y));
                    SetConstructionPosition(corner);constructionHeightBase=corner;
                    SizeX=Math.Clamp(rawWidth,0.001,MaxConstructionDimensionMm);SizeY=Math.Clamp(rawDepth,0.001,MaxConstructionDimensionMm);
                    if(ToolKind=="Wedge")SizeW=Math.Clamp(SizeW,0,SizeX);
                }
                else
                {
                    SetConstructionPosition(constructionAnchor);constructionHeightBase=constructionAnchor;SizeX=radius;
                    if(ToolKind=="Cone"&&(!(SizeY>=0&&SizeY<SizeX)||Math.Abs(SizeX-SizeY)<=1e-6*Math.Max(1,Math.Max(SizeX,SizeY))))SizeY=0;
                    if(ToolKind=="Torus")SizeY=radius>0.004?Math.Clamp(radius/4,0.001,radius-0.001):0.0005;
                }
                bool valid=rectangular?rawWidth>0.001&&rawDepth>0.001:ToolKind=="Torus"?rawRadius>0.004&&SizeY<SizeX:rawRadius>0.001;
                if(click&&valid&&singleStage){constructionStage=0;IsViewportConstructing=false;return(null,true);}
                if(click&&valid)
                {
                    constructionStage=2;constructionBaseY=y;constructionScale=pixelsPerMm;
                }
                return(valid?TryConstructionGhost():null,false);
            }
            if(constructionStage==1&&!primitive)
            {
                double measure=ToolKind=="Extrude"?Math.Abs(y-constructionBaseY)/Math.Max(constructionScale,0.01):Math.Abs(x-constructionStartX)*0.5;
                if(!double.IsFinite(measure))return(null,false);
                measure=Math.Min(measure,MaxConstructionDimensionMm);
                if(ToolKind=="Extrude")SizeZ=Math.Max(0.001,measure);
                else AngleDegrees=Math.Clamp(measure,0.01,360);
                if(click&&measure>0.001){constructionStage=0;IsViewportConstructing=false;return(null,true);}
                return(TryProfileConstructionGhost(),false);
            }
            double signedHeight=(constructionBaseY-y)/Math.Max(constructionScale,0.01);
            if(!double.IsFinite(signedHeight))return(null,false);
            signedHeight=Math.Clamp(signedHeight,-MaxConstructionDimensionMm,MaxConstructionDimensionMm);
            if(SnapToGrid)signedHeight=Math.Round(signedHeight/GridSpacingMm)*GridSpacingMm;
            double absHeight=Math.Abs(signedHeight);
            SizeZ=Math.Clamp(absHeight,0.001,MaxConstructionDimensionMm);
            var origin=constructionHeightBase+WorkPlaneSettings.Normal*Math.Min(0,signedHeight);
            SetConstructionPosition(origin);
            if(click&&absHeight>0.001){constructionStage=0;IsViewportConstructing=false;return(null,true);}
            return(absHeight>0.001?TryConstructionGhost():null,false);
        }
        finally{updatingFromViewport=false;}
    }
    private void SetConstructionPosition(Vector3d world)
    {
        var local=constructionOccurrence.Inverse().Apply(world);
        PositionX=local.X;PositionY=local.Y;PositionZ=local.Z;
    }
    // The occurrence of the target part the user drew on: the selected one, otherwise the part's only occurrence.
    // A part shown more than once with nothing selected keeps its own coordinates (there is no single placement).
    private RigidTransform3d TargetOccurrenceTransform()
    {
        if(SelectedTargetPart is not {} part)return RigidTransform3d.Identity;
        var snapshot=Session.Snapshot;
        try
        {
            if(Selection.Occurrence is {} path&&snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(path)) is {} chosen&&chosen.DefinitionId==part)
                return chosen.WorldTransform;
            var matches=snapshot.EnumerateOccurrences().Where(o=>o.DefinitionId==part).Take(2).ToArray();
            return matches.Length==1?matches[0].WorldTransform:RigidTransform3d.Identity;
        }
        catch(CadValidationException){return RigidTransform3d.Identity;}
    }
    private GeometryRecipe? TryConstructionGhost()
    {
        try{var recipe=Recipe();recipe.Validate();return recipe;}
        catch(CadValidationException){return null;}
    }
    private GeometryRecipe? TryProfileConstructionGhost()
    {
        // An unselected or temporarily invalid profile must not abort the pointer gesture.
        if(UseLinkedSketch&&SelectedSketchProfile is null)return null;
        return TryConstructionGhost();
    }
    public void EditAssemblyRepetition(OccurrencePath path)
    {
        if(IsReadOnly||IsClosingRequested)return;
        OccurrencePlacement.Resolve(Session.Snapshot,path);AssemblyRepetitionEditRequested?.Invoke(this,path);
    }
    /// <summary>
    /// An extrusion the tool form cannot edit (an end condition it does not offer, or a profile of curves without its sketch): the
    /// extrusion editor edits it.
    /// </summary>
    private bool IsFrozenExtrusion(FeatureDefinition feature)=>feature.Recipe is ExtrudeRecipe extrusion&&
        (extrusion.Options is {} options&&!FormCanEdit(options)||feature.SketchSource is null&&
         (extrusion.Profile.Circle is not null||extrusion.Profile.Arc is not null||extrusion.Profile.Bezier is not null||extrusion.Profile.Spline is not null||
          !extrusion.Profile.BoundaryCurves.IsEmpty||!extrusion.Profile.Holes.IsEmpty||!extrusion.Profile.PolygonHoles.IsEmpty||!extrusion.Profile.MixedHoles.IsEmpty||
          !extrusion.Profile.SplineHoles.IsEmpty||!extrusion.Profile.Islands.IsEmpty));
    /// <summary>Whether <see cref="EditFeature"/> opens the feature's values in the Properties panel (not in an editor of its own).</summary>
    private bool OpensInForm(FeatureDefinition feature)=>feature.Recipe is BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or RevolveRecipe or HelixRecipe or SpringRecipe or SheetMetalFormRecipe||
        feature.Recipe is ExtrudeRecipe&&!IsFrozenExtrusion(feature);
    public void EditFeature(FeatureId id)
    {
        // While the history is rolled back, any feature above the cursor (panel form or editor window) can be edited and keeps the cursor.
        if(Session.FeatureCursor is {} rolledBack&&!EditFeatureBeforeCursorCommand.CanEdit(Session.Snapshot,rolledBack,id))
        {ToolStatus=Strings.HistoryEditRequiresEnd;return;}
        var feature=Session.Snapshot.Features[id];IsViewportConstructing=false;InvalidatePreview();ModelingMode=CadModelingMode.None;EditingFeature=id;SelectedTargetPart=feature.PartId;ObjectName=feature.Name;
        if(feature.Recipe is RepetitionRecipe or HolePatternRecipe or ExtrusionPatternRecipe or FeaturePatternRecipe){EditingFeature=null;RepetitionEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is HoleRecipe or ThreadFeatureRecipe){EditingFeature=null;HoleEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is SheetMetalRecipe){EditingFeature=null;SheetMetalEditRequested?.Invoke(this,id);return;}
        // A solid converted to sheet metal (2026-12-10) opens its values in the Properties panel, as the tool that made it.
        if(feature.Recipe is SheetMetalConversionRecipe){EditingFeature=null;SheetMetalConversionTool.Edit(id);return;}
        // 2026-12-10: a sketched bend opens its tool again with its values, in the Properties panel.
        if(feature.Recipe is SheetMetalSketchedBendRecipe){EditingFeature=null;SketchedBend.Edit(id);return;}
        // 2026-12-10: an edge flange opens its tool with its values in the Properties panel.
        if(feature.Recipe is SheetMetalEdgeFlangeRecipe){EditingFeature=null;EdgeFlangeTool.Edit(id);return;}
        if(feature.Recipe is StructuralMemberRecipe or FilletWeldRecipe or Sketch3DRecipe or PipeRecipe){EditingFeature=null;WeldmentEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is ShellRecipe or DraftRecipe or SolidOffsetRecipe or PlanarPushPullRecipe or DefeatureRecipe or FaceOffsetRecipe or FaceFilletRecipe or FullRoundFilletRecipe){EditingFeature=null;FaceFeatureEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is ContourLocalRecipe){EditingFeature=null;ContourLocalEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is ScaleRecipe or SplitRecipe or ThickenRecipe or SideDraftRecipe or ThinWallRecipe or CurvePatternRecipe or RibRecipe)
        {EditingFeature=null;BodyFeatureEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is SweepRecipe or LoftRecipe){EditingFeature=null;GuidedEditRequested?.Invoke(this,id);return;}
        if(IsFrozenExtrusion(feature))
        {EditingFeature=null;ExtrusionEditRequested?.Invoke(this,id);return;}
        if(feature.Recipe is LocalFeatureRecipe or HistoryFilletRecipe or HistoryChamferRecipe)
        {
            EditingFeature=null;
            LocalFeatureEditRequested?.Invoke(this,id);
            return;
        }
        switch(feature.Recipe)
        {
            case BoxRecipe b:ToolKind="Box";SizeX=b.X;SizeY=b.Y;SizeZ=b.Z;SetPosition(b.Placement);break;
            case CylinderRecipe c:ToolKind="Cylinder";SizeX=c.Radius;SizeZ=c.Height;SetPosition(c.Placement);break;
            case SphereRecipe sp:ToolKind="Sphere";SizeX=sp.Radius;SetPosition(sp.Placement);break;
            case ConeRecipe k:ToolKind="Cone";SizeX=k.BottomRadius;SizeY=k.TopRadius;SizeZ=k.Height;SetPosition(k.Placement);break;
            case TorusRecipe t:ToolKind="Torus";SizeX=t.MajorRadius;SizeY=t.MinorRadius;SetPosition(t.Placement);break;
            case WedgeRecipe w:ToolKind="Wedge";SizeX=w.X;SizeY=w.Y;SizeZ=w.Z;SizeW=w.TopX;SetPosition(w.Placement);break;
            case ExtrudeRecipe e:ToolKind="Extrude";if(e.Distance>0)SizeZ=e.Distance;SetPosition(e.Placement);LoadProfile(e.Profile);LoadExtrusionEnd(e.Options);break;
            case RevolveRecipe r:ToolKind="Revolve";originalRevolveAngle=r.AngleRadians;AngleDegrees=r.AngleRadians*180/Math.PI;SetPosition(r.Placement);LoadProfile(r.Profile);LoadRevolveAxis(r.Axis);LoadRevolveEnd(r);
                SketchFeatureResult=r.Operation switch{ExtrusionOperation.Fuse=>"Add",ExtrusionOperation.Cut=>"Cut",_=>"NewBody"};break;
            case HelixRecipe h:ToolKind="Helix";LoadHelix(h,null);break;
            case SpringRecipe s:ToolKind="Spring";LoadHelix(s.Helix,s);break;
            case SheetMetalFormRecipe form:ToolKind=SheetMetalFormKind;LoadSheetMetalForm(feature,form);break;
            default:EditingFeature=null;ToolStatus=Strings.UnsupportedFeatureEdit;return;
        }
        // The values of the feature are edited in the Properties panel, as those of a body that is being made.
        ModelingMode=CadModelingMode.Tool;
        if(IsSheetMetalFormTool)StartSheetMetalFormPick();
        ToolStatus=feature.Recipe is BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or ExtrudeRecipe
            ?Strings.EditingFeatureStatus+" "+(Strings.ResourceManager.GetString("SolidHandleHint",Strings.Culture)??"Drag the orange handles to change dimensions, then confirm the preview.")
            :Strings.EditingFeatureStatus;
        UseLinkedSketch=feature.SketchSource is not null;
        SelectedSketchProfile=feature.SketchSource is {} source?SketchProfiles.FirstOrDefault(p=>SameProfileSource(p.Source,source)):null;
        if(feature.SketchSource is {} linked&&SelectedSketchProfile is null){var choice=new SketchProfileChoice(Session.Snapshot.Sketches[linked.SketchId].Name,linked);SketchProfiles.Add(choice);SelectedSketchProfile=choice;}
        if(feature.SketchSource is {Regions.IsEmpty:false} nested)
        {autoNestedSource=nested;AutoNestStatus=string.Format(Strings.ResourceManager.GetString("NestedRegionsCount",Strings.Culture)??"{0} nested sketch regions",nested.Regions.Length);}
        // The values just loaded are the feature's own: nothing is to be previewed until the user changes one.
        ResetParameterLinks(EditingFeature);IsPreviewWanted=false;
    }
    public void StartSketchFeature(string kind)
    {
        if(RefuseEdit())return;
        var sketch=SelectedSketchId;StartTool(kind);
        // One extrude and one revolve (2026-12-09): with a sketch to take the profile from, the tool takes it (the one selected in the
        // tree, otherwise the first; another is clicked in the view); with none, the profile is drawn in the view as the polygon tools
        // did, which were a second pair of buttons before.
        if(SketchProfiles.Count==0){ToolStatus=Text("ProfileToolNoSketch","This part has no sketch: click in the view to place the outline of the table below and move the pointer for the depth, or draw a sketch first.");return;}
        UseLinkedSketch=true;SetAutomaticObjectName();
        SelectedSketchProfile=SketchProfiles.FirstOrDefault(p=>p.Source.SketchId==sketch)??SketchProfiles.FirstOrDefault();
        // When extruding or revolving a sketch placed directly on a solid body's face, default to Add (boss) instead of a disconnected NewBody.
        if(SelectedSketchProfile is {} chosen&&Session.Snapshot.Sketches.TryGetValue(chosen.Source.SketchId,out var sk)&&
           Session.Snapshot.Datums.SketchBindings.TryGetValue(sk.Id,out var binding)&&
           Session.Snapshot.Datums.Planes.TryGetValue(binding.Datum,out var dp)&&dp.Primary.Exact is not null&&
           Session.Snapshot.Bodies.Values.Any(b=>b.PartId==sk.PartId&&b.Geometry.Kind==BodyKind.Solid))
            SketchFeatureResult="Add";
        ToolStatus=Text("ProfileToolPickRegion","Click the sketch region to use, then move the pointer for the depth and click; or type the values.");
    }
    private void SetPosition(RigidTransform3d p){PositionX=p.Translation.X;PositionY=p.Translation.Y;PositionZ=p.Translation.Z;placementRotation=p.Rotation;}
    private void LoadProfile(SketchProfile profile)
    {
        preservedCurveProfile=profile.Circle is not null||profile.Arc is not null||profile.Bezier is not null||profile.Spline is not null||!profile.BoundaryCurves.IsEmpty||
            !profile.Holes.IsEmpty||!profile.PolygonHoles.IsEmpty||!profile.MixedHoles.IsEmpty||!profile.SplineHoles.IsEmpty||!profile.Islands.IsEmpty?profile:null;
        ProfilePoints.Clear();foreach(var p in profile.Points)ProfilePoints.Add(new(p.X,p.Y));
        OnPropertyChanged(nameof(CanEditProfilePoints));OnPropertyChanged(nameof(ProfileInputHint));
    }
    private GeometryRecipe Recipe()
    {
        var placement=new RigidTransform3d(new(PositionX,PositionY,PositionZ),placementRotation);
        var profile=preservedCurveProfile??new SketchProfile(ProfilePoints.Select(p=>new Point2d(p.X,p.Y)).ToImmutableArray());
        GeometryRecipe recipe=ToolKind switch
        {
            "Box"=>new BoxRecipe(SizeX,SizeY,SizeZ,placement),
            "Cylinder"=>new CylinderRecipe(SizeX,SizeZ,placement),
            "Sphere"=>new SphereRecipe(SizeX,placement),
            "Cone"=>new ConeRecipe(SizeX,SizeY,SizeZ,placement),
            "Torus"=>new TorusRecipe(SizeX,SizeY,placement),
            "Wedge"=>new WedgeRecipe(SizeX,SizeY,SizeZ,SizeW,placement),
            // The depth is the extrusion's only for the ends that are a distance; an extrusion up to a face, a point, a plane or the
            // next face, or through all, has none (2026-12-09). Its options: those of the feature being edited, or of a new body.
            "Extrude"=>new ExtrudeRecipe(profile,UsesExtrusionDistance?SizeZ:0,placement,EditingFeature is {} edited&&Session.Snapshot.Features.TryGetValue(edited,out var editedFeature)?
                EditedExtrusionOptions(editedFeature):SketchFeatureResult=="NewBody"?ExtrusionEndOptions(ExtrusionOperation.NewBody,null):null),
            "Revolve"=>EditedRevolution(WithRevolveEnd(new RevolveRecipe(profile,RevolveAngleValue,placement){Axis=CurrentRevolveAxis()})),
            "Helix"=>HelixFromForm(placement),"Spring"=>SpringFromForm(placement),
            SheetMetalFormKind=>SheetMetalFormFromForm(),
            _=>throw CadMessage.Failure("Ui.ChooseSupportedModelingTool","Choose a supported modeling tool.")
        };
        if(UseLinkedSketch&&ToolKind is "Extrude" or "Revolve")
        {
            var source=CurrentSketchSource()??(EditingFeature is {} id?Session.Snapshot.Features[id].SketchSource:null)
                ??throw new CadValidationException(Strings.PickProfile);
            return source.Resolve(Session.Snapshot,SelectedTargetPart??throw new CadValidationException(Strings.SelectTargetPart),recipe);
        }
        return recipe;
    }
    public GeometryRecipe? SolidHandleRecipe()
    {
        if(IsReadOnly||IsWorking||IsViewportConstructing||EditingFeature is not {} id||
            !Session.Snapshot.Features.TryGetValue(id,out var feature)||feature.IsStale||
            !Session.Snapshot.Bodies.ContainsKey(feature.OutputBodyId))return null;
        if(feature.Recipe is ExtrudeRecipe {Options:{} handleOptions}&&handleOptions.Termination!=ExtrusionTermination.Distance||feature.Recipe is RevolveRecipe handleRevolution&&!RevolveEnds.IsPlain(handleRevolution)||feature.Recipe is not (BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe or ExtrudeRecipe or RevolveRecipe)||
            feature.Recipe is BoxRecipe&&ToolKind!="Box"||
            feature.Recipe is CylinderRecipe&&ToolKind!="Cylinder"||
            feature.Recipe is SphereRecipe&&ToolKind!="Sphere"||
            feature.Recipe is ConeRecipe&&ToolKind!="Cone"||
            feature.Recipe is TorusRecipe&&ToolKind!="Torus"||
            feature.Recipe is WedgeRecipe&&ToolKind!="Wedge"||
            feature.Recipe is ExtrudeRecipe&&ToolKind!="Extrude"||
            feature.Recipe is RevolveRecipe&&ToolKind!="Revolve")return null;
        return Recipe();
    }
    public void SetSolidHandleValue(SolidDimension dimension,double value)
    {
        if(SolidHandleRecipe() is null)throw new CadValidationException(Strings.UnsupportedFeatureEdit);
        if(!double.IsFinite(value)||value<=0||value>1_000_000)throw CadMessage.Failure("Ui.InvalidHandleDimension","Invalid handle dimension.");
        switch(dimension)
        {
            case SolidDimension.BoxX when ToolKind=="Box":SizeX=value;break;
            case SolidDimension.BoxY when ToolKind=="Box":SizeY=value;break;
            case SolidDimension.BoxZ when ToolKind=="Box":SizeZ=value;break;
            case SolidDimension.CylinderRadius when ToolKind=="Cylinder":SizeX=value;break;
            case SolidDimension.CylinderHeight when ToolKind=="Cylinder":SizeZ=value;break;
            case SolidDimension.ExtrudeDistance when ToolKind=="Extrude":SizeZ=value;break;
            case SolidDimension.ExtrudeBackward when ToolKind=="Extrude":ExtrusionBackward=value;break;
            case SolidDimension.SphereRadius when ToolKind=="Sphere":SizeX=value;break;
            case SolidDimension.ConeBottomRadius when ToolKind=="Cone":SizeX=value;break;
            case SolidDimension.ConeTopRadius when ToolKind=="Cone":SizeY=value;break;
            case SolidDimension.ConeHeight when ToolKind=="Cone":SizeZ=value;break;
            case SolidDimension.TorusMajorRadius when ToolKind=="Torus":SizeX=value;break;
            case SolidDimension.TorusMinorRadius when ToolKind=="Torus":SizeY=value;break;
            case SolidDimension.WedgeX when ToolKind=="Wedge":SizeX=value;break;
            case SolidDimension.WedgeY when ToolKind=="Wedge":SizeY=value;break;
            case SolidDimension.WedgeZ when ToolKind=="Wedge":SizeZ=value;break;
            case SolidDimension.WedgeTopX when ToolKind=="Wedge":SizeW=value;break;
            case SolidDimension.RevolveAngle when ToolKind=="Revolve"&&value<=Math.PI*2:AngleDegrees=value*180/Math.PI;break;
            default:throw new CadValidationException(Strings.UnsupportedFeatureEdit);
        }
    }
    public (ExtrudeRecipe Recipe,SketchProfileReference? Source) ExtrusionSeed()
    {
        var source=CurrentSketchSource();
        var recipe=new ExtrudeRecipe(new(ProfilePoints.Select(p=>new Point2d(p.X,p.Y)).ToImmutableArray()),SizeZ,
            new(new(PositionX,PositionY,PositionZ),placementRotation));
        if(source is not null)recipe=(ExtrudeRecipe)source.Resolve(Session.Snapshot,SelectedTargetPart??throw new CadValidationException(Strings.SelectTargetPart),recipe);
        return (recipe,source);
    }
    private SketchProfileReference? CurrentSketchSource()=>SelectedSketchProfile?.Source is {} source&&UseLinkedSketch?
        (autoNestedSource??(source with{Regions=[],HoleCircleIds=IsProfileTool?SketchHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Id).ToImmutableArray():[],
            PolygonHoleLines=IsProfileTool?SketchPolygonHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray():[],
            MixedHoleIds=IsProfileTool?SketchMixedHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray():[],
            HoleSplineIds=IsProfileTool?SketchSplineHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Id).ToImmutableArray():[],
            IslandCircleIds=IsProfileTool?SketchIslandCircleChoices.Where(c=>c.IsSelected).Select(c=>c.Id).ToImmutableArray():[],
            IslandPolygonLines=IsProfileTool?SketchIslandPolygonChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray():[],
            IslandMixedIds=IsProfileTool?SketchIslandMixedChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray():[]})):null;
    private ICadDocumentCommand ToolCommand()=>WithParameterLinks(EditingFeature is {} feature?new RecomputeCommand(feature,Recipe(),
            UseLinkedSketch&&ToolKind is "Extrude" or "Revolve"?CurrentSketchSource():null):
        CreateToolCommand(Recipe()));
    private ICadDocumentCommand CreateToolCommand(GeometryRecipe recipe)=>ToolKind==SheetMetalFormKind&&recipe is SheetMetalFormRecipe form?SheetMetalFormCommand(form):
        ToolKind=="Extrude"&&recipe is ExtrudeRecipe extrusion&&SingleExtrusionCommand(extrusion) is {} single?single:
        ToolKind=="Revolve"&&recipe is RevolveRecipe revolution&&SingleRevolutionCommand(revolution) is {} joined?joined:
        WithSketchFeatureResult(WithExtrusionOptions(
        new AddBodyCommand(recipe,ObjectName,SelectedTargetPart,SelectedCreationLayer,SelectedCreationMaterial,
            UseLinkedSketch&&ToolKind is "Extrude" or "Revolve"?CurrentSketchSource():null),recipe));
    partial void OnUseLinkedSketchChanged(bool value){InvalidatePreview();OnPropertyChanged(nameof(ModelingTitle));RefreshProfileOverlay();OnPropertyChanged(nameof(IsFrozenProfile));OnPropertyChanged(nameof(CanEditProfilePoints));OnPropertyChanged(nameof(ProfileInputHint));OnPropertyChanged(nameof(CanChooseSketchProfile));OnPropertyChanged(nameof(CanChooseSketchHoles));}
    private void ApplyDefaultSizes(string kind)
    {
        if(DefaultSizes(kind) is {} d){if(double.IsFinite(d.X))SizeX=d.X;if(double.IsFinite(d.Y))SizeY=d.Y;if(double.IsFinite(d.Z))SizeZ=d.Z;if(double.IsFinite(d.W))SizeW=d.W;}
    }
    partial void OnToolKindChanged(string value){OnPropertyChanged(nameof(ModelingTitle));foreach(var name in new[]{nameof(SizeXLabel),nameof(SizeYLabel),nameof(SizeZLabel),nameof(SizeWLabel),nameof(HasSizeX),nameof(HasSizeY),nameof(HasSizeZ),nameof(HasSizeW)})OnPropertyChanged(name);OnPropertyChanged(nameof(IsProfileTool));NotifyExtrusionEndChanged();NotifyRevolveEndChanged();NotifyHelixChanged();NotifySheetMetalFormChanged();OnPropertyChanged(nameof(IsFrozenProfile));OnPropertyChanged(nameof(IsRevolveTool));OnPropertyChanged(nameof(CanEditProfilePoints));OnPropertyChanged(nameof(ViewportDrawingHint));OnPropertyChanged(nameof(SizeYMinimum));
        // A new tool for a new object (not while a feature is reopened with its own numbers): its default sizes, and its name unless the user typed one.
        if(EditingFeature is null)
        {
            ApplyDefaultSizes(value);
            if(HasAutomaticObjectName)SetAutomaticObjectName();
        }
        RefreshSketchProfiles();}
    partial void OnSelectedSketchProfileChanged(SketchProfileChoice? value){autoNestedSource=null;RefreshProfileOverlay();AutoNestStatus=string.Empty;RefreshHoleChoices();InvalidatePreview();OnPropertyChanged(nameof(CanChooseSketchHoles));}
    partial void OnSelectedTargetPartChanged(DefinitionId? value){if(!refreshingTargets){RefreshSketchProfiles();RefreshRevolveAxes();}}
    private void RefreshSketchProfiles()
    {
        var source=SelectedSketchProfile?.Source;SketchProfiles.Clear();
        foreach(var sketch in Session.Snapshot.Sketches.Values.Where(s=>s.PartId==SelectedTargetPart).OrderBy(s=>s.Name))
        {
            foreach(var (loop,index) in SketchLoops.Find(sketch).Select((loop,index)=>(loop,index)))
            {
                var boundary=SketchProfileReference.Create(sketch,loop);
                SketchProfiles.Add(new($"{sketch.Name} · {index+1} ({loop.Length})",boundary));
                if(IsProfileTool)AddHoleChoices(sketch,boundary,$"{sketch.Name} · {index+1} ({loop.Length})");
            }
            foreach(var (circle,index) in sketch.Circles.Where(c=>!c.IsConstruction).OrderBy(c=>c.Id.Value).Select((circle,index)=>(circle,index)))
            {
                var boundary=SketchProfileReference.CreateCircle(sketch,circle.Id);
                var label=$"{sketch.Name} · ○ {index+1} (R {circle.Radius:G6})";
                SketchProfiles.Add(new(label,boundary));
                if(IsProfileTool)AddHoleChoices(sketch,boundary,label);
            }
            foreach(var (arc,index) in sketch.Arcs.Where(a=>!a.IsConstruction).OrderBy(a=>a.Id.Value).Select((arc,index)=>(arc,index)))
                SketchProfiles.Add(new($"{sketch.Name} · ⌒ {index+1}",SketchProfileReference.CreateArcSegment(sketch,arc.Id)));
            if(IsProfileTool)foreach(var (bezier,index) in sketch.Beziers.Where(b=>!b.IsConstruction).OrderBy(b=>b.Id.Value).Select((bezier,index)=>(bezier,index)))
                SketchProfiles.Add(new($"{sketch.Name} · ∿ {index+1}",SketchProfileReference.CreateBezierSegment(sketch,bezier.Id)));
            if(IsProfileTool)foreach(var (spline,index) in sketch.Splines.Where(s=>!s.IsConstruction).OrderBy(s=>s.Id.Value).Select((spline,index)=>(spline,index)))
                SketchProfiles.Add(new($"{sketch.Name} · S {index+1} ({spline.Controls.Length})",SketchProfileReference.CreateSplineSegment(sketch,spline.Id)));
            foreach(var (loop,index) in SketchMixedLoops.Find(sketch).Select((loop,index)=>(loop,index)))
                SketchProfiles.Add(new($"{sketch.Name} · "+(Strings.ResourceManager.GetString("MixedCurveLoop",Strings.Culture)??"Mixed curve loop")+
                    $" {index+1} ({loop.Length})",SketchProfileReference.CreateMixed(sketch,loop)));
        }
        if(ToolKind=="Revolve")foreach(var choice in SketchProfiles.ToArray())
        {
            // Axis clearance depends on the author's selected line; validate it during preview, not against an implicit Z here.
            try{choice.Source.Resolve(Session.Snapshot,SelectedTargetPart!.Value,new ExtrudeRecipe(new([]),1,RigidTransform3d.Identity));}
            catch(CadValidationException){SketchProfiles.Remove(choice);}
        }
        SelectedSketchProfile=source is null?null:SketchProfiles.FirstOrDefault(p=>SameProfileSource(p.Source,source));
        if(source is {Regions.IsEmpty:false}&&SelectedSketchProfile is not null)
        {
            autoNestedSource=source;
            AutoNestStatus=string.Format(Strings.ResourceManager.GetString("NestedRegionsCount",Strings.Culture)??"{0} nested sketch regions",
                source.Regions.Length);
        }
        OnPropertyChanged(nameof(CanChooseSketchHoles));
        profileCandidates=[];axisCandidates=[];RefreshProfileOverlay();
    }
    private void RefreshHoleChoices()
    {
        SketchHoleChoices.Clear();SketchPolygonHoleChoices.Clear();SketchMixedHoleChoices.Clear();SketchSplineHoleChoices.Clear();
        SketchIslandCircleChoices.Clear();SketchIslandPolygonChoices.Clear();SketchIslandMixedChoices.Clear();
        if(!IsProfileTool||SelectedSketchProfile?.Source is not {} boundary||boundary.ArcId is not null||boundary.BezierId is not null||
            !Session.Snapshot.Sketches.TryGetValue(boundary.SketchId,out var sketch))return;
        var selected=boundary.HoleCircleIds.IsDefaultOrEmpty?ImmutableArray<SketchEntityId>.Empty:boundary.HoleCircleIds;
        foreach(var (circle,index) in sketch.Circles.Where(c=>!c.IsConstruction&&c.Id!=boundary.CircleId)
                     .OrderBy(c=>c.Id.Value).Select((circle,index)=>(circle,index)))
        {
            var candidate=boundary with{HoleCircleIds=[circle.Id]};
            try{candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));}
            catch(CadValidationException){continue;}
            var choice=new SketchHoleChoice(circle.Id,$"◉ {index+1} · R {circle.Radius:G6}",selected.Contains(circle.Id));
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();RefreshIslandChoices();InvalidatePreview();};SketchHoleChoices.Add(choice);
        }
        foreach(var (loop,index) in SketchLoops.Find(sketch).Select((loop,index)=>(loop,index)))
        {
            if(loop.SequenceEqual(boundary.Lines)||loop.Intersect(boundary.Lines).Any())continue;
            var candidate=boundary with{HoleCircleIds=[],PolygonHoleLines=[loop]};
            try{candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));}
            catch(CadValidationException){continue;}
            bool polygonSelected=boundary.PolygonHoleLines.Any(h=>h.Length==loop.Length&&h.ToHashSet().SetEquals(loop));
            var choice=new SketchPolygonHoleChoice(loop,$"◇ {index+1} ({loop.Length})",polygonSelected);
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();RefreshIslandChoices();InvalidatePreview();};SketchPolygonHoleChoices.Add(choice);
        }
        foreach(var (loop,index) in SketchMixedLoops.Find(sketch).Select((loop,index)=>(loop,index)))
        {
            if(loop.Intersect(boundary.MixedBoundaryIds).Any()||loop.Intersect(boundary.Lines).Any())continue;
            var candidate=boundary with{HoleCircleIds=[],PolygonHoleLines=[],MixedHoleIds=[loop]};
            try{candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));}
            catch(CadValidationException){continue;}
            bool selectedMixed=boundary.MixedHoleIds.Any(h=>h.Length==loop.Length&&h.ToHashSet().SetEquals(loop));
            var choice=new SketchPolygonHoleChoice(loop,$"⌒ {index+1} ({loop.Length})",selectedMixed);
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();RefreshIslandChoices();InvalidatePreview();};SketchMixedHoleChoices.Add(choice);
        }
        foreach(var (spline,index) in sketch.Splines.Where(s=>!s.IsConstruction&&s.Id!=boundary.SplineId)
                     .OrderBy(s=>s.Id.Value).Select((spline,index)=>(spline,index)))
        {
            var candidate=boundary with{HoleCircleIds=[],PolygonHoleLines=[],MixedHoleIds=[],HoleSplineIds=[spline.Id]};
            try{candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));}
            catch(CadValidationException){continue;}
            var choice=new SketchHoleChoice(spline.Id,$"S {index+1} ({spline.Controls.Length})",boundary.HoleSplineIds.Contains(spline.Id));
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();RefreshIslandChoices();InvalidatePreview();};SketchSplineHoleChoices.Add(choice);
        }
        RefreshIslandChoices();
    }
    private void RefreshIslandChoices()
    {
        SketchIslandCircleChoices.Clear();SketchIslandPolygonChoices.Clear();SketchIslandMixedChoices.Clear();
        if(SelectedSketchProfile?.Source is not {} boundary||
            !Session.Snapshot.Sketches.TryGetValue(boundary.SketchId,out var sketch))return;
        var parent=boundary with
        {
            HoleCircleIds=SketchHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Id).ToImmutableArray(),
            PolygonHoleLines=SketchPolygonHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray(),
            MixedHoleIds=SketchMixedHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Lines).ToImmutableArray(),
            HoleSplineIds=SketchSplineHoleChoices.Where(c=>c.IsSelected).Select(c=>c.Id).ToImmutableArray(),
            IslandCircleIds=[],IslandPolygonLines=[],IslandMixedIds=[]
        };
        if(parent.HoleCircleIds.IsEmpty&&parent.PolygonHoleLines.IsEmpty&&parent.MixedHoleIds.IsEmpty&&parent.HoleSplineIds.IsEmpty)return;
        bool Valid(SketchProfileReference source)
        {
            try{source.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));return true;}
            catch(CadValidationException){return false;}
        }
        foreach(var circle in sketch.Circles.Where(c=>!c.IsConstruction).OrderBy(c=>c.Id.Value))
        {
            if(!Valid(parent with{IslandCircleIds=[circle.Id]}))continue;
            var choice=new SketchHoleChoice(circle.Id,$"○ R {circle.Radius:G6}",boundary.IslandCircleIds.Contains(circle.Id));
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();InvalidatePreview();};SketchIslandCircleChoices.Add(choice);
        }
        foreach(var loop in SketchLoops.Find(sketch))
        {
            if(!Valid(parent with{IslandPolygonLines=[loop]}))continue;
            var choice=new SketchPolygonHoleChoice(loop,$"◇ ({loop.Length})",
                boundary.IslandPolygonLines.Any(ids=>ids.Length==loop.Length&&ids.ToHashSet().SetEquals(loop)));
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();InvalidatePreview();};SketchIslandPolygonChoices.Add(choice);
        }
        foreach(var loop in SketchMixedLoops.Find(sketch))
        {
            if(!Valid(parent with{IslandMixedIds=[loop]}))continue;
            var choice=new SketchPolygonHoleChoice(loop,$"⌒ ({loop.Length})",
                boundary.IslandMixedIds.Any(ids=>ids.Length==loop.Length&&ids.ToHashSet().SetEquals(loop)));
            choice.PropertyChanged+=(_,_)=>{ClearAutoNested();InvalidatePreview();};SketchIslandMixedChoices.Add(choice);
        }
    }
    private void ClearAutoNested(){autoNestedSource=null;AutoNestStatus=string.Empty;}
    [RelayCommand]
    private void AutoNestSketchRegions()
    {
        if(!CanChooseSketchHoles||SelectedSketchProfile?.Source is not {} source||
            !Session.Snapshot.Sketches.TryGetValue(source.SketchId,out var sketch))return;
        try
        {
            autoNestedSource=null;AutoNestStatus=string.Empty;
            var boundary=source with{HoleCircleIds=[],PolygonHoleLines=[],MixedHoleIds=[],HoleSplineIds=[],
                IslandCircleIds=[],IslandPolygonLines=[],IslandMixedIds=[],Regions=[]};
            var outer=((ExtrudeRecipe)boundary.Resolve(Session.Snapshot,sketch.PartId,
                new ExtrudeRecipe(new SketchProfile([]),1,sketch.Plane))).Profile;
            static ImmutableArray<SketchBoundaryCurve> Curves(SketchProfile p)=>p.Circle is {} c?SketchMixedProfile.Circle(c):
                p.Spline is {} s?SketchSplineGeometry.ValidationBoundary(s):
                !p.BoundaryCurves.IsEmpty?p.BoundaryCurves:SketchMixedProfile.Polygon(p.Points);
            var outerCurves=Curves(outer);
            var nativeRelations=new Dictionary<(ImmutableArray<SketchBoundaryCurve>,ImmutableArray<SketchBoundaryCurve>),ExactRegionRelation>();
            bool Exact(ImmutableArray<SketchBoundaryCurve> curves)=>curves.Any(c=>c.Ellipse is not null||c.Freeform is not null||c.SplineKnots is not null);
            ExactRegionRelation Relation(ImmutableArray<SketchBoundaryCurve> first,ImmutableArray<SketchBoundaryCurve> second)
            {
                if(kernel is not IExactSketchRegionRelations geometry)throw CadMessage.Failure("Ui.KernelCannotClassifyRegions","The current kernel cannot classify these exact regions.");
                if(!nativeRelations.TryGetValue((first,second),out var relation))nativeRelations[(first,second)]=relation=geometry.CompareRegions(first,second);
                return relation;
            }
            bool Touches(ImmutableArray<SketchBoundaryCurve> first,ImmutableArray<SketchBoundaryCurve> second)=>Exact(first)||Exact(second)?
                Relation(first,second)==ExactRegionRelation.ContactOrOverlap:SketchMixedProfile.Touches(first,second);
            bool Contains(ImmutableArray<SketchBoundaryCurve> first,ImmutableArray<SketchBoundaryCurve> second)=>Exact(first)||Exact(second)?
                Relation(first,second)==ExactRegionRelation.Contains:SketchMixedProfile.StrictlyContains(first,second);
            var outerIds=boundary.Lines.Concat(boundary.MixedBoundaryIds).ToHashSet();
            if(boundary.CircleId is {} circleId)outerIds.Add(circleId);
            if(boundary.SplineId is {} splineId)outerIds.Add(splineId);
            var candidates=new List<(SketchRegionReference Ref,ImmutableArray<SketchBoundaryCurve> Curves)>();
            void Add(SketchRegionReference region,SketchProfile shape,IEnumerable<SketchEntityId> ids)
            {
                if(ids.Any(outerIds.Contains))return;
                var curves=Curves(shape);
                if(Touches(outerCurves,curves))
                    throw CadMessage.Failure("Ui.RegionTouchesOuterBoundary","A sketch region touches or crosses the selected outer boundary.");
                if(Contains(outerCurves,curves))candidates.Add((region,curves));
                if(candidates.Count>64)throw CadMessage.Failure("Ui.NestedProfileTooManyRegions","A nested profile has too many regions.");
            }
            foreach(var circle in sketch.Circles.Where(c=>!c.IsConstruction).OrderBy(c=>c.Id.Value))
                Add(new(CircleId:circle.Id),SketchProfileBuilder.Circle(sketch,circle.Id),[circle.Id]);
            foreach(var loop in SketchLoops.Find(sketch))
                Add(new(PolygonLineIds:loop),SketchProfileBuilder.Polygon(sketch,loop),loop);
            var mixedLoops=SketchMixedLoops.Find(sketch);
            foreach(var loop in mixedLoops)
                Add(new(MixedCurveIds:loop),SketchProfileBuilder.Mixed(sketch,loop),loop);
            var mixedMembers=mixedLoops.SelectMany(loop=>loop).ToHashSet();
            foreach(var spline in sketch.Splines.Where(s=>!s.IsConstruction&&!mixedMembers.Contains(s.Id)).OrderBy(s=>s.Id.Value))
                Add(new(SplineId:spline.Id),SketchProfileBuilder.SplineSegment(sketch,spline.Id),[spline.Id]);
            var parents=new int[candidates.Count];
            for(int i=0;i<candidates.Count;i++)
            {
                var containers=new List<int>();
                for(int j=0;j<candidates.Count;j++)if(i!=j)
                {
                    if(Touches(candidates[i].Curves,candidates[j].Curves))
                        throw CadMessage.Failure("Ui.RegionsTouchSelectBoundaries","Sketch regions touch or cross; select boundaries explicitly.");
                    if(Contains(candidates[j].Curves,candidates[i].Curves))containers.Add(j);
                }
                parents[i]=containers.Count==0?-1:containers.Single(j=>containers.All(k=>k==j||
                    Contains(candidates[k].Curves,candidates[j].Curves)));
            }
            ImmutableArray<SketchRegionReference> Children(int parent)=>Enumerable.Range(0,candidates.Count)
                .Where(i=>parents[i]==parent).Select(i=>candidates[i].Ref with{Children=Children(i)}).ToImmutableArray();
            var nested=boundary with{Regions=Children(-1)};
            _=nested.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new SketchProfile([]),1,sketch.Plane));
            foreach(var choice in SketchHoleChoices)choice.IsSelected=false;
            foreach(var choice in SketchPolygonHoleChoices)choice.IsSelected=false;
            foreach(var choice in SketchMixedHoleChoices)choice.IsSelected=false;
            foreach(var choice in SketchSplineHoleChoices)choice.IsSelected=false;
            foreach(var choice in SketchIslandCircleChoices)choice.IsSelected=false;
            foreach(var choice in SketchIslandPolygonChoices)choice.IsSelected=false;
            foreach(var choice in SketchIslandMixedChoices)choice.IsSelected=false;
            autoNestedSource=nested;
            AutoNestStatus=string.Format(Strings.ResourceManager.GetString("NestedRegionsCount",Strings.Culture)??"{0} nested sketch regions",candidates.Count);
            InvalidatePreview();
        }
        catch(Exception ex){autoNestedSource=null;AutoNestStatus=CadMessageText.Of(ex);InvalidatePreview();}
    }
    internal static bool SameProfileSource(SketchProfileReference a,SketchProfileReference b)=>
        a.SketchId==b.SketchId&&a.CircleId==b.CircleId&&a.ArcId==b.ArcId&&a.BezierId==b.BezierId&&a.SplineId==b.SplineId&&a.Lines.SequenceEqual(b.Lines)&&
        a.MixedBoundaryIds.SequenceEqual(b.MixedBoundaryIds)&&
        (a.HoleCircleIds.IsDefaultOrEmpty?ImmutableArray<SketchEntityId>.Empty:a.HoleCircleIds)
            .SequenceEqual(b.HoleCircleIds.IsDefaultOrEmpty?ImmutableArray<SketchEntityId>.Empty:b.HoleCircleIds)&&
        a.PolygonHoleLines.Length==b.PolygonHoleLines.Length&&
        a.PolygonHoleLines.Zip(b.PolygonHoleLines).All(pair=>pair.First.SequenceEqual(pair.Second))&&
        a.MixedHoleIds.Length==b.MixedHoleIds.Length&&
        a.MixedHoleIds.Zip(b.MixedHoleIds).All(pair=>pair.First.SequenceEqual(pair.Second))&&
        a.HoleSplineIds.SequenceEqual(b.HoleSplineIds)&&
        a.IslandCircleIds.SequenceEqual(b.IslandCircleIds)&&
        a.IslandPolygonLines.Length==b.IslandPolygonLines.Length&&
        a.IslandPolygonLines.Zip(b.IslandPolygonLines).All(pair=>pair.First.SequenceEqual(pair.Second))&&
        a.IslandMixedIds.Length==b.IslandMixedIds.Length&&
        a.IslandMixedIds.Zip(b.IslandMixedIds).All(pair=>pair.First.SequenceEqual(pair.Second));
    private void AddHoleChoices(CadSketch sketch,SketchProfileReference boundary,string label)
    {
        var circles=sketch.Circles.Where(c=>!c.IsConstruction&&c.Id!=boundary.CircleId).OrderBy(c=>c.Id.Value).ToArray();
        if(circles.Length==0)return;
        var valid=new List<SketchEntityId>();
        foreach(var circle in circles)
        {
            var candidate=boundary with{HoleCircleIds=[circle.Id]};
            try
            {
                candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));
                SketchProfiles.Add(new($"{label} · ◉ {Array.IndexOf(circles,circle)+1}",candidate));valid.Add(circle.Id);
            }
            catch(CadValidationException) { }
        }
        // Explicit multi-hole choices stay bounded; larger sketches can still choose each hole separately.
        if(valid.Count is <2 or >8)return;
        for(int mask=3;mask<(1<<valid.Count);mask++)
        {
            if(System.Numerics.BitOperations.PopCount((uint)mask)<2)continue;
            var holes=Enumerable.Range(0,valid.Count).Where(i=>(mask&(1<<i))!=0).Select(i=>valid[i]).ToImmutableArray();
            var candidate=boundary with{HoleCircleIds=holes};
            try
            {
                candidate.Resolve(Session.Snapshot,sketch.PartId,new ExtrudeRecipe(new([]),1,sketch.Plane));
                var indices=string.Join(",",Enumerable.Range(0,valid.Count).Where(i=>(mask&(1<<i))!=0)
                    .Select(i=>Array.FindIndex(circles,c=>c.Id==valid[i])+1));
                SketchProfiles.Add(new($"{label} · ◉ [{indices}]",candidate));
            }
            catch(CadValidationException) { }
        }
    }
    partial void OnEditingFeatureChanged(FeatureId? value){OnPropertyChanged(nameof(ModelingTitle));OnPropertyChanged(nameof(IsCreating));OnPropertyChanged(nameof(CanChooseSketchFeatureResult));OnPropertyChanged(nameof(CanChooseSketchProfile));OnPropertyChanged(nameof(CanChooseSketchHoles));OnPropertyChanged(nameof(CanChangeSketchAssociation));}
    [RelayCommand] private void ClearCreationMaterial()=>SelectedCreationMaterial=null;
    private void RefreshTargets()
    {
        refreshingTargets=true;
        try
        {
            var part=SelectedTargetPart;var layer=SelectedCreationLayer;var material=SelectedCreationMaterial;var snapshot=Session.Snapshot;
            TargetParts.Clear();foreach(var p in snapshot.Definitions.Values.OfType<PartDefinition>().OrderBy(p=>p.Name).ThenBy(p=>p.Id.Value))TargetParts.Add(p);
            CreationLayers.Clear();foreach(var l in snapshot.Layers.Values.OrderBy(l=>l.Name))CreationLayers.Add(l);
            CreationMaterials.Clear();foreach(var m in snapshot.Materials.Values.OrderBy(m=>m.Name))CreationMaterials.Add(m);
            SelectedTargetPart=TargetParts.FirstOrDefault(p=>p.Id==part)?.Id??TargetParts.FirstOrDefault()?.Id;
            SelectedCreationLayer=CreationLayers.FirstOrDefault(l=>l.Id==layer)?.Id??CreationLayers.OrderBy(l=>l.IsLocked).ThenBy(l=>l.Id.Value).FirstOrDefault()?.Id;
            SelectedCreationMaterial=CreationMaterials.FirstOrDefault(m=>m.Id==material)?.Id;
            OnPropertyChanged(nameof(TargetPartHint));
            RefreshSketchProfiles();
            RefreshRevolveAxes();
            if(SelectedSketchId is {} sketch&&!snapshot.Sketches.ContainsKey(sketch))SelectedSketchId=null;
        }
        finally{refreshingTargets=false;}
    }
    [RelayCommand] private void AddProfilePoint()=>ProfilePoints.Add(new(10,10));
    [RelayCommand] private void RemoveProfilePoint(){if(ProfilePoints.Count>3)ProfilePoints.RemoveAt(ProfilePoints.Count-1);}
    private bool CanPreview()=>!IsClosingRequested&&!IsWorking&&(!IsReadOnly||
        Session.Snapshot.Extensions.IsDefaultOrEmpty&&Session.FeatureCursor is {} cursor&&
        (EditingFeature is {} edited?EditFeatureBeforeCursorCommand.CanEdit(Session.Snapshot,cursor,edited):SelectedTargetPart==cursor.Part));
    private bool CanConfirm()=>CanPreview()&&HasPreview;
    [RelayCommand(CanExecute=nameof(CanPreview))] private async Task PreviewAsync()=>await PreparePreviewAsync(ToolCommand);
    /// <summary>
    /// Calculates a union, difference or intersection of the selected bodies and shows it as a preview, without keeping it
    /// (<see cref="CombineBodiesCommand"/> keeps it at once; this is for what looks at the result first).
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanPreview))] private async Task BooleanPreviewAsync(string operation)
    {
        // A union, difference or intersection takes the place of a tool that was open.
        CancelModeling();
        var kind=Enum.Parse<BooleanOperation>(operation);
        await PreparePreviewAsync(()=>new BooleanCommand(kind,Selection.Items.Select(x=>x.BodyId)));
    }
    /// <summary>
    /// A union, difference or intersection of the selected bodies, done at once (2026-12-05, user: "布尔运算的、也不需要这个确认吧";
    /// before, its preview waited in the Properties panel for Confirm or Cancel). Undo takes it back. A result that cannot be
    /// made is reported and nothing is changed.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanPreview))] private async Task CombineBodiesAsync(string operation)
    {
        await BooleanPreviewAsync(operation);
        if(HasPreview&&CanConfirm())await ConfirmAsync();
    }

    // "quiet" is the preview the form asks for by itself: values that cannot be previewed are told in the status and not logged as an error.
    private async Task PreparePreviewAsync(Func<ICadDocumentCommand> command,bool quiet=false,bool publishPreviewScene=true)
    {
        if(IsClosingRequested||RefuseEdit())return;
        InvalidatePreview();IsPreviewWanted=false;long request=previewSequence;var cancel=new CancellationTokenSource();previewCancellation=cancel;
        IsWorking=true;ToolStatus=Strings.CalculatingPreview;
        try
        {
            if(!Session.Snapshot.Extensions.IsDefaultOrEmpty)throw new NotSupportedException(Strings.UnsupportedDocumentReadOnly);
            using var capture=Session.Capture();long generation=Session.Generation;
            var cursor=Session.FeatureCursor;var operation=command();
            // At the cursor a new feature is inserted; a feature above it is edited, and the history stays rolled back (P13).
            bool keepsCursor=cursor is not null&&EditingFeature is not null&&ModelingMode==CadModelingMode.Tool;
            // In series (2026-12-14), the features that built on the one before the cursor build on the new one.
            bool serial=cursor is not null&&!keepsCursor&&InsertsInSeries;
            if(cursor is not null)operation=keepsCursor?new EditFeatureBeforeCursorCommand(operation,cursor,EditingFeature!.Value):new InsertFeatureAtCursorCommand(operation,cursor,serial);
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(operation,new(capture.Snapshot,generation,Session.Assets,kernel,Session.DeferDrawingUpdates,Session.AutoRematchTopology),cancel.Token);
            DocumentSnapshot shown,was;
            if(cancel.IsCancellationRequested||request!=previewSequence||Session.IsClosing||generation!=Session.Generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();
                // An edit above the cursor is shown as the history rolled back to the cursor shows it.
                shown=keepsCursor?FeatureTimeline.Preview(candidate.Snapshot,cursor! with{State=candidate.Snapshot.StateId}):candidate.Snapshot;
                was=keepsCursor?FeatureTimeline.Preview(capture.Snapshot,cursor!):capture.Snapshot;
                if(publishPreviewScene)
                {
                    var resultScene=CadScene.FromDocument(shown);
                    PreviewScene=resultScene with{Items=resultScene.Items.Select(item=>
                        !was.Bodies.TryGetValue(item.BodyId,out var old)||old.Geometry.Revision!=item.Geometry.Revision
                            ?item with{Argb=0xFF32CCA0,PreserveSourceStyles=false,MaterialAppearance=null}:item).ToImmutableArray()};
                }
            }
            catch{candidate.Dispose();throw;}
            prepared=candidate;preparedGeneration=generation;preparedCursor=cursor;preparedKeepsCursor=keepsCursor;preparedSerial=serial;
            PreviewGeometry=shown.Bodies.Values.FirstOrDefault(b=>!was.Bodies.TryGetValue(b.Id,out var old)||old.Geometry.Revision!=b.Geometry.Revision)?.Geometry;

            HasPreview=true;ToolStatus=PreviewGeometry is null?Strings.EmptyPreviewStatus:Strings.PreviewReadyStatus;
            if(publishPreviewScene)PreviewChanged?.Invoke(this,EventArgs.Empty);
        }
        catch(OperationCanceledException){if(request==previewSequence)ToolStatus=Strings.CanceledStatus;}
        catch(Exception ex){if(request==previewSequence){if(quiet)ToolStatus=MessageOf(ex);else Report(ex);}}
        finally{if(request==previewSequence)IsWorking=false;cancel.Dispose();if(ReferenceEquals(previewCancellation,cancel))previewCancellation=null;}
    }
    /// <summary>
    /// Finishes a viewport mouse construction click: cancels any stale in-flight preview so <see cref="IsWorking"/>
    /// never silently drops the click, evaluates the constructed recipe, and commits immediately for primitives.
    /// </summary>
    public async Task CompleteViewportConstructionAsync(bool commitImmediately)
    {
        if(IsClosingRequested||RefuseEdit())return;
        if(previewCancellation is not null||PreviewCommand.IsRunning)
        {
            InvalidatePreview();
            if(PreviewCommand.ExecutionTask is {} running)
                try{await running;}catch(OperationCanceledException){}
        }
        if(!CanPreview())return;
        await PreparePreviewAsync(ToolCommand,quiet:false,publishPreviewScene:!commitImmediately);
        if(!commitImmediately)return;
        if(HasPreview&&CanConfirm())await ConfirmAsync();
        else if(HasPreview)InvalidatePreview();
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null||!HasPreview||isConfirming||IsClosingRequested||RefuseEdit())return;
        var edit=prepared;prepared=null;
        var cursor=preparedCursor;preparedCursor=null;
        var keepsCursor=preparedKeepsCursor;var serial=preparedSerial;
        long expected=preparedGeneration;
        isConfirming=true;IsWorking=true;
        try
        {
            await Session.ExecuteAsync(new CommitPreparedDocumentCommand(edit.Snapshot,expected,Strings.Modeling,cursor,keepsCursor,handlesCompletion:serial));
            // Confirmed: the tool, or the editing of the feature, is over and the panel shows the selection again.
            IsViewportConstructing=false;InvalidatePreview();EditingFeature=null;ModelingMode=CadModelingMode.None;IsPreviewWanted=false;ToolStatus=Strings.CommittedStatus;RevealResult();
        }
        catch(Exception ex){Report(ex);InvalidatePreview();}
        finally{edit.Dispose();isConfirming=false;IsWorking=false;}
    }
    /// <summary>
    /// A value of the tool at work was changed since its last preview (2026-12-05: the form has no "Calculate preview" button;
    /// it asks for the preview by itself, see <see cref="PreviewChangedValuesAsync"/>). Not set by the values a tool starts with
    /// or a feature is opened with: an edit the user has not touched has no preview.
    /// </summary>
    public bool IsPreviewWanted {get;private set;}
    /// <summary>
    /// The preview the form asks for by itself after a value was changed. Nothing happens when none was changed since the last
    /// preview, while the tool is being drawn in the view, or while a preview is being calculated. Values that cannot be
    /// previewed are told in the status; they are not logged as an error, the user being still at it.
    /// </summary>
    public async Task PreviewChangedValuesAsync()
    {
        if(!IsPreviewWanted||ModelingMode!=CadModelingMode.Tool||IsViewportConstructing||!CanPreview())return;
        await PreparePreviewAsync(ToolCommand,quiet:true);
    }
    /// <summary>
    /// Enter (2026-12-05: the form has no "Confirm" button): keeps what the tool at work has made. A preview that is there is
    /// confirmed; changed values not yet previewed are previewed first; a feature opened and left as it was is closed again.
    /// </summary>
    [RelayCommand] private async Task ApplyToolAsync()
    {
        if(IsWorking||IsClosingRequested)return;
        if(HasPreview){if(CanConfirm())await ConfirmAsync();return;}
        if(ModelingMode!=CadModelingMode.Tool||IsViewportConstructing)return;
        if(EditingFeature is not null&&!IsPreviewWanted){CancelModeling();return;}
        if(!CanPreview())return;
        await PreparePreviewAsync(ToolCommand);
        if(HasPreview&&CanConfirm())await ConfirmAsync();
    }
    [RelayCommand] private void Cancel()=>CancelModeling();
    /// <summary>
    /// Ends the tool: the drawing, the preview and the editing of a feature in the panel (2026-12-04). Before, "Cancel" ended the
    /// drawing only and a feature opened for editing stayed open until another tool was started: no body could be moved with
    /// the gizmo or deleted meanwhile.
    /// </summary>
    public void CancelModeling(){CancelViewportConstruction();EditingFeature=null;ModelingMode=CadModelingMode.None;IsPreviewWanted=false;}
    public void InvalidatePreview()
    {
        bool hadPreviewScene=PreviewScene is not null;
        previewSequence++;previewCancellation?.Cancel();prepared?.Dispose();prepared=null;preparedCursor=null;
        PreviewGeometry=null;PreviewScene=null;HasPreview=false;if(!isConfirming)IsWorking=false;
        // A value of the tool at work was changed (or its preview dropped): the form calculates the preview again by itself.
        if(ModelingMode==CadModelingMode.Tool&&!IsViewportConstructing)IsPreviewWanted=true;
        if(hadPreviewScene)PreviewChanged?.Invoke(this,EventArgs.Empty);
    }
    public void SetSketchPreview(DocumentSnapshot? candidate)
    {
        PreviewScene=candidate is null?null:CadScene.FromDocument(candidate);
        PreviewChanged?.Invoke(this,EventArgs.Empty);
    }
    public void SetAssemblyPreview(DocumentSnapshot? candidate)=>SetSketchPreview(candidate);
    public async Task StopToolsAsync()
    {
        await Review.StopViewportReviewAsync();
        DeactivateOtherPanelTools();
        InvalidatePreview();
        await FinishRunningCommandsAsync();
    }
    /// <summary>
    /// Waits for the commands already running (a preview being made, a result being kept) and stops nothing: what is in progress (a
    /// sketch drawn in the view, a tool, a preview waiting for Enter) stays. Closing waits for this before it asks about saving, and
    /// stops the tools only once the close is decided (audit of 2026-12-14: Cancel in the question had lost the sketch).
    /// </summary>
    public async Task FinishRunningCommandsAsync()
    {
        var tasks=new[]{PreviewCommand.ExecutionTask,BooleanPreviewCommand.ExecutionTask,CombineBodiesCommand.ExecutionTask,ApplyToolCommand.ExecutionTask,ConfirmCommand.ExecutionTask}.Where(t=>t is not null).Cast<Task>().ToArray();
        try{await Task.WhenAll(tasks);}catch(OperationCanceledException){}
    }
    public void Detach()
    {
        if(IsDetached)return;IsDetached=true;
        detachCancellation.Cancel();
        DeactivateOtherPanelTools();
        CancelDrawingDatumPick();CancelModelPick();
        // Release native views before the session leases, without waiting for a deferred WPF Unloaded event.
        foreach(var observer in Detaching?.GetInvocationList()??[])
            try{((EventHandler)observer)(this,EventArgs.Empty);}catch(Exception ex){Report(ex);}
        Detaching=null;
        ClearSheetMetalFlat();
        InvalidatePreview();Session.Changed-=OnDocumentChanged;Session.StatusChanged-=OnSessionStatus;Session.ObserverFailed-=OnObserverFailed;
        PropertyChanged-=OnPropertiesChanged;Review.PropertyChanged-=OnReviewPropertyChanged;AssemblyConstraints.DatumPickRequested-=OnAssemblyDatumPickRequested;AssemblyConstraints.PropertyChanged-=OnAssemblyPropertyChanged;foreach(var p in ProfilePoints)p.PropertyChanged-=OnProfilePointChanged;
        Placement.Dispose();AssemblyConstraints.Dispose();History.Dispose();Review.Dispose();
    }
    private static string MessageOf(Exception error)=>error.Data[FeatureTimelineFailure.ResourceKey] is string key&&Strings.ResourceManager.GetString(key,Strings.Culture) is {} format?
        string.Format(format,error.Data[FeatureTimelineFailure.ArgumentsKey] as object[]??[]):CadMessageText.Of(error);
    public void Report(Exception error)
    {
        string message=MessageOf(error);ToolStatus=message;log.Add(message,CadMessageLevel.Error,"Document");
    }
    private void OnObserverFailed(object? sender,Exception error)=>Report(error);
    private void OnDocumentChanged(object? sender,DocumentChangeSet change)
    {
        var next=Session.Snapshot;
        bool planeChanged=observedSnapshot.Settings.WorkPlane!=next.Settings.WorkPlane;
        bool viewOnly=(observedSnapshot with {StateId=next.StateId,Settings=next.Settings})==next &&
                      (observedSnapshot.Settings with {Grid=next.Settings.Grid,Origin=next.Settings.Origin,WorkPlane=next.Settings.WorkPlane,
                          BackgroundTopArgb=next.Settings.BackgroundTopArgb,
                          BackgroundBottomArgb=next.Settings.BackgroundBottomArgb})==next.Settings;
        observedSnapshot=next;
        if(flattenedSheetMetal is {} flat&&flat.State!=next.StateId)ClearSheetMetalFlat();
        cachedScene=null;
        scaleReport=DocumentScaleReport.Measure(next,Session.Assets);
        OnPropertyChanged(nameof(ScaleReport));OnPropertyChanged(nameof(ScaleSummary));
        if(!viewOnly)
        {
            IsViewportConstructing=false;InvalidatePreview();Selection.Reconcile(next);RefreshTargets();
            SceneChanged?.Invoke(this,EventArgs.Empty);
        }
        UpdateTitle();
        OnPropertyChanged(nameof(GridVisible));OnPropertyChanged(nameof(GridSpacingMm));OnPropertyChanged(nameof(SnapToGrid));
        OnPropertyChanged(nameof(DisplayUnitSymbol));
        OnPropertyChanged(nameof(BackgroundTopArgb));OnPropertyChanged(nameof(BackgroundBottomArgb));
        OnPropertyChanged(nameof(OriginSettings));
        OnPropertyChanged(nameof(WorkPlaneSettings));
        if(planeChanged&&IsViewportConstructing)
            CancelViewportConstruction();
        ViewportSettingsChanged?.Invoke(this,EventArgs.Empty);
    }
    private void OnSessionStatus(object? sender,EventArgs e)
    {
        var cursor=Session.FeatureCursor;
        if(observedCursor!=cursor)
        {
            observedCursor=cursor;cachedScene=null;IsViewportConstructing=false;InvalidatePreview();
            Selection.Reconcile(Session.DisplaySnapshot);
            if(cursor is not null){EditingFeature=null;SelectedTargetPart=cursor.Part;ToolStatus=Strings.HistoryCursorHint;}
            // At the end again: the note about the intermediate results goes with them.
            else if(ToolStatus==Strings.HistoryCursorHint)ToolStatus=Strings.ToolStatusHint;
            SceneChanged?.Invoke(this,EventArgs.Empty);
        }
        UpdateTitle();OnPropertyChanged(nameof(IsReadOnly));
        PreviewCommand.NotifyCanExecuteChanged();BooleanPreviewCommand.NotifyCanExecuteChanged();CombineBodiesCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();
    }
    /// <summary>
    /// The document's name as the user sees it: the file's, once it is saved, else the name it was made with ("Untitled 1"). Its
    /// tab, the questions about saving it and the names offered for an export or a picture use it (2026-12-06: they used the name
    /// it was made with, so a document saved as bracket.cadoryx was offered as "Untitled 1" at every export).
    /// </summary>
    public string DisplayName=>Session.FilePath is {Length:>0} path?System.IO.Path.GetFileNameWithoutExtension(path):Session.Snapshot.Name;
    private void UpdateTitle(){Title=DisplayName+(Session.IsDirty?" *":"");IsModified=Session.IsDirty;}
    private void OnProfilePointChanged(object? sender,PropertyChangedEventArgs e)=>InvalidatePreview();
    private void OnPropertiesChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(IsActive)&&IsActive)Activated?.Invoke(this,EventArgs.Empty);
        if(e.PropertyName is nameof(IsInsertingComponent) or nameof(IsDatumToolActive) or nameof(IsSheetMetalConversionActive) or nameof(IsEdgeFlangeToolActive) or nameof(IsSketchedBendActive))
        {
            OnPropertyChanged(nameof(HasActivePanelTool));
            OnPropertyChanged(nameof(CanChangeSelectionLevel));
        }
        if(e.PropertyName is nameof(IsViewportConstructing) or nameof(EditingFeature))OnPropertyChanged(nameof(CanChangeSelectionLevel));
        if(e.PropertyName is nameof(IsViewportConstructing) or nameof(EditingFeature) or nameof(ToolKind))OnPropertyChanged(nameof(ModelingHint));
        if(e.PropertyName is nameof(ToolKind) or nameof(ObjectName) or nameof(SizeX) or nameof(SizeY) or nameof(SizeZ) or nameof(SizeW) or nameof(PositionX) or nameof(PositionY) or nameof(PositionZ) or nameof(AngleDegrees))
            InvalidatePreview();
        if(!refreshingTargets&&e.PropertyName is nameof(SelectedTargetPart) or nameof(SelectedCreationLayer) or nameof(SelectedCreationMaterial))InvalidatePreview();
        OnLinkedValueChanged(e.PropertyName);
        if(e.PropertyName is nameof(ModelingMode) or nameof(IsViewportConstructing) or nameof(CanChangeSelectionLevel) or nameof(HasActivePanelTool))EndToolPrompt();
    }
}
public sealed record SketchProfileChoice(string Label,SketchProfileReference Source);
/// <summary>
/// A loop of a sketch offered as a hole or an island of a profile: its name and whether it is taken. The panel shows every kind
/// of loop with one check box template, which names this as its data type.
/// </summary>
public interface ISketchLoopChoice
{
    string Label {get;}
    bool IsSelected {get;set;}
}
public partial class SketchHoleChoice(SketchEntityId id,string label,bool selected) : ObservableObject,ISketchLoopChoice
{
    public SketchEntityId Id {get;}=id;
    public string Label {get;}=label;
    [ObservableProperty] private bool isSelected=selected;
}
public partial class SketchPolygonHoleChoice(ImmutableArray<SketchEntityId> lines,string label,bool selected) : ObservableObject,ISketchLoopChoice
{
    public ImmutableArray<SketchEntityId> Lines {get;}=lines;
    public string Label {get;}=label;
    [ObservableProperty] private bool isSelected=selected;
}
public partial class ProfilePointViewModel(double x,double y) : ObservableObject
{
    [ObservableProperty] private double x=x;
    [ObservableProperty] private double y=y;
}
