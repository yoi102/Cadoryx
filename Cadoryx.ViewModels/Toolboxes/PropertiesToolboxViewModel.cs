using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AvalonDock.Core;
using Cadoryx.Db;
using Cadoryx.Commands;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.Db.Assemblies;
namespace Cadoryx.ViewModels.Toolboxes;
public partial class PropertiesToolboxViewModel:CadToolboxViewModelBase
{
    private CadDocumentViewModel? document;
    private SelectionTarget? target;
    [ObservableProperty] private string selectionSummary=Strings.NoSelection;
    [ObservableProperty] private string objectName="";
    [ObservableProperty] private uint argb=0xFF86ACC5;
    [ObservableProperty] private bool isBodyVisible;
    [ObservableProperty] private bool byLayer;
    [ObservableProperty] private bool hasSelection;
    /// <summary>
    /// The document whose tool the panel shows the values of (2026-12-04): what was the "Modeling parameters" panel is the top
    /// of this one while a body is being made or a feature is being edited, and at no other time.
    /// </summary>
    public CadDocumentViewModel? Document=>document;
    /// <summary>A body is being made with a tool, or a feature's values are being edited: the panel shows the tool's values.</summary>
    public bool IsModeling=>document?.ModelingMode==CadModelingMode.Tool;
    /// <summary>
    /// Something is selected, a body or an instance of an assembly, and no tool has the panel: its properties are shown. With
    /// nothing selected and no tool the panel is empty (2026-12-04, "没选择且不是绘制时候属性的View里面的内容也不应该显示吧").
    /// </summary>
    public bool ShowsSelection=>document is not null&&document.ModelingMode==CadModelingMode.None&&!document.IsInsertingComponent&&!document.IsDatumToolActive&&!document.IsSheetMetalConversionActive&&!document.IsSketchedBendActive&&!document.IsEdgeFlangeToolActive&&(HasSelection||document.Selection.Occurrence is not null);
    /// <summary>Insert component is running (2026-12-09, A1): the panel shows what to insert, as a tool shows its values.</summary>
    public bool IsInsertingComponent=>document?.IsInsertingComponent==true;
    /// <summary>What Insert component inserts; null without a document.</summary>
    public ComponentInsertionViewModel? ComponentInsertion=>document?.ComponentInsertion;
    /// <summary>Plane, Axis and Point (2026-12-09): their references and values while they run; null without a document.</summary>
    public DatumToolViewModel? DatumTool=>document?.DatumTool;
    /// <summary>Convert to Sheet Metal (2026-12-10): its picks and values while it runs, or a conversion's values opened from the model tree; null without a document.</summary>
    public SheetMetalConversionToolViewModel? SheetMetalConversionTool=>document?.SheetMetalConversionTool;
    /// <summary>Sketched bend (2026-12-10): its values while it runs; null without a document.</summary>
    public SketchedBendToolViewModel? SketchedBend=>document?.SketchedBend;
    /// <summary>Edge flange (2026-12-10): its edges and values while it runs; null without a document.</summary>
    public SheetMetalEdgeFlangeToolViewModel? EdgeFlangeTool=>document?.EdgeFlangeTool;
    private void RaiseShown(){OnPropertyChanged(nameof(IsModeling));OnPropertyChanged(nameof(ShowsSelection));OnPropertyChanged(nameof(IsInsertingComponent));}
    private void OnDocumentChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(e.PropertyName is null or nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsInsertingComponent) or nameof(CadDocumentViewModel.IsDatumToolActive) or nameof(CadDocumentViewModel.IsSheetMetalConversionActive) or nameof(CadDocumentViewModel.IsSketchedBendActive) or nameof(CadDocumentViewModel.IsEdgeFlangeToolActive))RaiseShown();}
    /// <summary>More than one body is measured, so the note on what the sums and the centre distance leave out applies.</summary>
    [ObservableProperty] private bool measuresSeveral;
    /// <summary>
    /// Several bodies are selected: colour, visibility, material and layer go to all of them, and the name and the feature,
    /// which belong to one body, are not offered. Until 2026-12-03 the panel said "2 selected" and changed only the first.
    /// </summary>
    [ObservableProperty] private bool editsSeveral;
    // The values the fields were loaded with, so that an edit to several bodies changes only the field the user changed.
    private (string Name,uint Argb,bool ByLayer,bool Visible,MaterialId? Material,LayerId Layer)? loaded;
    private BodyId[] selectedBodies=[];
    [ObservableProperty] private MaterialId? selectedMaterial;
    [ObservableProperty] private LayerId? selectedLayer;
    public InstancePlacementViewModel? Instance=>document?.Placement;
    public AssemblyConstraintsViewModel? AssemblyRelations=>document?.AssemblyConstraints;
    /// <summary>The selected mate's flip, distance or angle, at the top of the panel while the mate is selected (2026-12-09, A2).</summary>
    public AssemblyMateOptionsViewModel? MateOptions=>document?.AssemblyConstraints.Options;
    public ObservableCollection<CadMaterial> Materials {get;}=[];
    /// <summary>
    /// What the material list offers (2026-12-06, user: "做材料库"): the document's materials, then the library's that the document
    /// does not have yet. A library material that is chosen is added to the document and given to the selected bodies at once, as
    /// one undo step. Before, a new document had no material to choose: the resources dialog had to be opened, the material taken
    /// from the library there, added and the dialog closed, eight steps in all.
    /// </summary>
    public ObservableCollection<MaterialChoice> MaterialChoices {get;}=[];
    [ObservableProperty] private MaterialChoice? selectedMaterialChoice;
    partial void OnSelectedMaterialChoiceChanged(MaterialChoice? value)
    {
        if(refreshing||value is null)return;
        if(value.Id is {} id){SelectedMaterial=id;return;}
        if(value.Library is {} entry)PendingApply=AddLibraryMaterialAsync(entry);
    }
    private async Task AddLibraryMaterialAsync(MaterialLibrary.Entry entry)
    {
        if(document is not {} doc||selectedBodies.Length==0||target is not {} selection)return;
        // The bodies selected when the material was chosen (review of 2026-12-06: read after waiting for an edit in progress, they
        // could be those of a selection made meanwhile).
        var bodies=selectedBodies;
        await applyGate.WaitAsync();
        try
        {
            if(!ReferenceEquals(document,doc)||!Equals(target,selection))return;
            await doc.Session.ExecuteAsync(ResourceCommands.AddLibraryMaterial(entry,bodies));
            // The values are a catalogue's: said where it is seen, as the resources dialog says it.
            doc.ToolStatus=string.Format(Strings.MaterialFromLibraryGivenFormat,entry.Name,bodies.Length)+" "+(Strings.ResourceManager.GetString("MaterialLibraryTypical",Strings.Culture)??"");
        }
        catch(Exception ex){doc.Report(ex);}
        finally{applyGate.Release();}
        // The document's new material is chosen in the list now (the scene's change refreshes the panel; a refused one shows the old value).
        if(ReferenceEquals(document,doc))Refresh(this,EventArgs.Empty);
    }
    public ObservableCollection<CadLayer> Layers {get;}=[];
    public ObservableCollection<PropertyRowViewModel> Properties {get;}=[];
    public ObservableCollection<PropertyRowViewModel> Measurements {get;}=[];
    public void RefreshLanguage(){Retitle(Strings.Properties);document?.AssemblyConstraints.RefreshLanguage();document?.ComponentInsertion.RefreshLanguage();document?.DatumTool.RefreshLanguage();document?.SheetMetalConversionTool.RefreshLanguage();document?.SketchedBend.RefreshLanguage();document?.EdgeFlangeTool.RefreshLanguage();Refresh(this,EventArgs.Empty);}
    public PropertiesToolboxViewModel(IToolboxIconProvider iconProvider):base("toolbox.properties",Strings.Properties,DockZone.LeftBottom,"",true)
    {
        ArgumentNullException.ThrowIfNull(iconProvider);
        Icon=iconProvider.Properties;
    }
    public void Bind(CadDocumentViewModel? value)
    {
        if(document is not null){document.Selection.Changed-=Refresh;document.SceneChanged-=Refresh;document.PropertyChanged-=OnDocumentChanged;}
        document=value;
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(Instance));
        OnPropertyChanged(nameof(AssemblyRelations));
        OnPropertyChanged(nameof(MateOptions));
        OnPropertyChanged(nameof(ComponentInsertion));
        OnPropertyChanged(nameof(DatumTool));
        OnPropertyChanged(nameof(SheetMetalConversionTool));
        OnPropertyChanged(nameof(SketchedBend));
        OnPropertyChanged(nameof(EdgeFlangeTool));
        if(document is not null){document.Selection.Changed+=Refresh;document.SceneChanged+=Refresh;document.PropertyChanged+=OnDocumentChanged;}
        Refresh(this,EventArgs.Empty);
    }
    // Edits apply as they are made. Colour picks are coalesced so dragging in the picker is one undo step.
    private static readonly TimeSpan ColorSettleDelay=TimeSpan.FromMilliseconds(300);
    private bool refreshing;
    private int editGeneration;
    private readonly SemaphoreSlim applyGate=new(1,1);
    /// <summary>The latest automatic apply; awaiting it waits until the panel's edits have reached the document.</summary>
    public Task PendingApply {get;private set;}=Task.CompletedTask;
    partial void OnObjectNameChanged(string value)=>QueueApply(TimeSpan.Zero);
    partial void OnIsBodyVisibleChanged(bool value)=>QueueApply(TimeSpan.Zero);
    partial void OnByLayerChanged(bool value)=>QueueApply(TimeSpan.Zero);
    partial void OnSelectedMaterialChanged(MaterialId? value)
    {
        // "No material" and a material chosen in code show in the list too.
        if(SelectedMaterialChoice?.Id!=value)SelectedMaterialChoice=MaterialChoices.FirstOrDefault(c=>c.Id is {} id&&id==value);
        QueueApply(TimeSpan.Zero);
    }
    partial void OnSelectedLayerChanged(LayerId? value)
    {
        // A body always has a layer: a list that lost its choice is not an edit. The Avalonia panel's layer list, made again for a new
        // language, set none for a moment before its layer, and that was applied and refused ("Select a valid layer.", 2026-12-08). The
        // body's layer comes back, with nothing applied or reported.
        if(value is null)
        {
            if(!refreshing&&HasSelection&&target is {} selection&&document?.Session.Snapshot.Bodies.TryGetValue(selection.BodyId,out var body)==true)
                SelectedLayer=body.LayerId;
            return;
        }
        QueueApply(TimeSpan.Zero);
    }
    partial void OnArgbChanged(uint value)=>QueueApply(ColorSettleDelay);
    private void QueueApply(TimeSpan delay)
    {
        if(refreshing||!HasSelection||target is not {} selection)return;
        int generation=++editGeneration;
        PendingApply=Run();
        async Task Run()
        {
            if(delay>TimeSpan.Zero)
            {
                await Task.Delay(delay);
                // A later edit applies every current value itself; a changed selection drops the stale edit.
                if(generation!=editGeneration||!Equals(target,selection))return;
            }
            await ApplyAsync();
        }
    }
    private void Refresh(object? sender,EventArgs e)
    {
        refreshing=true;
        try{RefreshCore();}
        finally{refreshing=false;RaiseShown();}
    }
    private void RefreshCore()
    {
        target=document?.Selection.Items.FirstOrDefault();Properties.Clear();Measurements.Clear();Materials.Clear();MaterialChoices.Clear();Layers.Clear();MeasuresSeveral=false;
        selectedBodies=document?.Selection.Items.Select(i=>i.BodyId).Distinct().ToArray()??[];EditsSeveral=selectedBodies.Length>1;loaded=null;
        HasSelection=target is not null&&document is not null;
        if(!HasSelection)
        {
            SelectionSummary=document?.Selection.Occurrence is {} path?OccurrencePlacement.Resolve(document.Session.Snapshot,path).Slot.Name:Strings.NoSelection;return;
        }
        var snapshot=document!.Session.Snapshot;var body=snapshot.Bodies[target!.BodyId];
        RefreshMeasurements(snapshot);
        SelectionSummary=string.Format(Strings.SelectionSummaryFormat,document.Selection.Items.Length,BodyKindText(body.Geometry.Kind));
        ObjectName=body.Name;Argb=body.Appearance.Argb;ByLayer=body.Appearance.ByLayer;IsBodyVisible=body.IsVisible;
        foreach(var m in snapshot.Materials.Values)Materials.Add(m);
        MaterialChoices.Clear();
        foreach(var m in snapshot.Materials.Values.OrderBy(m=>m.Name))MaterialChoices.Add(new(m.Name,m.Id,null));
        var named=snapshot.Materials.Values.Select(m=>m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in MaterialLibrary.Entries.Where(e=>!named.Contains(e.Name)))
            MaterialChoices.Add(new(string.Format(Strings.MaterialFromLibraryFormat,entry.Name),null,entry));
        SelectedMaterial=body.MaterialId;SelectedMaterialChoice=MaterialChoices.FirstOrDefault(c=>c.Id is {} id&&id==body.MaterialId);
        foreach(var l in snapshot.Layers.Values)Layers.Add(l);SelectedLayer=body.LayerId;
        loaded=(body.Name,body.Appearance.Argb,body.Appearance.ByLayer,body.IsVisible,body.MaterialId,body.LayerId);
        // 2026-12-02: only what the fields above and the measurements do not already show. The volume, bounds and layer were
        // repeated (the bounds as raw "Vector3d { X = … }"), and the instance path was a chain of ids no one can read.
        Properties.Add(new(Strings.Part,snapshot.Definitions[body.PartId].Name));
        if(body.MaterialId is {} material)Properties.Add(new(Strings.MassKg,(body.Geometry.VolumeMm3*snapshot.Materials[material].DensityKgPerMm3).ToString("G6")));
        _=AddMassPropertiesAsync(target,body,snapshot,++massRefresh);
    }
    private int massRefresh;
    // Centre of mass and inertia come from the kernel; they are added when ready unless the selection changed meanwhile.
    private async Task AddMassPropertiesAsync(SelectionTarget selected,CadBody body,DocumentSnapshot snapshot,int refresh)
    {
        if(document is not {} doc||body.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound))return;
        try
        {
            // Only the latest refresh adds its rows: an earlier one for the same body (before a material change, say) is dropped.
            if(await doc.MeasureMassAsync(body) is not {} mass||!Equals(target,selected)||refresh!=massRefresh)return;
            var factor=DocumentSettings.MillimetersPerUnit(snapshot.Settings.DisplayUnit);string decimals="F"+snapshot.Settings.DecimalPlaces;
            var unit=snapshot.Settings.DisplayUnit switch{LengthUnit.Centimeter=>"cm",LengthUnit.Meter=>"m",LengthUnit.Inch=>"in",_=>"mm"};
            string R(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
            var c=mass.CenterOfMass;
            Properties.Add(new(R("CenterOfMass","Centre of mass (part)"),$"({(c.X/factor).ToString(decimals)}, {(c.Y/factor).ToString(decimals)}, {(c.Z/factor).ToString(decimals)}) {unit}"));
            if(body.MaterialId is {} material&&snapshot.Materials.TryGetValue(material,out var m))
            {
                double k=m.DensityKgPerMm3;
                Properties.Add(new(R("PrincipalMomentsLabel","Inertia about centre (kg·mm²)"),
                    // The products of inertia Pxy = ∫xy dm are shown as such: the tensor stores them negated.
                    $"Ixx {(mass.Ixx*k):G6}, Iyy {(mass.Iyy*k):G6}, Izz {(mass.Izz*k):G6}; Pxy {(-mass.Ixy*k):G6}, Pxz {(-mass.Ixz*k):G6}, Pyz {(-mass.Iyz*k):G6}"));
            }
            else Properties.Add(new(R("PrincipalMomentsLabel","Inertia about centre (kg·mm²)"),R("InertiaNeedsMaterial","Assign a material to compute the inertia.")));
        }
        catch(Exception ex) when(ex is CadValidationException or InvalidOperationException){}
    }
    private void RefreshMeasurements(DocumentSnapshot snapshot)
    {
        try
        {
            if(SelectionMeasurement.Measure(snapshot,document!.Selection.Items) is not {} m)return;
            var settings=snapshot.Settings;var factor=DocumentSettings.MillimetersPerUnit(settings.DisplayUnit);
            var unit=settings.DisplayUnit switch{LengthUnit.Centimeter=>"cm",LengthUnit.Meter=>"m",LengthUnit.Inch=>"in",_=>"mm"};
            // A value that rounds to zero is shown as 0, not -0.000.
        string Number(double value){var text=value.ToString("F"+settings.DecimalPlaces);return text.StartsWith('-')&&double.Parse(text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.CurrentCulture)==0?text[1..]:text;}
            string Point(Vector3d p)=>$"({Number(p.X/factor)}, {Number(p.Y/factor)}, {Number(p.Z/factor)}) {unit}";
            string R(string key)=>Strings.ResourceManager.GetString(key,Strings.Culture)!;
            // One body: its count says nothing (2026-12-02, panel tidy-up).
            MeasuresSeveral=m.BodyInstances>1;
            if(MeasuresSeveral)Measurements.Add(new(R("MeasuredInstances"),m.BodyInstances.ToString()));
            Measurements.Add(new(R("WorldEnvelopeMin"),Point(m.WorldEnvelope.Min)));
            Measurements.Add(new(R("WorldEnvelopeMax"),Point(m.WorldEnvelope.Max)));
            Measurements.Add(new(R("WorldEnvelopeSize"),Point(m.WorldEnvelope.Max-m.WorldEnvelope.Min)));
            Measurements.Add(new(R("SelectionVolumeSum"),$"{Number(m.VolumeSumMm3/(factor*factor*factor))} {unit}³ ({m.VolumetricInstances}/{m.BodyInstances})"));
            Measurements.Add(new(R("SelectionMassSum"),m.MassSumKg is {} mass?Number(mass)+" kg":R("MeasurementMassUnavailable")));
            if(m.EnvelopeCenterDistanceMm is {} distance)
                Measurements.Add(new(R("EnvelopeCenterDistance"),Number(distance/factor)+" "+unit));
        }
        catch(CadValidationException ex){Measurements.Add(new(Strings.ResourceManager.GetString("SelectionMeasurements",Strings.Culture)!,CadMessageText.Of(ex)));}
    }
    [RelayCommand] private async Task ApplyAsync()
    {
        if(document is not {} doc||target is not {} selection)return;
        if(doc.IsClosingRequested)return;
        await applyGate.WaitAsync();
        try
        {
            if(!ReferenceEquals(document,doc)||!Equals(target,selection))return;
            string name=ObjectName;uint color=Argb;bool visible=IsBodyVisible,byLayer=ByLayer;var material=SelectedMaterial;var layer=SelectedLayer;
            try
            {
                if(!doc.Session.Snapshot.Bodies.TryGetValue(selection.BodyId,out var body))return;
                if(layer is null)throw new CadValidationException(Strings.SelectLayer);
                if(EditsSeveral&&loaded is {} before)
                {
                    // Only what the user changed goes to every selected body; each keeps its own other values and its name.
                    uint? newColor=color!=before.Argb?color:null;bool? newByLayer=byLayer!=before.ByLayer?byLayer:null;
                    bool? newVisible=visible!=before.Visible?visible:null;LayerId? newLayer=layer!=before.Layer?layer:null;
                    bool newMaterial=material!=before.Material;
                    if(newColor is null&&newByLayer is null&&newVisible is null&&newLayer is null&&!newMaterial)return;
                    await doc.Session.ExecuteAsync(DocumentEdits.SetBodiesProperties(selectedBodies,newColor,newByLayer,newVisible,newLayer,newMaterial,material));
                    return;
                }
                var previous=body.Appearance;
                bool sameAppearance=previous.Argb==color&&previous.ByLayer==byLayer;
                // Nothing changed (for example the values were just loaded): no command, no empty undo step.
                if(sameAppearance&&body.Name==name&&body.IsVisible==visible&&body.LayerId==layer.Value&&body.MaterialId==material)return;
                var appearance=sameAppearance?previous:new CadAppearance(color,byLayer);
                await doc.Session.ExecuteAsync(DocumentEdits.SetBodyProperties(selection.BodyId,name,appearance,visible,layer.Value,material));
            }
            catch(Exception ex)
            {
                doc.Report(ex);
                // Show the document's values again instead of leaving the rejected edit in the panel.
                if(ReferenceEquals(document,doc))Refresh(this,EventArgs.Empty);
            }
        }
        finally{applyGate.Release();}
    }
    [RelayCommand] private void ClearMaterial()=>SelectedMaterial=null;
    [RelayCommand] private void EditFeature()
    {if(document is {} doc&&target is {} t&&doc.Session.Snapshot.Bodies[t.BodyId].Producer is {} id)doc.EditFeature(id);}
    private static string BodyKindText(BodyKind kind)=>kind switch
    {
        BodyKind.Solid=>Strings.Solid,
        BodyKind.Sheet=>Strings.Sheet,
        BodyKind.Wire=>Strings.Wire,
        BodyKind.Compound=>Strings.Compound,
        BodyKind.Mesh=>Strings.Mesh,
        BodyKind.Empty=>Strings.Empty,
        _=>Strings.Empty
    };
}
public sealed record PropertyRowViewModel(string Name,string Value);
/// <summary>A row of the material list: a material of the document (<see cref="Id"/>), or one of the library that the document does not have yet (<see cref="Library"/>).</summary>
public sealed record MaterialChoice(string Label,MaterialId? Id,MaterialLibrary.Entry? Library)
{
    public override string ToString()=>Label;
}
