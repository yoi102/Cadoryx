using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// What can be changed on the selected mate, at the top of the Properties panel while the mate is selected (2026-12-09, A2 of the
/// comparison with other CAD): a mate laid two faces on each other and nothing more; its direction could not be flipped, and a
/// distance or an angle took another relation built step by step in a closed section. Right after the one-step mate the new mate
/// is selected, so this is there at once, by the faces just clicked; it is there again whenever the mate is selected in the model
/// tree. Flip turns the moving part over; a plane mate keeps a distance between its faces (negative: one face behind the other),
/// a distance relation its distance and an angle relation its angle. Enter in a box, or leaving it, applies; Esc shows the mate as
/// it is again; each change and the solve after it are one step, which Ctrl+Z takes back. What does not apply to the mate is not
/// shown.
/// </summary>
public partial class AssemblyMateOptionsViewModel(AssemblyConstraintsViewModel owner,CadDocumentViewModel document) : ObservableObject
{
    private AssemblyConstraintId? mate;
    private AssemblyConstraintKind kind;
    private double shownDistance,shownAngle;
    /// <summary>The mate the user last chose (a refresh that empties and refills the list does not change it).</summary>
    private AssemblyConstraintId? chosen;
    /// <summary>Something else was selected after the mate: the options step aside until a mate is chosen again.</summary>
    private bool dismissed;
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    /// <summary>A mate is selected and something of it can be changed here.</summary>
    [ObservableProperty] private bool isVisible;
    /// <summary>The mate's name, kind and state, e.g. "Plane 3 · Plane · satisfied".</summary>
    [ObservableProperty] private string title="";
    /// <summary>Which way the faces or axes point now, in words.</summary>
    [ObservableProperty] private string directionText="";
    [ObservableProperty] private bool canFlip;
    /// <summary>A plane mate (its distance between the faces) or a distance relation.</summary>
    [ObservableProperty] private bool showsDistance;
    [ObservableProperty] private bool showsAngle;
    [ObservableProperty] private double distanceMm;
    [ObservableProperty] private double angleDegrees;
    [ObservableProperty] private bool isBusy;
    public string FlipLabel=>Label("AssemblyMateFlip","Flip");
    public string FlipHint=>Label("AssemblyMateFlipHint","Turn the moving part over: flat faces then face the same way, axes point against each other (or back again).");
    public string DistanceLabel=>Label("AssemblyMateDistance","Distance (mm)");
    public string DistanceHint=>kind==AssemblyConstraintKind.PlanarMate?Label("AssemblyMateOffsetHint","How far the moving face stands off the face that stays, out along its normal; negative puts it behind."):
        Label("AssemblyMateDistanceHint","How far apart the two points are kept.");
    public string AngleLabel=>Label("AssemblyMateAngle","Angle (°)");
    public string KeysHint=>Label("AssemblyMateKeysHint","Enter applies and solves · Esc shows the mate as it is · Ctrl+Z takes it back");
    /// <summary>The mate whose options are shown, or null.</summary>
    public AssemblyConstraintId? Mate=>mate;

