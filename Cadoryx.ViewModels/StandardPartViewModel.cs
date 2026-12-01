using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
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
    [ObservableProperty] private double rotationX,rotationY,rotationZ;
    /// <summary>The exact rotation last taken from a picked face; the degrees shown are rounded, the rotation is not.</summary>
    private (Quaterniond Rotation,(double,double,double) Shown)? pickedRotation;
    /// <summary>Cancelled when the window closes: a pick still being looked up ends with it.</summary>
    private readonly CancellationTokenSource closing=new();
    /// <summary>
    /// Where the part goes, in the document's coordinates: its origin (the underside of a bolt head, the base of a nut, washer or gear) at
    /// the position, its Z axis (out of the face it stands on) turned by the rotation.
    /// </summary>
    public RigidTransform3d Placement=>new(new(PositionX,PositionY,PositionZ),
        pickedRotation is {} picked&&picked.Shown==(RotationX,RotationY,RotationZ)?picked.Rotation:Quaterniond.FromEulerDegrees(RotationX,RotationY,RotationZ));
    [ObservableProperty] private string status=L("StandardHint","Choose a part and its size; it is inserted as a new part instance.");
    [ObservableProperty] private bool isWorking,isPicking;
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
            await document.Session.ExecuteAsync(new InsertStandardPartCommand(Spec,Placement));
            document.RevealResult();Status=string.Format(L("StandardInserted","Inserted {0}."),Spec.DisplayName);
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    /// <summary>
    /// Takes the placement from a point clicked on a face of the model in the main view: the part stands there, and on a planar face its Z
    /// axis is the face's outward normal, so a bolt's shank goes into the face and a nut, washer or gear sits on it. On a curved face only
    /// the position is taken.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions=true)] private async Task PickPositionAsync()
    {
        var hint=L("StandardPickHint","Click a face of the model in the main view to place the part there; Esc in the main view cancels.");
        IsPicking=true;Status=hint;ModelPick? pick;
        try{pick=await document.PickModelAsync(TopologyKind.Face,hint);}
        finally{IsPicking=false;}
        if(pick?.WorldPoint is not {} point){if(Status==hint)Status=L("StandardHint","Choose a part and its size; it is inserted as a new part instance.");return;}
        PositionX=PickedFrames.Clicked(point.X);PositionY=PickedFrames.Clicked(point.Y);PositionZ=PickedFrames.Clicked(point.Z);
        try
        {
            if(await NormalAsync(pick) is {} normal)
            {
                var rotation=PickedFrames.At(point,normal).Rotation;var e=rotation.ToEulerDegrees();
                RotationX=PickedFrames.Shown(e.X);RotationY=PickedFrames.Shown(e.Y);RotationZ=PickedFrames.Shown(e.Z);pickedRotation=(rotation,(RotationX,RotationY,RotationZ));
                Status=L("StandardPickedOnPlane","The part stands on the clicked face, its axis along the face's normal; Insert places it there.");
            }
            else Status=L("StandardPicked","The position is the clicked point; Insert places the part there.");
        }
        catch(OperationCanceledException){}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
    }
    /// <summary>The outward normal of a picked planar face in the document's coordinates; null for any other face.</summary>
    private async Task<Vector3d?> NormalAsync(ModelPick pick)
    {
        PickedGeometry geometry;
        try{geometry=await document.ResolveModelPickAsync(pick,closing.Token);}
        catch(CadValidationException){return null;}
        if(geometry.Kind!=PickedGeometryKind.Plane)return null;
        var instance=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(pick.Path)).WorldTransform;
        return instance.Rotation.Rotate(geometry.Direction.Normalized());
    }
    /// <summary>Ends a pick still waiting in the main view (the window is closing).</summary>
    public void EndPick(){if(IsPicking)document.CancelModelPick();closing.Cancel();}
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
}
