using System.Collections.ObjectModel;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>Where a helix or spiral stands: a plane of the part (its frame's Z is the axis) or the part's origin.</summary>
public sealed record HelixPlaneChoice(string Key,string Label,RigidTransform3d Frame);
/// <summary>The profile of a spring: a round wire (no sketch), a region of a sketch, or the profile the spring kept from before.</summary>
public sealed record SpringProfileChoice(string Key,string Label,SketchProfileChoice? Sketch=null,SketchProfile? Kept=null,RigidTransform3d KeptPlacement=default);

/// <summary>
/// The helix (or flat spiral) and spring tools (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09). Their values are in the tool
/// form of the Properties panel as a box's are: the curve, how it is given (pitch and turns, height and turns, height and pitch), the radius,
/// start angle, taper and hand. The curve stands on the part's origin, a datum plane or a sketch's plane chosen by name, or turns about an
/// axis edge or winds on a round face clicked on the model in the main view, which then gives its radius. A spring sweeps a round wire of the
/// diameter typed, or a region of a sketch of the part, along it. Enter makes them; a helix or spring in the tree opens here again, also
/// while the history is rolled back.
/// </summary>
public partial class CadDocumentViewModel
{
    public bool IsHelixTool=>ToolKind is "Helix" or "Spring";
    public bool IsSpringTool=>ToolKind=="Spring";
    public IReadOnlyList<ExtrusionEndChoice> HelixShapes=>[new("Helix",Text("Helix","Helix")),new("Spiral",Text("HelixShapeSpiral","Flat spiral"))];
    public IReadOnlyList<ExtrusionEndChoice> HelixInputs=>
    [
        new(nameof(HelixInput.PitchAndRevolutions),Text("HelixPitchAndTurns","Pitch and turns")),
        new(nameof(HelixInput.HeightAndRevolutions),Text("HelixHeightAndTurns","Height and turns")),
        new(nameof(HelixInput.HeightAndPitch),Text("HelixHeightAndPitch","Height and pitch")),
    ];
    /// <summary>"Helix" or "Spiral".</summary>
    [ObservableProperty] private string helixShape="Helix";
    /// <summary>The name of a <see cref="HelixInput"/>: which two of pitch, turns and height are typed.</summary>
    [ObservableProperty] private string helixDefinedBy=nameof(HelixInput.PitchAndRevolutions);
    [ObservableProperty] private double helixRadius=10;
    [ObservableProperty] private double helixPitch=5;
    [ObservableProperty] private double helixTurns=5;
    [ObservableProperty] private double helixHeight=25;
    [ObservableProperty] private double helixStartAngle;
    [ObservableProperty] private double helixTaper;
    [ObservableProperty] private bool helixLeftHanded;
    [ObservableProperty] private double springWireDiameter=1;
    /// <summary>Where the curve stands, said in words: the plane chosen, or the axis or face clicked.</summary>
    [ObservableProperty] private string helixPlacementText=string.Empty;
    public ObservableCollection<HelixPlaneChoice> HelixPlanes {get;}=[];
    [ObservableProperty] private HelixPlaneChoice? selectedHelixPlane;
    public ObservableCollection<SpringProfileChoice> SpringProfiles {get;}=[];
    [ObservableProperty] private SpringProfileChoice? selectedSpringProfile;
    private bool loadingHelix;

    public bool IsSpiral=>HelixShape=="Spiral";
    public bool UsesHelixDefinedBy=>IsHelixTool&&!IsSpiral;
    public bool UsesHelixPitch=>IsHelixTool&&(IsSpiral||HelixDefinedBy!=nameof(HelixInput.HeightAndRevolutions));
    public bool UsesHelixTurns=>IsHelixTool&&(IsSpiral||HelixDefinedBy!=nameof(HelixInput.HeightAndPitch));
    public bool UsesHelixHeight=>IsHelixTool&&!IsSpiral&&HelixDefinedBy!=nameof(HelixInput.PitchAndRevolutions);
    public bool UsesHelixTaper=>IsHelixTool&&!IsSpiral;
    public bool UsesSpringWire=>IsSpringTool&&SelectedSpringProfile is not {Sketch:not null}&&SelectedSpringProfile is not {Kept:not null};

    private void NotifyHelixChanged()
    {
        foreach(var name in new[]{nameof(IsHelixTool),nameof(IsSpringTool),nameof(IsSpiral),nameof(UsesHelixDefinedBy),nameof(UsesHelixPitch),nameof(UsesHelixTurns),
            nameof(UsesHelixHeight),nameof(UsesHelixTaper),nameof(UsesSpringWire)})OnPropertyChanged(name);
    }
    partial void OnHelixShapeChanged(string value){NotifyHelixChanged();HelixChanged();}
    partial void OnHelixDefinedByChanged(string value){NotifyHelixChanged();HelixChanged();}
    partial void OnHelixRadiusChanged(double value)=>HelixChanged();
    partial void OnHelixPitchChanged(double value)=>HelixChanged();
    partial void OnHelixTurnsChanged(double value)=>HelixChanged();
    partial void OnHelixHeightChanged(double value)=>HelixChanged();
    partial void OnHelixStartAngleChanged(double value)=>HelixChanged();
    partial void OnHelixTaperChanged(double value)=>HelixChanged();
    partial void OnHelixLeftHandedChanged(bool value)=>HelixChanged();
    partial void OnSpringWireDiameterChanged(double value)=>HelixChanged();
    partial void OnSelectedSpringProfileChanged(SpringProfileChoice? value){OnPropertyChanged(nameof(UsesSpringWire));HelixChanged();}
    partial void OnSelectedHelixPlaneChanged(HelixPlaneChoice? value)
    {
        if(value is null||loadingHelix)return;
        SetPosition(value.Frame);HelixPlacementText=value.Label;HelixChanged();
    }
    private void HelixChanged(){if(!loadingHelix&&IsHelixTool)InvalidatePreview();}

    /// <summary>A new helix or spring: the part's origin, the default values, a round wire.</summary>
    private void ResetHelix()
    {
        loadingHelix=true;
        try
        {
            HelixShape="Helix";HelixDefinedBy=nameof(HelixInput.PitchAndRevolutions);HelixRadius=10;HelixPitch=5;HelixTurns=5;HelixHeight=25;HelixStartAngle=0;HelixTaper=0;
            HelixLeftHanded=false;SpringWireDiameter=1;RefreshHelixPlanes();RefreshSpringProfiles(null);
            SelectedHelixPlane=HelixPlanes.FirstOrDefault();SelectedSpringProfile=SpringProfiles.FirstOrDefault();
        }
        finally{loadingHelix=false;}
        if(IsHelixTool&&SelectedHelixPlane is {} origin){SetPosition(origin.Frame);HelixPlacementText=origin.Label;ToolStatus=Text("HelixToolHint","Type the values; choose a plane, or click an axis edge or a round face, to place the curve; then press Enter.");}
        NotifyHelixChanged();
    }
    private void RefreshHelixPlanes()
    {
        var key=SelectedHelixPlane?.Key;HelixPlanes.Clear();var snapshot=Session.Snapshot;
        HelixPlanes.Add(new("Origin",Text("HelixPartOrigin","Part origin (XY plane)"),RigidTransform3d.Identity));
        foreach(var plane in snapshot.Datums.Planes.Values.Where(p=>p.PartId==SelectedTargetPart&&!p.IsStale).OrderBy(p=>p.Name))HelixPlanes.Add(new("Plane:"+plane.Id,plane.Name,plane.Frame));
        foreach(var axis in snapshot.Datums.Axes.Values.Where(a=>a.PartId==SelectedTargetPart&&!a.IsStale).OrderBy(a=>a.Name))HelixPlanes.Add(new("Axis:"+axis.Id,axis.Name,axis.Frame));
        foreach(var sketch in snapshot.Sketches.Values.Where(s=>s.PartId==SelectedTargetPart).OrderBy(s=>s.Name))HelixPlanes.Add(new("Sketch:"+sketch.Id.Value,sketch.Name,sketch.Plane));
        if(key is not null&&HelixPlanes.FirstOrDefault(p=>p.Key==key) is {} kept){loadingHelix=true;try{SelectedHelixPlane=kept;}finally{loadingHelix=false;}}
    }
    private void RefreshSpringProfiles(SpringRecipe? editing)
    {
        SpringProfiles.Clear();SpringProfiles.Add(new("Wire",Text("SpringRoundWire","Round wire")));
        if(editing is {Profile:{} kept})SpringProfiles.Add(new("Kept",Text("SpringKeptProfile","The profile used before"),Kept:kept,KeptPlacement:editing.ProfilePlacement));
        foreach(var sketch in SketchProfiles)SpringProfiles.Add(new("Sketch:"+sketch.Label,sketch.Label,sketch));
    }

    /// <summary>The curve of the form, standing where <paramref name="placement"/> says.</summary>
    private HelixRecipe HelixFromForm(RigidTransform3d placement)
    {
        bool spiral=IsSpiral;
        var input=spiral?HelixInput.PitchAndRevolutions:Enum.TryParse<HelixInput>(HelixDefinedBy,out var parsed)?parsed:HelixInput.PitchAndRevolutions;
        double pitch=HelixPitch,turns=HelixTurns;
        if(input==HelixInput.HeightAndRevolutions){if(!(turns>0&&HelixHeight>0))throw new CadValidationException(Text("HelixValueInvalid","Enter positive values for the turns, the pitch and the height."));pitch=HelixHeight/turns;}
        else if(input==HelixInput.HeightAndPitch){if(!(pitch>0&&HelixHeight>0))throw new CadValidationException(Text("HelixValueInvalid","Enter positive values for the turns, the pitch and the height."));turns=HelixHeight/pitch;}
        return new HelixRecipe(placement,HelixRadius,pitch,turns)
        {
            Kind=spiral?Cadoryx.Db.Features.HelixKind.Spiral:Cadoryx.Db.Features.HelixKind.Helix,Input=input,StartAngleRadians=HelixStartAngle*Math.PI/180,
            TaperRadians=spiral?0:HelixTaper*Math.PI/180,LeftHanded=HelixLeftHanded
        };
    }
    /// <summary>The spring of the form: a round wire, the region of a sketch (taken as it is now) or the profile it kept.</summary>
    private SpringRecipe SpringFromForm(RigidTransform3d placement)
    {
        var helix=HelixFromForm(placement);
        if(SelectedSpringProfile is {Kept:{} kept} keptChoice)return new SpringRecipe(helix,0){Profile=kept,ProfilePlacement=keptChoice.KeptPlacement};
        if(SelectedSpringProfile is {Sketch:{} sketch})
        {
            var part=SelectedTargetPart??throw new CadValidationException(Strings.SelectTargetPart);
            var seed=(ExtrudeRecipe)sketch.Source.Resolve(Session.Snapshot,part,new ExtrudeRecipe(new([new(0,0),new(1,0),new(0,1)]),1,RigidTransform3d.Identity));
            return new SpringRecipe(helix,0){Profile=seed.Profile,ProfilePlacement=seed.Placement};
        }
        return new SpringRecipe(helix,SpringWireDiameter);
    }
    /// <summary>Puts a helix, or the helix and profile of a spring, into the form.</summary>
    private void LoadHelix(HelixRecipe helix,SpringRecipe? spring)
    {
        loadingHelix=true;
        try
        {
            HelixShape=helix.Kind==Cadoryx.Db.Features.HelixKind.Spiral?"Spiral":"Helix";HelixDefinedBy=helix.Input.ToString();HelixRadius=helix.Radius;HelixPitch=helix.Pitch;
            HelixTurns=helix.Revolutions;HelixHeight=helix.Height;HelixStartAngle=ShownDegrees(helix.StartAngleRadians);HelixTaper=ShownDegrees(helix.TaperRadians);HelixLeftHanded=helix.LeftHanded;
            RefreshHelixPlanes();RefreshSpringProfiles(spring);SelectedHelixPlane=null;
            if(spring is not null){SpringWireDiameter=spring.Profile is null?spring.WireDiameter:SpringWireDiameter;SelectedSpringProfile=SpringProfiles.FirstOrDefault(p=>p.Key==(spring.Profile is null?"Wire":"Kept"));}
        }
        finally{loadingHelix=false;}
        SetPosition(helix.Placement);HelixPlacementText=Text("HelixPlacedAxis","About the picked axis");NotifyHelixChanged();
    }

    /// <summary>Clicks a straight edge (the curve turns about it from its start) or a round edge (about its axis, with its radius) in the main view.</summary>
    [RelayCommand] private async Task PickHelixAxisAsync()
    {
        if(!IsHelixTool||IsReadOnly)return;
        try
        {
            var hint=Text("HelixPickAxisHint","Click a straight edge or a round edge: the curve turns about it.");
            var pick=await PickModelAsync(TopologyKind.Edge,hint);
            if(pick is null||IsDetached)return;
            var picked=await ResolveModelPickAsync(pick);
            if(picked.Kind==PickedGeometryKind.Plane)throw new CadValidationException(Text("HelixAxisNeedsEdge","Pick a straight or round edge."));
            PlaceHelix(pick,picked,picked.Kind==PickedGeometryKind.Axis?picked.Radius:null,Text("HelixPlacedAxis","About the picked axis"));
        }
        catch(Exception error){ToolStatus=CadMessageText.Of(error);}
    }
    /// <summary>Clicks a cylindrical face in the main view: the helix winds on it, about its axis and with its radius.</summary>
    [RelayCommand] private async Task PickHelixFaceAsync()
    {
        if(!IsHelixTool||IsReadOnly)return;
        try
        {
            var pick=await PickModelAsync(TopologyKind.Face,Text("HelixPickFaceHint","Click a cylindrical face: the helix winds on it, with its radius."));
            if(pick is null||IsDetached)return;
            var picked=await ResolveModelPickAsync(pick);
            if(picked.Kind!=PickedGeometryKind.Axis||picked.Radius is not {} radius)throw new CadValidationException(Text("HelixFaceNotCylinder","Pick a cylindrical face."));
            PlaceHelix(pick,picked,radius,string.Format(Text("HelixPlacedFace","On the round face of {0}"),Session.Snapshot.Bodies[pick.Body].Name));
        }
        catch(Exception error){ToolStatus=CadMessageText.Of(error);}
    }
    // The axis picked on a body of another part is brought into the part the curve is made in, through the instances of both.
    private void PlaceHelix(ModelPick pick,PickedGeometry picked,double? radius,string text)
    {
        var part=SelectedTargetPart??throw new CadValidationException(Strings.SelectTargetPart);
        Vector3d point=picked.Point,direction=picked.Direction.Normalized();
        if(Session.Snapshot.Bodies[pick.Body].PartId!=part)
        {
            var world=WorldOf(pick.Path);var target=Session.Snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.DefinitionId==part)?.WorldTransform??RigidTransform3d.Identity;
            var inverse=target.Inverse();point=inverse.Apply(world.Apply(point));direction=inverse.Rotation.Rotate(world.Rotation.Rotate(direction)).Normalized();
        }
        loadingHelix=true;
        try{SelectedHelixPlane=null;if(radius is {} r&&r>0)HelixRadius=r;}finally{loadingHelix=false;}
        SetPosition(DatumConstructions.AxisFrame(point,direction));HelixPlacementText=text;UseTypedValues();HelixChanged();
    }
}