    /// <summary>A mate chosen by the user (the one-step mate just made, a mate row of the model tree): its options show.</summary>
    internal void Show(AssemblyConstraintRow? row){chosen=row?.Id;dismissed=false;Load(row);}
    /// <summary>The selected mate of the list changed: another mate than the last chosen one shows its options.</summary>
    internal void Choose(AssemblyConstraintRow? row)
    {
        if(row is not null&&row.Id!=chosen){chosen=row.Id;dismissed=false;}
        Load(row);
    }
    /// <summary>
    /// A body or an instance was selected: the options of the mate chosen before step aside (they stood above the new selection's
    /// properties until another mate was chosen); choosing the mate again shows them.
    /// </summary>
    internal void Dismiss(){dismissed=true;IsVisible=false;}
    /// <summary>Shows the options of <paramref name="row"/> (null hides them), as the document has it now.</summary>
    internal void Load(AssemblyConstraintRow? row)
    {
        var snapshot=document.Session.Snapshot;
        if(row is null||!snapshot.AssemblyConstraints.TryGetValue(row.Id,out var constraint)){Hide();return;}
        mate=row.Id;kind=constraint.Kind;
        Title=row.Name+" · "+AssemblyConstraintsViewModel.RelationName(constraint.Kind)+" · "+AssemblyConstraintsViewModel.StatusName(row.State);
        CanFlip=constraint.CanFlip;
        ShowsDistance=constraint.Kind is AssemblyConstraintKind.PlanarMate or AssemblyConstraintKind.Distance;
        ShowsAngle=constraint.Kind==AssemblyConstraintKind.AngleAxes;
        shownDistance=constraint.Kind==AssemblyConstraintKind.PlanarMate?constraint.OffsetMm:constraint.TargetDistanceMm;
        shownAngle=constraint.TargetAngleRad*180/Math.PI;
        DistanceMm=shownDistance;AngleDegrees=shownAngle;
        DirectionText=CanFlip?Direction(constraint,snapshot):"";
        IsVisible=!dismissed&&(CanFlip||ShowsDistance||ShowsAngle)&&!document.IsReadOnly&&document.ModelingMode==CadModelingMode.None;
        OnPropertyChanged(nameof(DistanceHint));
    }
    private void Hide(){mate=null;IsVisible=false;CanFlip=false;ShowsDistance=false;ShowsAngle=false;Title="";DirectionText="";}
    /// <summary>The words for the way a plane, coaxial or parallel mate points its faces or axes.</summary>
    private static string Direction(AssemblyConstraint constraint,DocumentSnapshot snapshot)
    {
        if(constraint.Kind==AssemblyConstraintKind.PlanarMate)
            return constraint.Alignment==AssemblyMateAlignment.Aligned?Label("AssemblyMateFacesAligned","The faces face the same way."):
                Label("AssemblyMateFacesOpposed","The faces face each other.");
        return constraint.Alignment switch
        {
            AssemblyMateAlignment.Aligned=>Label("AssemblyMateAxesAligned","The axes point the same way."),
            AssemblyMateAlignment.Opposed=>Label("AssemblyMateAxesOpposed","The axes point against each other."),
            _=>Label("AssemblyMateAxesEither","The axes keep the way they point now.")
        };
    }
    public void RefreshLanguage(){OnPropertyChanged(string.Empty);}

    /// <summary>Esc in a box: the boxes show the mate as it is again.</summary>
    public void Revert(){DistanceMm=shownDistance;AngleDegrees=shownAngle;}
    public bool HasDistanceChange=>ShowsDistance&&Math.Abs(DistanceMm-shownDistance)>1e-12;
    public bool HasAngleChange=>ShowsAngle&&Math.Abs(AngleDegrees-shownAngle)>1e-12;

    [RelayCommand] private Task FlipAsync()=>mate is {} id&&CanFlip?EditAsync(AssemblyConstraintCommands.Flip(id),Label("AssemblyFlipStep","Flip mate")):Task.CompletedTask;
    [RelayCommand] private Task ApplyDistanceAsync()
    {
        if(mate is not {} id||!HasDistanceChange)return Task.CompletedTask;
        return kind==AssemblyConstraintKind.PlanarMate?EditAsync(AssemblyConstraintCommands.SetOffset(id,DistanceMm),Label("AssemblyOffsetStep","Change mate offset")):
            EditAsync(AssemblyConstraintCommands.SetDistance(id,DistanceMm),Label("AssemblyApplyDistance","Change assembly distance"));
    }
    [RelayCommand] private Task ApplyAngleAsync()=>mate is {} id&&HasAngleChange?
        EditAsync(AssemblyConstraintCommands.SetAngle(id,AngleDegrees*Math.PI/180),Label("AssemblyApplyAngle","Change assembly datum angle")):Task.CompletedTask;

    /// <summary>The change and the solve as one step; a change the solve cannot meet changes nothing, and the boxes show the mate as it is.</summary>
    private async Task EditAsync(ICadDocumentCommand edit,string name)
    {
        if(IsBusy||document.IsReadOnly||document.IsClosingRequested)return;
        if(document.RefuseEdit())return;
        IsBusy=true;
        try{await owner.EditMateAsync(edit,name);}
        finally{IsBusy=false;Revert();}
    }
}
