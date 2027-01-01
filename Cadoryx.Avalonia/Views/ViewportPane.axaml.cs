using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvalonDock.Core;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Viewport;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.Ava.Views;

/// <summary>
/// One 3D view of a document (Cadoryx.wpf/Views/ViewportPane.xaml.cs): the native viewer in <c>HostPanel</c>, the scene shown body by body
/// when it is large, the camera's eased moves, the selection both ways, the right-click menu, the double clicks, the keyed move and turn,
/// the gizmos and handles, sections, measurements, markup, walking, the zoom window, the lasso and circle, construction ghosts,
/// see-through bodies, the view cube, the application's view settings, the picture copied, saved, written to PDF and printed, the radial
/// menu with its wheel, and a new native view after the graphics device was lost (ViewportPane.GraphicsRecovery.cs). A split document has
/// a second pane (<see cref="IsSecondary"/>).
/// </summary>
public partial class ViewportPane : UserControl
{
    public bool IsSecondary {get;set;}
    private bool IsActive=>document?.Review.ActivePane==(IsSecondary?1:0);
    private CadCamera? SavedCamera {get=>IsSecondary?document?.Review.SecondaryCamera:document?.Camera;set {if(document is {} vm){if(IsSecondary)vm.Review.SecondaryCamera=value;else vm.Camera=value;}}}
    private OcctViewportHost? host;
    private CadDocumentViewModel? document;
    private long lastGhostTick;
    private DispatcherTimer? ghostTimer;
    private (GeometryRecipe? Ghost,RigidTransform3d Transform,OcctViewport Viewport)? pendingGhost;
    private void OnGhostTimer(object? sender,EventArgs e)
    {
        var pending=pendingGhost;StopGhostTimer();
        if(pending is not {} p||document?.IsViewportConstructing!=true||!ReferenceEquals(host?.Viewport,p.Viewport))return;
        Guard(()=>p.Viewport.SetConstructionGhost(p.Ghost,p.Transform));lastGhostTick=Environment.TickCount64;
    }
    private void StopGhostTimer()
    {
        if(ghostTimer is {} timer){timer.Stop();timer.Tick-=OnGhostTimer;ghostTimer=null;}
        pendingGhost=null;
    }
    private DispatcherTimer? cameraTimer;
    private Stopwatch? cameraClock;
    private CadCamera? cameraFrom,cameraTo;
    private OcctViewport? cameraViewport;
    internal event Action<CadCamera>? AnimationFramePresented;
    private MainWindowViewModel? main;
    private readonly CadoryxRadialMenuPopup radialMenu=new();
    private CadoryxRadialPage radialPage;
    private bool radialWheelOverride;
    private int radialWheelAccumulated;
    private int radialWheelEmitted;
    private int radialWheelDirection;
    private long radialWheelLastTick;
    internal int RadialPageNumber=>radialMenu.Page+1;
    internal bool IsRadialPopupOpen=>radialMenu.IsOpen;
    internal bool IsCameraAnimationActive=>cameraTimer is not null;
    internal CadoryxRadialAction RadialSelectedAction=>radialMenu.SelectedAction;
    internal CadoryxRadialAction LastRadialCompletedAction {get;private set;}
    internal CadoryxRadialAction LastRadialExecutedAction {get;private set;}
    internal Point RadialCenterScreen=>radialMenu.ScreenCenter;
    internal Control RadialVisual=>radialMenu.Visual;
    internal nint RadialPopupHandle=>radialMenu.WindowHandle;
    // The window whose messages the radial menu's hook reads (WPF: the HwndSource of the window the pane is in).
    private TopLevel? radialWindow;
    private Win32Properties.CustomWndProcHookCallback? radialWindowHook;
    private Func<uint,nuint,bool>? radialThreadHook;
    private int sceneLoadVersion;
    private string? sceneLoadStatus;
    internal static event Action<ProgressiveSceneTiming>? SceneLoadTimed;
    private DocumentStateId? occurrenceHandleState;
    // The drag of a selected part held by assembly relations, within what they leave free (2026-12-09, A4).
    private AssemblyDragSession? occurrenceDrag;
    private BodyId? occurrenceHandleBody;
    // The gizmo stands on a body that is moved by a "Move body" feature: not a plain primitive, in a part of several bodies.
    private bool occurrenceHandleByFeature;
    // G, R or Shift+D asked for the gizmo while the status bar has it switched off: it shows for this selection.
    private bool gizmoAsked;
    // Why the selection has no gizmo, for the status bar; null when it has one or needs no telling.
    private string? gizmoWhy;
    public ViewportPane()
    {
        radialMenu.Wheel+=OnRadialWheel;
        InitializeComponent();Loaded+=(_,_)=>OnPaneLoaded();Unloaded+=(_,_)=>OnPaneUnloaded();
    }
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if(IsLoaded){Detach();Attach();}
    }
    // The WPF dock rebuilt its grids whenever a side panel opened: it took the document pane out of the window and put it back, which
    // unloaded and loaded this pane again. Tearing the 3D view down on that and building a new one (a new native window, the whole scene
    // sent again) made the view flash on every panel switch (2026-12-02). The teardown waits until the dispatcher has finished such a
    // move, and happens only when the pane has not come back; Avalonia's NativeControlHost keeps the native window meanwhile.
    private int paneUnloads;
    private void OnPaneLoaded()
    {
        paneUnloads++;
        if(host is null){Attach();return;}
        // A kept view is not made ready again, so the radial menu's hook on the window is checked here: the view may have become
        // ready while the pane was out of the window, or the pane may now be in another window.
        if(host.Viewport is not null&&!ReferenceEquals(TopLevel.GetTopLevel(HostPanel),radialWindow))
        {DetachRadialWindowHook();AttachRadialWindowHook();}
    }
    private void OnPaneUnloaded()
    {
        int unload=++paneUnloads;
        if(host is null||document is not {} vm||vm.IsDetached||vm.Session.IsClosing){Detach();return;}
        Dispatcher.UIThread.Post(()=>{if(unload==paneUnloads&&!IsLoaded)Detach();},DispatcherPriority.Background);
    }
    /// <summary>How many native views this pane has built; moving the pane must not build another (see <see cref="OnPaneUnloaded"/>).</summary>
    internal int HostsBuilt {get;private set;}
    /// <summary>The native view's host, while the pane has one.</summary>
    internal OcctViewportHost? Host=>host;
    /// <summary>The native viewer, once it is ready.</summary>
    internal OcctViewport? Viewport=>host?.Viewport;
    /// <summary>The radial menu's hook is on the window this pane is in (it routes the wheel sent to that window).</summary>
    internal bool RadialWindowHooked=>radialWindow is not null&&ReferenceEquals(radialWindow,TopLevel.GetTopLevel(HostPanel));
    /// <summary>The main window the pane is in (its view model is the main view model), else the application's main window.</summary>
    private Window? MainWindow=>TopLevel.GetTopLevel(this) is Window {DataContext:MainWindowViewModel} own?own:MainWindows.Main;
    private Window? OwnerWindow=>TopLevel.GetTopLevel(this) as Window??MainWindows.Main;
    private void Attach()
    {
        if(host is not null||DataContext is not CadDocumentViewModel vm||vm.IsDetached||vm.Session.IsClosing)return;
        BeginGraphicsAttachment();document=vm;host=new(vm.Session.Assets);HostsBuilt++;
        main=MainWindow?.DataContext as MainWindowViewModel;
        host.RadialMenuEnabled=main?.ApplicationSettings.RadialMenu.IsEnabled??false;
        if(main is not null)main.PropertyChanged+=OnApplicationSettingsChanged;
        host.Ready+=OnReady;host.Error+=OnError;
        host.Destroying+=OnHostDestroying;
        host.ShortcutPressed+=OnShortcut;
        host.ContextMenuRequested+=OnContextMenu;
        // A press in a 3D view while this view's menu is open only closes the menu (WPF's menu holds the mouse).
        host.IsMenuOpen=IsReviewMenuOpen;host.MenuDismissRequested+=OnMenuDismissRequested;
        host.DoubleClicked+=OnDoubleClicked;host.MiddleDoubleClicked+=OnMiddleDoubleClicked;
        host.RadialStarted+=OnRadialStarted;host.RadialMoved+=OnRadialMoved;
        host.FocusLost+=OnHostFocusLost;
        host.RadialModifiersChanged+=OnRadialModifiersChanged;
        host.RadialCompleted+=OnRadialCompleted;host.RadialCancelled+=OnRadialCancelled;
        host.RadialWheel+=OnRadialWheel;
        host.FilesDropped+=OnFilesDropped;
        vm.SceneChanged+=OnScene;vm.PreviewChanged+=OnPreview;vm.FitRequested+=OnFit;vm.RevealRequested+=OnReveal;
        vm.ProjectionRequested+=OnProjection;vm.DisplayModeRequested+=OnDisplay;vm.ViewRequested+=OnViewRequested;vm.Selection.Changed+=OnSelection;
        vm.ViewportSettingsChanged+=OnViewportSettings;vm.PropertyChanged+=OnDocumentProperty;
        vm.Detaching+=OnDocumentDetaching;vm.Review.ViewChanged+=OnReview;vm.Review.SeeThroughChanged+=OnSeeThroughChanged;vm.Review.FocusRequested+=OnFocus;
        vm.Review.SectionChanged+=OnReviewSection;
        vm.Review.PropertyChanged+=OnReviewSettingsChanged;
        vm.Review.MeasurementOverlayChanged+=OnMeasurementOverlays;
        vm.AssemblyConstraints.DatumPickRequested+=OnDatumPickRequested;
        vm.DrawingDatumPickRequested+=OnDatumPickRequested;
        vm.SketchFacePickRequested+=OnDatumPickRequested;
        vm.ModelPickRequested+=OnDatumPickRequested;
        vm.BodyFeatureEditRequested+=OnBodyFeatureEditRequested;
        vm.ComponentInsertion.PropertyChanged+=OnComponentInsertionProperty;
        vm.DatumTool.PropertyChanged+=OnDatumToolProperty;vm.SceneChanged+=OnDatumScene;vm.SheetMetalConversionTool.PropertyChanged+=OnDatumToolProperty;
        vm.Review.CaptureCamerasRequested+=OnCaptureCameras;vm.Review.RestoreCamerasRequested+=OnRestoreCameras;
        vm.Markup.Changed+=OnMarkupChanged;vm.Markup.ToolRequested+=OnMarkupToolRequested;vm.Markup.SheetViewRequested+=OnMarkupSheetView;
        HostPanel.Children.Add(host);
    }
    private void OnReady(object? sender,EventArgs e)
    {
        if(!ReferenceEquals(sender,host)||host?.Viewport is not {} viewport||document is not {} vm)return;
        AttachRadialWindowHook();
        if(!Guard(()=>{viewport.SetDisplayMode(vm.CurrentDisplayMode);if(IsSecondary&&SavedCamera is null)viewport.SetProjection(CadProjection.Top);if(SavedCamera is {} c)viewport.RestoreCamera(c);viewport.SetBackgroundGradient(vm.BackgroundTopArgb,vm.BackgroundBottomArgb);viewport.SetWorkGrid(vm.GridVisible,vm.GridSpacingMm,vm.WorkPlaneSettings);viewport.SetOriginAxes(vm.OriginSettings);viewport.SetConstructionMode(vm.IsViewportConstructing);viewport.SetSection(vm.Review.Section);viewport.SetViewCubeAppearance(ViewCubeAppearance());viewport.SetViewCubeVisible(main?.ApplicationSettings.Viewport.ShowViewCube??true);ApplyViewerSettings(viewport);if(!IsSecondary&&SavedCamera is null)ApplyDefaultProjection(viewport);viewport.SetPerspective(vm.IsPerspective);if(vm.IsZoomWindowPending)viewport.BeginZoomWindow();ShowScene(vm.Review.Filter(vm.PreviewScene??vm.Scene),SavedCamera is null);}))return;
        OnSelection(this,EventArgs.Empty);
        viewport.SelectionChanged+=OnNativeSelection;
        viewport.SectionPlaneRequested+=OnSectionPlane;viewport.SectionPlanePicked+=OnSectionPlanePicked;
        viewport.GeometrySelectionChanged+=OnGeometrySelection;
        viewport.MeasurementPointPicked+=OnMeasurementPoint;viewport.MeasurementGeometryPicked+=OnMeasurementGeometry;
        viewport.MeasurementPointRejected+=OnMeasurementRejected;
        OnReviewSettingsChanged(this,new PropertyChangedEventArgs(null));
        OnReviewSection(this,EventArgs.Empty);
        viewport.AssemblyDatumSelected+=OnAssemblyDatumSelected;
        viewport.AssemblyDatumPickRejected+=OnAssemblyDatumPickRejected;
        viewport.ConstructionPointer+=OnConstructionPointer;
        viewport.ComponentPreviewPointer+=OnComponentPreviewPointer;
        viewport.ConstructionPressed+=OnConstructionPressed;
        viewport.NavigationStarted+=OnNavigationStarted;
        viewport.ZoomWindowCompleted+=OnZoomWindowCompleted;
        viewport.ShapedSelectionCompleted+=OnShapedSelectionCompleted;
        viewport.WalkFinished+=OnWalkFinished;
        viewport.MarkupDrawn+=OnMarkupDrawn;viewport.MarkupTextRequested+=OnMarkupTextRequested;Guard(ApplyMarkup);
        Guard(ApplySeeThrough);
        Guard(ApplyDatumGlyphs);
        Guard(ApplyExplodeTrails);
        viewport.ViewCubeOrientationRequested+=OnCubeOrientation;
        viewport.ViewCubeTurnRequested+=OnCubeTurn;
        viewport.SolidHandleChanged+=OnSolidHandleChanged;
        viewport.SolidHandleFinished+=OnSolidHandleFinished;
        viewport.OccurrenceGizmoFinished+=OnOccurrenceGizmoFinished;
        viewport.KeyedTransformFollowed+=OnKeyedTransformFollowed;viewport.KeyedTransformClicked+=OnKeyedTransformClicked;viewport.KeyedTransformEnded+=OnKeyedTransformEnded;
        viewport.KeyedPlaneFollowed+=OnKeyedPlaneFollowed;
        RefreshSolidHandles();
        Guard(ApplyComponentPreview);
        RefreshOccurrenceHandles();CompleteGraphicsRecovery(viewport);
    }
    private void Detach()
    {
        var vm=document;var closing=host;var viewport=closing?.Viewport;
        var primary=graphicsPrimaryFailure;bool automaticRetirement=retiringGraphicsHost;bool disposedOwner=false;
        var cleanupFailures=new List<Exception>();
        void Track(Exception failure)
        {
            cleanupFailures.Add(failure);
            if(primary is not null)RecordGraphicsRecoveryFailure(primary,failure);
            else if(cleanupFailures.Count>1)RecordGraphicsRecoveryFailure(cleanupFailures[0],failure);
        }
        void Retire(Action action)
        {
            try{action();}
            catch(Exception failure)
            {
                Track(failure);
                try{vm?.Report(failure);}catch(Exception reporting){Track(reporting);}
            }
        }
        // Teardown continues through every subscription, capture, popup and
        // native owner even when an earlier operation fails.
        Retire(EndGraphicsAttachment);
        if(viewport is not null)Retire(()=>
            disposedOwner=viewport.TryObserveRecoverableGraphicsFault(out var observation)&&observation.OwnerDisposed);
        Retire(CancelSceneLoad);Retire(DetachRadialWindowHook);Retire(StopTurntable);Retire(StopGhostTimer);Retire(()=>StopWalk(true));
        Retire(CloseReviewMenu);Retire(radialMenu.Close);
        Retire(()=>{if(reviewMenu is {} menu)menu.DataContext=null;});Retire(StopCameraAnimation);
        if(main is {} previousMain){main=null;Retire(()=>previousMain.PropertyChanged-=OnApplicationSettingsChanged);}
        if(vm is not null)
        {
            Retire(()=>vm.Detaching-=OnDocumentDetaching);
            Retire(()=>vm.Review.ViewChanged-=OnReview);
            Retire(()=>vm.Review.SeeThroughChanged-=OnSeeThroughChanged);
            Retire(()=>vm.Review.SectionChanged-=OnReviewSection);
            Retire(()=>vm.Review.PropertyChanged-=OnReviewSettingsChanged);
            Retire(()=>vm.Review.MeasurementOverlayChanged-=OnMeasurementOverlays);
            Retire(()=>vm.Review.FocusRequested-=OnFocus);
            Retire(()=>vm.AssemblyConstraints.DatumPickRequested-=OnDatumPickRequested);
            Retire(()=>vm.DrawingDatumPickRequested-=OnDatumPickRequested);
            Retire(()=>vm.SketchFacePickRequested-=OnDatumPickRequested);
            Retire(()=>vm.ModelPickRequested-=OnDatumPickRequested);
            Retire(()=>vm.BodyFeatureEditRequested-=OnBodyFeatureEditRequested);
            Retire(()=>vm.ComponentInsertion.PropertyChanged-=OnComponentInsertionProperty);
            Retire(()=>vm.DatumTool.PropertyChanged-=OnDatumToolProperty);Retire(()=>vm.SceneChanged-=OnDatumScene);Retire(()=>vm.SheetMetalConversionTool.PropertyChanged-=OnDatumToolProperty);
            Retire(()=>vm.Review.CaptureCamerasRequested-=OnCaptureCameras);
            Retire(()=>vm.Review.RestoreCamerasRequested-=OnRestoreCameras);
            Retire(()=>vm.Markup.Changed-=OnMarkupChanged);Retire(()=>vm.Markup.ToolRequested-=OnMarkupToolRequested);Retire(()=>vm.Markup.SheetViewRequested-=OnMarkupSheetView);
            Retire(()=>vm.SceneChanged-=OnScene);
            Retire(()=>vm.PreviewChanged-=OnPreview);
            Retire(()=>vm.FitRequested-=OnFit);Retire(()=>vm.RevealRequested-=OnReveal);
            Retire(()=>vm.ProjectionRequested-=OnProjection);
            Retire(()=>vm.DisplayModeRequested-=OnDisplay);
            Retire(()=>vm.ViewRequested-=OnViewRequested);
            Retire(()=>vm.Selection.Changed-=OnSelection);
            Retire(()=>vm.ViewportSettingsChanged-=OnViewportSettings);
            Retire(()=>vm.PropertyChanged-=OnDocumentProperty);
        }
        if(viewport is not null)
        {
            Retire(()=>
            {
                var camera=disposedOwner?viewport.LastKnownCamera:viewport.CaptureCamera();
                if(camera is not null)SavedCamera=camera;
            });
            Retire(()=>viewport.SelectionChanged-=OnNativeSelection);
            Retire(()=>viewport.SectionPlaneRequested-=OnSectionPlane);Retire(()=>viewport.SectionPlanePicked-=OnSectionPlanePicked);
            Retire(()=>viewport.GeometrySelectionChanged-=OnGeometrySelection);
            Retire(()=>viewport.MeasurementPointPicked-=OnMeasurementPoint);Retire(()=>viewport.MeasurementGeometryPicked-=OnMeasurementGeometry);
            Retire(()=>viewport.MeasurementPointRejected-=OnMeasurementRejected);
            Retire(()=>viewport.AssemblyDatumSelected-=OnAssemblyDatumSelected);
            Retire(()=>viewport.AssemblyDatumPickRejected-=OnAssemblyDatumPickRejected);
            Retire(()=>viewport.ConstructionPointer-=OnConstructionPointer);
            Retire(()=>viewport.ComponentPreviewPointer-=OnComponentPreviewPointer);
            Retire(()=>viewport.ConstructionPressed-=OnConstructionPressed);
            Retire(()=>viewport.NavigationStarted-=OnNavigationStarted);
            Retire(()=>viewport.ZoomWindowCompleted-=OnZoomWindowCompleted);
            Retire(()=>viewport.ShapedSelectionCompleted-=OnShapedSelectionCompleted);
            Retire(()=>viewport.WalkFinished-=OnWalkFinished);
            Retire(()=>viewport.MarkupDrawn-=OnMarkupDrawn);Retire(()=>viewport.MarkupTextRequested-=OnMarkupTextRequested);
            Retire(()=>viewport.ViewCubeOrientationRequested-=OnCubeOrientation);
            Retire(()=>viewport.ViewCubeTurnRequested-=OnCubeTurn);
            Retire(()=>viewport.SolidHandleChanged-=OnSolidHandleChanged);
            Retire(()=>viewport.SolidHandleFinished-=OnSolidHandleFinished);
            Retire(()=>viewport.OccurrenceGizmoFinished-=OnOccurrenceGizmoFinished);
            Retire(()=>viewport.KeyedTransformFollowed-=OnKeyedTransformFollowed);Retire(()=>viewport.KeyedTransformClicked-=OnKeyedTransformClicked);
            Retire(()=>viewport.KeyedPlaneFollowed-=OnKeyedPlaneFollowed);
            Retire(()=>viewport.KeyedTransformEnded-=OnKeyedTransformEnded);Retire(()=>OnKeyedTransformEnded(this,EventArgs.Empty));
        }
        if(closing is not null)
        {
            host=null;
            Retire(()=>closing.Ready-=OnReady);
            Retire(()=>closing.Error-=OnError);
            Retire(()=>closing.Destroying-=OnHostDestroying);
            Retire(()=>closing.ShortcutPressed-=OnShortcut);
            Retire(()=>closing.ContextMenuRequested-=OnContextMenu);
            Retire(()=>{closing.IsMenuOpen=null;closing.MenuDismissRequested-=OnMenuDismissRequested;});
            Retire(()=>closing.DoubleClicked-=OnDoubleClicked);
            Retire(()=>closing.MiddleDoubleClicked-=OnMiddleDoubleClicked);
            Retire(()=>closing.RadialStarted-=OnRadialStarted);
            Retire(()=>closing.FocusLost-=OnHostFocusLost);
            Retire(()=>closing.RadialMoved-=OnRadialMoved);
            Retire(()=>closing.RadialModifiersChanged-=OnRadialModifiersChanged);
            Retire(()=>closing.RadialCompleted-=OnRadialCompleted);
            Retire(()=>closing.RadialCancelled-=OnRadialCancelled);
            Retire(()=>closing.RadialWheel-=OnRadialWheel);
            Retire(()=>closing.FilesDropped-=OnFilesDropped);
            // The native window goes now, as WPF's HwndHost.Dispose did; Avalonia would destroy it later, after the dispatcher's idle.
            Retire(()=>HostPanel.Children.Remove(closing));Retire(closing.Dispose);
        }
        document=null;
        if(automaticRetirement)
        {
            // An already disposed exact native owner rejects owner operations;
            // those exceptions remain on the primary error. Every other
            // teardown failure prevents replacement instead of hiding a leak.
            bool IsOnlyDisposedOwnerFailure(Exception failure)
            {
                var seen=new HashSet<Exception>(ReferenceEqualityComparer.Instance);
                var pending=new Stack<Exception>();pending.Push(failure);
                while(pending.TryPop(out var current))
                {
                    if(!seen.Add(current))continue;
                    if(current is not ObjectDisposedException disposed||
                        disposed.ObjectName!=typeof(NativeViewer).FullName)return false;
                    if(current.InnerException is {} inner)pending.Push(inner);
                    foreach(string key in new[]{"Cadoryx.Rendering.CleanupFailures","Cadoryx.Viewport.GraphicsRecoveryFailures"})
                        if(current.Data[key] is IEnumerable<Exception> additional)
                            foreach(var error in additional)pending.Push(error);
                }
                return true;
            }
            var fatal=cleanupFailures.FirstOrDefault(failure=>!(disposedOwner&&IsOnlyDisposedOwnerFailure(failure)));
            if(fatal is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fatal).Throw();
        }
    }
    private void OnDocumentDetaching(object? sender,EventArgs e)=>Detach();
    private void OnCaptureCameras(object? sender,EventArgs e)=>Guard(()=>{if(host?.Viewport is {} v)SavedCamera=v.CaptureCamera();});
    private void OnRestoreCameras(object? sender,EventArgs e)=>Guard(()=>{if(host?.Viewport is {} v&&SavedCamera is {} c){StopCameraAnimation();v.RestoreCamera(c);v.Redraw();if(!IsSecondary)document?.ReportPerspective(c.Perspective);}});
    private void OnHostDestroying(object? sender,EventArgs e){DetachRadialWindowHook();CloseReviewMenu();radialMenu.Close();StopCameraAnimation();StopTurntable();StopGhostTimer();StopWalk(true);Guard(CancelSceneLoad);Guard(()=>{if(document is {} vm&&host?.Viewport is {} viewport)SavedCamera=viewport.CaptureCamera();});}
    private void OnScene(object? sender,EventArgs e)=>Guard(()=>{if(document is {} vm){RememberScene(vm.Scene);ShowScene(vm.Review.Filter(vm.Scene));ApplyExplodeTrails();OnReviewSection(sender,e);RefreshSolidHandles();RefreshOccurrenceHandles();}});
    private void OnPreview(object? sender,EventArgs e)=>Guard(()=>{if(document is {} vm){ShowScene(vm.Review.Filter(vm.PreviewScene??vm.Scene));ApplyExplodeTrails();RefreshSolidHandles();RefreshOccurrenceHandles();}});
    // The bodies of the scene shown before the latest change, to tell what a commit made or changed.
    private HashSet<(OccurrencePath Path,BodyId Body,GeometryAssetRef Geometry)> sceneBefore=[],sceneNow=[];
    private static HashSet<(OccurrencePath Path,BodyId Body,GeometryAssetRef Geometry)> Keys(CadScene scene)=>scene.Items.Select(i=>(i.Path,i.BodyId,i.Geometry)).ToHashSet();
    private void RememberScene(CadScene scene){sceneBefore=sceneNow;sceneNow=Keys(scene);}
    /// <summary>The scale of the window the view is in: device pixels per device-independent pixel (WPF's DPI scale).</summary>
    private double Scaling=>TopLevel.GetTopLevel(this)?.RenderScaling??1;
    /// <summary>A point on the screen (device pixels) in the native view's own pixels.</summary>
    private (int X,int Y) ViewPixels(OcctViewportHost view,Point screenPoint)
    {
        var client=view.PointToClient(new PixelPoint((int)Math.Round(screenPoint.X),(int)Math.Round(screenPoint.Y)));
        double scale=Scaling;return((int)Math.Round(client.X*scale),(int)Math.Round(client.Y*scale));
    }
    /// <summary>After a commit: the camera moves (eased, to fit everything) only when a new or changed body is not wholly in view.</summary>
    private void OnReveal(object? sender,EventArgs e)
    {
        if(!IsActive)return;
        Guard(()=>
        {
            if(document is not {} vm||host?.Viewport is not {} viewport)return;
            // The scene before the commit: the one before the last shown change when that change was the commit, else the one shown.
            var baseline=Keys(vm.Scene).SetEquals(sceneNow)?sceneBefore:sceneNow;
            var made=vm.Review.Filter(vm.Scene).Items.Where(i=>!baseline.Contains((i.Path,i.BodyId,i.Geometry))).ToArray();
            if(SceneEnvelope.Measure(made) is not {} b)return;
            double scale=Scaling,w=host.Bounds.Width*scale,h=host.Bounds.Height*scale;
            for(int i=0;i<8;i++)
            {
                var corner=new Vector3d((i&1)==0?b.Min.X:b.Max.X,(i&2)==0?b.Min.Y:b.Max.Y,(i&4)==0?b.Min.Z:b.Max.Z);
                var (x,y)=viewport.WorldToScreen(corner);
                if(x<0||y<0||x>w||y>h){StartCameraAnimation(viewport.CaptureFitTarget());return;}
            }
        });
    }
    private void OnFit(object? sender,EventArgs e){if(IsActive)Guard(()=>{if(host?.Viewport is {} viewport)StartCameraAnimation(viewport.CaptureFitTarget());});}
    private void OnReview(object? sender,EventArgs e)=>Guard(()=>{if(document is {} vm&&host?.Viewport is {} viewport){ShowScene(vm.Review.Filter(vm.PreviewScene??vm.Scene));ApplyExplodeTrails();OnReviewSection(sender,e);RefreshOccurrenceHandles();}});
    private void OnReviewSection(object? sender,EventArgs e)=>Guard(()=>
    {
        if(document is not {} vm||host?.Viewport is not {} viewport)return;
        viewport.SetSections(vm.Review.SectionSnapshots,vm.Review.Section,vm.Review.IsViewportSection);
        viewport.SetPointMeasurementMode(vm.Review.ViewportMeasurementMode);
        viewport.SetReviewInteraction(vm.Review.IsViewportSection,vm.Review.IsViewportMeasurement);
        RefreshSolidHandles();RefreshOccurrenceHandles();
    });
    private void OnSectionPlane(object? sender,SectionPlaneRequest plane)=>document?.Review.MoveViewportSectionPlane(plane.Axis,plane.Normal,plane.OffsetMm);
    private void OnSectionPlanePicked(object? sender,SectionAxis axis)=>document?.Review.SelectViewportSection(axis);
    private void OnMeasurementPoint(object? sender,ViewportMeasurementPick pick)=>document?.Review.AcceptViewportPoint(pick);
    private void OnMeasurementGeometry(object? sender,ViewportGeometryMeasurement measured)=>document?.Review.AcceptViewportGeometry(measured);
    private void OnMeasurementRejected(object? sender,string message)
    {
        if(document is not {} vm)return;
        vm.Review.RejectViewportMeasurementPick(message);
        // Facing a plane has no panel of its own: the status bar says why the click was not taken.
        if(vm.Review.ViewportMeasurementMode==ViewportMeasurementMode.AlignView)ShowStatus(vm.Review.MeasurementStatus);
    }
    private void OnMeasurementOverlays(object? sender,EventArgs e)=>Guard(()=>
        host?.Viewport?.SetMeasurementOverlay(document?.Review.MeasurementPicks.Select(pick=>pick.Point)??[]));
    private void OnReviewSettingsChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(DocumentReviewViewModel.IsViewportSection))
        {if(document?.Review.IsViewportSection==true&&main is not null)main.LayoutService.ShowAnchorable(main.Review);return;}
        if(e.PropertyName is not (null or nameof(DocumentReviewViewModel.HighlightWhileHover) or nameof(DocumentReviewViewModel.SelectionLevel)))return;
        Guard(()=>
        {
            if(document is not {} vm||host?.Viewport is not {} viewport)return;
            viewport.SetHighlightWhileHover(vm.Review.HighlightWhileHover);
            if(viewport.SelectionLevel!=vm.Review.SelectionLevel)vm.ClearPreselection();
            viewport.SetReviewSelectionLevel(vm.Review.SelectionLevel);
            RefreshSolidHandles();RefreshOccurrenceHandles();
        });
    }
    private void OnGeometrySelection(object? sender,(CadSelectionLevel Level,int Count) selected)
    {
        if(main is null)return;
        string key=selected.Level switch{CadSelectionLevel.Edge=>"SelectionEdge",CadSelectionLevel.Vertex=>"SelectionVertex",_=>"SelectionFace"};
        main.StatusText=string.Format(Strings.GeometrySelectionCount,selected.Count,Strings.ResourceManager.GetString(key,Strings.Culture));
        // P9 (2026-12-09): the faces or edges themselves, for a fillet, chamfer, shell or draft started after them or open now.
        if(document is {} vm&&host?.Viewport is {} viewport)Guard(()=>{vm.ReceivePreselection(viewport.ReadSelectedSubshapes()
            .Select(p=>new ModelSubshape(p.Path,p.Body,p.FullTopologyIndex,p.Fingerprint,p.Kind,p.AdapterVersion,p.AdjacentFace)));DialogKeys.NotifyExternalInput();});
    }
    private void ShowScene(CadScene scene,bool fit=false)
    {
        CancelSceneLoad();
        if(host?.Viewport is not {} viewport)return;
        if((scene.Items.Length<300&&!IsHeavy(scene))||viewport.VisibleBodyCount!=0)
        {viewport.SetScene(scene);if(fit)viewport.FitAll();return;}
        viewport.BeginProgressiveScene(scene);
        if(fit&&SceneEnvelope.Measure(scene.Items) is not null)
            viewport.RestoreCamera(SceneEnvelope.FitVisible(viewport.CaptureCamera(),scene.Items));
        int version=sceneLoadVersion;
        _=ContinueSceneLoadAsync(viewport,scene,version);
    }
    /// <summary>
    /// From this much stored geometry on, a scene of a few bodies is shown body by body as a scene of hundreds is (2026-12-04,
    /// "打开文件非常的慢"): the seven bodies of a 59 MB document were read, meshed and drawn in one call that held the window
    /// for 14 s. Between two bodies the window paints, tells how far it is and takes input.
    /// </summary>
    internal static long ProgressiveGeometryBytes{get;set;}=4L<<20;
    private bool IsHeavy(CadScene scene)
    {
        if(scene.Items.Length<2||document?.Session.Assets is not {} assets)return false;
        try
        {
            long bytes=0;var seen=new HashSet<AssetId>();
            foreach(var item in scene.Items)
            {
                if(!seen.Add(item.Geometry.AssetId))continue;
                using var lease=assets.Acquire(item.Geometry.AssetId);
                if((bytes+=lease.Length)>=ProgressiveGeometryBytes)return true;
            }
            return false;
        }
        // A scene whose geometry cannot be weighed is shown as before; showing it tells what is wrong with it.
        catch(Exception error) when(error is KeyNotFoundException or InvalidOperationException or ObjectDisposedException){return false;}
    }
    internal bool IsSceneLoading=>sceneLoadStatus is not null;
    internal void ShowSceneForSmoke(CadScene scene)=>ShowScene(scene);
    // WPF's Dispatcher.Yield(DispatcherPriority.Background): the rest runs after everything of a higher priority (input, layout, paint).
    private static async Task YieldBackground()=>await Dispatcher.UIThread.InvokeAsync(()=>{},DispatcherPriority.Background);
    private async Task ContinueSceneLoadAsync(OcctViewport viewport,CadScene scene,int version)
    {
        try
        {
            int count=0,batches=0,redraws=0,statusUpdates=1;
            var redrawClock=Stopwatch.StartNew();var statusClock=Stopwatch.StartNew();var sceneClock=Stopwatch.StartNew();double firstVisibleMs=0;
            SetSceneLoadStatus(0,scene.Items.Length);
            await YieldBackground();
            while(count<scene.Items.Length)
            {
                if(version!=sceneLoadVersion||!ReferenceEquals(host?.Viewport,viewport))return;
                bool redraw=count==0||redrawClock.ElapsedMilliseconds>=1200;
                count=viewport.AppendProgressiveScene(64,TimeSpan.FromMilliseconds(50),redraw);
                batches++;if(redraw)redraws++;
                if(firstVisibleMs==0&&count>0)firstVisibleMs=sceneClock.Elapsed.TotalMilliseconds;
                if(redraw)redrawClock.Restart();
                if(statusClock.ElapsedMilliseconds>=250||count==scene.Items.Length)
                {SetSceneLoadStatus(count,scene.Items.Length);statusUpdates++;statusClock.Restart();}
                // Background priority allows paint, pointer navigation and cancellation between native batches.
                await YieldBackground();
            }
            if(version!=sceneLoadVersion||!ReferenceEquals(host?.Viewport,viewport))return;
            viewport.CompleteProgressiveScene();
            SceneLoadTimed?.Invoke(new(scene.DocumentId,IsSecondary,scene.Items.Length,firstVisibleMs,
                sceneClock.Elapsed.TotalMilliseconds,batches,redraws,statusUpdates));
            ClearSceneLoadStatus();RefreshOccurrenceHandles();CompleteGraphicsRecovery(viewport);
        }
        catch(Exception ex)
        {
            if(version!=sceneLoadVersion||!ReferenceEquals(host?.Viewport,viewport))return;
            viewport.PreserveGraphicsFailure(ex);
            try{viewport.AbortProgressiveScene();}catch(Exception cleanup){document?.Report(cleanup);}
            ClearSceneLoadStatus();ReportViewportFailure(ex,host,viewport);
        }
    }
    private void SetSceneLoadStatus(int count,int total)
    {
        if(main is null)return;
        var format=Strings.ResourceManager.GetString("ViewportLoadingFormat",Strings.Culture)??"Loading view {0}/{1}…";
        main.StatusText=sceneLoadStatus=string.Format(format,count,total);
    }
    private void ClearSceneLoadStatus()
    {
        if(main is not null&&main.StatusText==sceneLoadStatus)main.StatusText=Strings.Ready;
        sceneLoadStatus=null;
    }
    private void CancelSceneLoad()
    {
        sceneLoadVersion++;
        try{host?.Viewport?.AbortProgressiveScene();}finally{ClearSceneLoadStatus();}
    }
    private void OnFocus(object? sender,Bounds3d bounds){if(IsActive)Guard(()=>{if(host?.Viewport is {} viewport)StartCameraAnimation(viewport.CaptureFocusTarget(bounds));});}
    private void ActivatePane(){if(document is {} vm)vm.Review.ActivePane=IsSecondary?1:0;}
    private ContextMenu? reviewMenu;
    /// <summary>The review menu, made from the resources the first time it is needed.</summary>
    internal ContextMenu ReviewMenu=>reviewMenu??=(ContextMenu)Resources["ReviewContextMenu"]!;
    /// <summary>
    /// Teardown only closes a menu that exists. Asking for it there would make it, and while the application shuts down with a 3D view open that throws
    /// and ends the process.
    /// </summary>
    internal bool ReviewMenuCreated=>reviewMenu is not null;
    private void CloseReviewMenu(){if(reviewMenu is {} menu)menu.Close();}
    /// <summary>Whether the view's menu is open; asked by the native view when a button is pressed in a 3D view.</summary>
    internal bool IsReviewMenuOpen()=>reviewMenu?.IsOpen==true;
    // The press only closes the menu; the view does not see it (OcctViewportHost.IsMenuOpen).
    private void OnMenuDismissRequested(object? sender,EventArgs e)=>CloseReviewMenu();
    /// <summary>
    /// "Select other" (2026-12-04): the bodies under the right click, nearest first, each by its name and, in an assembly, its
    /// instance; the one that is selected is checked. Hidden unless bodies lie behind one another there, and while the view picks
    /// faces, edges, measuring points or a tool's points, where a click means something else.
    /// </summary>
    internal void FillSelectOther(MenuItem menu,Point screenPoint)
    {
        menu.Items.Clear();menu.IsVisible=false;
        if(document is not {} vm||host?.Viewport is not {} viewport||vm.PreviewScene is not null||vm.IsViewportConstructing||vm.Review.IsViewportMeasurement||
           vm.IsModelPickPending||vm.IsSketchFacePickPending||vm.IsDrawingDatumPickPending||
           vm.AssemblyConstraints.IsPickPending||vm.ModelingMode!=CadModelingMode.None||vm.EditingFeature is not null||vm.HasActivePanelTool)return;
        var (x,y)=ViewPixels(host,screenPoint);
        var snapshot=vm.Session.Snapshot;
        if(vm.Review.SelectionLevel is CadSelectionLevel.Face or CadSelectionLevel.Edge)
        {
            IReadOnlyList<(SubshapePick Pick,int DetectedRank)> shapes=[];
            if(!Guard(()=>shapes=viewport.SubshapesAt(x,y))||shapes.Count<2)return;
            foreach(var (pick,rank) in shapes)
            {
                string bodyName=snapshot.Bodies.TryGetValue(pick.Body,out var rec)?rec.Name:Strings.ResourceManager.GetString("SelectionBody",Strings.Culture)??"Body";
                string kindText=pick.Kind==TopologyKind.Edge?Strings.SelectionEdge:Strings.SelectionFace;
                // The names in a text of their own (2026-12-16): as the header itself they lost their underscore, the mark of an access key.
                string shapeName=$"{kindText} #{pick.FullTopologyIndex} — {bodyName}";
                var item=new MenuItem{Header=new TextBlock{Text=shapeName},[AutomationProperties.NameProperty]=shapeName,ToggleType=MenuItemToggleType.CheckBox,StaysOpenOnClick=false,
                    IsChecked=vm.PreselectedSubshapes.Any(s=>s.Body==pick.Body&&s.Index==pick.FullTopologyIndex&&s.Kind==pick.Kind)};
                int chosenRank=rank;
                // The check mark toggles: the face or edge joins the chosen ones or leaves them (2026-12-14: it replaced them).
                item.Click+=(_,_)=>Guard(()=>{if(viewport.SelectSubshapeAt(x,y,chosenRank,toggle:true))vm.ReceivePreselection(viewport.ReadSelectedSubshapes()
                    .Select(s=>new ModelSubshape(s.Path,s.Body,s.FullTopologyIndex,s.Fingerprint,s.Kind,s.AdapterVersion,s.AdjacentFace)));});
                menu.Items.Add(item);
            }
            if(menu.Items.Count>=2)menu.IsVisible=true;else menu.Items.Clear();
            return;
        }
        if(vm.Review.SelectionLevel!=CadSelectionLevel.Entity)return;
        IReadOnlyList<SceneItem> bodies=[];
        if(!Guard(()=>bodies=viewport.BodiesAt(x,y))||bodies.Count<2)return;
        var instances=snapshot.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.Name);
        // Bodies of one part show their names alone; when they belong to several instances each says which.
        bool several=bodies.Select(b=>b.Path).Distinct().Count()>1;
        foreach(var body in bodies)
        {
            if(!snapshot.Bodies.TryGetValue(body.BodyId,out var record))continue;
            string name=several&&instances.TryGetValue(body.Path,out var instance)?instance+" / "+record.Name:record.Name;
            var item=new MenuItem{Header=new TextBlock{Text=name},[AutomationProperties.NameProperty]=name,ToggleType=MenuItemToggleType.CheckBox,StaysOpenOnClick=false,
                IsChecked=vm.Selection.Items.Any(s=>s.Path.Equals(body.Path)&&s.BodyId==body.BodyId)};
            // The check mark toggles: the body joins the selection or leaves it (2026-12-14: it replaced the selection).
            var chosen=body;item.Click+=(_,_)=>Guard(()=>vm.ToggleInSelection(chosen));
            menu.Items.Add(item);
        }
        if(menu.Items.Count>=2)menu.IsVisible=true;else menu.Items.Clear();
    }
    /// <summary>Opens the view's menu at a screen point (device pixels), as a right click there does.</summary>
    internal void OpenReviewMenu(Point screenPoint)=>OnContextMenu(host,screenPoint);
    private void OnContextMenu(object? sender,Point screenPoint)
    {
        if(document is null||host is null||!IsLoaded)return;
        // The right button during a keyed move or turn cancels it, as in Blender; no menu opens.
        if(keyed is not null){FinishKeyed(false);return;}
        ActivatePane();
        var point=HostPanel.PointToClient(new PixelPoint((int)Math.Round(screenPoint.X),(int)Math.Round(screenPoint.Y)));
        var menu=ReviewMenu;
        menu.DataContext=document.Review;
        SelectUnderPointer(screenPoint);
        ArrangeReviewMenu(screenPoint);
        // WPF's PlacementMode.RelativePoint: the menu's top left corner at the point of the click, kept on the screen.
        menu.PlacementTarget=HostPanel;menu.Placement=PlacementMode.AnchorAndGravity;
        menu.PlacementAnchor=PopupAnchor.TopLeft;menu.PlacementGravity=PopupGravity.BottomRight;
        menu.PlacementRect=new Rect(point,new Size(1,1));menu.HorizontalOffset=0;menu.VerticalOffset=0;
        menu.Open(HostPanel);
    }
    /// <summary>
    /// A right click on a body that is not selected selects it, so that the menu is about what was clicked (2026-12-06: the menu
    /// shows the rows of the selection only; before, a right click never changed the selection, and the menu was the same
    /// anywhere). A right click on a selected body, or beside the model, leaves the selection as it is. Not while the view picks
    /// faces, edges, measuring points or a tool's points, where a click means something else.
    /// </summary>
    internal void SelectUnderPointer(Point screenPoint)
    {
        if(document is not {} vm||host?.Viewport is not {} viewport||vm.PreviewScene is not null||vm.IsViewportConstructing||vm.Review.IsViewportMeasurement||
           vm.Review.SelectionLevel!=CadSelectionLevel.Entity||vm.IsModelPickPending||vm.IsSketchFacePickPending||vm.IsDrawingDatumPickPending||
           // 2026-12-06: nor while a mate or an assembly pick waits for a click, or a tool or an opened feature is at work (a new
           // selection would close a feature that was opened and left as it was).
           vm.AssemblyConstraints.IsPickPending||vm.ModelingMode!=CadModelingMode.None||vm.EditingFeature is not null||vm.HasActivePanelTool)return;
        var (x,y)=ViewPixels(host,screenPoint);
        IReadOnlyList<SceneItem> bodies=[];
        if(!Guard(()=>bodies=viewport.BodiesAt(x,y))||bodies.Count==0)return;
        // One of the bodies under the pointer is selected already (the far one, chosen with "Select other", say): it stays.
        if(bodies.Any(body=>vm.Selection.Items.Any(s=>s.Path.Equals(body.Path)&&s.BodyId==body.BodyId)))return;
        OnNativeSelection(this,[bodies[0]]);
    }
    /// <summary>
    /// What the view's menu shows for what is selected now (2026-12-06, user: "三维视图右键菜单 太多要、简化。有些要选中时候才显示的，
    /// 有些平常显示的，重复的要删除掉"). Before, its 26 rows were all there whatever was selected, greyed out where they could do
    /// nothing. With nothing selected it is the view's rows (Fit, Look at a face) and the scene's (Hide all; Show all and Swap
    /// once something is hidden). With a selection it is what is done to it: Hide, Isolate, See-through, the keyed move and turn,
    /// Duplicate, Delete; the body tools for one body, the booleans for two or more. A row that could change nothing is left out.
    /// </summary>
    internal void ArrangeReviewMenu(Point screenPoint)
    {
        if(document is not {} vm||host is null)return;
        var review=vm.Review;var viewport=host.Viewport;
        int bodies=vm.Selection.Items.Select(i=>i.BodyId).Distinct().Count();
        bool any=bodies>0||vm.Selection.Occurrence is not null,hidden=review.ShowAllCommand.CanExecute(null);
        bool busy=vm.IsLockedByEditor||vm.IsReadOnly||vm.IsClosingRequested;
        bool hasPreselectedFaces=review.SelectionLevel==CadSelectionLevel.Face&&vm.PreselectedSubshapes.Any(s=>s.Kind==TopologyKind.Face);
        bool hasPreselectedEdges=review.SelectionLevel==CadSelectionLevel.Edge&&vm.PreselectedSubshapes.Any(s=>s.Kind==TopologyKind.Edge);
        bool hasPreselectedSubshapes=hasPreselectedFaces||hasPreselectedEdges;
        foreach(var item in ReviewMenu.Items.OfType<MenuItem>())
        {
            bool shown=true,enabled=true;
            switch(item.Tag as string)
            {
                // "Edit feature" opens the feature that made the one selected body.
                case "EditFeature":shown=vm.SelectedBodyFeature is not null;enabled=!busy&&vm.EditingFeature is null;break;
                case "SelectOther":FillSelectOther(item,screenPoint);continue;
                case "Selected:Hide" or "Selected:Isolate" or "Selected:SeeThrough":shown=any;break;
                // The gizmo's other mode: only where a primitive can be sized with it.
                case "GizmoScale":shown=any&&viewport?.CanScaleOccurrence==true;item.IsChecked=viewport?.GizmoMode==OccurrenceGizmoMode.Scale;break;
                case "KeyedMove" or "KeyedTurn":shown=any;enabled=viewport?.CanKeyTransform==true;break;
                case "DuplicateBodies":shown=bodies>0;enabled=main?.DuplicateBodiesCommand.CanExecute(null)==true;break;
                // Union, difference and intersection take two or more selected bodies.
                case "Boolean":shown=bodies>=2;enabled=!vm.IsLockedByEditor&&vm.BooleanPreviewCommand.CanExecute("Fuse");break;
                case "BodyEdit":shown=bodies==1;enabled=vm.CanDeleteSelection;break;
                // 2026-12-10: the flat DXF of the one selected body, when it is sheet metal.
                case "FlatPatternDxf":shown=bodies==1&&vm.IsSheetMetalSelected;enabled=main?.ExportFlatPatternDxfCommand.CanExecute(null)==true;break;
                // A flattened body folds again from here, whatever is selected (2026-12-14: the row needed the body selected and said "Unfold").
                case "SheetMetalFlat3D":shown=vm.IsSheetMetalFlattened||bodies==1&&vm.IsSheetMetalSelected;enabled=main?.ToggleSheetMetalFlatCommand.CanExecute(null)==true;
                    item.Header=Strings.ResourceManager.GetString(vm.IsSheetMetalFlattened?"SheetMetalFold3D":"SheetMetalUnfold",Strings.Culture);break;
                // 2026-12-10: Edge flange, with edges of one sheet-metal body selected in the view.
                case "EdgeFlange":shown=vm.CanEdgeFlangeSelectedEdges;break;
                case "Face:SketchOnFace":shown=hasPreselectedFaces;enabled=!busy&&main?.SketchOnFaceCommand.CanExecute(null)==true;break;
                case "Face:PushPull":shown=hasPreselectedFaces;enabled=!busy&&main?.PlanarPushPullCommand.CanExecute(null)==true;break;
                case "Face:Shell":shown=hasPreselectedFaces;enabled=!busy&&main?.ShellCommand.CanExecute(null)==true;break;
                case "Edge:Fillet":shown=hasPreselectedEdges;enabled=!busy&&main?.ContourFilletCommand.CanExecute(null)==true;break;
                case "Edge:Chamfer":shown=hasPreselectedEdges;enabled=!busy&&main?.ContourChamferCommand.CanExecute(null)==true;break;
                case "Subshape:Mate":shown=hasPreselectedSubshapes;enabled=!busy&&vm.AssemblyConstraints.StartMateCommand.CanExecute(null);break;
                case "DeleteSelection":shown=any;enabled=vm.CanDeleteSelection;break;
                case "SelectionBack":shown=vm.CanSelectionBack;break;
                case "SelectionForward":shown=vm.CanSelectionForward;break;
                case "Scene:ShowAll":shown=hidden;break;
                // Swapping shown and hidden says something once a part of the scene is hidden; hiding all is for the whole scene.
                case "Scene:Invert":shown=hidden&&!any;break;
                case "Scene:HideAll":shown=!any&&review.HideAllCommand.CanExecute(null);break;
                case "Scene:ClearSeeThrough":shown=review.HasSeeThrough;break;
            }
            item.IsVisible=shown;
            // A row with a command is enabled by the command; the others here.
            if(item.Command is null)item.IsEnabled=enabled;
        }
        TidySeparators(ReviewMenu);
    }
    /// <summary>Shows a separator of a menu only between two shown groups: none at the top, at the bottom or after another one.</summary>
    internal static void TidySeparators(ItemsControl menu)
    {
        Separator? pending=null;bool rowsBefore=false;
        foreach(var entry in menu.Items)
        {
            if(entry is Separator separator){separator.IsVisible=false;if(rowsBefore)pending=separator;continue;}
            if(entry is not Control {IsVisible:true})continue;
            if(pending is not null){pending.IsVisible=true;pending=null;}
            rowsBefore=true;
        }
    }
    private async Task FinishViewportSketchAsync()
    {
        if(document is not {} vm)return;
        if(await vm.FinishViewportSketchAsync()||!vm.IsViewportSketching)Guard(()=>host?.Viewport?.SetSketchOverlay([]));
        Guard(()=>host?.Viewport?.SetConstructionMode(false));
    }
    // Double-clicking a body opens the feature that made it, as in other CAD applications; double-clicking one of its faces, the feature
    // that made that face (P10, 2026-12-09).
    private void OnDoubleClicked(object? sender,Point point)
    {
        if(document?.IsViewportSketching==true){_=FinishViewportSketchAsync();return;}
        if(document is not {} vm||vm.IsReadOnly||vm.IsClosingRequested||vm.EditingFeature is not null||vm.IsViewportConstructing||
           vm.Review.HasViewportReview||vm.SelectedBodyFeature is not {} feature)return;
        if(host?.Viewport?.BodyPointAt((int)Math.Round(point.X),(int)Math.Round(point.Y)) is {} hit&&vm.Selection.Items.Any(i=>i.BodyId==hit.Body))
        {_=vm.EditFeatureAtAsync(hit.Body,hit.Local);return;}
        vm.EditFeature(feature);
    }
    private static IReadOnlyList<BodyEditSketch> PartSketches(DocumentSnapshot snapshot,DefinitionId part)=>BodyEditHost.PartSketches(snapshot,part);
    // Move/copy, scale, split, thicken, curve pattern or rib of the one selected body, through a small numeric dialog: the same
    // command as the ribbon's Body group (2026-12-08).
    private void OnBodyEditClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:string tag}||main?.BodyEditCommand is not {} command)return;
        string kind=tag["BodyEdit:".Length..];if(command.CanExecute(kind))command.Execute(kind);
    }
    // 2026-12-10: the selected sheet-metal body's flat pattern as a DXF file, as File > Export flat pattern DXF.
    private void OnFlatPatternDxfClicked(object? sender,RoutedEventArgs e)
    {
        if(main?.ExportFlatPatternDxfCommand is {} command&&command.CanExecute(null))command.Execute(null);
    }
    private void OnToggleSheetMetalFlatClicked(object? sender,RoutedEventArgs e)
    {
        if(main?.ToggleSheetMetalFlatCommand is {} command&&command.CanExecute(null))command.Execute(null);
    }
    private void OnDirectModelingClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:string tag})return;
        System.Windows.Input.ICommand? command=tag switch
        {
            "Face:SketchOnFace"=>main?.SketchOnFaceCommand,
            "Face:PushPull"=>main?.PlanarPushPullCommand,
            "Face:Shell"=>main?.ShellCommand,
            "Edge:Fillet"=>main?.ContourFilletCommand,
            "Edge:Chamfer"=>main?.ContourChamferCommand,
            "Subshape:Mate"=>document?.AssemblyConstraints.StartMateCommand,
            _=>null
        };
        if(command is not null&&command.CanExecute(null))command.Execute(null);
    }
    // 2026-12-10: Edge flange on the edges selected in the view, as the ribbon's Edge flange started with them.
    private void OnEdgeFlangeClicked(object? sender,RoutedEventArgs e)
    {
        if(document is {} vm&&vm.EdgeFlangeTool.StartCommand.CanExecute(null))vm.EdgeFlangeTool.StartCommand.Execute(null);
    }
    // Editing a body feature reopens its dialog with its numbers and recomputes it (and what follows) in place.
    private async void OnBodyFeatureEditRequested(object? sender,FeatureId id)
    {
        if(document is not {} vm||vm.RefuseEdit()||OwnerWindow is not {} owner)return;
        var snapshot=vm.Session.Snapshot;if(!snapshot.Features.TryGetValue(id,out var feature))return;
        var recipe=feature.Recipe;
        string kind=recipe switch
        {
            ScaleRecipe=>"Scale",SplitRecipe=>"Split",ThickenRecipe=>"Thicken",
            SideDraftRecipe=>"Draft",ThinWallRecipe=>"ThinWall",
            CurvePatternRecipe=>"CurvePattern",RibRecipe=>"Rib",_=>""
        };
        if(kind.Length==0)return;
        try
        {
            var request=await BodyEditDialog.Ask(owner,kind,recipe,PartSketches(snapshot,feature.PartId));if(request is null)return;
            var current=vm.Session.Snapshot;
            GeometryRecipe updated=(recipe,request) switch
            {
                (ScaleRecipe s,ScaleBodyRequest r)=>s with{Factor=r.Factor,Center=r.Center},
                (SplitRecipe s,SplitBodyRequest r)=>s with{Plane=r.Plane},
                (ThickenRecipe s,ThickenBodyRequest r)=>s with{Thickness=r.Thickness},
                (SideDraftRecipe s,DraftBodyRequest r)=>s with{AngleRadians=r.AngleRadians,Steps=r.Steps,Continuous=r.Continuous},
                (ThinWallRecipe s,ThinWallBodyRequest r)=>s with{Thickness=r.Thickness},
                (CurvePatternRecipe s,CurvePatternBodyRequest r)=>s with{Count=r.Count,AlignToCurve=r.AlignToCurve,Fuse=r.Fuse,
                    Path=BodyEditCommands.SketchPath(current,feature.PartId,r.Sketch,false,(s.Source.Bounds.Min+s.Source.Bounds.Max)*0.5)},
                (RibRecipe s,RibBodyRequest r)=>s with{Thickness=r.Thickness,Flip=r.Flip,
                    Path=BodyEditCommands.SketchPath(current,feature.PartId,r.Sketch,true)},
                _=>throw new InvalidOperationException()
            };
            // While the history is rolled back the feature is above the cursor (EditFeature checked it): an edit there keeps the cursor (2026-12-14).
            await vm.Session.ExecuteAsync(vm.AtHistoryCursor(BodyEditCommands.EditFeature(current,id,updated),id));
        }
        catch(Exception ex){vm.Report(ex);}
    }
    // The union, difference or intersection of the selected bodies, done at once (2026-12-05); Undo takes it back.
    private void OnBooleanClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:string tag}||main?.StartBooleanCommand is not {} command)return;
        string operation=tag["Boolean:".Length..];if(command.CanExecute(operation))command.Execute(operation);
    }
    private void OnEditFeatureClicked(object? sender,RoutedEventArgs e){if(document?.SelectedBodyFeature is {} feature)document.EditFeature(feature);}
    private void OnFitClicked(object? sender,RoutedEventArgs e)=>document?.FitView();
    private async void OnDeleteSelectionClicked(object? sender,RoutedEventArgs e)
    {
        if(document is not {} vm)return;
        try{await vm.DeleteSelectionAsync();}
        catch(Exception ex){vm.Report(ex);}
    }
    // One tick in the menu (2026-12-06; before, two rows, "Move / rotate" and "Scale primitive"): ticked, the gizmo sizes a
    // primitive; unticked, it moves and turns as it does from the start. The click turns the gizmo's mode over; the tick shows the
    // mode whenever the menu opens.
    private void OnGizmoModeClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:"GizmoScale"} item||host?.Viewport is not {} viewport)return;
        var mode=viewport.GizmoMode==OccurrenceGizmoMode.Scale?OccurrenceGizmoMode.Move:OccurrenceGizmoMode.Scale;
        viewport.SetOccurrenceGizmoMode(mode);item.IsChecked=mode==OccurrenceGizmoMode.Scale;
    }
    private static CadoryxRadialPage PageFor(int modifiers)=>
        (modifiers&1)!=0?CadoryxRadialPage.Shift:(modifiers&2)!=0?CadoryxRadialPage.Control:
        (modifiers&4)!=0?CadoryxRadialPage.Alt:CadoryxRadialPage.Middle;
    private void AttachRadialWindowHook()
    {
        // WPF's ComponentDispatcher.ThreadPreprocessMessage: the wheel is taken before any window of the thread gets it.
        if(radialThreadHook is null){radialThreadHook=OnRadialThreadMessage;ThreadMessageHook.Add(radialThreadHook);}
        if(radialWindow is not null)return;
        if(TopLevel.GetTopLevel(HostPanel) is not {} top)return;
        radialWindowHook??=OnRadialWindowMessage;
        Win32Properties.AddWndProcHookCallback(top,radialWindowHook);
        radialWindow=top;
    }
    private void DetachRadialWindowHook()
    {
        if(radialThreadHook is {} thread){ThreadMessageHook.Remove(thread);radialThreadHook=null;}
        if(radialWindow is {} top&&radialWindowHook is {} hook)Win32Properties.RemoveWndProcHookCallback(top,hook);
        radialWindow=null;
    }
    private bool OnRadialThreadMessage(uint message,nuint w)
    {
        // Physical wheel input is queued and can target another window of the application,
        // the popup, or the native child. Consume it before HWND dispatch so the
        // same message cannot be applied again by one of their window hooks.
        if(message!=0x20A||host?.IsRadialActive!=true||!radialMenu.IsOpen)return false;
        OnRadialWheel(this,unchecked((short)(((ulong)w>>16)&0xFFFF)));
        return true;
    }
    private nint OnRadialWindowMessage(nint hwnd,uint message,nint w,nint l,ref bool handled)
    {
        if(host is null)return 0;
        if((message is 0x100 or 0x101 or 0x104 or 0x105 or 0x290 or 0x291)&&
            OcctViewportHost.IsRadialTrigger((int)w,l)&&
            (host.IsRadialActive||IsActive&&ReferenceEquals(main?.ActiveDocument,document)))
        {
            if((message is 0x100 or 0x104 or 0x290)&&
                TopLevel.GetTopLevel(HostPanel)?.FocusManager?.GetFocusedElement() is TextBox or ComboBox {IsEditable:true})return 0;
            handled=host.HandleRadialKey(message,(int)w,l);
            return 0;
        }
        if(!host.IsRadialActive)return 0;
        if(message==0x20A) // WM_MOUSEWHEEL can target the Avalonia window instead of either child HWND.
        {OnRadialWheel(this,unchecked((short)(((long)w>>16)&0xFFFF)));handled=true;}
        else if((message is 0x104 or 0x105)&&((int)w is 0x12 or 0xA4 or 0xA5))
        {host.NotifyRadialKey(message,(int)w);handled=true;}
        else if(message==0x112&&((long)w&0xFFF0)==0xF100) // SC_KEYMENU
            handled=true;
        return 0;
    }
    private static double Distance(Point a,Point b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private void OnRadialStarted(object? sender,RadialPointerEventArgs e)
    {
        if(document is null||host is null||main is null||!IsLoaded)return;
        ActivatePane();CloseReviewMenu();
        // A new radial gesture freezes the current view just like native
        // navigation. A preceding projection can still have queued frames.
        StopCameraAnimation();
        LastRadialCompletedAction=CadoryxRadialAction.None;
        LastRadialExecutedAction=CadoryxRadialAction.None;
        radialWheelOverride=false;radialWheelAccumulated=0;radialWheelEmitted=0;radialWheelDirection=0;radialWheelLastTick=0;
        radialPage=PageFor(e.Modifiers);
        var center=HostPanel.PointToClient(new PixelPoint((int)Math.Round(e.ScreenPoint.X),(int)Math.Round(e.ScreenPoint.Y)));
        radialMenu.Show(HostPanel,center,main.ApplicationSettings.RadialMenu.Get(radialPage),(int)radialPage);
        var actualCursor=host.WarpRadialCursor(radialMenu.ScreenCenter);
        if(Distance(actualCursor,radialMenu.ScreenCenter)>2)
            radialMenu.CenterAtScreen(actualCursor);
    }
    private void OnRadialMoved(object? sender,RadialPointerEventArgs e)
    {
        if(host?.IsRadialActive!=true)return;
        // Pointer motion only changes the selected sector. Page changes come
        // exclusively from wheel or modifier-key events.
        radialMenu.Update(e.ScreenPoint);
    }
    private void OnRadialModifiersChanged(object? sender,int modifiers)
    {
        if(host?.IsRadialActive==true&&!radialWheelOverride)
            SetRadialPage(PageFor(modifiers));
    }
    private void SetRadialPage(CadoryxRadialPage page)
    {
        if(main is null||radialPage==page)return;
        radialPage=page;
        radialMenu.SetPage((int)page,main.ApplicationSettings.RadialMenu.Get(page));
    }
    private void OnRadialWheel(object? sender,int delta)
    {
        if(main is null||host?.IsRadialActive!=true||delta==0)return;
        const int wheelDelta=120;
        const long gesturePauseMs=500;
        int direction=Math.Sign(delta);
        long now=Environment.TickCount64;
        bool newGesture=direction!=radialWheelDirection||now-radialWheelLastTick>gesturePauseMs;
        if(newGesture){radialWheelAccumulated=0;radialWheelEmitted=0;radialWheelDirection=direction;}
        radialWheelLastTick=now;
        radialWheelAccumulated+=Math.Abs(delta);
        int targetSteps=Math.Max(1,radialWheelAccumulated/wheelDelta);
        int steps=targetSteps-radialWheelEmitted;
        if(steps==0)return;
        radialWheelEmitted=targetSteps;
        radialWheelOverride=true;
        SetRadialPage((CadoryxRadialPage)(((int)radialPage+4-direction*(steps%4))%4));
    }
    private void OnRadialCompleted(object? sender,RadialPointerEventArgs e)
    {
        radialMenu.Update(e.ScreenPoint);
        var action=radialMenu.Complete(e.ScreenPoint);
        LastRadialCompletedAction=action;
        if(action==CadoryxRadialAction.None)return;
        var currentDocument=document;
        Dispatcher.UIThread.Post(()=>{if(host is not null&&ReferenceEquals(document,currentDocument))ExecuteRadialAction(action);});
    }
    private void OnRadialCancelled(object? sender,EventArgs e)=>radialMenu.Close();
    internal void ExecuteRadialAction(CadoryxRadialAction action)
    {
        if(main is null||document is null||!ReferenceEquals(main.ActiveDocument,document))return;
        LastRadialExecutedAction=action;
        static void Run(ICommand command,object? parameter=null){if(command.CanExecute(parameter))command.Execute(parameter);}
        switch(action)
        {
            case CadoryxRadialAction.Fit:Run(main.FitViewCommand);break;
            case CadoryxRadialAction.FocusSelection:Run(document.Review.FocusCommand);break;
            case CadoryxRadialAction.Top:Run(main.SetViewCommand,"Top");break;
            case CadoryxRadialAction.Front:Run(main.SetViewCommand,"Front");break;
            case CadoryxRadialAction.Right:Run(main.SetViewCommand,"Right");break;
            case CadoryxRadialAction.Axonometric:Run(main.SetViewCommand,"Axonometric");break;
            case CadoryxRadialAction.Undo:Run(main.UndoCommand);break;
            case CadoryxRadialAction.Redo:Run(main.RedoCommand);break;
            case CadoryxRadialAction.Save:Run(main.SaveCommand);break;
            case CadoryxRadialAction.Isolate:Run(document.Review.IsolateCommand);break;
            case CadoryxRadialAction.Hide:Run(document.Review.HideCommand);break;
            case CadoryxRadialAction.ShowAll:Run(document.Review.ShowAllCommand);break;
            case CadoryxRadialAction.NewSketch:Run(main.NewSketchCommand);break;
            case CadoryxRadialAction.Box:Run(main.StartToolCommand,"Box");break;
            case CadoryxRadialAction.Cylinder:Run(main.StartToolCommand,"Cylinder");break;
            case CadoryxRadialAction.Shaded:Run(main.SetDisplayCommand,"Shaded");break;
            case CadoryxRadialAction.Wireframe:Run(main.SetDisplayCommand,"Wireframe");break;
            case CadoryxRadialAction.HiddenLine:Run(main.SetDisplayCommand,"HiddenLine");break;
            case CadoryxRadialAction.XRay:Run(main.SetDisplayCommand,"XRay");break;
        }
    }
    private void OnProjection(object? sender,CadProjection p){if(IsActive)Guard(()=>StartCameraAnimation(p));}
    private void OnDatumPickRequested(object? sender,TopologyKind? kind)
    {if(IsActive)Guard(()=>{host?.Viewport?.SetAssemblyDatumSelection(kind,kind is not null&&ReferenceEquals(sender,document)&&document!.ModelPickTakesEdges,kind is not null&&ReferenceEquals(sender,document)&&document!.ModelPickTakesVertices);RefreshOccurrenceHandles();});}
    private async void OnAssemblyDatumSelected(object? sender,AssemblyDatumPick pick)
    {
        if(document is not {} vm)return;
        try
        {
            host?.Viewport?.SetAssemblyDatumSelection(null);
            Guard(RefreshOccurrenceHandles);
            if(vm.IsModelPickPending)
            {
                vm.ReceiveModelPick(new(pick.Path,pick.Body,pick.FullTopologyIndex,pick.Fingerprint,pick.WorldPoint,pick.LocalPoint,pick.Kind,pick.Vertex,pick.AdapterVersion,pick.AdjacentFace));
                // The click was for the open editor (a hole's position, a pattern's direction): it gets the keyboard back, so that Enter
                // keeps its preview (2026-12-06: Enter went to the main view, which repeated the last ribbon command).
                EditorWindows.FocusAfterPick();
            }
            else if(vm.IsSketchFacePickPending)
                await vm.ReceiveSketchFacePickAsync(pick.Path,pick.Body,pick.FullTopologyIndex,pick.Fingerprint);
            else if(vm.IsDrawingDatumPickPending)
                await vm.ReceiveDrawingDatumPickAsync(pick.Path,pick.Body,pick.FullTopologyIndex,pick.Fingerprint);
            else await vm.AssemblyConstraints.ReceiveDatumPickAsync(pick.Path,pick.Body,pick.FullTopologyIndex,pick.Fingerprint);
        }
        // An async void handler that throws would end the application (WPF's dispatcher would have reported it).
        catch(Exception ex){vm.Report(ex);}
    }
    private void OnAssemblyDatumPickRejected(object? sender,string message)
    {
        // Insert component (2026-12-09, A1): a click beside the model places the component on the work plane under the click.
        if(document?.IsModelPickPending==true&&document.IsInsertingComponent&&WorkplanePointUnderClick() is {} point)document.ComponentInsertion.PlaceAt(point);
        else if(document?.IsModelPickPending==true)document.RejectModelPick();
        else if(document?.IsSketchFacePickPending==true)document.RejectSketchFacePick(message);
        else if(document?.IsDrawingDatumPickPending==true)document.RejectDrawingDatumPick(message);
        else document?.AssemblyConstraints.ReportDatumPickFailure(message);
    }
    /// <summary>
    /// Insert component (2026-12-09, follow-up of A1): what is chosen follows the pointer, at the point a click there would place it, the
    /// face's point under the pointer or the work plane's beside the model (snapped to the grid as the click's is).
    /// </summary>
    private void OnComponentPreviewPointer(object? sender,(int X,int Y) at)=>Guard(()=>
    {
        if(document is not {} vm||!vm.IsInsertingComponent||host?.Viewport is not {} viewport)return;
        Vector3d? point=viewport.BodyPointAt(at.X,at.Y)?.World;
        if(point is null&&viewport.TryWorkplanePoint(at.X,at.Y,vm.GridSpacingMm,vm.SnapToGrid,vm.WorkPlaneSettings,out var onPlane))point=onPlane;
        vm.ComponentInsertion.Hover(point);
    });
    /// <summary>The datums of the document, and what the datum tool would make, drawn in the view (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
    private void OnDatumScene(object? sender,EventArgs e)=>Guard(ApplyDatumGlyphs);
    private void OnDatumToolProperty(object? sender,PropertyChangedEventArgs e){if(e.PropertyName is nameof(DatumToolViewModel.PreviewGlyphs) or nameof(SheetMetalConversionToolViewModel.PreviewGlyphs))Guard(ApplyDatumGlyphs);}
    private void ApplyDatumGlyphs(){if(host?.Viewport is {} viewport&&document is {} vm)viewport.SetDatumGlyphs([..vm.DatumGlyphs,..vm.DatumTool.PreviewGlyphs,..vm.SheetMetalConversionTool.PreviewGlyphs]);}
    private void ApplyExplodeTrails(){if(host?.Viewport is {} viewport&&document is {} vm)viewport.SetExplodeTrails(vm.CurrentExplodeTrails(vm.Review.Filter));}
    private void OnComponentInsertionProperty(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(ComponentInsertionViewModel.PreviewItems))Guard(ApplyComponentPreview);
        else if(e.PropertyName==nameof(ComponentInsertionViewModel.PreviewPlacement))Guard(()=>host?.Viewport?.MoveComponentPreview(document?.ComponentInsertion.PreviewPlacement));
    }
    private void ApplyComponentPreview()
    {
        if(host?.Viewport is not {} viewport||document is not {} vm)return;
        viewport.SetComponentPreview(vm.ComponentInsertion.PreviewItems);viewport.MoveComponentPreview(vm.ComponentInsertion.PreviewPlacement);
    }
    /// <summary>The point of the document's work plane under the last click (snapped to the grid when the grid snaps), or null.</summary>
    private Vector3d? WorkplanePointUnderClick()
    {
        if(host?.Viewport is not {} viewport||document is not {} vm)return null;
        Vector3d? result=null;
        Guard(()=>{var (x,y)=viewport.LastPointer;if(viewport.TryWorkplanePoint(x,y,vm.GridSpacingMm,vm.SnapToGrid,vm.WorkPlaneSettings,out var point))result=point;});
        return result;
    }
    private void OnCubeOrientation(object? sender,ViewerCubeOrientation orientation)=>Guard(()=>StartCameraAnimation(host!.Viewport!.CaptureCubeTarget(orientation)));
    private void OnCubeTurn(object? sender,ViewerCubeTurn turn)=>Guard(()=>
        StartCameraAnimation(host!.Viewport!.CaptureCubeTurnTarget(turn,main?.ApplicationSettings.Viewport.ViewCubeRotationDegrees??45)));
    private void OnApplicationSettingsChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(MainWindowViewModel.ApplicationSettings))
            Guard(()=>{host?.Viewport?.SetViewCubeVisible(main?.ApplicationSettings.Viewport.ShowViewCube??true);if(host?.Viewport is {} viewport){ApplyViewerSettings(viewport);RefreshOccurrenceHandles();viewport.Redraw();}if(host is not null)host.RadialMenuEnabled=main?.ApplicationSettings.RadialMenu.IsEnabled??true;radialMenu.Close();});
        else if(e.PropertyName==nameof(MainWindowViewModel.CurrentCultureLCID))
            Guard(()=>host?.Viewport?.SetViewCubeAppearance(ViewCubeAppearance()));
    }
    // The viewport and interaction settings of the application that the viewer itself carries out.
    private void ApplyViewerSettings(OcctViewport viewport)
    {
        if(main?.ApplicationSettings is not {} settings)return;
        viewport.SetTrihedronVisible(settings.Viewport.ShowAxes);
        viewport.SetNavigation(settings.Interaction.OrbitSensitivity,settings.Interaction.InvertOrbitVerticalAxis,settings.Interaction.InvertZoom);
        viewport.NavigationStyle=settings.Interaction.NavigationStyle switch
        {
            CadoryxNavigationStyle.Blender=>CadNavigationStyle.Blender,CadoryxNavigationStyle.SolidWorks=>CadNavigationStyle.SolidWorks,
            CadoryxNavigationStyle.FreeCad=>CadNavigationStyle.FreeCad,_=>CadNavigationStyle.Cadoryx
        };
        // The key light, its shadows and the ground (2026-12-04): the same in every view.
        viewport.SetVisualEffects(new(settings.Viewport.Lighting switch
        {
            CadoryxLighting.SunLeft=>CadLighting.SunLeft,CadoryxLighting.SunRight=>CadLighting.SunRight,CadoryxLighting.SunTop=>CadLighting.SunTop,_=>CadLighting.Headlight
        },settings.Viewport.ShowShadows,settings.Viewport.ShowGround));
        viewport.SetSelectionBoundsVisible(settings.Viewport.ShowSelectionBounds);
    }
    // A double click with the middle button fits all, in every navigation style (as SolidWorks and FreeCAD do).
    private void OnMiddleDoubleClicked(object? sender,EventArgs e)
    {
        if(document is not {} vm)return;
        ActivatePane();
        if(main is not null&&ReferenceEquals(main.ActiveDocument,vm)&&main.FitViewCommand.CanExecute(null))main.FitViewCommand.Execute(null);
        else vm.FitView();
    }
    // A new view starts in the default projection: axonometric, the front view, or axonometric seen in perspective.
    private void ApplyDefaultProjection(OcctViewport viewport)
    {
        switch(main?.ApplicationSettings.Viewport.Projection)
        {
            case CadoryxProjection.Orthographic:viewport.SetProjection(CadProjection.Front);break;
            case CadoryxProjection.Perspective:viewport.SetPerspective(true);break;
        }
    }
    private ViewerCubeAppearance ViewCubeAppearance()
    {
        var culture=CultureInfo.GetCultureInfo(main?.CurrentCultureLCID??CultureInfo.CurrentUICulture.LCID);
        string Label(string side)=>Strings.ResourceManager.GetString("ViewCube"+side,culture)??side;
        string font=culture.TwoLetterISOLanguageName switch{"zh"=>"Microsoft YaHei","ja"=>"Yu Gothic UI",_=>"Segoe UI"};
        // One character in Chinese and Japanese reads at 16 px; a whole English word ("BOTTOM") fits a face at 12 px. Nearly
        // opaque at rest: at 30 % the grid and the model showed through and blurred the labels (2026-12-02).
        bool words=culture.TwoLetterISOLanguageName is not ("zh" or "ja");
        return new(Label("Front"),Label("Back"),Label("Left"),Label("Right"),
            Label("Top"),Label("Bottom"),font,words?13:19,0.08);
    }
    // A button pressed or the wheel turned in the view ends the turntable, as it ends a move of the camera under way. The view's
    // menu goes too: WPF's menu held the mouse and closed on a click outside it, while here the click reaches the native view.
    private void OnNavigationStarted(object? sender,EventArgs e){ActivatePane();CloseReviewMenu();StopCameraAnimation();if(turntableTimer is not null)document?.SetTurntable(false);}
    /// <summary>The turntable turns the view by this angle every second (a whole turn in twelve).</summary>
    internal const double TurntableDegreesPerSecond=30;
    private DispatcherTimer? turntableTimer;
    private Stopwatch? turntableClock;
    internal bool IsTurntableRunning=>turntableTimer is not null;
    private void StartTurntable()
    {
        if(turntableTimer is not null||host?.Viewport is null)return;
        StopCameraAnimation();
        turntableClock=Stopwatch.StartNew();
        turntableTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
        turntableTimer.Tick+=OnTurntableFrame;turntableTimer.Start();
    }
    private void StopTurntable()
    {
        if(turntableTimer is {} timer){timer.Stop();timer.Tick-=OnTurntableFrame;turntableTimer=null;}
        turntableClock=null;
    }
    private void OnTurntableFrame(object? sender,EventArgs e)
    {
        if(host?.Viewport is not {} viewport||turntableClock is not {} clock){StopTurntable();document?.SetTurntable(false);return;}
        double degrees=clock.Elapsed.TotalSeconds*TurntableDegreesPerSecond;clock.Restart();
        if(!Guard(()=>{viewport.RestoreCamera(CadCameraMoves.Orbit(viewport.CaptureCamera(),degrees,0));viewport.Redraw();})){StopTurntable();document?.SetTurntable(false);}
    }
    private void StartCameraAnimation(CadProjection projection)
    {
        if(host?.Viewport is not {} viewport)return;
        var to=viewport.CaptureProjectionTarget(projection);
        StartCameraAnimation(to);
    }
    private void StartCameraAnimation(CadCamera to)
    {
        StopCameraAnimation();
        if(host?.Viewport is not {} viewport)return;
        var from=viewport.CaptureCamera();
        if(from==to)
        {viewport.RestoreCamera(to);viewport.Redraw();return;}
        cameraFrom=from;cameraTo=to;cameraViewport=viewport;cameraClock=Stopwatch.StartNew();
        cameraTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
        cameraTimer.Tick+=OnCameraFrame;cameraTimer.Start();
    }
    private void OnCameraFrame(object? sender,EventArgs e)
    {
        var sourceHost=host;
        if(cameraViewport is not {} viewport||!ReferenceEquals(sourceHost?.Viewport,viewport)||cameraFrom is not {} from||cameraTo is not {} to||cameraClock is not {} clock)
        {StopCameraAnimation();return;}
        try
        {
            double t=Math.Clamp(clock.Elapsed.TotalMilliseconds/320,0,1);
            if(t>=1){viewport.RestoreCamera(to);viewport.Redraw();AnimationFramePresented?.Invoke(viewport.CaptureCamera());StopCameraAnimation();return;}
            double eased=t*t*(3-2*t);
            viewport.RestoreCamera(CadCameraAnimation.Interpolate(from,to,eased));viewport.Redraw();
            AnimationFramePresented?.Invoke(viewport.CaptureCamera());
        }
        catch(Exception ex){StopCameraAnimation();ReportViewportFailure(ex,sourceHost,viewport);}
    }
    private void StopCameraAnimation()
    {
        if(cameraTimer is {} timer){timer.Stop();timer.Tick-=OnCameraFrame;cameraTimer=null;}
        cameraClock=null;cameraFrom=null;cameraTo=null;cameraViewport=null;
    }
    // A change of the display can make presentations anew (the see-through bodies'): what stands on one is refreshed.
    private void OnDisplay(object? sender,CadDisplayMode mode)=>Guard(()=>{host?.Viewport?.SetDisplayMode(mode);RefreshSolidHandles();RefreshOccurrenceHandles();});
    // The bodies drawn see-through one by one (2026-12-04, FreeCAD's "Toggle transparency"), in every view of the document.
    private void OnSeeThroughChanged(object? sender,EventArgs e)=>Guard(ApplySeeThrough);
    private void ApplySeeThrough()
    {
        if(document is not {} vm||host?.Viewport is not {} viewport)return;
        viewport.SetSeeThroughBodies(vm.Review.SeeThrough.Select(key=>(key.Path,key.BodyId)));
        RefreshSolidHandles();RefreshOccurrenceHandles();
    }
    // The view commands of 2026-12-04 (reference: ODA Viewer, FreeCAD, Blender). The projection and the zoom window go to both
    // views of a split document; zoom, turn and the pictures to the view used last.
    private void OnViewRequested(object? sender,CadViewRequest request)=>Guard(()=>
    {
        if(host?.Viewport is not {} viewport)return;
        switch(request)
        {
            case CadViewRequest.Projection projection:viewport.SetPerspective(projection.Perspective);viewport.Redraw();break;
            case CadViewRequest.ZoomWindow window:
                if(window.Armed)viewport.BeginZoomWindow();else if(viewport.CancelZoomWindow())viewport.Redraw();
                break;
            // The lasso and the circle are armed in both views of a split document, as the zoom window is.
            // A walk begins in the view used last; its end reaches the view that walks whichever is in use by then.
            case CadViewRequest.Walk walk:
                if(!walk.Active)StopWalk(walk.Keep);else if(IsActive&&!walk.Done){StartWalk(viewport);walk.Done=true;}
                break;
            case CadViewRequest.SelectShape shape:
                if(shape.Shape==CadSelectionShape.None)viewport.CancelShapedSelection();else viewport.BeginShapedSelection(shape.Shape);
                break;
            case CadViewRequest.Zoom zoom when IsActive:StartCameraAnimation(CadCameraMoves.Zoom(MoveBase(viewport),zoom.Factor));break;
            case CadViewRequest.Orbit orbit when IsActive:StartCameraAnimation(CadCameraMoves.Orbit(MoveBase(viewport),orbit.YawDegrees,orbit.PitchDegrees));break;
            case CadViewRequest.Turntable turn:if(turn.Turning&&IsActive)StartTurntable();else StopTurntable();break;
            case CadViewRequest.Roll roll when IsActive:StartCameraAnimation(CadCameraMoves.Roll(MoveBase(viewport),roll.Degrees));break;
            case CadViewRequest.Pan pan when IsActive:StartCameraAnimation(CadCameraMoves.Pan(MoveBase(viewport),pan.Right,pan.Up));break;
            // After the document's new scene and selection have reached the view and its gizmo.
            case CadViewRequest.StartKeyed start when IsActive:
                // Shift+D starts the move of the copy: with the gizmo switched off, the copy gets it for this move.
                if(main?.ApplicationSettings.Interaction.ShowMoveGizmo==false){gizmoAsked=true;Guard(RefreshOccurrenceHandles);}
                Dispatcher.UIThread.Post(()=>{if(keyed is null&&host?.Viewport?.CanKeyTransform==true)StartKeyedTransform(start.Kind);},DispatcherPriority.Background);break;
            case CadViewRequest.Align align when IsActive:
                StartCameraAnimation(CadCameraMoves.FaceOn(MoveBase(viewport),align.Point,align.Normal));ShowStatus(Strings.AlignViewDone);break;
            // The view as it will stand once a move in progress has ended.
            case CadViewRequest.Capture capture when IsActive&&capture.Camera is null:capture.Camera=MoveBase(viewport);break;
            case CadViewRequest.Restore restore when IsActive:StartCameraAnimation(restore.Camera);break;
            case CadViewRequest.SaveImage save when IsActive&&!save.Done:SaveViewPicture(viewport,save.Path);save.Done=true;break;
            case CadViewRequest.CopyImage copy when IsActive&&!copy.Done:CopyViewPicture(viewport);copy.Done=true;break;
            case CadViewRequest.SavePdf pdf when IsActive&&!pdf.Done:pdf.Error=SaveViewPdf(viewport,pdf.Path,pdf.Title);pdf.Done=true;break;
            case CadViewRequest.Print print when IsActive&&!print.Done:(print.Printer,print.Error)=PrintViewPicture(viewport,print.Title);print.Done=true;break;
        }
    });
    // A step repeated while the view still moves starts from where that move ends, so three presses zoom three steps.
    private CadCamera MoveBase(OcctViewport viewport)=>cameraTo is {} pending&&ReferenceEquals(cameraViewport,viewport)?pending:viewport.CaptureCamera();
    // Walking through the model (2026-12-05, as Blender's walk navigation). The view turns to perspective for it. A timer moves
    // the camera by the keys that are held: W A S D along the line of sight and sideways, Q and E down and up, the arrow keys
    // turn (the mouse turns too, in the viewport), Shift is three times as fast. Kept, the view stays; given up, it goes back.
    private DispatcherTimer? walkTimer;
    private CadCamera? walkStart;
    private long walkTick;
    private double walkSpeed;
    internal bool IsWalking=>walkStart is not null;
    /// <summary>The arrow keys turn the walk's line of sight by this many degrees a second.</summary>
    internal const double WalkTurnDegreesPerSecond=60;
    /// <summary>Whether a key is down now; tests replace it, as they have no keyboard.</summary>
    internal static Func<int,bool> IsKeyDown {get;set;}=key=>(GetAsyncKeyState(key)&0x8000)!=0;
    [LibraryImport("user32.dll")]private static partial short GetAsyncKeyState(int key);

    private void StartWalk(OcctViewport viewport)
    {
        if(walkStart is not null)return;
        StopCameraAnimation();
        var camera=viewport.CaptureCamera();
        walkStart=camera;
        if(!camera.Perspective)viewport.SetPerspective(true);
        // Each second, without Shift and before the wheel is turned: two fifths of the way to what the view looks at.
        walkSpeed=Math.Max(1,(camera.Eye-camera.Target).Length*0.4);
        viewport.BeginWalk();
        walkTick=Stopwatch.GetTimestamp();
        walkTimer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};
        walkTimer.Tick+=OnWalkTick;walkTimer.Start();
    }
    private void OnWalkTick(object? sender,EventArgs e)
    {
        long now=Stopwatch.GetTimestamp();
        // A frame that came late does not become a leap.
        double seconds=Math.Min(0.1,Stopwatch.GetElapsedTime(walkTick,now).TotalSeconds);walkTick=now;
        WalkStep(seconds);
    }
    /// <summary>One step of the walk: the keys that are down now move and turn the camera for this long.</summary>
    internal void WalkStep(double seconds)
    {
        if(walkStart is null)return;
        // The document left the pane: nothing is left to walk in.
        if(document is null){StopWalk(true);return;}
        // The pane is no longer the one in use, or its view is gone: the walk ends where it is.
        if(!IsActive||host?.Viewport is not {} viewport){EndWalk(true);return;}
        Guard(()=>
        {
            double step=walkSpeed*viewport.WalkSpeedFactor*(IsKeyDown(0x10)?3:1)*seconds;
            static int Axis(int plus,int minus)=>(IsKeyDown(plus)?1:0)-(IsKeyDown(minus)?1:0);
            viewport.WalkBy(Axis(0x57,0x53)*step,Axis(0x44,0x41)*step,Axis(0x45,0x51)*step);
            viewport.WalkLook(Axis(0x27,0x25)*WalkTurnDegreesPerSecond*seconds,Axis(0x26,0x28)*WalkTurnDegreesPerSecond*seconds);
        });
    }
    private void StopWalk(bool keep)
    {
        if(walkStart is not {} start)return;
        if(walkTimer is {} timer){timer.Stop();timer.Tick-=OnWalkTick;}
        walkTimer=null;walkStart=null;
        if(host?.Viewport is not {} viewport)return;
        Guard(()=>
        {
            viewport.EndWalk();
            if(!keep)viewport.RestoreCamera(start);
            // The view stays in perspective: the document and the ribbon's switch are told.
            else if(!start.Perspective)document?.ReportPerspective(true);
        });
    }
    /// <summary>Ends the document's walk and says in the status bar how it ended. True when one was going on.</summary>
    private bool EndWalk(bool keep)
    {
        if(document?.EndWalk(keep)!=true)return false;
        if(main is not null)main.StatusText=keep?Strings.WalkViewKept:Strings.WalkViewCanceled;
        return true;
    }
    private void OnWalkFinished(object? sender,bool keep)=>EndWalk(keep);
    private void OnHostFocusLost(object? sender,EventArgs e)=>EndWalk(true);

    // A lasso was drawn: it has selected, and the next drag is the usual rectangle again.
    private void OnShapedSelectionCompleted(object? sender,EventArgs e)=>document?.EndSelectionShape();
    private void OnZoomWindowCompleted(object? sender,CadCamera target)
    {
        Guard(()=>StartCameraAnimation(target));
        document?.EndZoomWindow();
    }
    // The red-line marks of the document's review (2026-12-04, after ODA Viewer's markups): every view shows them and draws with the
    // tool; the view used last gives the sheet its camera and shows the sheet's view when asked.
    private void OnMarkupChanged(object? sender,EventArgs e)=>Guard(ApplyMarkup);
    private void ApplyMarkup()
    {
        if(document is not {} vm||host?.Viewport is not {} viewport)return;
        var sheet=vm.Markup.Sheet;var frame=sheet?.Frame;
        // A font that has the interface language's characters, as the view cube's labels use.
        var culture=CultureInfo.GetCultureInfo(main?.CurrentCultureLCID??CultureInfo.CurrentUICulture.LCID);
        viewport.MarkupFont=culture.TwoLetterISOLanguageName switch{"ja"=>"Yu Gothic UI",_=>"Microsoft YaHei"};
        viewport.SetMarkups(frame,sheet is null?[]:sheet.Shapes);
        viewport.SetMarkupTool(frame is null?null:vm.Markup.Tool,frame);
    }
    private void OnMarkupToolRequested(object? sender,ViewMarkupKind kind)
    {if(IsActive&&document is {} vm&&host?.Viewport is {} viewport)Guard(()=>vm.Markup.Begin(kind,viewport.CaptureCamera()));}
    private void OnMarkupSheetView(object? sender,EventArgs e)
    {
        if(!IsActive||document?.Markup.Sheet is not {} sheet||host?.Viewport is not {} viewport)return;
        // The sheet's direction, centre and scale; this view keeps its own shape and projection.
        Guard(()=>StartCameraAnimation(viewport.CaptureCamera() with{Eye=sheet.Camera.Eye,Target=sheet.Camera.Target,Up=sheet.Camera.Up,Scale=sheet.Camera.Scale}));
    }
    private void OnMarkupDrawn(object? sender,ViewMarkupShape shape)
    {
        if(document is not {} vm)return;
        try{vm.Markup.Add(shape);}catch(Exception error){vm.Report(error);}
    }
    /// <summary>
    /// Asks for the text of a note over the main window; tests replace it. Null or blank places no note. WPF's window was modal and
    /// synchronous; Avalonia's modal window completes a task.
    /// </summary>
    internal static Func<Window?,Task<string?>> AskMarkupText {get;set;}=owner=>TextPromptWindow.AskAsync(owner,Strings.MarkupTextPrompt);
    private void OnMarkupTextRequested(object? sender,Point2d at)
    {
        if(document is not {} vm)return;
        // After the click's own messages: a window opened inside the mouse release would take the capture mid-message.
        Dispatcher.UIThread.Post(()=>
        {
            if(!ReferenceEquals(document,vm)||vm.Markup.Tool!=ViewMarkupKind.Text)return;
            _=AddMarkupTextAsync(vm,at);
        });
    }
    private async Task AddMarkupTextAsync(CadDocumentViewModel vm,Point2d at)
    {
        try{vm.Markup.AddText(at,await AskMarkupText(OwnerWindow));}catch(Exception error){vm.Report(error);}
    }
    // The picture shows the model as it is drawn, without the view cube and without the highlight under the mouse.
    private void SaveViewPicture(OcctViewport viewport,string path)
    {
        bool cube=main?.ApplicationSettings.Viewport.ShowViewCube??true;
        viewport.PointerExited();
        if(cube)viewport.SetViewCubeVisible(false);
        try{viewport.Redraw();viewport.SaveScreenshot(path);}
        finally{if(cube)viewport.SetViewCubeVisible(true);viewport.Redraw();}
    }
    /// <summary>
    /// Puts a picture on the clipboard of the window; tests replace it so that they leave the user's clipboard alone. Avalonia's clipboard
    /// takes it as a task (WPF's Clipboard.SetImage did at once); it is flushed, so that the picture stays when the application ends.
    /// </summary>
    internal static Func<TopLevel?,Avalonia.Media.Imaging.Bitmap,Task> SetClipboardImage {get;set;}=async (top,image)=>
    {
        if(top?.Clipboard is not {} clipboard)throw new InvalidOperationException("The window has no clipboard.");
        await clipboard.SetBitmapAsync(image);
        await clipboard.FlushAsync();
    };
    private static string TemporaryPicture(string extension)=>Path.Combine(Path.GetTempPath(),"cadoryx-view-"+Guid.NewGuid().ToString("N")+extension);
    private static void DeleteTemporary(string path){try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}
    private void CopyViewPicture(OcctViewport viewport)
    {
        string temporary=TemporaryPicture(".png");
        Avalonia.Media.Imaging.Bitmap image;
        try
        {
            SaveViewPicture(viewport,temporary);
            using(var stream=File.OpenRead(temporary))image=new Avalonia.Media.Imaging.Bitmap(stream);
        }
        finally{DeleteTemporary(temporary);}
        var vm=document;
        _=PutOnClipboardAsync(vm,image);
    }
    private async Task PutOnClipboardAsync(CadDocumentViewModel? vm,Avalonia.Media.Imaging.Bitmap image)
    {
        try{await SetClipboardImage(TopLevel.GetTopLevel(this),image);image.Dispose();}
        catch(Exception error){vm?.Report(error);}
    }
    // A picture for paper (2026-12-05, for printing and for the PDF): the model as it is drawn, on white as the page is. The
    // view's own background is back afterwards. What is done with the picture may fail (a file that cannot be written, a
    // printer); that is not the view's failure and goes back to the one who asked.
    private (T? Result,Exception? Error) WithPaperPicture<T>(OcctViewport viewport,string extension,Func<string,T> use)
    {
        string temporary=TemporaryPicture(extension);
        try
        {
            viewport.SetBackgroundGradient(0xFFFFFFFFu,0xFFFFFFFFu);
            try{SaveViewPicture(viewport,temporary);}
            finally{if(document is {} vm)viewport.SetBackgroundGradient(vm.BackgroundTopArgb,vm.BackgroundBottomArgb);viewport.Redraw();}
            try{return(use(temporary),null);}catch(Exception error){return(default,error);}
        }
        finally{DeleteTemporary(temporary);}
    }
    private Exception? SaveViewPdf(OcctViewport viewport,string path,string title)=>
        WithPaperPicture(viewport,".png",picture=>{Cadoryx.IO.Views.ViewPicturePdf.Write(picture,path,title);return true;}).Error;
    /// <summary>
    /// Prints a picture as a job of the given name and returns the printer's name, null when the user gave up. Tests replace it so
    /// that no printer dialog opens and nothing is printed. The picture is the view's, as 32-bit BGRA (Avalonia has no printing: the
    /// job goes through the system's print dialog and GDI, <see cref="Win32PrintJob"/>).
    /// </summary>
    internal static Func<Window?,BgraPicture,string,string?> PrintPicture {get;set;}=ViewPrintDocument.Print;
    private (string? Printer,Exception? Error) PrintViewPicture(OcctViewport viewport,string title)=>
        WithPaperPicture(viewport,".bmp",picture=>PrintPicture(OwnerWindow,ViewPictureFile.ReadBgra(picture),title));
    private void OnViewportSettings(object? sender,EventArgs e)=>Guard(()=>
    {
        if(document is not {} vm||host?.Viewport is not {} viewport)return;
        viewport.SetBackgroundGradient(vm.BackgroundTopArgb,vm.BackgroundBottomArgb);viewport.SetWorkGrid(vm.GridVisible,vm.GridSpacingMm,vm.WorkPlaneSettings);viewport.SetOriginAxes(vm.OriginSettings);
        // A grid or view setting is a new document state without a new scene: the gizmo shown before it refused the next drag
        // with "document changed during manipulation" (2026-12-02), so it takes the new state.
        if(occurrenceHandleState is {} shown&&shown!=vm.Session.Snapshot.StateId)RefreshOccurrenceHandles();
    });
    private void OnDocumentProperty(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(CadDocumentViewModel.EditingFeature) or nameof(CadDocumentViewModel.IsWorking) or nameof(CadDocumentViewModel.IsLockedByEditor))
            Guard(()=>{RefreshSolidHandles();RefreshOccurrenceHandles();});
        // However sketching in the viewport ends (another tool, an error, closing), its preview goes with it.
        if(e.PropertyName is nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.ToolKind) or
           nameof(CadDocumentViewModel.IsViewportSketching)&&document?.IsViewportSketching!=true)
            Guard(()=>host?.Viewport?.SetSketchOverlay([]));
        // The sketch regions (and lines) extrude and revolve can take, while they wait for their first click (2026-12-09, WPF ViewportPane).
        if(e.PropertyName is nameof(CadDocumentViewModel.ProfileOverlay) or nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.ToolKind)&&
           document is {IsViewportSketching:false} sketchless&&(sketchless.ProfileOverlay.Count>0||e.PropertyName==nameof(CadDocumentViewModel.ProfileOverlay)))
            Guard(()=>host?.Viewport?.SetSketchOverlay([..sketchless.ProfileOverlay.Select(l=>(IReadOnlyList<Cadoryx.Db.Vector3d>)(l.Closed?[..l.Points,l.Points[0]]:[..l.Points]))],
                [..sketchless.ProfileOverlay.Select(l=>l.Emphasized)]));
        if(e.PropertyName!=nameof(CadDocumentViewModel.IsViewportConstructing))return;
        StopGhostTimer();
        if(document?.IsViewportConstructing==true)lastGhostTick=0;
        Guard(()=>host?.Viewport?.SetConstructionMode(document?.IsViewportConstructing==true));
        Guard(RefreshSolidHandles);
        Guard(RefreshOccurrenceHandles);
    }
    // Pressing on a spline control point while sketching starts dragging it (the view model decides, at this screen scale).
    private void OnConstructionPressed(object? sender,(int X,int Y) sample)=>Guard(()=>
    {
        if(document is not {IsViewportSketching:true} vm||host?.Viewport is not {} viewport)return;
        if(!viewport.TryWorkplanePoint(sample.X,sample.Y,vm.GridSpacingMm,false,vm.WorkPlaneSettings,out var point))return;
        vm.ViewportSketchPress(point,viewport.PixelsPerMillimeter(point,vm.WorkPlaneSettings));
    });
    private bool finishingConstruction;
    private async void OnConstructionPointer(object? sender,(int X,int Y,bool Click) sample)
    {
        if(finishingConstruction||document is not {} vm||host?.Viewport is not {} viewport)return;
        try
        {
            bool hit=viewport.TryWorkplanePoint(sample.X,sample.Y,vm.GridSpacingMm,vm.SnapToGrid,vm.WorkPlaneSettings,out var point);
            if(vm.IsViewportSketching)
            {
                // Lines drawn on the work plane show as an overlay until the sketch is kept or dropped; a spline control point
                // pressed on is dragged instead (the view model decides, and ends a drag released off the plane).
                var overlay=vm.ViewportSketchSample(hit?point:null,sample.Click,hit?viewport.PixelsPerMillimeter(point,vm.WorkPlaneSettings):0);
                if(overlay is not null)viewport.SetSketchOverlay(overlay);
                return;
            }
            // Stage 2 (height drag) uses screen Y rather than a workplane intersection, so moving above the horizon still works.
            if(!hit&&CadDocumentViewModel.IsPrimitiveKind(vm.ToolKind)&&!vm.IsConstructionHeightStage)
            {vm.ToolStatus=Strings.ResourceManager.GetString("ViewportPlaneUnavailable",Strings.Culture)??"Switch to a top or axonometric view.";return;}
            if(!hit)point=vm.WorkPlaneSettings.Origin;
            // The first click of extrude or revolve takes the sketch region under it, or a sketch line as the revolve axis (2026-12-09).
            if(sample.Click&&vm.WantsProfilePick&&vm.PickProfileUnder(plane=>
                viewport.TryWorkplanePoint(sample.X,sample.Y,1,false,plane,out var onPlane)?(onPlane,viewport.PixelsPerMillimeter(onPlane,plane)):null))return;
            double scale=hit?viewport.PixelsPerMillimeter(point,vm.WorkPlaneSettings):1;
            var update=vm.ConstructionPointer(point,sample.X,sample.Y,scale,sample.Click);
            long since=Environment.TickCount64-lastGhostTick;
            if(sample.Click||since>=40)
            {
                StopGhostTimer();
                viewport.SetConstructionGhost(update.Ghost,vm.ConstructionOccurrenceTransform);
                // A click starts the next construction stage; its first move must not inherit this frame's throttle.
                lastGhostTick=sample.Click?0:Environment.TickCount64;
            }
            else
            {
                // A move inside the throttle is drawn when it ends: otherwise a mouse that stops there leaves the ghost
                // behind the cursor, and the body made by the click appears where the ghost was not (2026-11-30).
                pendingGhost=(update.Ghost,vm.ConstructionOccurrenceTransform,viewport);
                if(ghostTimer is null)
                {
                    ghostTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(Math.Max(1,40-since))};
                    ghostTimer.Tick+=OnGhostTimer;ghostTimer.Start();
                }
            }
            if(update.PreviewNow)
            {
                // The final viewport click completes a primitive or profile tool; cancel any stale preview so IsWorking
                // cannot silently drop the click, then commit immediately for primitives.
                finishingConstruction=true;
                try{await vm.CompleteViewportConstructionAsync(CadDocumentViewModel.IsPrimitiveKind(vm.ToolKind));}
                finally{finishingConstruction=false;}
            }
        }
        catch(Exception ex){vm.Report(ex);vm.CancelViewportConstruction();}
    }
    private async void OnNativeSelection(object? sender,IReadOnlyList<SceneItem> items)
    {
        ActivatePane();
        if(document is not {} vm||vm.PreviewScene is not null)return;
        // A body shown flattened (3D flatten) is picked as the body itself: the flat blank is not its revision (2026-12-14).
        var targets=vm.SelectionTargetsOf(items);
        try
        {
            if(vm.Review.IsViewportMeasurement)await vm.Review.AcceptViewportMeasurementAsync(targets);
            else vm.Selection.Replace(targets);
        }
        catch(Exception ex){vm.Report(ex);}
    }
    private void OnSelection(object? sender,EventArgs e)=>Guard(()=>
    {
        if(document is not {} vm)return;
        var targets=vm.Selection.Items.Select(i=>(i.Path,i.BodyId));
        if(vm.Selection.Items.IsEmpty&&vm.Selection.Occurrence is {} path)
            targets=vm.Scene.Items.Where(i=>i.Path.DocumentId==path.DocumentId&&
                i.Path.Slots.Length>=path.Slots.Length&&
                i.Path.Slots.Take(path.Slots.Length).SequenceEqual(path.Slots))
                .Select(i=>(i.Path,i.BodyId));
        host?.Viewport?.Highlight(targets);
        // A feature opened for editing that nothing was done to closes when something else is selected (2026-12-04): a double
        // click on a body opens its feature, and until the panel's Cancel was pressed no body had a gizmo.
        if(vm.EditingFeature is {} editing&&!vm.HasPreview&&!vm.IsWorking&&
            vm.Selection.Items.All(item=>!vm.Session.Snapshot.Bodies.TryGetValue(item.BodyId,out var body)||body.Producer!=editing))
            vm.CancelModeling();
        gizmoAsked=false;
        RefreshSolidHandles();
        RefreshOccurrenceHandles();
        // Only the view the user works in says why its selection has no gizmo.
        if(IsActive&&vm.Selection.Items.Length<=1&&gizmoWhy is {} why&&main is not null)main.StatusText=why;
        TellSelectionBounds();
    });
    // With the box of the selection shown, the status bar tells its size along the model's axes (2026-12-04).
    private void TellSelectionBounds()
    {
        if(main?.ShowSelectionBounds!=true||host?.Viewport?.SelectionBounds is not {} bounds)return;
        var size=bounds.Max-bounds.Min;
        string Number(double value)=>value.ToString("0.###",CultureInfo.CurrentCulture);
        ShowStatus(string.Format(CultureInfo.CurrentCulture,Strings.SelectionBoundsFormat,Number(size.X),Number(size.Y),Number(size.Z)));
    }
    private SceneItem? SolidHandleItem()
    {
        if(document is not {} vm||vm.EditingFeature is not {} id||
            !vm.Session.Snapshot.Features.TryGetValue(id,out var feature))return null;
        var items=vm.Review.Filter(vm.Scene).Items.Where(i=>i.BodyId==feature.OutputBodyId).ToArray();
        return items.Length==1?items[0]:items.FirstOrDefault(i=>vm.Selection.Items.Any(s=>s.Path==i.Path&&s.BodyId==i.BodyId));
    }
    private void RefreshSolidHandles()
    {
        if(committingHandles||host?.Viewport is not {} viewport||document is not {} vm)return;
        // No drag handles on an exploded view: its positions are for display, a drag there would move the real part wrongly.
        var item=vm.Review.HasViewportReview||vm.ExplodeFactor>0||vm.Review.SelectionLevel!=CadSelectionLevel.Entity?null:SolidHandleItem();
        viewport.SetSolidHandles(item is null?null:vm.SolidHandleRecipe(),item?.WorldTransform??RigidTransform3d.Identity);
    }
    private void RefreshOccurrenceHandles()
    {
        if(committingHandles||host?.Viewport is not {} viewport||document is not {} vm)return;
        occurrenceHandleState=null;occurrenceHandleBody=null;occurrenceHandleByFeature=false;gizmoWhy=null;occurrenceDrag=null;
        OccurrencePath? path=null;
        var selected=vm.Selection.Occurrence;
        // The status bar switches the gizmo off (2026-12-04); a move or a turn asked for with G, R or Shift+D still gets it.
        bool wanted=gizmoAsked||(main?.ApplicationSettings.Interaction.ShowMoveGizmo??true);
        if(wanted&&selected is not null&&!vm.IsLockedByEditor&&!vm.IsReadOnly&&!vm.IsClosingRequested&&!vm.Session.IsClosing&&
            !vm.IsWorking&&!vm.IsViewportConstructing&&!vm.Review.HasViewportReview&&vm.ExplodeFactor<=0&&vm.Review.SelectionLevel==CadSelectionLevel.Entity&&vm.EditingFeature is null&&vm.PreviewScene is null&&
            vm.Selection.Items.All(i=>i.Path.Equals(selected)))
        {
            var snapshot=vm.Session.Snapshot;
            try
            {
                if(!vm.Review.Filter(vm.Scene).Items.Any(i=>OccurrenceDrag.Contains(selected,i.Path))){}
                else if(OccurrenceDrag.CanMove(snapshot,selected)){path=selected;occurrenceHandleState=snapshot.StateId;}
                // A part held by relations is dragged within what they leave free; one they hold still says so (2026-12-09, A4).
                else if(AssemblyDragSession.Start(snapshot,selected,DragLength(vm,selected),out var why) is {} drag)
                {path=selected;occurrenceHandleState=snapshot.StateId;occurrenceDrag=drag;}
                else gizmoWhy=why??(OccurrencePlacement.Resolve(snapshot,selected).CanMoveIndependently?Strings.GizmoWhyHeld:Strings.GizmoWhyShared);
            }
            catch(CadValidationException){}
            BodyId? only=vm.Selection.Items.FirstOrDefault(i=>i.Path.Equals(path))?.BodyId;
            // The whole held part is dragged, whichever of its bodies is selected.
            if(path is not null&&occurrenceDrag is null&&!vm.Selection.Items.IsEmpty)
            {
                if(vm.Selection.Items.Length!=1||only is not {} selectedBody){path=null;gizmoWhy=Strings.GizmoWhySeveral;}
                else if(MovePrimitiveBodyCommand.CanMove(snapshot,path,selectedBody))
                {occurrenceHandleBody=selectedBody;}
                else if(snapshot.Definitions[snapshot.Bodies[selectedBody].PartId] is PartDefinition part&&part.Bodies.Length!=1)
                {
                    // One body of a part of several, and not a plain primitive (the result of a union or a cut, say): the gizmo
                    // moves it with a "Move body" feature, as the menu's "Move or copy body" does (2026-12-04; such a body had no
                    // gizmo). Never is such a pick taken for a move of the whole part.
                    if(BodyMoveReason(snapshot,path,selectedBody) is {} reason){path=null;gizmoWhy=reason.Length==0?null:reason;}
                    else{occurrenceHandleBody=selectedBody;occurrenceHandleByFeature=true;}
                }
            }
        }
        BodyId? focusBody=vm.Selection.Items.FirstOrDefault(i=>i.Path.Equals(path))?.BodyId;
        bool bodyOnly=path is not null&&occurrenceHandleBody is not null;
        // Bodies of several instances, selected together: the same reason as several bodies of one.
        if(path is null&&gizmoWhy is null&&wanted&&vm.Selection.Items.Length>1)gizmoWhy=Strings.GizmoWhySeveral;
        bool canScale=occurrenceDrag is null&&focusBody is {} bodyId&&vm.Scene.Items.Count(i=>i.BodyId==bodyId)==1&&
            vm.Session.Snapshot.Bodies.TryGetValue(bodyId,out var body)&&
            body.Producer is {} producer&&vm.Session.Snapshot.Features.TryGetValue(producer,out var feature)&&
            PrimitiveRecipes.IsPrimitive(feature.Recipe);
        viewport.SetOccurrenceHandles(path,focusBody,canScale,bodyOnly,GizmoOrientation(vm,path,focusBody,bodyOnly),
            occurrenceDrag is {} held?new(held.Moved,held.Allows,held.Begin,held.Drag):null);
    }
    /// <summary>The size of the part shown, so that a held part's drag weighs a turn and a slide of that size alike.</summary>
    private static double DragLength(CadDocumentViewModel vm,OccurrencePath path)=>
        SceneEnvelope.Measure(vm.Scene.Items.Where(i=>OccurrenceDrag.Contains(path,i.Path))) is {} bounds?(bounds.Max-bounds.Min).Length:100;

    /// <summary>
    /// Why a body cannot be moved by a "Move body" feature from the gizmo: a reason for the status bar, an empty text when it
    /// needs no telling, null when it can be moved. The feature moves the body in its part, so in every place of the part.
    /// </summary>
    private static string? BodyMoveReason(DocumentSnapshot snapshot,OccurrencePath path,BodyId bodyId)
    {
        if(!snapshot.Bodies.TryGetValue(bodyId,out var body))return "";
        if(snapshot.Layers[body.LayerId].IsLocked)return Strings.GizmoWhyLocked;
        if(snapshot.ExternalParts.ContainsKey(body.PartId))return Strings.GizmoWhyExternal;
        if(body.Producer is {} producer&&snapshot.Features.TryGetValue(producer,out var feature)&&feature.IsStale)return "";
        var places=snapshot.EnumerateOccurrences().Where(item=>item.DefinitionId==body.PartId).ToArray();
        return places.Length==1&&places[0].Path.Equals(path)?null:Strings.GizmoWhySeveralInstances;
    }

    // A primitive moved on its own keeps its turn in the recipe placement, not in the occurrence, so the gizmo
    // axes are the occurrence rotation followed by that placement; otherwise the scene item's rotation is used.
    private static Quaterniond? GizmoOrientation(CadDocumentViewModel vm,OccurrencePath? path,BodyId? focusBody,bool bodyOnly)
    {
        if(path is null||!bodyOnly||focusBody is not {} bodyId)return null;
        var snapshot=vm.Session.Snapshot;
        if(!snapshot.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} producer||
           !snapshot.Features.TryGetValue(producer,out var feature)||!PrimitiveRecipes.IsPrimitive(feature.Recipe))return null;
        var item=vm.Scene.Items.FirstOrDefault(i=>i.Path.Equals(path)&&i.BodyId==bodyId);
        if(item is null)return null;
        var occurrence=snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(path));
        if(occurrence is null)return null;
        return occurrence.WorldTransform.Rotation*PrimitiveRecipes.Placement(feature.Recipe).Rotation;
    }
    private async void OnOccurrenceGizmoFinished(object? sender,
        (OccurrencePath Path,BodyId? FocusBody,ViewerManipulatorMode Mode,double[] WorldMatrix,bool Commit) result)
    {
        // A typed amount is taken as typed; a dragged one is rounded to the grid when the grid snaps.
        bool exact=keyedExact;keyedExact=false;
        if(!result.Commit||document is not {} vm||host?.Viewport is not {} viewport)return;
        // The handles stay where the drag left them, and cannot be grabbed, until the document has taken the move; the new
        // scene and the new selection each took them away and brought them back, and the gizmo blinked after every drag
        // (2026-12-02).
        committingHandles=true;viewport.HandlesPaused=true;
        try{if(!vm.RefuseEdit())await CommitOccurrenceGizmo(vm,result,exact);}
        finally
        {
            committingHandles=false;
            if(ReferenceEquals(host?.Viewport,viewport))
            {
                viewport.HandlesPaused=false;
                // A move the document did not take (refused, failed, or rounded away by the grid) leaves the bodies where
                // the drag left them, since their scene items did not change; they go back here, in the same frame as the
                // gizmo (2026-12-02). A move the document took has already replaced them with the new scene.
                Guard(()=>{RefreshSolidHandles();bool back=viewport.RestoreDraggedPoses();RefreshOccurrenceHandles();if(back)viewport.Redraw();});
            }
        }
    }
    private bool committingHandles;
    private async Task CommitOccurrenceGizmo(CadDocumentViewModel vm,
        (OccurrencePath Path,BodyId? FocusBody,ViewerManipulatorMode Mode,double[] WorldMatrix,bool Commit) result,bool exact=false)
    {
        try
        {
            var snapshot=vm.Session.Snapshot;
            // A held part's drag keeps the poses it reached, of it and of the parts its relations carried, in one step (2026-12-09).
            if(occurrenceDrag is {} held&&held.Path.Equals(result.Path))
            {
                if(snapshot.StateId!=held.StateId||vm.IsReadOnly||vm.IsWorking||vm.IsClosingRequested)
                    throw CadMessage.Failure("Ui.DocumentChangedDuringManipulation","Document changed during manipulation; select the instance again.");
                if(result.Mode is ViewerManipulatorMode.Translation or ViewerManipulatorMode.TranslationPlane or ViewerManipulatorMode.Rotation&&held.Commit() is {} keep)
                    await vm.Session.ExecuteAsync(keep);
                return;
            }
            if(snapshot.StateId!=occurrenceHandleState||vm.IsReadOnly||vm.IsWorking||vm.IsClosingRequested||
                !OccurrenceDrag.CanMove(snapshot,result.Path))
                throw CadMessage.Failure("Ui.DocumentChangedDuringManipulation","Document changed during manipulation; select the instance again.");
            var (delta,scale)=OccurrenceGizmoMath.Decompose(result.WorldMatrix);
            if(result.Mode==ViewerManipulatorMode.Scaling)
            {
                if(result.FocusBody is not {} bodyId||
                    vm.Selection.Items.All(i=>i.Path!=result.Path||i.BodyId!=bodyId)||
                    vm.Scene.Items.Count(i=>i.BodyId==bodyId)!=1||
                    !snapshot.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} producer||
                    !snapshot.Features.TryGetValue(producer,out var feature))
                    throw CadMessage.Failure("Ui.ScalingNeedsBoxOrCylinder","Scaling requires one unique Box or Cylinder feature.");
                if(Math.Abs(scale-1)<1e-5)return;
                GeometryRecipe next=OccurrenceGizmoMath.ScalePrimitive(feature.Recipe,scale);
                await vm.Session.ExecuteAsync(new RecomputeCommand(producer,next));
            }
            else if(result.Mode is ViewerManipulatorMode.Translation or ViewerManipulatorMode.TranslationPlane or ViewerManipulatorMode.Rotation)
            {
                if(Math.Abs(scale-1)>1e-3)throw CadMessage.Failure("Ui.UnexpectedPlacementScaling","Unexpected scaling in placement transform.");
                if(occurrenceHandleBody is {} selectedBody)
                {
                    var selected=vm.Selection.Items.SingleOrDefault(item=>item.Path.Equals(result.Path)&&item.BodyId==selectedBody);
                    if(selected is null||result.FocusBody!=selectedBody)throw CadMessage.Failure("Ui.BodySelectionChangedDuringManipulation","Body selection changed during manipulation.");
                    if(occurrenceHandleByFeature)
                    {
                        // The gizmo moved the body in the world; the feature moves it in its part.
                        var place=snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(result.Path)).WorldTransform;
                        var local=place.Inverse()*delta*place;
                        if(vm.SnapToGrid&&!exact&&result.Mode!=ViewerManipulatorMode.Rotation)
                        {
                            var t=local.Translation;double spacing=vm.GridSpacingMm;
                            local=local with{Translation=new(Math.Round(t.X/spacing)*spacing,Math.Round(t.Y/spacing)*spacing,Math.Round(t.Z/spacing)*spacing)};
                        }
                        if(local==RigidTransform3d.Identity)return;
                        var body=snapshot.Bodies[selectedBody];var before=snapshot.Bodies.Keys.ToHashSet();
                        // A body that a "Move body" feature made is moved on by that feature: every drag does not add another one.
                        if(body.Producer is {} moving&&snapshot.Features.TryGetValue(moving,out var made)&&made.Recipe is TransformRecipe earlier&&made.OutputBodyId==selectedBody)
                            await vm.Session.ExecuteAsync(new RecomputeCommand(moving,earlier with{Transform=local*earlier.Transform}));
                        else await vm.Session.ExecuteAsync(BodyEditCommands.Move(selectedBody,local,false));
                        // The moved body is new, or has new geometry: it stays selected, so the gizmo stays on it.
                        var after=vm.Session.Snapshot;
                        var now=after.Bodies.TryGetValue(selectedBody,out var same)?same:after.Bodies.Values.FirstOrDefault(b=>!before.Contains(b.Id)&&b.PartId==body.PartId);
                        if(now is not null)vm.Selection.Replace([new(result.Path,now.Id,now.Geometry.Revision)]);
                        return;
                    }
                    await vm.Session.ExecuteAsync(new MovePrimitiveBodyCommand(result.Path,selectedBody,selected.GeometryRevision,delta,
                        vm.SnapToGrid&&!exact&&result.Mode!=ViewerManipulatorMode.Rotation?vm.GridSpacingMm:null));
                    // The moved body has new geometry, so the selection let it go and kept only its part: the gizmo then
                    // changed to the whole part's axes after every move of a body (2026-12-02). The body stays selected.
                    if(vm.Selection.Items.IsEmpty&&Equals(vm.Selection.Occurrence,result.Path)&&
                       vm.Session.Snapshot.Bodies.TryGetValue(selectedBody,out var moved))
                        vm.Selection.Replace([new(result.Path,selectedBody,moved.Geometry.Revision)]);
                    return;
                }
                var resolved=OccurrencePlacement.Resolve(snapshot,result.Path);
                var occurrence=snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(result.Path));
                var parentWorld=occurrence.WorldTransform*resolved.Slot.LocalTransform.Inverse();
                var next=parentWorld.Inverse()*(delta*occurrence.WorldTransform);
                if(vm.SnapToGrid&&!exact&&result.Mode!=ViewerManipulatorMode.Rotation)
                {
                    var t=next.Translation;double spacing=vm.GridSpacingMm;
                    next=next with{Translation=new(Math.Round(t.X/spacing)*spacing,
                        Math.Round(t.Y/spacing)*spacing,Math.Round(t.Z/spacing)*spacing)};
                }
                if(next!=resolved.Slot.LocalTransform)
                    await vm.Session.ExecuteAsync(DocumentEdits.MoveOccurrence(result.Path,next));
            }
        }
        catch(Exception ex){vm.Report(ex);}
    }
    private void OnSolidHandleChanged(object? sender,(SolidDimension Dimension,double Value) change)
    {
        if(document is not {} vm)return;
        Guard(()=>
        {
            vm.SetSolidHandleValue(change.Dimension,vm.SnapToGrid&&change.Dimension!=SolidDimension.RevolveAngle?
                Math.Max(0.001,Math.Round(change.Value/vm.GridSpacingMm)*vm.GridSpacingMm):change.Value);
            if(host?.Viewport is {} viewport&&SolidHandleItem() is {} item)
            {
                viewport.SetConstructionGhost(vm.SolidHandleRecipe(),item.WorldTransform);
                viewport.UpdateSolidHandlePositions(vm.SolidHandleRecipe(),item.WorldTransform);
            }
        });
    }
    private async void OnSolidHandleFinished(object? sender,(SolidDimension Dimension,double Initial,bool Commit) result)
    {
        if(document is not {} vm||host?.Viewport is not {} viewport)return;
        try
        {
            viewport.SetConstructionGhost(null);
            if(!result.Commit){vm.SetSolidHandleValue(result.Dimension,result.Initial);return;}
            if(vm.SolidHandleRecipe() is null)return;
            var editing=vm.EditingFeature;
            await vm.PreviewCommand.ExecuteAsync(null);
            // 2026-12-05 (user: "要去改"): the size dragged with a handle of a feature is kept when the handle is released, as a move
            // with the gizmo is; before, its preview waited for Enter. The feature stays open, so that another handle can be dragged
            // or a value typed; Undo takes one drag back. A body that is still being made keeps its preview until it is kept.
            if(editing is not {} feature||!vm.HasPreview||!ReferenceEquals(document,vm))return;
            await vm.ConfirmCommand.ExecuteAsync(null);
            if(ReferenceEquals(document,vm)&&vm.EditingFeature is null&&!vm.HasPreview&&vm.Session.Snapshot.Features.ContainsKey(feature))vm.EditFeature(feature);
        }
        catch(Exception ex){vm.Report(ex);}
    }
    private void OnError(object? sender,Exception ex)=>ReportViewportFailure(ex,sender as OcctViewportHost,(sender as OcctViewportHost)?.Viewport);
    private void OnFilesDropped(object? sender,string[] files)
    {
        if(!ReferenceEquals(sender,host)||main is null||files.Length==0)return;
        _=main.OpenDroppedAsync(files);
    }
    /// <summary>A key as the viewport hands it over; the tests give chords with Shift or Ctrl this way, since a window message cannot carry a modifier.</summary>
    internal void Shortcut(ViewportShortcut shortcut)=>OnShortcut(host,shortcut);
    private void OnShortcut(object? sender,ViewportShortcut shortcut)
    {
        // During a walk the keys move the camera (read by its timer); only Esc, which gives it up, and Enter, which keeps it, are commands.
        if(IsWalking){if(shortcut.Key==27)EndWalk(false);else if(shortcut.Key==0x0D&&shortcut.Modifiers==0)EndWalk(true);return;}
        if(HandleKeyedKey(shortcut))return;
        // X / Y / Z rotate the ghost component preview 90° (Shift for -90°) while inserting components.
        if(document?.IsInsertingComponent==true&&shortcut.Key is 0x58 or 0x59 or 0x5A&&(shortcut.Modifiers&~1)==0)
        {
            double degrees=(shortcut.Modifiers&1)!=0?-90:90;
            var axis=shortcut.Key switch{0x58=>new Vector3d(1,0,0),0x59=>new Vector3d(0,1,0),_=>new Vector3d(0,0,1)};
            document.ComponentInsertion.RotatePreview(axis,degrees);
            return;
        }
        // Esc stops the turntable and does nothing else.
        if(shortcut.Key==27&&document is {IsTurntable:true} turning){turning.SetTurntable(false);if(main is not null)main.StatusText=Strings.TurntableOffStatus;return;}
        if(document?.IsViewportSketching==true&&shortcut.Key==0x0D&&shortcut.Modifiers==0){_=FinishViewportSketchAsync();return;}
        // Esc with the zoom window armed only ends that; the selection and the tool stay.
        if(shortcut.Key==27&&document?.EndZoomWindow()==true){Guard(()=>host?.Viewport?.CancelInput());if(main is not null)main.StatusText=Strings.ZoomWindowCanceled;return;}
        // Esc with the lasso or the circle armed only ends that, and so does Enter; what was selected with it stays.
        if(shortcut.Key is 27 or 0x0D&&shortcut.Modifiers==0&&document?.EndSelectionShape()==true){Guard(()=>host?.Viewport?.CancelInput());if(main is not null)main.StatusText=Strings.ShapeSelectEnded;return;}
        // Esc with a markup tool on ends the tool; the marks stay.
        if(shortcut.Key==27&&document?.Markup.Tool is not null){Guard(()=>host?.Viewport?.CancelInput());document.Markup.EndTool();if(main is not null)main.StatusText=Strings.Ready;return;}
        if(shortcut.Key==27){if(document?.IsViewportSketching==true){document.CancelViewportSketch();Guard(()=>host?.Viewport?.SetSketchOverlay([]));}
            Guard(()=>host?.Viewport?.CancelInput());document?.CancelSketchFacePick();document?.CancelModelPick();document?.AssemblyConstraints.CancelPick();document?.Review.EndViewportReview();document?.CancelModeling();document?.Selection.Replace([]);Guard(()=>host?.Viewport?.ClearSelection());return;}
        if(shortcut.Key==0x2E&&shortcut.Modifiers==0){_=document?.DeleteSelectionAsync();return;}
        if(shortcut.Key==0x46&&shortcut.Modifiers==0){document?.FitView();return;}
        if(RunViewKey(shortcut))return;
        // The keys of a keyed move or turn do nothing outside one.
        if(OcctViewportHost.IsTransformKey(shortcut.Key,shortcut.Modifiers))return;
        // Enter keeps what the tool at work has made, as it does in the panel (2026-12-05: there is no Confirm button): a preview that
        // is there, values changed in the panel and not previewed yet, and it closes a feature that was opened and left as it was.
        // Starting the last tool again instead would throw the result away.
        if(shortcut.Key==0x0D&&shortcut.Modifiers==0&&document is {} applying&&
           (applying.HasPreview||applying is {ModelingMode:CadModelingMode.Tool,IsViewportConstructing:false}&&(applying.IsPreviewWanted||applying.EditingFeature is not null)))
        {if(applying.ApplyToolCommand.CanExecute(null))_=applying.ApplyToolCommand.ExecuteAsync(null);return;}
        // Space or Enter repeats the last ribbon tool (SolidWorks uses Enter).
        if(shortcut.Key is 0x20 or 0x0D&&shortcut.Modifiers==0){if(main?.RepeatLastCommandCommand.CanExecute(null)==true)main.RepeatLastCommandCommand.Execute(null);return;}
        // Run the main window's own key binding, so the viewport answers exactly the shortcuts the window and its menu show.
        if(MainWindow is not {} window||
           ViewportKeys.MatchingBinding(window.KeyBindings,ViewportKeys.KeyFromVirtualKey(shortcut.Key),ViewportKeys.ToKeyModifiers(shortcut.Modifiers)) is not {Command:{} command} binding)return;
        if(command.CanExecute(binding.CommandParameter))command.Execute(binding.CommandParameter);
    }
    // A move or a turn steered from the keyboard (2026-12-04, as Blender's G and R): G or R starts it on what the move gizmo
    // stands on, X, Y or Z chooses one of the gizmo's axes, the mouse or typed digits give the amount, Enter or a click
    // confirms and Esc or the right button cancels. Until it ends every key that reaches the view is its own, and the
    // status bar shows its axis and its amount. The document takes the result as it takes a drag of the gizmo.
    private KeyedTransformInput? keyed;
    // The amount of the keyed transform being confirmed was typed: the document takes it as typed, not rounded to the grid.
    private bool keyedExact;
    // The keyed transform is being ended by its own keys or click, not by something else.
    private bool finishingKeyed;
    /// <summary>The keyed move or turn in progress, or null.</summary>
    internal KeyedTransformInput? KeyedTransform=>keyed;
    private void ShowStatus(string text){if(main is not null)main.StatusText=text;}
    /// <summary>Starts a keyed move or turn of what the move gizmo stands on. False, with the reason in the status bar, when nothing can be moved now.</summary>
    internal bool StartKeyedTransform(KeyedTransformKind kind)
    {
        if(keyed is not null||document is not {} vm||host?.Viewport is not {} viewport)return false;
        // The status bar may have the gizmo switched off: a move or a turn that is asked for brings it for this selection.
        if(!viewport.CanKeyTransform&&!gizmoAsked&&main?.ApplicationSettings.Interaction.ShowMoveGizmo==false){gizmoAsked=true;Guard(RefreshOccurrenceHandles);}
        if(!viewport.CanKeyTransform){ShowStatus(gizmoWhy??Strings.KeyedTransformUnavailable);return false;}
        if(vm.RefuseEdit())return false;
        bool started=false;
        if(!Guard(()=>started=viewport.BeginKeyedTransform(kind==KeyedTransformKind.Turn?ViewerManipulatorMode.Rotation:ViewerManipulatorMode.Translation))||!started)return false;
        keyed=new(kind);vm.ReportKeyedTransform(true);
        // A move says its planes and its free move too; a turn has only its axes.
        ShowStatus(kind==KeyedTransformKind.Turn?string.Format(CultureInfo.CurrentCulture,Strings.KeyedTransformPickAxisFormat,Strings.KeyedTurn):Strings.KeyedMovePickAxis);
        return true;
    }
    // The keys of a keyed transform. True while one is in progress: no key does anything else until it is over.
    private bool HandleKeyedKey(ViewportShortcut shortcut)
    {
        if(keyed is not {} input)return false;
        if(shortcut.Modifiers is not (0 or 1))return true;
        bool shift=shortcut.Modifiers==1;
        // G during a turn, or R during a move, starts the other one over (Blender's keys do the same within its transform).
        if(!shift&&(shortcut.Key==0x47&&input.Kind==KeyedTransformKind.Turn||shortcut.Key==0x52&&input.Kind==KeyedTransformKind.Move))
        {
            FinishKeyed(false);StartKeyedTransform(shortcut.Key==0x47?KeyedTransformKind.Move:KeyedTransformKind.Turn);return true;
        }
        switch(input.Key(shortcut.Key,shift))
        {
            case KeyedTransformStep.Changed:ApplyKeyed(input);break;
            case KeyedTransformStep.Confirm:FinishKeyed(true);break;
            case KeyedTransformStep.Cancel:FinishKeyed(false);break;
        }
        return true;
    }
    // Shows the amount in force on the chosen axis, or the move in the chosen plane, in the view and in the status bar.
    private void ApplyKeyed(KeyedTransformInput input)
    {
        if(input.IsPlane)
        {
            Guard(()=>host?.Viewport?.SetKeyedPlane(input.Axis,input.PlaneDelta));
            // The move by the gizmo's own axes, as the amounts along an axis are.
            var axes=host?.Viewport?.KeyedTransformAxes??(new Vector3d(1,0,0),new Vector3d(0,1,0),new Vector3d(0,0,1));
            string Along(Vector3d axis)=>input.PlaneDelta.Dot(axis).ToString("0.###",CultureInfo.CurrentCulture);
            string[] amounts=[Along(axes.Item1),Along(axes.Item2),Along(axes.Item3)];
            int first=(input.Axis+1)%3,second=(input.Axis+2)%3;
            ShowStatus(input.Axis<0?string.Format(CultureInfo.CurrentCulture,Strings.KeyedFreeStatusFormat,amounts[0],amounts[1],amounts[2])
                :string.Format(CultureInfo.CurrentCulture,Strings.KeyedPlaneStatusFormat,"XYZ"[Math.Min(first,second)],"XYZ"[Math.Max(first,second)],
                    amounts[Math.Min(first,second)],amounts[Math.Max(first,second)]));
            return;
        }
        if(input.Axis<0)return;
        Guard(()=>host?.Viewport?.SetKeyedTransform(input.Axis,input.Value));
        string amount=input.IsTyped?input.Text:input.Value.ToString("0.###",CultureInfo.CurrentCulture);
        ShowStatus(string.Format(CultureInfo.CurrentCulture,input.Kind==KeyedTransformKind.Turn?Strings.KeyedTurnStatusFormat:Strings.KeyedMoveStatusFormat,
            "XYZ"[input.Axis],amount));
    }
    private void FinishKeyed(bool commit)
    {
        if(keyed is not {} input)return;
        commit&=input.CanConfirm;
        keyedExact=commit&&input.IsTyped;finishingKeyed=true;
        ShowStatus(commit?Strings.Ready:Strings.KeyedTransformCanceled);
        // The viewport reports the end (OnKeyedTransformEnded) and then, when confirmed, the move as a finished drag of the gizmo.
        try{Guard(()=>host?.Viewport?.FinishKeyedTransform(commit));}
        finally
        {
            finishingKeyed=false;keyedExact=false;
            if(keyed is not null){keyed=null;document?.ReportKeyedTransform(false);} // The viewport failed or is gone.
        }
    }
    /// <summary>With Ctrl held the mouse turns a keyed transform by steps of this angle (degrees), as Blender's does.</summary>
    internal const double KeyedTurnStepDegrees=5;
    // The mouse gives the amount until one is typed: to a thousandth of a mm or of a degree (what the status bar shows), or, with
    // Ctrl held, in steps (2026-12-04, as Blender's Ctrl): the document's grid spacing along an axis, 5 degrees about one.
    private void OnKeyedTransformFollowed(object? sender,(double Amount,int Modifiers) followed)
    {
        if(keyed is not {} input)return;
        double amount=followed.Amount;
        if((followed.Modifiers&2)!=0)
        {
            double step=input.Kind==KeyedTransformKind.Turn?KeyedTurnStepDegrees:document?.GridSpacingMm??1;
            amount=Math.Round(amount/step)*step;
        }
        if(input.Follow(Math.Round(amount,3)))ApplyKeyed(input);
    }
    // In a plane the mouse alone says where to, by the gizmo's axes: to a thousandth of a mm, or with Ctrl held in steps of the grid.
    private void OnKeyedPlaneFollowed(object? sender,(Vector3d Delta,int Modifiers) followed)
    {
        if(keyed is not {IsPlane:true} input||host?.Viewport?.KeyedTransformAxes is not {} axes)return;
        double step=(followed.Modifiers&2)!=0?document?.GridSpacingMm??1:0.001;
        double Along(Vector3d axis)=>Math.Round(followed.Delta.Dot(axis)/step)*step;
        if(input.FollowPlane(axes.X*Along(axes.X)+axes.Y*Along(axes.Y)+axes.Z*Along(axes.Z)))ApplyKeyed(input);
    }
    private void OnKeyedTransformClicked(object? sender,EventArgs e)=>FinishKeyed(true);
    // Ended by its keys or its click, or by something else: a new scene, another selection, the keyboard gone to another window.
    private void OnKeyedTransformEnded(object? sender,EventArgs e)
    {
        if(keyed is null)return;
        keyed=null;document?.ReportKeyedTransform(false);
        if(!finishingKeyed)ShowStatus(Strings.KeyedTransformCanceled);
    }
    private void OnSelectionHistoryClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:string tag}||main is null)return;
        var command=tag=="SelectionForward"?main.SelectionForwardCommand:main.SelectionBackCommand;
        if(command.CanExecute(null))command.Execute(null);
    }
    private void OnDuplicateClicked(object? sender,RoutedEventArgs e)
    {
        if(main?.DuplicateBodiesCommand is not {} command||!command.CanExecute(null))return;
        // The keys of the move that follows go to the 3D view, which the menu took the keyboard from.
        host?.FocusView();command.Execute(null);
    }
    private void OnKeyedMenuClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem {Tag:string tag})return;
        var kind=tag=="KeyedTurn"?KeyedTransformKind.Turn:KeyedTransformKind.Move;
        // After the menu has gone and given the keyboard back: the keys of the move go to the 3D view, as after a click in it.
        Dispatcher.UIThread.Post(()=>{host?.FocusView();StartKeyedTransform(kind);},DispatcherPriority.Background);
    }
    /// <summary>One press of the numeric keypad's 4, 6, 8 or 2 turns the view by this angle (degrees), as Blender's does.</summary>
    internal const double OrbitStepDegrees=15;
    /// <summary>One press of Ctrl with the keypad's 4, 6, 8 or 2 moves the view by this part of its height.</summary>
    internal const double PanStep=0.125;
    /// <summary>
    /// The view keys of the 3D view (2026-12-04, as Blender's numeric keypad and FreeCAD's draw style keys): keypad 1, 3, 7
    /// front, right and top, with Ctrl the opposite side; 0 axonometric; 5 parallel or perspective; 4, 6, 8, 2 turn by a step;
    /// + and − zoom; the keypad's point focuses the selection and Home fits all; 1 to 4 on the main row choose the display mode.
    /// They run the window's commands, so the command record and the ribbon's switches follow.
    /// </summary>
    internal bool RunViewKey(ViewportShortcut shortcut)
    {
        if(main is null||document is not {} vm||!ReferenceEquals(main.ActiveDocument,vm))return false;
        static bool Run(ICommand command,object? parameter=null){if(command.CanExecute(parameter))command.Execute(parameter);return true;}
        bool plain=shortcut.Modifiers==0,control=shortcut.Modifiers==2;
        // H hides the selection, Shift+H shows only it, Alt+H shows everything again (Blender's keys). Each does nothing when there is
        // nothing to hide or to show, as its menu entry is disabled then.
        if(shortcut.Key==0x48)
            switch(shortcut.Modifiers)
            {
                case 0:return Run(vm.Review.HideCommand);
                case 1:return Run(vm.Review.IsolateCommand);
                case 4:return Run(vm.Review.ShowAllCommand);
                default:return false;
            }
        // G moves and R turns what the move gizmo stands on, steered from the keyboard (Blender's keys).
        if(plain&&shortcut.Key is 0x47 or 0x52){StartKeyedTransform(shortcut.Key==0x47?KeyedTransformKind.Move:KeyedTransformKind.Turn);return true;}
        // Shift+Left and Shift+Right turn the picture by a quarter and Shift+End remembers the view (FreeCAD's keys).
        if(shortcut.Modifiers==1)
            switch(shortcut.Key)
            {
                case 0x25:return Run(main.RollViewCommand,"Left");
                case 0x27:return Run(main.RollViewCommand,"Right");
                case 0x23:return Run(main.StoreViewCommand);
                // Shift+D copies the selection in place and starts a move of the copy (Blender's key).
                case 0x44:return Run(main.DuplicateBodiesCommand);
                // Shift+F walks through the model (the key of Blender's fly and walk navigation).
                case 0x46:return Run(main.WalkViewCommand);
            }
        if(!plain&&!control)return false;
        switch(shortcut.Key)
        {
            case 0x61:return Run(main.SetViewCommand,control?"Back":"Front");
            case 0x63:return Run(main.SetViewCommand,control?"Left":"Right");
            case 0x67:return Run(main.SetViewCommand,control?"Bottom":"Top");
            // The keypad's 9 looks from the opposite side; Ctrl with 4, 6, 8, 2 moves the view by a step (Blender's keys).
            case 0x69 when plain:return Run(main.OppositeViewCommand);
            case 0x64 when control:vm.PanView(-PanStep,0);return true;
            case 0x66 when control:vm.PanView(PanStep,0);return true;
            case 0x68 when control:vm.PanView(0,PanStep);return true;
            case 0x62 when control:vm.PanView(0,-PanStep);return true;
            // End goes back to the remembered view (FreeCAD's key).
            case 0x23 when plain:return Run(main.RecallViewCommand);
        }
        if(!plain)return false;
        switch(shortcut.Key)
        {
            case 0x60:return Run(main.SetViewCommand,"Axonometric");
            case 0x65:return Run(main.TogglePerspectiveCommand);
            // C selects with the circle (Blender's key), L with the lasso.
            case 0x43:return Run(main.SelectWithShapeCommand,"Circle");
            case 0x4C:return Run(main.SelectWithShapeCommand,"Lasso");
            case 0x64:vm.OrbitView(-OrbitStepDegrees,0);return true;
            case 0x66:vm.OrbitView(OrbitStepDegrees,0);return true;
            case 0x68:vm.OrbitView(0,OrbitStepDegrees);return true;
            case 0x62:vm.OrbitView(0,-OrbitStepDegrees);return true;
            case 0x6B:return Run(main.ZoomViewCommand,"In");
            case 0x6D:return Run(main.ZoomViewCommand,"Out");
            case 0x6E:return Run(vm.Review.FocusCommand);
            case 0x24:return Run(main.FitViewCommand);
            case 0x31:return Run(main.SetDisplayCommand,"Shaded");
            case 0x32:return Run(main.SetDisplayCommand,"Wireframe");
            case 0x33:return Run(main.SetDisplayCommand,"HiddenLine");
            case 0x34:return Run(main.SetDisplayCommand,"XRay");
        }
        return false;
    }
    private bool Guard(Action action){var sourceHost=host;var sourceViewport=sourceHost?.Viewport;try{action();return true;}catch(Exception ex){ReportViewportFailure(ex,sourceHost,sourceViewport);return false;}}
}

internal sealed record ProgressiveSceneTiming(DocumentId DocumentId,bool IsSecondary,int VisibleInstances,
    double FirstVisibleMs,double CompleteMs,int Batches,int Redraws,int StatusUpdates);
