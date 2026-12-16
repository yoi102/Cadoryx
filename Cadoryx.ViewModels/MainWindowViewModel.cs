using AvalonDock.Core;
using AvalonDock.Mvvm;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Toolboxes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Text;
using System.Collections.ObjectModel;
using Cadoryx.Editor;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Settings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IDockLayoutService _dockLayoutService;
    private readonly SideToggleManager _sideToggleManager;
    private readonly IApplicationCultureService _cultureSettingService;
    private readonly IApplicationThemeService _themeSettingService;
    private readonly IApplicationSettingsStore _applicationSettingsStore;
    private readonly IDialogService _dialogService;
    private readonly CadoryxApplicationSettings _applicationSettings;
    private readonly CadWorkspace workspace;
    private readonly IGeometryKernel kernel;
    private readonly IDocumentDeliveryService delivery;
    private readonly IDocumentFileService? documentFiles;
    private readonly IDeliveryHost deliveryHost;
    private readonly IExchangeImportService importer;
    private readonly ICadNotificationService notifications;
    private CancellationTokenSource? openingCancellation;
    private Task? openingTask;
    private readonly IAssetStore assets;
    private readonly IDocumentStorage storage;
    private readonly ICadFileDialogs files;
    private readonly ICadMessageLog log;
    private readonly DocumentRecoveryService recovery;
    private readonly IRecoveryStore recoveryStore;
    private readonly IRecoveryDialogService recoveryDialog;
    private readonly IDocumentResourcesDialogService resourcesDialog;
    private readonly IMaterialTextureImportService? materialTextureImports;
    private readonly ISketchEditorHost sketchEditor;
    private readonly IParameterEditorHost? parameterEditor;
    private readonly IDatumEditorHost? datumEditor;
    private readonly IRepetitionEditorHost? repetitionEditor;
    private readonly IAssemblyRepetitionEditorHost? assemblyRepetitionEditor;
    private readonly IHoleEditorHost? holeEditor;
    private readonly IExtrusionEditorHost? extrusionEditor;
    private readonly IGuidedEditorHost? guidedEditor;
    private readonly IFaceFeatureEditorHost? faceFeatureEditor;
    private readonly IBodyEditHost? bodyEdit;
    private readonly Cadoryx.Kernel.Abstractions.Drawings.ISheetMetalFlatDxfWriter? flatDxfWriter;
    private readonly Cadoryx.Editor.Sketches.ISketchDwgReader? sketchDwgReader;
    private readonly IContourLocalEditorHost? contourLocalEditor;
    private readonly ISurfaceEditorHost? surfaceEditor;
    private readonly ISheetMetalEditorHost? sheetMetalEditor;
    private readonly IWeldmentEditorHost? weldmentEditor;
    private readonly IConfigurationEditorHost? configurationEditor;
    private readonly IExplodedViewEditorHost? explodedViewEditor;
    private readonly IMechanismEditorHost? mechanismEditor;
    private readonly ICamEditorHost? camEditor;
    private readonly IEditorWindows? editorWindows;
    private readonly IStandardPartHost? standardParts;
    private readonly IStaticStudyHost? staticStudy;
    private readonly ILocalFeatureHost localFeatureHost;
    private readonly IHistoryQueryHost historyQueryHost;
    private readonly IDocumentSettingsHost documentSettingsHost;
    private readonly Cadoryx.Sketching.ISketchConstraintSolver sketchSolver;
    private readonly HashSet<CadDocumentViewModel> closingDocuments=[];
    private CadWorkspaceAuthoring? workspaceAuthoring;
    public void InitializeWorkspaceTools()
    {
        workspaceAuthoring ??= new(workspace, Documents, () => ActiveDocument, Attach,
            doc => ActiveDocument = doc, () => !IsBusy && !IsEditorOpen && !IsOpening && !IsShuttingDown && closingDocuments.Count == 0,
            assets, storage, importer);
        CommandLine.BindWorkspace(workspaceAuthoring);
        AiAssistant.BindWorkspace(workspaceAuthoring);
    }
    public ObservableCollection<CadDocumentViewModel> Documents {get;}=[];
    [ObservableProperty] private CadDocumentViewModel? activeDocument;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isOpening;
    public bool IsShuttingDown {get;private set;}

    public MainWindowViewModel(IDockLayoutService dockLayoutService, SideToggleManager sideToggleManager,
    IApplicationCultureService cultureSettingService,
    IApplicationThemeService themeSettingService,
    IApplicationSettingsStore applicationSettingsStore,
    IDialogService dialogService, CadWorkspace workspace, IGeometryKernel kernel, IAssetStore assets, IExchangeImportService importer,
    IDocumentStorage storage, ICadFileDialogs files, ICadMessageLog log, ICadNotificationService notifications,
    DocumentRecoveryService recovery, IRecoveryStore recoveryStore, IRecoveryDialogService recoveryDialog, IDocumentResourcesDialogService resourcesDialog,
    ISketchEditorHost sketchEditor,Cadoryx.Sketching.ISketchConstraintSolver sketchSolver,ILocalFeatureHost localFeatureHost,IHistoryQueryHost historyQueryHost,IDocumentSettingsHost documentSettingsHost,
    IDocumentDeliveryService delivery,IDeliveryHost deliveryHost,IParameterEditorHost? parameterEditor=null,IDatumEditorHost? datumEditor=null,IRepetitionEditorHost? repetitionEditor=null,IHoleEditorHost? holeEditor=null,IExtrusionEditorHost? extrusionEditor=null,IGuidedEditorHost? guidedEditor=null,IFaceFeatureEditorHost? faceFeatureEditor=null,IAssemblyRepetitionEditorHost? assemblyRepetitionEditor=null,IDocumentFileService? documentFiles=null,IContourLocalEditorHost? contourLocalEditor=null,IMaterialTextureImportService? materialTextureImports=null,ISurfaceEditorHost? surfaceEditor=null,ISheetMetalEditorHost? sheetMetalEditor=null,IMechanismEditorHost? mechanismEditor=null,IStandardPartHost? standardParts=null,IWeldmentEditorHost? weldmentEditor=null,IConfigurationEditorHost? configurationEditor=null,IStaticStudyHost? staticStudy=null,ICamEditorHost? camEditor=null,IEditorWindows? editorWindows=null,IBodyEditHost? bodyEdit=null,Cadoryx.Kernel.Abstractions.Drawings.ISheetMetalFlatDxfWriter? flatDxfWriter=null,Cadoryx.Editor.Sketches.ISketchDwgReader? sketchDwgReader=null,IExplodedViewEditorHost? explodedViewEditor=null
    )
    {
        this._dockLayoutService = dockLayoutService;
        this._sideToggleManager = sideToggleManager;
        this._cultureSettingService = cultureSettingService;
        this._themeSettingService = themeSettingService;
        _applicationSettingsStore = applicationSettingsStore;
        _dialogService = dialogService;
        this.workspace=workspace;this.kernel=kernel;this.assets=assets;this.storage=storage;this.files=files;this.log=log;
        this.importer=importer;
        this.delivery=delivery;this.deliveryHost=deliveryHost;
        this.documentFiles=documentFiles;
        this.notifications=notifications;
        this.recovery=recovery;this.recoveryStore=recoveryStore;this.recoveryDialog=recoveryDialog;
        this.localFeatureHost=localFeatureHost;
        this.historyQueryHost=historyQueryHost;
        this.documentSettingsHost=documentSettingsHost;
        this.resourcesDialog=resourcesDialog;this.materialTextureImports=materialTextureImports;
        this.sketchEditor=sketchEditor;this.sketchSolver=sketchSolver;
        this.parameterEditor=parameterEditor;
        this.datumEditor=datumEditor;
        this.repetitionEditor=repetitionEditor;
        this.assemblyRepetitionEditor=assemblyRepetitionEditor;
        this.holeEditor=holeEditor;this.extrusionEditor=extrusionEditor;
        this.guidedEditor=guidedEditor;this.faceFeatureEditor=faceFeatureEditor;
        this.contourLocalEditor=contourLocalEditor;this.surfaceEditor=surfaceEditor;this.sheetMetalEditor=sheetMetalEditor;this.mechanismEditor=mechanismEditor;this.standardParts=standardParts;this.weldmentEditor=weldmentEditor;this.configurationEditor=configurationEditor;this.staticStudy=staticStudy;this.camEditor=camEditor;this.editorWindows=editorWindows;this.bodyEdit=bodyEdit;this.flatDxfWriter=flatDxfWriter;this.sketchDwgReader=sketchDwgReader;this.explodedViewEditor=explodedViewEditor;
        _applicationSettings = applicationSettingsStore.Load();

        ApplySettingsToServices(_applicationSettings);
        CurrentCultureLCID = _applicationSettings.General.CultureLcid;
        IsDarkTheme = _applicationSettings.General.IsDarkTheme;
        // The start page stands in for the documents while there is none.
        Documents.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsStartPageVisible));
    }

    public IRootDock DockLayout => _dockLayoutService.Layout;

    public IDockLayoutService LayoutService => _dockLayoutService;

    public ModelTreeToolboxViewModel ModelTree =>
        _dockLayoutService.GetAnchorable<ModelTreeToolboxViewModel>()
        ?? throw new InvalidOperationException("The model tree toolbox is not registered.");

    public PropertiesToolboxViewModel Properties =>
        _dockLayoutService.GetAnchorable<PropertiesToolboxViewModel>()
        ?? throw new InvalidOperationException("The properties toolbox is not registered.");

    public ReviewToolboxViewModel Review =>
        _dockLayoutService.GetAnchorable<ReviewToolboxViewModel>()
        ?? throw new InvalidOperationException("The review toolbox is not registered.");

    /// <summary>The bill of materials panel (2026-12-09, A8).</summary>
    public BomToolboxViewModel Bom =>
        _dockLayoutService.GetAnchorable<BomToolboxViewModel>()
        ?? throw new InvalidOperationException("The bill of materials toolbox is not registered.");

    public MessagesToolboxViewModel Messages =>
        _dockLayoutService.GetAnchorable<MessagesToolboxViewModel>()
        ?? throw new InvalidOperationException("The messages toolbox is not registered.");

    public CommandLineToolboxViewModel CommandLine =>
        _dockLayoutService.GetAnchorable<CommandLineToolboxViewModel>()
        ?? throw new InvalidOperationException("The command toolbox is not registered.");
    public AiAssistantToolboxViewModel AiAssistant =>
        _dockLayoutService.GetAnchorable<AiAssistantToolboxViewModel>()
        ?? throw new InvalidOperationException("The AI assistant toolbox is not registered.");

    [RelayCommand] private void ShowCommandLine() => _dockLayoutService.ShowAnchorable(CommandLine);
    [RelayCommand] private void ShowAiAssistant() => _dockLayoutService.ShowAnchorable(AiAssistant);
    [RelayCommand] private void ShowReview() => _dockLayoutService.ShowAnchorable(Review);
    [RelayCommand] private void ShowBom() => _dockLayoutService.ShowAnchorable(Bom);
    /// <summary>Asks the window to put every side panel back in its default place, size and open state.</summary>
    public event EventHandler? WindowLayoutResetRequested;
    [RelayCommand] private void ResetWindowLayout() => WindowLayoutResetRequested?.Invoke(this, EventArgs.Empty);

    public CadoryxApplicationSettings ApplicationSettings => _applicationSettings;
    public string GridVisibleLabel=>Strings.ResourceManager.GetString("GridVisible",Strings.Culture)??"Show work grid";
    public string GridSpacingLabel=>Strings.ResourceManager.GetString("GridSpacing",Strings.Culture)??"Grid spacing (mm)";
    public string GridSnapLabel=>Strings.ResourceManager.GetString("SnapToGrid",Strings.Culture)??"Snap to grid";
    public string GridDisplayHint=>Strings.ResourceManager.GetString("GridDisplayHint",Strings.Culture)??
        "Visual grid density adapts to zoom; snapping uses the document spacing.";
    public string DocumentSettingsTitle=>Strings.ResourceManager.GetString("DocumentSettingsTitle",Strings.Culture)??"Document settings";
    public string HistoryQueryTitle=>Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("HistoryQueryTitle",Cadoryx.Lang.Strings.Strings.Culture)??"History diagnostics";


    [ObservableProperty]
    public partial bool Topmost { get; set; }

    [ObservableProperty]
    public partial int CurrentCultureLCID { get; set; }

    [ObservableProperty]
    public partial bool IsDarkTheme { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = Strings.Ready;

    partial void OnIsDarkThemeChanged(bool value)
    {
        if (value == _applicationSettings.General.IsDarkTheme)
            return;

        _applicationSettings.General.IsDarkTheme = value;
        _themeSettingService.ApplyThemeLightDark(value);
        _applicationSettingsStore.Save(_applicationSettings);
      

    }

    [RelayCommand]
    private void ChangeCulture(string lcidString)
    {
        if (!int.TryParse(lcidString, out var lcid))
            return;
        CurrentCultureLCID = lcid;
        var ready = Strings.Ready;
        _cultureSettingService.ChangeCulture(lcid);
        // The idle status follows the language (it stayed "Ready" after switching to Chinese).
        if (StatusText == ready) StatusText = Strings.Ready;
        RefreshLanguage();
        _applicationSettings.General.CultureLcid = lcid;
        _applicationSettingsStore.Save(_applicationSettings);
    }
    /// <summary>Texts made in code follow a language change: every open document, the panels and their titles.</summary>
    private void RefreshLanguage()
    {
        foreach(var name in new[]{nameof(HistoryQueryTitle),nameof(GridVisibleLabel),nameof(GridSpacingLabel),nameof(GridSnapLabel),nameof(GridDisplayHint),nameof(DocumentSettingsTitle)})
            OnPropertyChanged(name);
        // A status the documents only put into the new language is not news for the status bar; a prompt shown there is put into it too.
        retranslating=true;int asked=Array.IndexOf(prompts,StatusText);
        try{foreach(var doc in Documents)doc.RefreshLanguage();}finally{retranslating=false;}
        RetranslatePrompts(asked);
        RaiseStartPage();
        ModelTree.RefreshLanguage();Properties.RefreshLanguage();Review.RefreshLanguage();Bom.RefreshLanguage();
        Messages.RefreshLanguage();CommandLine.RefreshLanguage();AiAssistant.RefreshLanguage();
        RefreshInputHints();
    }

    [RelayCommand]
    private void ChangeTopmost()
    {
        Topmost = !Topmost;
    }

    [RelayCommand(CanExecute=nameof(CanStartOperation))]
    private async Task NewAsync()=>await RunAsync(async()=>
        await AttachOwnedAsync(workspace.Create(NextUntitledName(),NewDocumentSettings())));

    [RelayCommand(CanExecute=nameof(CanOpenFile))]
    private async Task OpenFileAsync()
    {
        if(IsShuttingDown||RefuseWhileEditing())return;var path=files.OpenDocument();if(path is null)return;
        await OpenPathAsync(path);
    }
    /// <summary>
    /// Opens a file the way every entry point does (File > Open, recent files, a file dropped on the window, the command line, the PDM
    /// vault): an STL file, which carries no units, first asks for its source units and axes; Cancel there opens nothing. Before
    /// 2026-12-14 only File > Open asked, and the others imported at scale 1.
    /// </summary>
    public async Task OpenPathAsync(string path)
    {
        if(RefuseWhileEditing()||!CanStartOperation()||IsOpening)return;
        CadImportRequest? importOptions=null;
        if(Path.GetExtension(path).Equals(".stl",StringComparison.OrdinalIgnoreCase))
        {
            importOptions=await files.AskImportOptionsAsync(path);
            if(importOptions is null)return;
        }
        await OpenPathAsync(path,importOptions);
    }
    public async Task OpenPathAsync(string path,CadImportRequest? importOptions)
    {
        if(RefuseWhileEditing()||!CanStartOperation()||IsOpening)return;
        if(Path.GetExtension(path).Equals(".cadoryx",StringComparison.OrdinalIgnoreCase))
        {await OpenNativePathAsync(path);return;}
        IsOpening=true;
        using var cancellation=new CancellationTokenSource();openingCancellation=cancellation;
        try{openingTask=OpenExchangeAsync(path,importOptions,cancellation.Token);await openingTask;}
        finally{openingTask=null;openingCancellation=null;IsOpening=false;}
    }
    private async Task OpenExchangeAsync(string path,CadImportRequest? importOptions,CancellationToken token)
    {
        try
        {
            await notifications.RunWithProgressAsync(async cancellation=>
            {
                using var loaded=await Task.Run(()=>importer.ImportAsync(path,assets,cancellation),cancellation);
                // Let foreground edits/close prompts finish before activating the new document.
                while(IsBusy||IsEditorOpen||closingDocuments.Count>0)await Task.Delay(50,cancellation);
                cancellation.ThrowIfCancellationRequested();
                if(IsShuttingDown)throw new OperationCanceledException(cancellation);
                var session=workspace.Attach(loaded.Snapshot);
                await AttachOwnedAsync(session);
                if(importOptions is not null&&(Math.Abs(importOptions.UnitScale-1.0)>1e-9||importOptions.ConvertYUpToZUp))
                {
                    var bodyIds=session.Snapshot.Bodies.Keys.ToArray();
                    foreach(var bodyId in bodyIds)
                    {
                        if(!session.Snapshot.Bodies.ContainsKey(bodyId))continue;
                        if(Math.Abs(importOptions.UnitScale-1.0)>1e-9)
                            await session.ExecuteAsync(Commands.Features.BodyEditCommands.Scale(bodyId,importOptions.UnitScale,Vector3d.Zero),cancellation);
                    }
                    if(importOptions.ConvertYUpToZUp)
                    {
                        var rot=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI/2));
                        foreach(var bodyId in session.Snapshot.Bodies.Keys.ToArray())
                            await session.ExecuteAsync(Commands.Features.BodyEditCommands.Move(bodyId,rot,false),cancellation);
                    }
                }
                Recent.Add(path);
                foreach(var diagnostic in loaded.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Information,diagnostic.Code);
                StatusText=string.Format(Strings.OpenedFormat,Path.GetFileName(path));
            },string.Format(Strings.ProgressOpeningFormat,Path.GetFileName(path)),token);
            log.Add(string.Format(Strings.OpenedFormat,Path.GetFileName(path)),CadMessageLevel.Information,"Open.Completed");
        }
        catch(OperationCanceledException)
        {StatusText=Strings.CanceledStatus;log.Add(string.Format(Strings.NotificationOpenCancelledFormat,Path.GetFileName(path)),CadMessageLevel.Information,"Open.Cancelled");}
        catch(Exception ex){Report(ex);}
    }
    private async Task OpenNativePathAsync(string path)=>await RunAsync(async()=>
    {
        var existing=Documents.FirstOrDefault(d=>string.Equals(d.Session.FilePath,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase));
        if(existing is not null){existing.IsActive=true;ActiveDocument=existing;return;}
        await _dialogService.RunWithProgressAsync(async token =>
        {
            using var loaded=await Task.Run(()=>storage.LoadAsync(path,assets,token),token);
            // Cancellation can race with a completed read; only commit an uncancelled result.
            token.ThrowIfCancellationRequested();
            await AttachOwnedAsync(workspace.Attach(loaded.Snapshot,Path.GetFullPath(path)));
            Recent.Add(path);
            foreach(var diagnostic in loaded.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Information,diagnostic.Code);
            StatusText=string.Format(Strings.OpenedFormat,Path.GetFileName(path));
        },canCancel:true,message:string.Format(Strings.ProgressOpeningFormat,Path.GetFileName(path)));
    });

    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private async Task SaveAsync(){if(ActiveDocument is {} doc)await RunAsync(async()=>{await SaveDocumentAsync(doc,false);});}
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task SaveAsAsync(){if(ActiveDocument is {} doc)await RunAsync(async()=>{await SaveDocumentAsync(doc,true);});}
    private async Task<bool> SaveDocumentAsync(CadDocumentViewModel doc,bool saveAs)
    {
        var path=saveAs?null:doc.Session.FilePath;path??=files.SaveDocument(doc.DisplayName);
        if(path is null)return false;
        await doc.Session.SaveAsync(storage,path);
        Recent.Add(path);
        try{await recovery.CheckpointAsync(doc.Session);}catch(Exception ex){ReportRecoveryFailure(ex);}
        StatusText=string.Format(Strings.SavedFormat,Path.GetFileName(path));
        CommandLine.RecordAction(StatusText);
        return !doc.Session.IsDirty;
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task ExportAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        if(doc.Session.IsRolledBack){doc.Report(new CadValidationException(Strings.HistoryExportRequiresEnd));return;}
        var shown=doc.Session.Snapshot;
        bool anyHidden=shown.Bodies.Values.Any(body=>!body.IsVisible||!shown.Layers[body.LayerId].IsVisible);
        bool hasPmi=shown.DrawingSheets.Count>0;
        var request=await files.ExportDocumentAsync(doc.DisplayName,anyHidden,hasPmi);if(request is null)return;
        await RunAsync(async()=>
        {
            using var capture=doc.Session.Capture();
            if(doc.Session.IsRolledBack)throw new CadValidationException(Strings.HistoryExportRequiresEnd);
            var report=await kernel.ExportAsync(capture.Snapshot,assets,request.Path,new CadExportOptions(request.LinearDeflectionMm,request.AngularDeflectionRad,request.BinaryStl,request.VisibleOnly,request.IncludePmi));
            foreach(var diagnostic in report.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Information,diagnostic.Code);
            StatusText=string.Format(Strings.ExportedFormat,report.Format,Path.GetFileName(report.Path));
            CommandLine.RecordAction(StatusText);
        });
    }

    [RelayCommand(CanExecute=nameof(CanUndo))]
    private async Task UndoAsync(){if(ActiveDocument is {} doc)await RunAsync(doc.Session.UndoAsync);}

    [RelayCommand(CanExecute=nameof(CanRedo))]
    private async Task RedoAsync(){if(ActiveDocument is {} doc)await RunAsync(doc.Session.RedoAsync);}

    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void FitView()
    {
        if(ActiveDocument is not {} doc)return;
        doc.FitView();CommandLine.RecordAction(Strings.TerminalFitView);
    }

    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SetView(string viewName)
    {
        if(ActiveDocument is not {} doc)return;
        doc.SetView(viewName switch{"Front"=>CadProjection.Front,"Top"=>CadProjection.Top,"Right"=>CadProjection.Right,"Back"=>CadProjection.Back,"Bottom"=>CadProjection.Bottom,"Left"=>CadProjection.Left,
            "AxonometricFrontLeft"=>CadProjection.AxonometricFrontLeft,"AxonometricBackRight"=>CadProjection.AxonometricBackRight,"AxonometricBackLeft"=>CadProjection.AxonometricBackLeft,
            "Dimetric"=>CadProjection.Dimetric,"Trimetric"=>CadProjection.Trimetric,_=>CadProjection.Axonometric});
        string view=Strings.ResourceManager.GetString(viewName is "Back" or "Bottom" or "Left"?"View"+viewName:viewName,Strings.Culture)??viewName;
        CommandLine.RecordAction(string.Format(Strings.TerminalViewFormat,view));
    }
    /// <summary>One step of the zoom buttons and keys: a quarter closer, or the same back.</summary>
    public const double ViewZoomStep=1.25;
    /// <summary>Zooms the active view about its centre by one step: "In" closer, "Out" farther.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void ZoomView(string direction)
    {
        if(ActiveDocument is not {} doc)return;
        bool closer=direction!="Out";
        doc.ZoomView(closer?ViewZoomStep:1/ViewZoomStep);
        CommandLine.RecordAction(string.Format(Strings.TerminalZoomFormat,closer?Strings.ZoomIn:Strings.ZoomOut));
    }
    /// <summary>Arms the zoom window: the next left drag in a view fills the view with the dragged rectangle. A second call, or Esc, cancels it.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void ZoomWindow()
    {
        if(ActiveDocument is not {} doc)return;
        if(doc.EndZoomWindow()){StatusText=Strings.ZoomWindowCanceled;return;}
        doc.BeginZoomWindow();StatusText=Strings.ZoomWindowHint;
        CommandLine.RecordAction(string.Format(Strings.TerminalZoomFormat,Strings.ZoomWindow));
    }
    /// <summary>Switches the active document's views between parallel and perspective projection.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void TogglePerspective()
    {
        if(ActiveDocument is not {} doc)return;
        doc.SetPerspective(!doc.IsPerspective);
        CommandLine.RecordAction(string.Format(Strings.TerminalProjectionFormat,doc.IsPerspective?Strings.PerspectiveView:Strings.ParallelProjection));
    }
    /// <summary>
    /// The visual effects of the 3D views (2026-12-04, after Blender's viewport shading and the lights of ODA Viewer): shadows, a
    /// ground under the model and where the key light comes from. They are settings of the application, changed from the ribbon
    /// and saved at once; every open view follows.
    /// </summary>
    public bool ShowShadows=>_applicationSettings.Viewport.ShowShadows;
    public bool ShowGround=>_applicationSettings.Viewport.ShowGround;
    public CadoryxLighting Lighting=>_applicationSettings.Viewport.Lighting;
    [RelayCommand]
    private void ToggleShadows()
    {
        var viewport=_applicationSettings.Viewport;
        viewport.ShowShadows=!viewport.ShowShadows;
        // Shadows are cast by a light fixed in the model's space: the shadows of a light that comes with the eye fall where the eye cannot see them.
        bool moved=viewport.ShowShadows&&viewport.Lighting==CadoryxLighting.Headlight;
        if(moved)viewport.Lighting=CadoryxLighting.SunLeft;
        VisualEffectsChanged(!viewport.ShowShadows?Strings.ShadowsOffStatus:moved?Strings.ShadowsOnWithSunStatus:Strings.ShadowsOnStatus);
    }
    [RelayCommand]
    private void ToggleGround()
    {
        var viewport=_applicationSettings.Viewport;
        viewport.ShowGround=!viewport.ShowGround;
        VisualEffectsChanged(viewport.ShowGround?Strings.GroundOnStatus:Strings.GroundOffStatus);
    }
    /// <summary>Chooses where the key light comes from: "Headlight", "SunLeft", "SunRight" or "SunTop".</summary>
    [RelayCommand]
    private void SetLighting(string name)
    {
        if(!Enum.TryParse<CadoryxLighting>(name,out var lighting)||!Enum.IsDefined(lighting))return;
        var viewport=_applicationSettings.Viewport;
        viewport.Lighting=lighting;
        // The light that comes with the eye casts no shadow that can be seen: the shadows go off with it.
        bool dropped=lighting==CadoryxLighting.Headlight&&viewport.ShowShadows;
        if(dropped)viewport.ShowShadows=false;
        string text=Strings.ResourceManager.GetString("Lighting"+lighting,Strings.Culture)??lighting.ToString();
        VisualEffectsChanged(string.Format(dropped?Strings.LightingNoShadowsStatusFormat:Strings.LightingStatusFormat,text));
    }
    private void VisualEffectsChanged(string status)
    {
        _applicationSettingsStore.Save(_applicationSettings);
        RaiseVisualEffects();
        // The views read the application's settings anew.
        OnPropertyChanged(nameof(ApplicationSettings));
        StatusText=status;CommandLine.RecordAction(status);
    }
    // Also when nothing changed: a menu entry clicked while it was already the choice unchecks itself, and reads its state again.
    /// <summary>
    /// What the two toggles at the right of the status bar switch (2026-12-04, "悬停高亮也可以放在MainStatusBarView吧、而不是右键菜单",
    /// "应该弄个可以开关选中后显示移动用的Gizmo吧"): whether the body under the mouse lights up, and whether a selected body or instance
    /// gets the gizmo that moves it. Both are settings of the application, saved at once; every open document follows.
    /// </summary>
    public bool HoverHighlight=>_applicationSettings.Interaction.EnablePreselection;
    public bool ShowMoveGizmo=>_applicationSettings.Interaction.ShowMoveGizmo;
    [RelayCommand]
    private void ToggleHoverHighlight()
    {
        var interaction=_applicationSettings.Interaction;interaction.EnablePreselection=!interaction.EnablePreselection;
        foreach(var doc in Documents)doc.Review.HighlightWhileHover=interaction.EnablePreselection;
        InteractionChanged(interaction.EnablePreselection?Strings.HoverHighlightOnStatus:Strings.HoverHighlightOffStatus);
    }
    [RelayCommand]
    private void ToggleMoveGizmo()
    {
        var interaction=_applicationSettings.Interaction;interaction.ShowMoveGizmo=!interaction.ShowMoveGizmo;
        InteractionChanged(interaction.ShowMoveGizmo?Strings.MoveGizmoOnStatus:Strings.MoveGizmoOffStatus);
    }
    private void InteractionChanged(string status)
    {
        _applicationSettingsStore.Save(_applicationSettings);
        RaiseInteraction();
        // The views read the application's settings anew.
        OnPropertyChanged(nameof(ApplicationSettings));
        StatusText=status;CommandLine.RecordAction(status);
    }
    private void RaiseInteraction(){OnPropertyChanged(nameof(HoverHighlight));OnPropertyChanged(nameof(ShowMoveGizmo));}
    private void RaiseVisualEffects(){OnPropertyChanged(nameof(ShowShadows));OnPropertyChanged(nameof(ShowGround));OnPropertyChanged(nameof(Lighting));OnPropertyChanged(nameof(ShowSelectionBounds));}
    /// <summary>Saves the active 3D view as it is drawn to a picture file the user chooses.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SaveViewImage()
    {
        if(ActiveDocument is not {} doc||files.SaveViewImage(doc.Title) is not {} path)return;
        try
        {
            if(!doc.SaveViewImage(path)){StatusText=Strings.ViewImageUnavailable;return;}
            StatusText=string.Format(Strings.ViewImageSavedFormat,path);CommandLine.RecordAction(StatusText);
        }
        catch(Exception ex){Report(ex);}
    }
    /// <summary>
    /// Starts a markup tool of the active document ("Rectangle", "Circle", "Cloud", "Freehand", "Text"): the left button then draws
    /// red-line marks over the 3D view. The same tool again, or Esc, ends it. The marks are not part of the document.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void MarkupTool(string kind)
    {
        if(ActiveDocument is not {} doc||!Enum.TryParse<ViewMarkupKind>(kind,out var tool)||!Enum.IsDefined(tool))return;
        if(doc.Markup.Tool==tool){doc.Markup.EndTool();StatusText=Strings.Ready;return;}
        if(!doc.Markup.StartTool(tool)){StatusText=Strings.MarkupNoView;return;}
        StatusText=MarkupPrompt(tool);
    }
    /// <summary>Removes the mark made last.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void MarkupUndo(){if(ActiveDocument is {} doc&&!doc.Markup.RemoveLast())StatusText=Strings.MarkupEmpty;}
    /// <summary>Removes every mark of the active document.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void MarkupClear(){if(ActiveDocument is {} doc)StatusText=doc.Markup.Clear()?Strings.MarkupCleared:Strings.MarkupEmpty;}
    /// <summary>Shows the view the marks were made in.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void MarkupSheetView(){if(ActiveDocument is {} doc){if(doc.Markup.Sheet is null)StatusText=Strings.MarkupEmpty;else doc.Markup.ShowSheetView();}}
    /// <summary>Saves the marks and the camera of their view to a file the user chooses.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private async Task MarkupSaveAsync()
    {
        if(ActiveDocument is not {} doc)return;
        if(!doc.Markup.HasMarks){StatusText=Strings.MarkupNothingToSave;return;}
        if(files.SaveMarkup(doc.Title) is not {} path)return;
        try
        {
            var localPath=Path.GetFullPath(path);
            var json=doc.Markup.Save();
            await Task.Run(()=>
            {
                var directory=Path.GetDirectoryName(localPath);
                if(!string.IsNullOrEmpty(directory))Directory.CreateDirectory(directory);
                CadDurableFile.WriteAllText(localPath,json);
            });
            StatusText=string.Format(Strings.MarkupSavedFormat,path);CommandLine.RecordAction(StatusText);
        }
        catch(Exception ex){Report(ex);}
    }
    /// <summary>Loads marks from a file the user chooses, in place of the present ones, and shows their view.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private async Task MarkupLoadAsync()
    {
        if(ActiveDocument is not {} doc||files.OpenMarkup() is not {} path)return;
        try
        {
            var localPath=Path.GetFullPath(path);
            var text=await Task.Run(()=>
            {
                if(new FileInfo(localPath).Length>32L*1024*1024)throw new CadValidationException("MarkupInvalid");
                return System.IO.File.ReadAllText(localPath);
            });
            if(doc.IsDetached||doc.IsClosingRequested||IsShuttingDown||!ReferenceEquals(ActiveDocument,doc))return;
            doc.Markup.Load(text);StatusText=string.Format(Strings.MarkupLoadedFormat,doc.Markup.Count);CommandLine.RecordAction(StatusText);
        }
        // A file that is not one of marks, or a damaged one, is refused in words; the marks shown stay.
        catch(Cadoryx.Db.CadValidationException refused){StatusText=CadMessageText.Of(refused);}
        catch(Exception ex){Report(ex);}
    }
    /// <summary>Copies the active 3D view as it is drawn to the clipboard.</summary>
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void CopyViewImage()
    {
        if(ActiveDocument is not {} doc)return;
        try
        {
            if(!doc.CopyViewImage()){StatusText=Strings.ViewImageUnavailable;return;}
            StatusText=Strings.ViewImageCopied;CommandLine.RecordAction(StatusText);
        }
        catch(Exception ex){Report(ex);}
    }
    [RelayCommand] private async Task StartToolAsync(string kind)
    {
        if(RefuseWhileEditing())return;
        await StartToolCoreAsync(kind);
    }
    /// <summary>2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the forming tool, from the sheet-metal group of the advanced tab.</summary>
    [RelayCommand] private Task SheetMetalFormAsync()=>StartToolAsync(CadDocumentViewModel.SheetMetalFormKind);
    private async Task StartToolCoreAsync(string kind)
    {
        if(ActiveDocument is null)await NewAsync();
        ActiveDocument?.StartTool(kind);
        // The tool's hint and sizes are at the top of the Properties panel (2026-12-04; a panel of their own before): bring it
        // forward when another panel covers it.
        if(ActiveDocument?.ModelingMode==CadModelingMode.Tool)_dockLayoutService.ShowAnchorable(Properties);
        if(ActiveDocument?.IsViewportConstructing==true)CommandLine.RecordAction(string.Format(Strings.TerminalToolActiveFormat,CadDocumentViewModel.ToolName(kind)));
        // A read-only document does not start drawing; say why instead of doing nothing.
        else if(ActiveDocument is {IsReadOnly:true} doc&&CadDocumentViewModel.IsDrawingKind(kind))StatusText=doc.ToolStatus;
    }
    /// <summary>
    /// Union, difference or intersection of the selected bodies from the ribbon (before 2026-12-01 only at the foot of the
    /// modeling panel), or from the 3D view's menu. It is done at once (2026-12-05, user: "布尔运算的、也不需要这个确认吧"; before, its
    /// preview waited in the Properties panel to be confirmed); Undo takes it back.
    /// </summary>
    [RelayCommand] private async Task StartBooleanAsync(string operation)
    {
        if(RefuseWhileEditing()||ActiveDocument is not {} doc)return;
        if(doc.CombineBodiesCommand.CanExecute(operation))await doc.CombineBodiesCommand.ExecuteAsync(operation);
    }
    [RelayCommand] private void SetDisplay(string mode)
    {
        if(Enum.TryParse<CadDisplayMode>(mode,true,out var display)&&Enum.IsDefined(display))ActiveDocument?.SetDisplay(display);
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task OpenDocumentSettingsAsync()
    {
        if(ActiveDocument is {} doc)await RunAsync(()=>documentSettingsHost.ShowAsync(doc));
    }
    [RelayCommand(CanExecute=nameof(CanStartOperation))] private async Task NewSketchAsync()
    {
        if(ActiveDocument is null)await NewAsync();if(ActiveDocument is not {} doc||doc.IsReadOnly)return;
        // P2 (2026-12-09): a planar face selected in the main view first is where the sketch goes, as in other CAD programs.
        if(doc.PreselectedSketchFace is {} face){if(!RefuseWhileEditing())await SketchOnFaceAsync(doc,face);return;}
        var part=doc.SelectedTargetPart??Cadoryx.Db.DefinitionId.New();
        var workPlane=doc.WorkPlaneSettings;
        var link=doc.Session.Snapshot.Datums.WorkPlane;
        var datum=link is {} w?doc.Session.Snapshot.Datums.Planes[w.Datum]:null;
        if(datum is not null)part=datum.PartId;
        var sketch=Cadoryx.Db.Sketches.CadSketch.Create(part,Strings.Sketch+" "+(doc.Session.Snapshot.Sketches.Count+1),
            datum?.Frame??new Cadoryx.Db.RigidTransform3d(workPlane.Origin,workPlane.Rotation));
        await RunEditorAsync(async()=>{await using var editor=new SketchEditorViewModel(doc,kernel,sketchSolver,sketch,true,datum?.Id,sketchDwgReader);await sketchEditor.ShowAsync(editor);});
    }
    /// <summary>Sketch on face: pick a planar face; a datum plane is made on it and the sketch opens there.</summary>
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task SketchOnFaceAsync()
    {
        if(ActiveDocument is not {} doc||doc.IsReadOnly||RefuseWhileEditing())return;
        await SketchOnFaceAsync(doc,doc.PreselectedSketchFace);
    }
    /// <summary>The sketch opens on the face selected in the main view, or on the face picked now; a face that has its plane already uses it.</summary>
    private async Task SketchOnFaceAsync(CadDocumentViewModel doc,ModelSubshape? preselected)
    {
        var before=doc.Session.Snapshot.StateId;Guid? id;
        if(preselected is {} face)
        {
            try{id=await doc.CreateFaceDatumAsync(face.Path,face.Body,face.Index,face.Fingerprint);}
            catch(Exception e){doc.ToolStatus=CadMessageText.Of(e);return;}
        }
        else id=await doc.PickSketchFaceAsync();
        if(id is not {} plane||doc.IsDetached||doc.IsClosingRequested||IsShuttingDown||IsEditorOpen||!ReferenceEquals(ActiveDocument,doc)||
           !doc.Session.Snapshot.Datums.Planes.TryGetValue(plane,out var datum))return;
        var withDatum=doc.Session.Snapshot.StateId;
        var sketch=Cadoryx.Db.Sketches.CadSketch.Create(datum.PartId,Strings.Sketch+" "+(doc.Session.Snapshot.Sketches.Count+1),datum.Frame);
        await RunEditorAsync(async()=>{await using var editor=new SketchEditorViewModel(doc,kernel,sketchSolver,sketch,true,datum.Id,sketchDwgReader);await sketchEditor.ShowAsync(editor);});
        // Cancelling the sketch also takes back the face plane made for it, as if the command never ran (not one that was there before).
        if(!doc.IsDetached&&withDatum!=before&&doc.Session.Snapshot.StateId==withDatum&&doc.Session.CanUndo)await RunAsync(()=>doc.Session.UndoAsync());
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditParametersAsync()
    {
        if(ActiveDocument is not {} doc||parameterEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new ParameterEditorViewModel(doc,kernel);await parameterEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditDatumsAsync()
    {
        if(ActiveDocument is not {} doc||datumEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new DatumEditorViewModel(doc,kernel);await datumEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditRepetitionsAsync()
    {
        if(ActiveDocument is not {} doc||repetitionEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new RepetitionEditorViewModel(doc,kernel);await repetitionEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditAssemblyRepetitionsAsync()
    {
        if(ActiveDocument is not {} doc||assemblyRepetitionEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new AssemblyRepetitionEditorViewModel(doc,kernel,doc.Selection.Occurrence);await assemblyRepetitionEditor.ShowAsync(editor);});
    }
    private async void OnAssemblyRepetitionEditRequested(object? sender,Cadoryx.Db.OccurrencePath source)
    {
        if(sender is not CadDocumentViewModel doc||assemblyRepetitionEditor is null||doc.IsReadOnly||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc))return;
        try{await RunEditorAsync(async()=>{await using var editor=new AssemblyRepetitionEditorViewModel(doc,kernel,source);await assemblyRepetitionEditor.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task LocalFeatureAsync()
    {
        if(ActiveDocument is not {} doc||doc.IsReadOnly||RefuseWhileEditing())return;
        await RunEditorAsync(async()=>{await using var editor=new LocalFeatureViewModel(doc.Session,kernel);await localFeatureHost.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditHolesAsync()
    {
        if(ActiveDocument is not {} doc||holeEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new HoleEditorViewModel(doc,kernel);await holeEditor.ShowAsync(editor);});
    }
    /// <summary>A thread on a cylindrical face of a shaft or a hole (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2).</summary>
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ThreadFeatureAsync()
    {
        if(ActiveDocument is not {} doc||holeEditor is not IThreadFeatureEditorHost threads)return;
        await RunEditorAsync(async()=>{await using var editor=new ThreadFeatureEditorViewModel(doc,kernel);await threads.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task EditExtrusionsAsync()
    {
        if(ActiveDocument is not {} doc||extrusionEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new ExtrusionEditorViewModel(doc,kernel);await extrusionEditor.ShowAsync(editor);});
    }
    private async void OnExtrusionEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||extrusionEditor is null)return;
        try{await RunEditorAsync(async()=>{await using var editor=new ExtrusionEditorViewModel(doc,kernel,id);await extrusionEditor.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task SweepAsync()=>await OpenGuidedAsync(GuidedEditorKind.Sweep);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task LoftAsync()=>await OpenGuidedAsync(GuidedEditorKind.Loft);
    private async Task OpenGuidedAsync(GuidedEditorKind kind)
    {
        if(ActiveDocument is not {} doc||guidedEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new GuidedEditorViewModel(doc,kernel,kind);await guidedEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task SurfaceEditAsync(string? operation)
    {
        if(ActiveDocument is not {} doc||surfaceEditor is null)return;
        var kind=Enum.TryParse<SurfaceEditOperation>(operation,true,out var parsed)?parsed:SurfaceEditOperation.Sew;
        await RunEditorAsync(async()=>{await using var editor=new SurfaceEditorViewModel(doc,kernel,kind);await surfaceEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task SheetMetalAsync()
    {
        if(ActiveDocument is null)await NewAsync();
        if(ActiveDocument is not {} doc||sheetMetalEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new SheetMetalEditorViewModel(doc,kernel);await sheetMetalEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task MechanismAsync()
    {
        if(ActiveDocument is not {} doc||mechanismEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new MechanismEditorViewModel(doc,kernel,_dialogService);await mechanismEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task CamAsync()
    {
        if(ActiveDocument is not {} doc||camEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new CamEditorViewModel(doc,kernel,camEditor.ChooseProgram,_dialogService);await camEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task StaticStudyAsync()
    {
        if(ActiveDocument is not {} doc||staticStudy is not {} host)return;
        await RunEditorAsync(async()=>{await using var study=new StaticStudyViewModel(doc,kernel,host.ChooseResultFile,_dialogService);await host.ShowAsync(study);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task StandardPartsAsync()
    {
        if(ActiveDocument is not {} doc||standardParts is null)return;
        await RunEditorAsync(()=>standardParts.ShowAsync(new StandardPartViewModel(doc)));
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task WeldmentAsync(string? mode)
    {
        if(ActiveDocument is null)await NewAsync();
        if(ActiveDocument is not {} doc||weldmentEditor is null)return;
        var kind=Enum.TryParse<WeldmentMode>(mode,true,out var parsed)?parsed:WeldmentMode.Member;
        await RunEditorAsync(async()=>{await using var editor=new WeldmentEditorViewModel(doc,kernel,kind);await weldmentEditor.ShowAsync(editor);});
    }
    /// <summary>
    /// The exploded views of the assembly (2026-12-14): made, renamed and deleted, and their steps added by moving components, in an editor
    /// beside the 3D view; the slider of the ribbon's Exploded view group plays the chosen one.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ExplodedViewsAsync()
    {
        if(ActiveDocument is not {} doc||explodedViewEditor is null)return;
        await RunEditorAsync(async()=>{using var editor=new ExplodedViewEditorViewModel(doc);await explodedViewEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ConfigurationsAsync()
    {
        if(ActiveDocument is not {} doc||configurationEditor is null)return;
        await RunEditorAsync(()=>configurationEditor.ShowAsync(new ConfigurationEditorViewModel(doc,kernel,storage,title=>files.ChooseFolder(title),_dialogService)));
    }
    private async void OnWeldmentEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||weldmentEditor is null)return;
        try{await RunEditorAsync(async()=>{await using var editor=new WeldmentEditorViewModel(doc,kernel,feature:id);await weldmentEditor.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    private async void OnSheetMetalEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||sheetMetalEditor is null)return;
        try{await RunEditorAsync(async()=>{await using var editor=new SheetMetalEditorViewModel(doc,kernel,id);await sheetMetalEditor.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ShellAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.Shell);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task DraftAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.Draft);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task SolidOffsetAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.SolidOffset);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task PlanarPushPullAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.PlanarPushPull);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task DefeatureAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.Defeature);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task OffsetFacesAsync()=>await OpenFaceFeatureAsync(FaceFeatureKind.OffsetFaces);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ContourFilletAsync()=>await OpenContourAsync(LocalFeatureOperation.Fillet);
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task ContourChamferAsync()=>await OpenContourAsync(LocalFeatureOperation.Chamfer);
    private async Task OpenContourAsync(LocalFeatureOperation operation)
    {
        if(ActiveDocument is not {} doc||contourLocalEditor is null)return;
        // A fillet between face sets or a full round chosen in the one fillet window is made in the face editor, opened when it closes.
        FaceFeatureKind? faceBlend=null;
        await RunEditorAsync(async()=>{await using var editor=new ContourLocalEditorViewModel(doc,kernel,operation);editor.FaceBlendRequested+=(_,kind)=>faceBlend=kind;await contourLocalEditor.ShowAsync(editor);});
        if(faceBlend is {} blend&&!doc.IsDetached&&!doc.IsClosingRequested&&!IsShuttingDown&&!IsEditorOpen&&ReferenceEquals(ActiveDocument,doc))await OpenFaceFeatureAsync(blend);
    }
    private async void OnContourLocalEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||contourLocalEditor is null)return;
        try
        {
            if(!doc.Session.Snapshot.Features.TryGetValue(id,out var feature)||feature.Recipe is not ContourLocalRecipe contour)
                throw new CadValidationException(Strings.UnsupportedFeatureEdit);
            await RunEditorAsync(async()=>{await using var editor=new ContourLocalEditorViewModel(doc,kernel,contour.Operation,id);await contourLocalEditor.ShowAsync(editor);});
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private async Task OpenFaceFeatureAsync(FaceFeatureKind kind)
    {
        if(ActiveDocument is not {} doc||faceFeatureEditor is null)return;
        await RunEditorAsync(async()=>{await using var editor=new FaceFeatureEditorViewModel(doc,kernel,kind);await faceFeatureEditor.ShowAsync(editor);});
    }
    private async void OnFaceFeatureEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||faceFeatureEditor is null)return;
        try
        {
            if(!doc.Session.Snapshot.Features.TryGetValue(id,out var feature))
                throw new CadValidationException(Strings.UnsupportedFeatureEdit);
            var kind=feature.Recipe switch{ShellRecipe=>FaceFeatureKind.Shell,DraftRecipe=>FaceFeatureKind.Draft,SolidOffsetRecipe=>FaceFeatureKind.SolidOffset,PlanarPushPullRecipe=>FaceFeatureKind.PlanarPushPull,DefeatureRecipe=>FaceFeatureKind.Defeature,FaceOffsetRecipe=>FaceFeatureKind.OffsetFaces,
                FaceFilletRecipe=>FaceFeatureKind.FaceFillet,FullRoundFilletRecipe=>FaceFeatureKind.FullRound,_=>throw new CadValidationException(Strings.UnsupportedFeatureEdit)};
            await RunEditorAsync(async()=>{await using var editor=new FaceFeatureEditorViewModel(doc,kernel,kind,id);await faceFeatureEditor.ShowAsync(editor);});
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private async void OnGuidedEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||guidedEditor is null)return;
        try
        {
            if(!doc.Session.Snapshot.Features.TryGetValue(id,out var feature))
                throw new CadValidationException(Strings.UnsupportedFeatureEdit);
            var kind=feature.Recipe is SweepRecipe?GuidedEditorKind.Sweep:GuidedEditorKind.Loft;
            await RunEditorAsync(async()=>{await using var editor=new GuidedEditorViewModel(doc,kernel,kind,id);await guidedEditor.ShowAsync(editor);});
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private async void OnHoleEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||holeEditor is null)return;
        try
        {
            // A thread on a cylinder (2026-12-09) opens in the thread editor, which the hole editor's host shows.
            if(doc.Session.Snapshot.Features.TryGetValue(id,out var thread)&&thread.Recipe is ThreadFeatureRecipe)
            {
                if(holeEditor is IThreadFeatureEditorHost threads)
                    await RunEditorAsync(async()=>{await using var editor=new ThreadFeatureEditorViewModel(doc,kernel,id);await threads.ShowAsync(editor);});
                return;
            }
            await RunEditorAsync(async()=>{await using var editor=new HoleEditorViewModel(doc,kernel,id);await holeEditor.ShowAsync(editor);});
        }
        catch(Exception ex){doc.Report(ex);}
    }
    private async void OnLocalFeatureEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc))return;
        try{await RunEditorAsync(async()=>{await using var editor=new LocalFeatureViewModel(doc.Session,kernel,id);await localFeatureHost.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    private async void OnRepetitionEditRequested(object? sender,FeatureId id)
    {
        if(sender is not CadDocumentViewModel doc||!doc.CanEditFeatureInHistory(id)||doc.IsClosingRequested||!ReferenceEquals(ActiveDocument,doc)||repetitionEditor is null)return;
        try{await RunEditorAsync(async()=>{await using var editor=new RepetitionEditorViewModel(doc,kernel,id);await repetitionEditor.ShowAsync(editor);});}
        catch(Exception ex){doc.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task HistoryQueryAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        await RunEditorAsync(async()=>{await using var editor=new HistoryQueryViewModel(doc.Session,kernel);await historyQueryHost.ShowAsync(editor);});
    }
    /// <summary>
    /// The sketch that Edit sketch opens: the chosen one (clicked in the model tree, or the one just drawn or edited), or the only
    /// sketch of the document, which needs no choosing (2026-12-06: before, "Select a sketch in the model tree first" was the
    /// answer even then). None when there are several and none is chosen.
    /// </summary>
    internal static SketchId? SketchToEdit(SketchId? selected,IEnumerable<SketchId> sketches)
    {
        if(selected is not null)return selected;
        SketchId? only=null;
        foreach(var id in sketches){if(only is not null)return null;only=id;}
        return only;
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task EditSketchAsync()
    {
        // 2026-12-14 audit: refused for a rolled back history too (IsReadOnly), so the check of the cursor below never ran: a sketch
        // above the cursor is edited while it is rolled back (P13), one below it is answered with why.
        if(ActiveDocument is not {} doc||doc.IsExtensionReadOnly||RefuseWhileEditing())return;
        var sketches=doc.Session.Snapshot.Sketches;
        if(SketchToEdit(doc.SelectedSketchId,sketches.Keys) is not {} id||!sketches.TryGetValue(id,out var sketch)){StatusText=Strings.PickSketch;return;}
        if(doc.Session.FeatureCursor is {} cursor&&!EditSketchBeforeCursor.CanEdit(doc.Session.Snapshot,cursor,id)){StatusText=Strings.HistoryEditRequiresEnd;return;}
        await RunEditorAsync(async()=>{await using var editor=new SketchEditorViewModel(doc,kernel,sketchSolver,sketch,false,dwgReader:sketchDwgReader);await sketchEditor.ShowAsync(editor);});
    }
    [RelayCommand(CanExecute=nameof(CanEditDocument))] private async Task RepairStaleFeaturesAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        await RunAsync(()=>doc.Session.ExecuteAsync(new RepairStaleTopologyCommand(sketchSolver)));
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private async Task DeleteSketchAsync()
    {
        if(ActiveDocument is not {} doc||doc.SelectedSketchId is not {} id){StatusText=Strings.PickSketch;return;}
        await RunAsync(()=>doc.Session.ExecuteAsync(new Cadoryx.Commands.Sketches.RemoveSketchCommand(id)));
    }
    [RelayCommand(CanExecute=nameof(CanUseDocument))] private void StartSketchFeature(string kind){if(!RefuseWhileEditing())ActiveDocument?.StartSketchFeature(kind);}
    partial void OnActiveDocumentChanged(CadDocumentViewModel? value)
    {
        workspaceAuthoring?.NotifyChanged();
        foreach(var doc in Documents)
        {
            if(!ReferenceEquals(doc,value)){doc.IsActive=false;doc.InvalidatePreview();}
        }
        if(value is not null){value.IsActive=true;if(!ReferenceEquals(_dockLayoutService.ActiveDockable,value))_dockLayoutService.ActiveDockable=value;}
        ModelTree.RepairStale=RepairStaleFeaturesCommand;
        ModelTree.Bind(value);Properties.Bind(value);Review.Bind(value);Bom.Bind(value);CommandLine.Bind(value);AiAssistant.Bind(value);
        RefreshCommandState();
        FollowInputHints(value);FollowPrompts();ShowWaitingPrompt();
    }
    /// <summary>
    /// What the mouse and the keys do in the active document's 3D view now, for the status bar (2026-12-04, as Blender's status
    /// bar): the current mode's click, then the navigation of the chosen navigation style.
    /// </summary>
    public IReadOnlyList<InputHint> InputHints {get;private set;}=[];
    private CadDocumentViewModel? hintedDocument;
    private void FollowInputHints(CadDocumentViewModel? document)
    {
        if(!ReferenceEquals(hintedDocument,document))
        {
            if(hintedDocument is {} old)
            {
                old.PropertyChanged-=OnHintedDocumentChanged;old.Review.PropertyChanged-=OnHintedDocumentChanged;old.Selection.Changed-=OnHintedDocumentEvent;
                old.ModelPickRequested-=OnHintedPick;old.SketchFacePickRequested-=OnHintedPick;old.DrawingDatumPickRequested-=OnHintedPick;old.Markup.Changed-=OnHintedDocumentEvent;
            }
            hintedDocument=document;
            if(document is not null)
            {
                document.PropertyChanged+=OnHintedDocumentChanged;document.Review.PropertyChanged+=OnHintedDocumentChanged;document.Selection.Changed+=OnHintedDocumentEvent;
                document.ModelPickRequested+=OnHintedPick;document.SketchFacePickRequested+=OnHintedPick;document.DrawingDatumPickRequested+=OnHintedPick;document.Markup.Changed+=OnHintedDocumentEvent;
            }
        }
        RefreshInputHints();
    }
    private bool retranslating;
    private void OnHintedDocumentChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        // What the tool at work says (its hint, "preview ready", why values cannot be previewed) is told in the status bar: the form in
        // the Properties panel no longer has a line for it (2026-12-05).
        // Not the idle "select a tool", and not a status that was only put into another language.
        if(e.PropertyName==nameof(CadDocumentViewModel.ToolStatus)&&!retranslating&&sender is CadDocumentViewModel {ToolStatus:{Length:>0} told} telling&&ReferenceEquals(telling,ActiveDocument)&&told!=Strings.ToolStatusHint)StatusText=told;
        if(e.PropertyName is nameof(CadDocumentViewModel.ToolStatus) or nameof(CadDocumentViewModel.ToolPrompt) or nameof(CadDocumentViewModel.IsTurntable) or nameof(DocumentReviewViewModel.ViewportMeasurementMode))FollowPrompts();
        if(e.PropertyName is null or nameof(CadDocumentViewModel.IsZoomWindowPending) or nameof(CadDocumentViewModel.SelectionShape) or nameof(CadDocumentViewModel.IsWalking) or nameof(CadDocumentViewModel.HasPreview) or nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.ToolKind)
           or nameof(CadDocumentViewModel.IsKeyedTransform)
           or nameof(DocumentReviewViewModel.IsViewportMeasurement) or nameof(DocumentReviewViewModel.IsViewportSection)){RefreshInputHints();FollowPrompts();}
    }
    private void OnHintedDocumentEvent(object? sender,EventArgs e){RefreshInputHints();FollowPrompts();}
    private void OnHintedPick(object? sender,Cadoryx.Db.History.TopologyKind? kind)=>RefreshInputHints();
    private void RefreshInputHints()
    {
        var hints=ViewportInputHints.For(hintedDocument is {IsDetached:false}?hintedDocument:null,_applicationSettings.Interaction.NavigationStyle);
        if(hints.SequenceEqual(InputHints))return;
        InputHints=hints;OnPropertyChanged(nameof(InputHints));
    }
    private bool CanStartOperation()=>!IsBusy&&!IsShuttingDown;
    private bool CanOpenFile()=>CanStartOperation()&&!IsOpening;
    partial void OnIsOpeningChanged(bool value){OpenFileCommand.NotifyCanExecuteChanged();OpenRecentCommand.NotifyCanExecuteChanged();}
    private bool CanUseDocument()=>CanStartOperation()&&ActiveDocument is {IsClosingRequested:false};
    private bool CanEditDocument()=>CanUseDocument()&&ActiveDocument is {IsReadOnly:false};
    private bool CanUndo()=>CanUseDocument()&&ActiveDocument!.Session.CanUndo;
    private bool CanRedo()=>CanUseDocument()&&ActiveDocument!.Session.CanRedo;
    partial void OnIsBusyChanged(bool value)=>RefreshCommandState();
    private void OnDocumentStatus(object? sender,EventArgs e)=>RefreshCommandState();
    private void RefreshCommandState()
    {
        NewCommand.NotifyCanExecuteChanged();OpenFileCommand.NotifyCanExecuteChanged();OpenRecentCommand.NotifyCanExecuteChanged();SaveCommand.NotifyCanExecuteChanged();
        SaveAsCommand.NotifyCanExecuteChanged();ExportCommand.NotifyCanExecuteChanged();DeliveryCommand.NotifyCanExecuteChanged();OpenTechnicalDrawingCommand.NotifyCanExecuteChanged();UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();FitViewCommand.NotifyCanExecuteChanged();SetViewCommand.NotifyCanExecuteChanged();
        ZoomViewCommand.NotifyCanExecuteChanged();ZoomWindowCommand.NotifyCanExecuteChanged();TogglePerspectiveCommand.NotifyCanExecuteChanged();SaveViewImageCommand.NotifyCanExecuteChanged();ExportViewPdfCommand.NotifyCanExecuteChanged();PrintViewCommand.NotifyCanExecuteChanged();SelectWithShapeCommand.NotifyCanExecuteChanged();WalkViewCommand.NotifyCanExecuteChanged();CopyViewImageCommand.NotifyCanExecuteChanged();
        MarkupToolCommand.NotifyCanExecuteChanged();MarkupUndoCommand.NotifyCanExecuteChanged();MarkupClearCommand.NotifyCanExecuteChanged();MarkupSheetViewCommand.NotifyCanExecuteChanged();MarkupSaveCommand.NotifyCanExecuteChanged();MarkupLoadCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();InvertSelectionCommand.NotifyCanExecuteChanged();CopyBodiesCommand.NotifyCanExecuteChanged();PasteBodiesCommand.NotifyCanExecuteChanged();DuplicateBodiesCommand.NotifyCanExecuteChanged();
        ToggleTurntableCommand.NotifyCanExecuteChanged();SelectionBackCommand.NotifyCanExecuteChanged();SelectionForwardCommand.NotifyCanExecuteChanged();
        AlignViewCommand.NotifyCanExecuteChanged();RollViewCommand.NotifyCanExecuteChanged();OppositeViewCommand.NotifyCanExecuteChanged();StoreViewCommand.NotifyCanExecuteChanged();RecallViewCommand.NotifyCanExecuteChanged();
        OpenDocumentSettingsCommand.NotifyCanExecuteChanged();
        SolidOffsetCommand.NotifyCanExecuteChanged();PlanarPushPullCommand.NotifyCanExecuteChanged();DefeatureCommand.NotifyCanExecuteChanged();OffsetFacesCommand.NotifyCanExecuteChanged();ContourFilletCommand.NotifyCanExecuteChanged();ContourChamferCommand.NotifyCanExecuteChanged();
        OpenRecoveryCommand.NotifyCanExecuteChanged();OpenVaultCommand.NotifyCanExecuteChanged();
        ManageResourcesCommand.NotifyCanExecuteChanged();
        NewSketchCommand.NotifyCanExecuteChanged();SketchOnFaceCommand.NotifyCanExecuteChanged();EditSketchCommand.NotifyCanExecuteChanged();DeleteSketchCommand.NotifyCanExecuteChanged();StartSketchFeatureCommand.NotifyCanExecuteChanged();LocalFeatureCommand.NotifyCanExecuteChanged();HistoryQueryCommand.NotifyCanExecuteChanged();EditParametersCommand.NotifyCanExecuteChanged();EditDatumsCommand.NotifyCanExecuteChanged();EditRepetitionsCommand.NotifyCanExecuteChanged();EditAssemblyRepetitionsCommand.NotifyCanExecuteChanged();EditHolesCommand.NotifyCanExecuteChanged();EditExtrusionsCommand.NotifyCanExecuteChanged();SweepCommand.NotifyCanExecuteChanged();LoftCommand.NotifyCanExecuteChanged();SurfaceEditCommand.NotifyCanExecuteChanged();SheetMetalCommand.NotifyCanExecuteChanged();WeldmentCommand.NotifyCanExecuteChanged();ConfigurationsCommand.NotifyCanExecuteChanged();ExplodedViewsCommand.NotifyCanExecuteChanged();MechanismCommand.NotifyCanExecuteChanged();StaticStudyCommand.NotifyCanExecuteChanged();CamCommand.NotifyCanExecuteChanged();StandardPartsCommand.NotifyCanExecuteChanged();ShellCommand.NotifyCanExecuteChanged();DraftCommand.NotifyCanExecuteChanged();BodyEditCommand.NotifyCanExecuteChanged();
        ThreadFeatureCommand.NotifyCanExecuteChanged();
        RepairStaleFeaturesCommand.NotifyCanExecuteChanged();
        OpenDocumentPropertiesCommand.NotifyCanExecuteChanged();
    }
    private CadDocumentViewModel Attach(CadDocumentSession session)
    {
        session.AutoRematchTopology=true;
        var previousActive=ActiveDocument;
        var doc=new CadDocumentViewModel(session,kernel,log,storage,files,documentFiles);
        doc.Review.HighlightWhileHover=_applicationSettings.Interaction.EnablePreselection;
        // What its first view will show; the view reports again once it exists.
        doc.ReportPerspective(_applicationSettings.Viewport.Projection==CadoryxProjection.Perspective);
        doc.IsLockedByEditor=IsEditorOpen;doc.EditRefused+=OnEditRefused;
        doc.Activated+=OnDocumentActivated;doc.CloseRequested+=OnDocumentCloseRequested;doc.LocalFeatureEditRequested+=OnLocalFeatureEditRequested;doc.RepetitionEditRequested+=OnRepetitionEditRequested;doc.AssemblyRepetitionEditRequested+=OnAssemblyRepetitionEditRequested;doc.HoleEditRequested+=OnHoleEditRequested;doc.ExtrusionEditRequested+=OnExtrusionEditRequested;doc.GuidedEditRequested+=OnGuidedEditRequested;doc.FaceFeatureEditRequested+=OnFaceFeatureEditRequested;doc.SheetMetalEditRequested+=OnSheetMetalEditRequested;doc.WeldmentEditRequested+=OnWeldmentEditRequested;doc.ContourLocalEditRequested+=OnContourLocalEditRequested;
        session.StatusChanged+=OnDocumentStatus;
        try{Documents.Add(doc);_dockLayoutService.OpenDocument(doc);ActiveDocument=doc;doc.IsActive=true;}
        catch
        {
            // A failed dock attachment must not leave a view model observing a discarded recovery candidate.
            try{doc.PermitClose();_dockLayoutService.CloseDocument(doc);}
            finally
            {
                doc.Detach();doc.Activated-=OnDocumentActivated;doc.CloseRequested-=OnDocumentCloseRequested;doc.LocalFeatureEditRequested-=OnLocalFeatureEditRequested;doc.RepetitionEditRequested-=OnRepetitionEditRequested;doc.AssemblyRepetitionEditRequested-=OnAssemblyRepetitionEditRequested;doc.HoleEditRequested-=OnHoleEditRequested;doc.ExtrusionEditRequested-=OnExtrusionEditRequested;doc.GuidedEditRequested-=OnGuidedEditRequested;doc.FaceFeatureEditRequested-=OnFaceFeatureEditRequested;doc.SheetMetalEditRequested-=OnSheetMetalEditRequested;doc.WeldmentEditRequested-=OnWeldmentEditRequested;doc.ContourLocalEditRequested-=OnContourLocalEditRequested;
                session.StatusChanged-=OnDocumentStatus;doc.EditRefused-=OnEditRefused;Documents.Remove(doc);
                if(ReferenceEquals(ActiveDocument,doc))ActiveDocument=previousActive is null||Documents.Contains(previousActive)&&!previousActive.IsDetached?
                    previousActive:Documents.LastOrDefault();
            }
            throw;
        }
        return doc;
    }
    // Manual new/open own the freshly attached session until the dock accepts it.
    // Workspace tools and recovery already have their own candidate ownership guards.
    private async Task<CadDocumentViewModel> AttachOwnedAsync(CadDocumentSession candidate)
    {
        try{return Attach(candidate);}
        catch{await workspace.CloseAsync(candidate);throw;}
    }
    private void OnDocumentActivated(object? sender,EventArgs e)
    {
        // A refused switch puts the dock back on the document the editor works on.
        if(!ActivateDocument((CadDocumentViewModel)sender!)&&ActiveDocument is {} kept)_dockLayoutService.ActiveDockable=kept;
    }
    private async void OnDocumentCloseRequested(object? sender,EventArgs e)
    {
        if(sender is not CadDocumentViewModel doc||IsShuttingDown||IsBusy||RefuseWhileEditing()||!closingDocuments.Add(doc))return;
        doc.IsClosingRequested=true;
        RefreshCommandState();
        try{if(await CanCloseAsync(doc))await CloseDocumentAsync(doc);}catch(Exception ex){Report(ex);}finally{doc.IsClosingRequested=false;closingDocuments.Remove(doc);RefreshCommandState();}
    }
    /// <summary>
    /// Asks about saving, then stops what is in progress. Commands already running end first, so what they keep is in the question and
    /// in the save; a sketch drawn in the view, a tool or a preview waiting for Enter stays until the close is decided, so Cancel keeps it
    /// (audit of 2026-12-14: they were stopped before the question).
    /// </summary>
    private async Task<bool> CanCloseAsync(CadDocumentViewModel doc)
    {
        await doc.FinishRunningCommandsAsync();
        bool discarded=false;
        if(doc.Session.IsDirty)
        {
            switch(await files.ConfirmSaveAsync(doc.DisplayName))
            {
                case SaveDecision.Discard:discarded=true;break;
                case SaveDecision.Save:if(!await SaveDocumentAsync(doc,false))return false;break;
                default:return false;
            }
        }
        await doc.StopToolsAsync();
        // A change kept while the tools stopped was in no answer: the document stays open rather than lose it.
        return discarded||!doc.Session.IsDirty;
    }
    private async Task CloseDocumentAsync(CadDocumentViewModel doc)
    {
        doc.PermitClose();_dockLayoutService.CloseDocument(doc);doc.Detach();
        doc.Activated-=OnDocumentActivated;doc.CloseRequested-=OnDocumentCloseRequested;doc.LocalFeatureEditRequested-=OnLocalFeatureEditRequested;doc.RepetitionEditRequested-=OnRepetitionEditRequested;doc.AssemblyRepetitionEditRequested-=OnAssemblyRepetitionEditRequested;doc.HoleEditRequested-=OnHoleEditRequested;doc.ExtrusionEditRequested-=OnExtrusionEditRequested;doc.GuidedEditRequested-=OnGuidedEditRequested;doc.FaceFeatureEditRequested-=OnFaceFeatureEditRequested;doc.SheetMetalEditRequested-=OnSheetMetalEditRequested;doc.WeldmentEditRequested-=OnWeldmentEditRequested;doc.ContourLocalEditRequested-=OnContourLocalEditRequested;
        doc.Session.StatusChanged-=OnDocumentStatus;doc.EditRefused-=OnEditRefused;
        await workspace.CloseAsync(doc.Session);Documents.Remove(doc);
        if(ReferenceEquals(ActiveDocument,doc))ActiveDocument=Documents.LastOrDefault();
        if(ActiveDocument is {} next)next.IsActive=true;
    }
    /// <summary>
    /// Closes every document, asking about the unsaved ones. With <paramref name="askAboutUnkeptWork"/> (the window's own close) it
    /// also asks when a result was not kept yet: a preview that waits for Enter, or a sketch being drawn in the view. They are in no
    /// document, so the list of unsaved documents does not name them (2026-12-06: since the window stopped asking "Are you sure you
    /// want to exit?", they were lost without a word).
    /// </summary>
    public async Task<bool> CloseAllAsync(bool askAboutUnkeptWork=false)
    {
        if(IsBusy||IsShuttingDown||closingDocuments.Count>0)return false;
        // An open editor is closed first, as if its own Close was pressed: it may ask about its changes, and Cancel keeps everything open.
        if(!await CloseEditorAsync())return false;
        if(askAboutUnkeptWork&&Documents.Any(doc=>doc.HasPreview||doc.IsViewportSketching)&&
           !await _dialogService.ConfirmAsync(Strings.ExitDropsUnkeptWork,Strings.ExitAnyway))return false;
        if(IsBusy||IsShuttingDown||IsEditorOpen||closingDocuments.Count>0)return false;
        IsShuttingDown=true;OnPropertyChanged(nameof(IsStartPageVisible));
        foreach(var doc in Documents)doc.IsClosingRequested=true;
        RefreshCommandState();
        try
        {
            openingCancellation?.Cancel();
            if(openingTask is {} pendingOpen)await pendingOpen;
            var documents=Documents.ToArray();
            foreach(var doc in documents)doc.IsClosingRequested=true;
            // Commands already running end before the question; what is in progress stops only once every answer is in (CanCloseAsync).
            foreach(var doc in documents)await doc.FinishRunningCommandsAsync();
            var modified=documents.Where(doc=>doc.Session.IsDirty).ToArray();
            var discarded=new HashSet<CadDocumentViewModel>();
            if(modified.Length>0)
            {
                var decisions=await files.ConfirmSaveDocumentsAsync(modified.Select(doc=>
                    new UnsavedDocument(doc.DisplayName,doc.Session.FilePath)).ToArray());
                if(decisions is null||decisions.Count!=modified.Length||
                    decisions.Any(value=>value is not (SaveDecision.Save or SaveDecision.Discard)))return false;
                // Finish every requested save before closing anything. A cancelled Save As or
                // failed save leaves all documents open, including those marked for discard.
                for(int i=0;i<modified.Length;i++)
                    if(decisions[i]==SaveDecision.Save&&!await SaveDocumentAsync(modified[i],false))return false;
                for(int i=0;i<modified.Length;i++)
                    if(decisions[i]==SaveDecision.Save&&modified[i].Session.IsDirty)return false;
                for(int i=0;i<modified.Length;i++)
                    if(decisions[i]==SaveDecision.Discard)discarded.Add(modified[i]);
            }
            foreach(var doc in documents)await doc.StopToolsAsync();
            // A change kept while the tools stopped was in no answer: everything stays open rather than lose it.
            if(documents.Any(doc=>doc.Session.IsDirty&&!discarded.Contains(doc)))return false;
            // Nothing is unsaved: the window closes without a question (2026-12-06; before, "Are you sure you want to exit?" was
            // asked every time; what is not kept yet is asked about above).
            foreach(var doc in documents)await CloseDocumentAsync(doc);
            return true;
        }
        catch(Exception ex){Report(ex);return false;}
        finally{IsShuttingDown=false;foreach(var doc in Documents)doc.IsClosingRequested=false;RefreshCommandState();OnPropertyChanged(nameof(IsStartPageVisible));}
    }
    private async Task RunAsync(Func<Task> action)
    {
        if(RefuseWhileEditing()||IsShuttingDown||IsBusy)return;IsBusy=true;
        try{await action();}catch(OperationCanceledException){StatusText=Strings.CanceledStatus;}catch(Exception ex){Report(ex);}finally{IsBusy=false;}
    }
    /// <summary>
    /// Whether an editor window is open beside the main window. It is modeless, so the viewport stays live for turning, zooming, panning, the
    /// standard views, display modes, section and measure review and selection; everything that would change the document is refused meanwhile.
    /// </summary>
    [ObservableProperty] private bool isEditorOpen;
    private Task? editorTask;
    partial void OnIsEditorOpenChanged(bool value)
    {
        foreach(var doc in Documents)doc.IsLockedByEditor=value;
        RefreshCommandState();
    }
    /// <summary>
    /// Opens one editor window and waits until it closes. Only one is open at a time; the document it edits stays active and unchanged by
    /// anything else until then.
    /// </summary>
    private async Task RunEditorAsync(Func<Task> show)
    {
        if(RefuseWhileEditing()||IsShuttingDown||IsBusy)return;
        var task=ShowEditorAsync(show);editorTask=task;
        await task;
    }
    private async Task ShowEditorAsync(Func<Task> show)
    {
        IsEditorOpen=true;
        try{await show();}catch(OperationCanceledException){StatusText=Strings.CanceledStatus;}catch(Exception ex){Report(ex);}
        // "An editor window is open" goes with the window.
        finally{IsEditorOpen=false;if(StatusText==Strings.EditorOpenBlocked)StatusText=Strings.Ready;}
    }
    /// <summary>True, after saying so in the status bar and bringing the editor to the front, while an editor window is open.</summary>
    public bool RefuseWhileEditing()
    {
        if(!IsEditorOpen)return false;
        StatusText=Strings.EditorOpenBlocked;editorWindows?.Focus();
        return true;
    }
    private void OnEditRefused(object? sender,EventArgs e)=>RefuseWhileEditing();
    /// <summary>Closes the open editor through its own close (and its questions) and waits until it is gone; false when it stays open.</summary>
    private async Task<bool> CloseEditorAsync()
    {
        if(!IsEditorOpen)return true;
        if(editorWindows is null||!await editorWindows.CloseAsync())return false;
        if(editorTask is {} pending)await pending;
        return !IsEditorOpen;
    }
    /// <summary>Makes <paramref name="doc"/> the active document, unless an editor holds the active one; false when refused.</summary>
    public bool ActivateDocument(CadDocumentViewModel doc)
    {
        if(ReferenceEquals(ActiveDocument,doc))return true;
        if(RefuseWhileEditing())return false;
        ActiveDocument=doc;return true;
    }
    public void Report(Exception ex){var text=CadMessageText.Of(ex);StatusText=text;log.Add(text,CadMessageLevel.Error,"Workspace");}
    public void ReportRecoveryFailure(Exception ex)
    {log.Add(string.Format(Strings.RecoveryWriteFailed,CadMessageText.Of(ex)),CadMessageLevel.Warning,"Recovery");}
    [RelayCommand(CanExecute=nameof(CanStartOperation))]
    private async Task OpenRecoveryAsync(){if(!RefuseWhileEditing())await recoveryDialog.ShowAsync();}
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private async Task ManageResourcesAsync()
    {
        if(ActiveDocument is not {} doc||RefuseWhileEditing())return;
        using var model=new DocumentResourcesViewModel(doc,materialTextureImports);await resourcesDialog.ShowAsync(model);
    }
    public async Task CheckForRecoveryAsync()
    {
        try
        {
            var scan=await recoveryStore.ScanAsync();
            foreach(var diagnostic in scan.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Warning,diagnostic.Code);
            if(scan.Entries.Count>0)await recoveryDialog.ShowAsync();
        }
        catch(Exception ex){ReportRecoveryFailure(ex);}
    }
    public async Task<bool> RestoreRecoveryAsync(RecoveryKey key)
    {
        if(RefuseWhileEditing()||!CanStartOperation())return false;IsBusy=true;
        CadDocumentSession? candidate=null;bool attached=false;
        try
        {
            using var source=await recoveryStore.OpenAsync(key,assets);
            candidate=workspace.AttachRecovered(source.Document.Snapshot,source.Entry.OriginalPath);
            // Establish a durable checkpoint in this process before retiring the old source.
            await recovery.CheckpointAsync(candidate);
            Attach(candidate);attached=true;
            foreach(var diagnostic in source.Document.Diagnostics)log.Add(diagnostic.Message,CadMessageLevel.Warning,diagnostic.Code);
            try{await source.RetireAsync();}catch(Exception ex){ReportRecoveryFailure(ex);}
            StatusText=Strings.RecoveryOpened;return true;
        }
        catch(Exception ex)
        {
            if(candidate is not null&&!attached)await workspace.CloseAsync(candidate);
            Report(ex);return false;
        }
        finally{IsBusy=false;}
    }

    [RelayCommand]
    private void ToggleLeftPanel() => _sideToggleManager.Toggle(ToolboxSide.Left);

    [RelayCommand]
    private void ToggleRightPanel() => _sideToggleManager.Toggle(ToolboxSide.Right);

    [RelayCommand]
    private void ToggleBottomPanel() => _sideToggleManager.Toggle(ToolboxSide.Bottom);

    [RelayCommand]
    private void OpenApplicationSettings(string? page)
    {
        _dialogService.ShowApplicationSettingsDialog(
            _applicationSettings.Clone(),
            ApplyApplicationSettings,
            page);
    }

    private void ApplyApplicationSettings(CadoryxApplicationSettings settings)
    {
        bool preselection = _applicationSettings.Interaction.EnablePreselection;
        _applicationSettings.CopyFrom(settings);
        ApplySettingsToServices(_applicationSettings);
        UpdateMcpService();
        CurrentCultureLCID = _applicationSettings.General.CultureLcid;
        RefreshLanguage();
        // Hover highlighting is the default of every view; a change applies to the open documents too.
        if (preselection != _applicationSettings.Interaction.EnablePreselection)
            foreach (var doc in Documents) doc.Review.HighlightWhileHover = _applicationSettings.Interaction.EnablePreselection;
        IsDarkTheme = _applicationSettings.General.IsDarkTheme;
        OnPropertyChanged(nameof(ApplicationSettings));
        RaiseVisualEffects();RaiseStartPage();RaiseInteraction();
        // The navigation style may have changed: the status bar's hints say what the buttons do.
        RefreshInputHints();
        StatusText = Strings.ApplicationSettingsApplied;
    }

    private void ApplySettingsToServices(CadoryxApplicationSettings settings)
    {
        notifications.SetAnchor(settings.General.NotificationAnchor);
        _themeSettingService.ApplyTheme(
            settings.General.IsDarkTheme,
            settings.General.PrimaryColor,
            settings.General.SecondaryColor);
        _cultureSettingService.ChangeCulture(settings.General.CultureLcid);
    }



}
