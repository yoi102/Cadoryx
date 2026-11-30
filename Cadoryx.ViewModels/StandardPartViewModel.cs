using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface IStandardPartHost {Task ShowAsync(StandardPartViewModel library);}

/// <summary>Standard-part library: ISO bolts, nuts and washers, spur gears and racks inserted as new part instances.</summary>
public partial class StandardPartViewModel(CadDocumentViewModel document):ObservableObject
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public IReadOnlyList<ExtrusionChoice<StandardPartKind>> Kinds {get;}=
    [
        new(StandardPartKind.HexBolt,L("StandardHexBolt","Hex bolt (ISO 4017)")),new(StandardPartKind.HexNut,L("StandardHexNut","Hex nut (ISO 4032)")),
        new(StandardPartKind.Washer,L("StandardWasher","Plain washer (ISO 7089)")),new(StandardPartKind.SpurGear,L("StandardSpurGear","Spur gear")),
        new(StandardPartKind.Rack,L("StandardRack","Gear rack"))
    ];
    public IReadOnlyList<string> Sizes {get;}=StandardParts.Fasteners.Select(f=>f.Name).ToArray();
    [ObservableProperty][NotifyPropertyChangedFor(nameof(IsFastener),nameof(IsGear),nameof(IsBolt),nameof(IsSpurGear),nameof(Description))]
    private StandardPartKind kind;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(Description))] private string size="M8";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(Description))] private double length=30,module=2,width=10,bore=10;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(Description))] private int teeth=20;
    [ObservableProperty] private double positionX,positionY,positionZ;
    [ObservableProperty] private string status=L("StandardHint","Choose a part and its size; it is inserted as a new part instance.");
    [ObservableProperty] private bool isWorking;
    public event EventHandler? CloseRequested;
    public bool IsFastener=>Kind is StandardPartKind.HexBolt or StandardPartKind.HexNut or StandardPartKind.Washer;
    public bool IsBolt=>Kind==StandardPartKind.HexBolt;
    public bool IsGear=>!IsFastener;
    public bool IsSpurGear=>Kind==StandardPartKind.SpurGear;
    public StandardPartSpec Spec=>new(Kind,Size,Length,Module,Teeth,Width,IsSpurGear?Bore:0);
    public string Description
    {
        get
        {
            try
            {
                StandardParts.Validate(Spec);
                return IsGear?string.Format(System.Globalization.CultureInfo.CurrentCulture,L("StandardGearInfo","Pitch diameter {0:0.###} mm, tip {1:0.###} mm, pitch {2:0.###} mm"),
                    Module*Teeth,Module*Teeth+2*Module,Math.PI*Module):Spec.DisplayName;
            }
            catch(Exception e){return CadMessageText.Of(e);}
        }
    }
    [RelayCommand] private async Task InsertAsync()
    {
        if(IsWorking||document.IsReadOnly)return;IsWorking=true;
        try
        {
            await document.Session.ExecuteAsync(new InsertStandardPartCommand(Spec,RigidTransform3d.Translate(PositionX,PositionY,PositionZ)));
            document.RevealResult();Status=string.Format(L("StandardInserted","Inserted {0}."),Spec.DisplayName);
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
}
