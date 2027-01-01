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
    /// <summary>
    /// The hole a bolt, a nut or a washer goes in (2026-12-09, A5), with the placement it was given there: Insert puts the part in the hole
    /// and mates it, unless the placement has been typed over since.
    /// </summary>
    private (StandardPartHole Hole,(double,double,double,double,double,double) Shown)? onHole;
    private (double,double,double,double,double,double) Fields=>(PositionX,PositionY,PositionZ,RotationX,RotationY,RotationZ);
    [RelayCommand] private async Task InsertAsync()
    {
        if(IsWorking||document.IsReadOnly)return;IsWorking=true;
        try
        {
            var target=IsFastener&&onHole is {} picked&&picked.Shown==Fields?picked.Hole:null;
            // The two mates are named as a mate made with Mate is.
            int count=document.Session.Snapshot.AssemblyConstraints.Count;
            var command=new InsertStandardPartCommand(Spec,Placement,hole:target,
                coaxialName:AssemblyConstraintsViewModel.RelationName(Db.Assemblies.AssemblyConstraintKind.Coaxial)+" "+(count+1),
                seatName:AssemblyConstraintsViewModel.RelationName(Db.Assemblies.AssemblyConstraintKind.PlanarMate)+" "+(count+2));
            await document.Session.ExecuteAsync(command);
            document.RevealResult();
            Status=string.Format(target is not null?L("StandardInsertedInHole","Inserted {0} in the hole and mated it there."):
                command.Shared?L("StandardInsertedShared","Inserted one more {0}: it is an instance of the part the document has already."):
                L("StandardInserted","Inserted {0}."),command.Name);
            if(target is not null)onHole=null;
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
        // 2026-12-09 (A5): a bolt, a nut or a washer also goes in a hole whose wall or rim is clicked; the rim says from which end.
        var hint=IsFastener?L("StandardPickHoleHint","In the main view click a face to place the part there, or a hole's wall or rim to put it in the hole (from that rim's end); Esc there cancels."):
            L("StandardPickHint","Click a face of the model in the main view to place the part there; Esc in the main view cancels.");
        IsPicking=true;Status=hint;ModelPick? pick;
        try{pick=await (IsFastener?document.PickModelFaceOrEdgeAsync(hint):document.PickModelAsync(TopologyKind.Face,hint));}
        finally{IsPicking=false;}
        if(pick?.WorldPoint is not {} point){if(Status==hint)Status=L("StandardHint","Choose a part and its size; it is inserted as a new part instance.");return;}
        onHole=null;
        PositionX=PickedFrames.Clicked(point.X,document.SnapToGrid,document.GridSpacingMm);
        PositionY=PickedFrames.Clicked(point.Y,document.SnapToGrid,document.GridSpacingMm);
        PositionZ=PickedFrames.Clicked(point.Z,document.SnapToGrid,document.GridSpacingMm);
        try
        {
            var geometry=await GeometryAsync(pick);
            // A rim is a round edge, or a fitted one (the rim of a bore extruded from a sketch circle), which has no picked geometry.
            bool rim=pick.Kind==TopologyKind.Edge&&geometry?.Kind is null or PickedGeometryKind.Axis;
            if((rim||geometry?.Kind==PickedGeometryKind.Axis&&pick.Kind==TopologyKind.Face)&&IsFastener&&document.GeometryKernel is IAssemblyHoleReader reader&&pick.LocalPoint is {} local)
            {
                // A round face or a rim: the part goes in the hole it belongs to, or the reason it cannot is said and the clicked point stays.
                var snapshot=document.Session.Snapshot;
                try
                {
                    var hole=await reader.ReadAssemblyHoleAsync(snapshot,pick.Path,pick.Body,pick.Index,pick.Fingerprint,local,document.Session.Assets,closing.Token);
                    if(document.Session.Snapshot.StateId!=snapshot.StateId)throw CadMessage.Failure("Ui.DocumentChangedWhilePickingDatum","The document changed while picking; reselect the datum.");
                    var frame=StandardPartCommands.PlacementIn(Commands.Assemblies.AssemblyComponentCommands.WorldOf(snapshot,pick.Path),hole);
                    // 2026-12-09: a clearance hole (close, normal or loose, ISO 273) or tap drill of a listed size gives the part that size.
                    string? fits=StandardParts.SizeForHole(hole.DiameterMm) is {} named&&Sizes.Contains(named)?named:null;
                    if(fits is not null)Size=fits;
                    Show(frame);
                    onHole=(new StandardPartHole(pick.Path,pick.Body,pick.Index,pick.Fingerprint,local),Fields);
                    Status=fits is not null?string.Format(System.Globalization.CultureInfo.CurrentCulture,
                        L("StandardPickedHoleSize","The part goes in the hole (⌀{0:0.###} mm, made for {1}) against the face round it; its size is set to {1}. Insert places it there and mates it to the hole."),hole.DiameterMm,fits):
                        string.Format(System.Globalization.CultureInfo.CurrentCulture,
                        L("StandardPickedHole","The part goes in the hole (⌀{0:0.###} mm) against the face round it; Insert places it there and mates it to the hole."),hole.DiameterMm);
                }
                catch(Exception e) when(e is not OperationCanceledException)
                {Status=string.Format(L("StandardHoleRefused","The part cannot go in this hole: {0} The position is the clicked point."),CadMessageText.Of(e));}
                return;
            }
            if(geometry?.Kind==PickedGeometryKind.Plane)
            {
                var instance=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(pick.Path)).WorldTransform;
                var worldNormal=instance.Rotation.Rotate(geometry.Direction.Normalized());
                var worldOrigin=instance.Apply(geometry.Point);
                var snapped=point;
                if(document.SnapToGrid&&document.GridSpacingMm>0)
                {
                    var plane=PickedFrames.OnPlane(worldOrigin,worldNormal);
                    var planeLocal=plane.Inverse().Apply(point);
                    snapped=plane.Apply(new(PickedFrames.Clicked(planeLocal.X,true,document.GridSpacingMm),PickedFrames.Clicked(planeLocal.Y,true,document.GridSpacingMm),0));
                }
                Show(PickedFrames.At(snapped,worldNormal),keepPosition:!document.SnapToGrid);
                Status=L("StandardPickedOnPlane","The part stands on the clicked face, its axis along the face's normal; Insert places it there.");
            }
            else Status=L("StandardPicked","The position is the clicked point; Insert places the part there.");
        }
        catch(OperationCanceledException){}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
    }
    /// <summary>The plane, axis or line of a picked face, in the coordinates of its part; null for a face that is none of them.</summary>
    private async Task<PickedGeometry?> GeometryAsync(ModelPick pick)
    {
        try{return await document.ResolveModelPickAsync(pick,closing.Token);}
        catch(CadValidationException){return null;}
    }
    /// <summary>Shows a picked frame in the boxes; the exact rotation is kept while the rounded degrees shown are not changed.</summary>
    private void Show(RigidTransform3d frame,bool keepPosition=false)
    {
        if(!keepPosition){PositionX=PickedFrames.Clicked(frame.Translation.X);PositionY=PickedFrames.Clicked(frame.Translation.Y);PositionZ=PickedFrames.Clicked(frame.Translation.Z);}
        var e=frame.Rotation.ToEulerDegrees();
        RotationX=PickedFrames.Shown(e.X);RotationY=PickedFrames.Shown(e.Y);RotationZ=PickedFrames.Shown(e.Z);pickedRotation=(frame.Rotation,(RotationX,RotationY,RotationZ));
    }
    /// <summary>Ends a pick still waiting in the main view (the window is closing).</summary>
    public void EndPick(){if(IsPicking)document.CancelModelPick();closing.Cancel();}
    [RelayCommand] private void Close()=>CloseRequested?.Invoke(this,EventArgs.Empty);
}
