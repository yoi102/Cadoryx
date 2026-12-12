using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.ViewModels;

public sealed record DeliveryRequest(string Path,DeliveryOptions Options);
public interface IDeliveryHost
{
    Task<DeliveryRequest?> ShowAsync(DocumentSnapshot snapshot);
}
public partial class DeliveryViewModel:ObservableObject
{
    private readonly DocumentSnapshot snapshot;
    [ObservableProperty] private bool visibleOnly=true;
    [ObservableProperty] private bool includeStep=true;
    [ObservableProperty] private bool includeIges;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(UsesMesh))] private bool includeStl;
    [ObservableProperty] private bool includeDrawingPdf;
    [ObservableProperty] private bool includeDrawingDxf;
    public bool HasDrawings=>snapshot.DrawingSheets.Count>0;
    [ObservableProperty] private double linearDeflectionMm=.1;
    /// <summary>30°, as the export dialog starts with (it was 0.5 rad, shown as 28.65°).</summary>
    [ObservableProperty] private double angularDeflectionDegrees=30;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(UsesMesh))] private int outputIndex;
    /// <summary>The mesh accuracy is used: STL is in the package, or the exchange measurement meshes its STL.</summary>
    public bool UsesMesh=>IncludeStl||OutputIndex==3;
    public BillOfMaterials Bom {get;private set;}
    public string Summary=>string.Format(Strings.DeliverySummary,Bom.Parts.Length,Bom.Parts.Sum(p=>p.Quantity));
    public DeliveryViewModel(DocumentSnapshot snapshot){this.snapshot=snapshot;Bom=BillOfMaterials.Create(snapshot);}
    partial void OnVisibleOnlyChanged(bool value)
    {Bom=BillOfMaterials.Create(snapshot,value);OnPropertyChanged(nameof(Bom));OnPropertyChanged(nameof(Summary));}
    public DeliveryOptions GetOptions()
    {
        var options=new DeliveryOptions((DeliveryOutput)OutputIndex,VisibleOnly,IncludeStep,IncludeIges,IncludeStl,
            LinearDeflectionMm,AngularDeflectionDegrees*Math.PI/180,IncludeDrawingPdf&&HasDrawings,IncludeDrawingDxf&&HasDrawings);options.Validate();return options;
    }
}
