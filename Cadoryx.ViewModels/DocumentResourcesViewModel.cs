using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface IDocumentResourcesDialogService { Task ShowAsync(DocumentResourcesViewModel model); }

/// <summary>Applies explicit, undoable edits to the document that opened the window.</summary>
public partial class DocumentResourcesViewModel : ObservableObject, IDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IMaterialTextureImportService? textureImports;
    private readonly CancellationTokenSource lifetime=new();
    private bool disposed;
    public MaterialAppearanceEditorViewModel MaterialAppearance {get;}=new();
    public string DocumentName => document.Session.Snapshot.Name;
    public ObservableCollection<PartDefinition> Parts {get;}=[];
    public ObservableCollection<CadLayer> Layers {get;}=[];
    public ObservableCollection<CadMaterial> Materials {get;}=[];
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RenamePartCommand),nameof(UsePartCommand))] private PartDefinition? selectedPart;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(ApplyLayerCommand),nameof(DeleteLayerCommand))] private CadLayer? selectedLayer;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(ApplyMaterialCommand),nameof(DeleteMaterialCommand))] private CadMaterial? selectedMaterial;
    /// <summary>The selected part's name, for Rename.</summary>
    [ObservableProperty] private string partName="";
    /// <summary>
    /// The name of a part to add, a box of its own (2026-12-01: Add and Rename shared one box, so a part selected before Add was added
    /// again under its own name). Left empty, the new part is named "Part n".
    /// </summary>
    [ObservableProperty] private string newPartName="";
    [ObservableProperty] private string layerName="";
    [ObservableProperty] private uint layerArgb=0xFF86ACC5;
    [ObservableProperty] private bool layerVisible=true;
    [ObservableProperty] private bool layerLocked;
    [ObservableProperty] private string materialName="";
    [ObservableProperty] private double densityKgPerM3=7850;
    [ObservableProperty] private double? youngsModulus,poissonRatio,yieldStrength,tensileStrength,thermalExpansion,thermalConductivity,specificHeat;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(FillFromLibraryCommand))] private MaterialLibrary.Entry? selectedLibraryEntry;
    public IReadOnlyList<MaterialLibrary.Entry> Library=>MaterialLibrary.Entries;
    [ObservableProperty] private string status="";
    [ObservableProperty] private bool isBusy;
    public bool CanEdit=>!disposed&&!IsBusy&&!document.IsDetached&&!document.IsReadOnly&&!document.IsClosingRequested&&!document.Session.IsClosing;
    public int LayerReferences=>SelectedLayer is {} layer?ResourceCommands.LayerReferences(document.Session.Snapshot,layer.Id):0;
    public int MaterialReferences=>SelectedMaterial is {} material?ResourceCommands.MaterialReferences(document.Session.Snapshot,material.Id):0;
    private bool HasSelectedPart=>SelectedPart is not null;
    private bool HasSelectedLayer=>SelectedLayer is not null;
    private bool HasSelectedMaterial=>SelectedMaterial is not null;
    private bool HasLibraryEntry=>SelectedLibraryEntry is not null;
    public DocumentResourcesViewModel(CadDocumentViewModel document,IMaterialTextureImportService? textureImports=null)
    {
        this.document=document;this.textureImports=textureImports;document.SceneChanged+=OnScene;document.PropertyChanged+=OnDocumentProperty;Refresh();
    }
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    private void OnDocumentProperty(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(e.PropertyName is nameof(CadDocumentViewModel.IsClosingRequested) or nameof(CadDocumentViewModel.IsReadOnly))OnPropertyChanged(nameof(CanEdit));}
    partial void OnIsBusyChanged(bool value)=>OnPropertyChanged(nameof(CanEdit));
    partial void OnSelectedPartChanged(PartDefinition? value){PartName=value?.Name??"";}
    partial void OnSelectedLayerChanged(CadLayer? value)
    {LayerName=value?.Name??"";LayerArgb=value?.Argb??0xFF86ACC5;LayerVisible=value?.IsVisible??true;LayerLocked=value?.IsLocked??false;OnPropertyChanged(nameof(LayerReferences));}
    partial void OnSelectedMaterialChanged(CadMaterial? value)
    {MaterialName=value?.Name??"";DensityKgPerM3=value is null?7850:value.DensityKgPerMm3*1e9;MaterialAppearance.Load(value?.Appearance);LoadEngineering(value?.Engineering);OnPropertyChanged(nameof(MaterialReferences));}
    private void LoadEngineering(MaterialEngineering? value)
    {
        YoungsModulus=value?.YoungsModulusMPa;PoissonRatio=value?.PoissonRatio;YieldStrength=value?.YieldStrengthMPa;TensileStrength=value?.TensileStrengthMPa;
        // Expansion is shown per million.
        ThermalExpansion=value?.ThermalExpansionPerK*1e6;ThermalConductivity=value?.ThermalConductivity;SpecificHeat=value?.SpecificHeat;
    }
    private MaterialEngineering? BuildEngineering()
    {
        var value=new MaterialEngineering{YoungsModulusMPa=YoungsModulus,PoissonRatio=PoissonRatio,YieldStrengthMPa=YieldStrength,TensileStrengthMPa=TensileStrength,
            ThermalExpansionPerK=ThermalExpansion/1e6,ThermalConductivity=ThermalConductivity,SpecificHeat=SpecificHeat};
        return value.IsEmpty?null:value;
    }
    /// <summary>Fills the fields with the typical values of the chosen library material; nothing is stored until it is added or applied.</summary>
    [RelayCommand(CanExecute=nameof(HasLibraryEntry))] private void FillFromLibrary()
    {
        if(SelectedLibraryEntry is not {} entry)return;
        MaterialName=entry.Name;DensityKgPerM3=entry.DensityKgPerM3;LoadEngineering(entry.Engineering);
        Status=Strings.ResourceManager.GetString("MaterialLibraryTypical",Strings.Culture)??"Typical values; check them against the certificate of the actual material.";
    }
    private void Refresh()
    {
        var part=SelectedPart?.Id;var layer=SelectedLayer?.Id;var material=SelectedMaterial?.Id;
        var snapshot=document.Session.Snapshot;
        Parts.Clear();foreach(var value in snapshot.Definitions.Values.OfType<PartDefinition>().OrderBy(p=>p.Name).ThenBy(p=>p.Id.Value))Parts.Add(value);
        Layers.Clear();foreach(var value in snapshot.Layers.Values.OrderBy(l=>l.Name))Layers.Add(value);
        Materials.Clear();foreach(var value in snapshot.Materials.Values.OrderBy(m=>m.Name))Materials.Add(value);
        SelectedPart=Parts.FirstOrDefault(p=>p.Id==part)??Parts.FirstOrDefault();
        SelectedLayer=Layers.FirstOrDefault(l=>l.Id==layer)??Layers.FirstOrDefault();
        SelectedMaterial=Materials.FirstOrDefault(m=>m.Id==material)??Materials.FirstOrDefault();
        OnPropertyChanged(nameof(DocumentName));OnPropertyChanged(nameof(LayerReferences));OnPropertyChanged(nameof(MaterialReferences));
    }
    private async Task<bool> RunAsync(ICadDocumentCommand command)
    {
        if(!CanEdit)return false;IsBusy=true;
        try{await document.Session.ExecuteAsync(command);Status=Strings.ResourceEditApplied;return true;}
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);return false;}
        finally{IsBusy=false;}
    }
    [RelayCommand] private async Task AddPartAsync()
    {
        var name=NewPartName.Trim();
        if(name.Length==0){int n=Parts.Count+1;while(Parts.Any(p=>p.Name==Strings.Part+" "+n))n++;name=Strings.Part+" "+n;}
        var id=DefinitionId.New();if(await RunAsync(ResourceCommands.AddPart(id,name)))
        {SelectedPart=Parts.First(p=>p.Id==id);document.SelectedTargetPart=id;NewPartName="";}
    }
    [RelayCommand(CanExecute=nameof(HasSelectedPart))] private async Task RenamePartAsync()
    {if(SelectedPart is {} part)await RunAsync(ResourceCommands.RenamePart(part.Id,PartName.Trim()));}
    [RelayCommand(CanExecute=nameof(HasSelectedPart))] private void UsePart(){if(SelectedPart is {} part)document.SelectedTargetPart=part.Id;}
    [RelayCommand] private async Task AddLayerAsync()
    {
        var value=new CadLayer(LayerId.New(),LayerName.Trim(),LayerArgb,LayerVisible,LayerLocked);
        if(await RunAsync(ResourceCommands.AddLayer(value)))SelectedLayer=Layers.First(l=>l.Id==value.Id);
    }
    [RelayCommand(CanExecute=nameof(HasSelectedLayer))] private async Task ApplyLayerAsync()
    {if(SelectedLayer is {} layer)await RunAsync(ResourceCommands.UpdateLayer(new(layer.Id,LayerName.Trim(),LayerArgb,LayerVisible,LayerLocked)));}
    [RelayCommand(CanExecute=nameof(HasSelectedLayer))] private async Task DeleteLayerAsync()
    {if(SelectedLayer is {} layer)await RunAsync(ResourceCommands.DeleteLayer(layer.Id));}
    [RelayCommand] private async Task AddMaterialAsync()
    {
        try
        {
            var value=new CadMaterial(MaterialId.New(),MaterialName.Trim(),DensityKgPerM3/1e9,MaterialAppearance.Build()){Engineering=BuildEngineering()};
            var command=value.Appearance is not null&&MaterialAppearance.PendingTexture is {} texture?
                (ICadDocumentCommand)new SetMaterialTextureCommand(value,texture.Width,texture.Height,texture.CopyPixels(),add:true):ResourceCommands.AddMaterial(value);
            if(await RunAsync(command))SelectedMaterial=Materials.First(m=>m.Id==value.Id);
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }
    [RelayCommand(CanExecute=nameof(HasSelectedMaterial))] private async Task ApplyMaterialAsync()
    {
        if(SelectedMaterial is not {} material)return;
        try
        {
            var value=new CadMaterial(material.Id,MaterialName.Trim(),DensityKgPerM3/1e9,MaterialAppearance.Build()){Engineering=BuildEngineering()};
            var command=value.Appearance is not null&&MaterialAppearance.PendingTexture is {} texture?
                (ICadDocumentCommand)new SetMaterialTextureCommand(value,texture.Width,texture.Height,texture.CopyPixels()):ResourceCommands.UpdateMaterial(value);
            await RunAsync(command);
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }
    [RelayCommand] private async Task ImportMaterialTextureAsync()
    {
        if(!CanEdit||textureImports is null)return;
        var state=document.Session.Snapshot.StateId;var material=SelectedMaterial?.Id;IsBusy=true;
        try
        {
            var texture=await textureImports.ImportAsync(lifetime.Token);
            if(texture is null)return;
            if(disposed||document.IsDetached||document.IsClosingRequested||document.Session.IsClosing)return;
            if(document.IsReadOnly||document.Session.Snapshot.StateId!=state||SelectedMaterial?.Id!=material)
                throw new CadValidationException(Strings.MaterialTextureEditExpired);
            MaterialAppearance.Import(texture);
        }
        catch(OperationCanceledException) when(disposed||document.IsClosingRequested||document.Session.IsClosing){}
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
        finally{IsBusy=false;}
    }
    [RelayCommand] private void ClearMaterialTexture(){if(CanEdit)MaterialAppearance.ClearTexture();}
    [RelayCommand(CanExecute=nameof(HasSelectedMaterial))] private async Task DeleteMaterialAsync()
    {if(SelectedMaterial is {} material)await RunAsync(ResourceCommands.DeleteMaterial(material.Id));}
    public void Dispose(){if(disposed)return;disposed=true;lifetime.Cancel();lifetime.Dispose();document.SceneChanged-=OnScene;document.PropertyChanged-=OnDocumentProperty;OnPropertyChanged(nameof(CanEdit));}
}
