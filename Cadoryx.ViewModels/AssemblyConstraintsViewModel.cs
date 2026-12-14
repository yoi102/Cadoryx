using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.History;
using Cadoryx.Commands.Assemblies;

namespace Cadoryx.ViewModels;

public partial class AssemblyConstraintsViewModel : ObservableObject, IDisposable
{
    private readonly CadDocumentViewModel document;
    [ObservableProperty] private AssemblyConstraintRow? selectedConstraint;
    [ObservableProperty] private AssemblyOccurrenceChoice? selectedReference;
    [ObservableProperty] private double distanceMm=10;
    [ObservableProperty] private double angleDegrees=90;
    [ObservableProperty] private double primaryX;
    [ObservableProperty] private double primaryY;
    [ObservableProperty] private double primaryZ;
    [ObservableProperty] private double secondaryX;
    [ObservableProperty] private double secondaryY;
    [ObservableProperty] private double secondaryZ;
    [ObservableProperty] private double primaryAxisX;
    [ObservableProperty] private double primaryAxisY;
    [ObservableProperty] private double primaryAxisZ=1;
    [ObservableProperty] private double secondaryAxisX;
    [ObservableProperty] private double secondaryAxisY;
    [ObservableProperty] private double secondaryAxisZ=1;
    [ObservableProperty] private bool canCreate;
    [ObservableProperty] private bool canEditSelected;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string status="";
    [ObservableProperty] private TopologyKind datumPickKind=TopologyKind.Face;
    [ObservableProperty] private AssemblyConstraintKind datumRelationKind=AssemblyConstraintKind.PlanarMate;
    [ObservableProperty] private string referenceDatumLabel="—";
    [ObservableProperty] private string movingDatumLabel="—";
    [ObservableProperty] private bool hasSolvePreview;
    /// <summary>Whether a mate waits for its clicks in the view.</summary>
    [ObservableProperty] private bool isMating;
    public string MateLabel=>Label("AssemblyMate","Mate: click two faces");
    public string MateHint=>Label("AssemblyMateHint","Click the face or edge that stays, then the one that moves. Two flat faces are laid on each other, two round ones share their axis; the assembly is solved at once.");
    public string MoreRelationsLabel=>Label("AssemblyMoreRelations","Other relations, step by step");
    [ObservableProperty] private string solvePreviewSummary="";
    private AssemblyDatumReference? referenceDatum,movingDatum;
    private DocumentStateId? solvePreviewState;
    private long solvePreviewGeneration;
    private CancellationTokenSource? solvePreviewCancellation;
    private AssemblySolveCommands.PreparedAssemblySolveCommand? preparedSolve;
    private bool disposed;
    public AssemblySolveReport? LastSolveReport {get;private set;}
    public void RefreshLanguage(){OnPropertyChanged(string.Empty);Options.RefreshLanguage();Refresh(this,EventArgs.Empty);}
    private bool pickingReference;
    public event EventHandler<TopologyKind?>? DatumPickRequested;
    public IReadOnlyList<TopologyKind> DatumKinds {get;}=[TopologyKind.Face,TopologyKind.Edge];
    public IReadOnlyList<AssemblyConstraintKind> DatumRelationKinds {get;}=[AssemblyConstraintKind.Coincident,
        AssemblyConstraintKind.Distance,AssemblyConstraintKind.ParallelAxes,AssemblyConstraintKind.Coaxial,
        AssemblyConstraintKind.AngleAxes,AssemblyConstraintKind.PlanarMate,AssemblyConstraintKind.Tangent];
    public ObservableCollection<AssemblyConstraintRow> Constraints {get;}=[];
    public ObservableCollection<AssemblyOccurrenceChoice> References {get;}=[];
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public string Title=>Label("AssemblyRelations","Assembly relations");
    public string ReferenceLabel=>Label("AssemblyReference","Reference instance");
    public string DistanceLabel=>Label("AssemblyDistance","Distance (mm)");
    public string FixLabel=>Label("AssemblyFix","Fix selected instance");
    public string CoincidentLabel=>Label("AssemblyCoincident","Make origins coincident");
    public string AddDistanceLabel=>Label("AssemblyAddDistance","Add origin distance");
    public string AdjustLabel=>Label("AssemblyAdjust","Adjust second instance");
    public string RetargetLabel=>Label("AssemblyRetarget","Retarget using selection");
    public string ToggleLabel=>Label("AssemblyToggle","Enable / disable");
    public string RemoveLabel=>Label("AssemblyRemove","Remove relation");
    public string ApplyDistanceLabel=>Label("AssemblyApplyDistance","Change distance target");
    public string PrimaryPointLabel=>Label("AssemblyPrimaryPoint","Reference local point (mm)");
    public string SecondaryPointLabel=>Label("AssemblySecondaryPoint","Moving local point (mm)");
    public string PrimaryAxisLabel=>Label("AssemblyPrimaryAxis","Reference local axis");
    public string SecondaryAxisLabel=>Label("AssemblySecondaryAxis","Moving local axis");
    public string ParallelLabel=>Label("AssemblyParallel","Add parallel axes");
    public string CoaxialLabel=>Label("AssemblyCoaxial","Add coaxial axes");
    public string ApplyAnchorsLabel=>Label("AssemblyApplyAnchors","Apply local points");
    public string ApplyAxesLabel=>Label("AssemblyApplyAxes","Apply local axes");
    public string AngleLabel=>Label("AssemblyAngle","Angle (degrees)");
    public string AddAngleLabel=>Label("AssemblyAddAngle","Add axis angle");
    public string AddPlaneLabel=>Label("AssemblyAddPlane","Add plane mate");
    public string ApplyAngleLabel=>Label("AssemblyApplyAngle","Change angle target");
    public string SolveAllLabel=>Label("AssemblySolveAll","Solve assembly relations");
    public string PreviewSolveLabel=>Label("AssemblyPreviewSolve","Preview assembly solve");
    public string ConfirmSolveLabel=>Label("AssemblyConfirmSolve","Confirm positions");
    public string CancelSolveLabel=>Label("AssemblyCancelSolve","Cancel preview");
    public string DatumSectionLabel=>Label("AssemblyDatumSection","BRep geometric datums");
    public string PickReferenceDatumLabel=>Label("AssemblyPickReferenceDatum","Pick reference face or edge");
    public string PickMovingDatumLabel=>Label("AssemblyPickMovingDatum","Pick moving face or edge");
    public string AddDatumRelationLabel=>Label("AssemblyAddDatumRelation","Add geometric relation");
    public string ReselectDatumRelationLabel=>Label("AssemblyReselectDatumRelation","Reselect selected relation datums");

    /// <summary>What can be changed on the selected mate (2026-12-09, A2): shown at the top of the Properties panel while a mate is selected.</summary>
    public AssemblyMateOptionsViewModel Options {get;}
    public AssemblyConstraintsViewModel(CadDocumentViewModel document)
    {
        this.document=document;Options=new(this,document);document.Selection.Changed+=Refresh;document.SceneChanged+=Refresh;
        document.Selection.Changed+=(_,_)=>Options.Dismiss();
        document.PropertyChanged+=OnDocumentProperty;Refresh(this,EventArgs.Empty);
    }
    private void OnDocumentProperty(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(CadDocumentViewModel.IsReadOnly) or nameof(CadDocumentViewModel.IsClosingRequested))Refresh(sender,EventArgs.Empty);
        // A tool, an editor or a sketch drawn in the view takes the view's clicks: a mate or a pick that waited for one is given up
        // (review of 2026-12-06: it stayed armed, and two clicks on faces much later added a relation and moved a part).
        // A close that asks about saving does not give it up: Cancel there keeps it (audit of 2026-12-14); a close that goes ahead stops it.
        if(e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or nameof(CadDocumentViewModel.IsViewportConstructing)
           or nameof(CadDocumentViewModel.IsReadOnly)
           &&(document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly))CancelPick();
        if(e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsReadOnly))Options.Load(SelectedConstraint);
    }
    private void Refresh(object? sender,EventArgs e)
    {
        var snapshot=document.Session.Snapshot;
        if((HasSolvePreview&&(solvePreviewState!=snapshot.StateId||solvePreviewGeneration!=document.Session.Generation))||
            document.IsClosingRequested||document.Session.IsClosing)CancelSolvePreview();
        if(referenceDatum is {} first&&!first.IsCurrent(snapshot,first.Path,first.DefinitionId))
        {referenceDatum=null;ReferenceDatumLabel="—";}
        if(movingDatum is {} second&&!second.IsCurrent(snapshot,second.Path,second.DefinitionId))
        {movingDatum=null;MovingDatumLabel="—";}
        var selectedId=SelectedConstraint?.Id;
        var referencePath=SelectedReference?.Path;
        Constraints.Clear();References.Clear();
        var occurrences=snapshot.EnumerateOccurrences().ToArray();
        var occurrenceMap=occurrences.ToDictionary(o=>o.Path);
        foreach(var constraint in snapshot.AssemblyConstraints.Values.OrderBy(c=>c.Name).ThenBy(c=>c.Id.Value))
        {
            var evaluation=constraint.Evaluate(snapshot,occurrenceMap);
            Constraints.Add(new(constraint.Id,constraint.Name,constraint.Kind,constraint.IsEnabled,
                evaluation.Status,evaluation.ErrorMm,evaluation.Explanation,evaluation.AngleErrorRad));
        }
        SelectedConstraint=Constraints.FirstOrDefault(c=>c.Id==selectedId);
        Options.Load(SelectedConstraint);
        var selectedPath=document.Selection.Occurrence;
        foreach(var occurrence in occurrences)
            if(selectedPath is null||!occurrence.Path.Equals(selectedPath))
                References.Add(new(occurrence.Name,occurrence.Path));
        SelectedReference=References.FirstOrDefault(r=>r.Path.Equals(referencePath))??References.FirstOrDefault();
        bool editable=!document.IsReadOnly&&!document.IsClosingRequested&&!document.Session.IsClosing;
        CanCreate=editable&&selectedPath is not null;
        CanEditSelected=editable&&SelectedConstraint is not null;
    }
    partial void OnSelectedConstraintChanged(AssemblyConstraintRow? value)
    {
        Options.Choose(value);
        CanEditSelected=value is not null&&!document.IsReadOnly&&!document.IsClosingRequested&&!document.Session.IsClosing;
        if(value is {} row&&document.Session.Snapshot.AssemblyConstraints.TryGetValue(row.Id,out var constraint))
        {
            if(constraint.Kind==AssemblyConstraintKind.Distance)DistanceMm=constraint.TargetDistanceMm;
            if(constraint.Kind==AssemblyConstraintKind.AngleAxes)AngleDegrees=constraint.TargetAngleRad*180/Math.PI;
            (PrimaryX,PrimaryY,PrimaryZ)=(constraint.PrimaryLocalPoint.X,constraint.PrimaryLocalPoint.Y,constraint.PrimaryLocalPoint.Z);
            (SecondaryX,SecondaryY,SecondaryZ)=(constraint.SecondaryLocalPoint.X,constraint.SecondaryLocalPoint.Y,constraint.SecondaryLocalPoint.Z);
            var axisA=constraint.PrimaryLocalAxis==Vector3d.Zero?Vector3d.UnitZ:constraint.PrimaryLocalAxis;
            var axisB=constraint.SecondaryLocalAxis==Vector3d.Zero?Vector3d.UnitZ:constraint.SecondaryLocalAxis;
            (PrimaryAxisX,PrimaryAxisY,PrimaryAxisZ)=(axisA.X,axisA.Y,axisA.Z);
            (SecondaryAxisX,SecondaryAxisY,SecondaryAxisZ)=(axisB.X,axisB.Y,axisB.Z);
        }
    }
    [RelayCommand] private async Task AddFixedAsync()
    {
        if(!CanCreate||IsBusy||document.Selection.Occurrence is not {} path)return;
        await ExecuteAsync(AssemblyConstraintCommands.AddFixed(AssemblyConstraintId.New(),
            Label("AssemblyFixedName","Fixed")+" "+(Constraints.Count+1),path));
    }
    // A pair relation needs a reference instance besides the selected one.
    private bool CanAddPair=>CanCreate&&!IsBusy&&SelectedReference is not null;
    private void NotifyPairCommands()
    {foreach(var command in new IRelayCommand[]{AddCoincidentCommand,AddDistanceCommand,AddParallelCommand,AddCoaxialCommand,AddAngleCommand,AddPlaneCommand})command.NotifyCanExecuteChanged();}
    partial void OnSelectedReferenceChanged(AssemblyOccurrenceChoice? value)=>NotifyPairCommands();
    partial void OnCanCreateChanged(bool value)=>NotifyPairCommands();
    partial void OnIsBusyChanged(bool value)=>NotifyPairCommands();
    [RelayCommand(CanExecute=nameof(CanAddPair))] private async Task AddCoincidentAsync()
    {
        if(!CanCreate||IsBusy||document.Selection.Occurrence is not {} path||SelectedReference is not {} reference)return;
        await ExecuteAsync(AssemblyConstraintCommands.AddPair(AssemblyConstraintId.New(),
            Label("AssemblyCoincidentName","Coincident")+" "+(Constraints.Count+1),AssemblyConstraintKind.Coincident,
            reference.Path,path,PrimaryPoint,SecondaryPoint,0));
    }
    [RelayCommand(CanExecute=nameof(CanAddPair))] private async Task AddDistanceAsync()
    {
        if(!CanCreate||IsBusy||document.Selection.Occurrence is not {} path||SelectedReference is not {} reference)return;
        await ExecuteAsync(AssemblyConstraintCommands.AddPair(AssemblyConstraintId.New(),
            Label("AssemblyDistanceName","Distance")+" "+(Constraints.Count+1),AssemblyConstraintKind.Distance,
            reference.Path,path,PrimaryPoint,SecondaryPoint,DistanceMm));
    }
    [RelayCommand(CanExecute=nameof(CanAddPair))] private Task AddParallelAsync()=>AddAxisAsync(AssemblyConstraintKind.ParallelAxes);
    [RelayCommand(CanExecute=nameof(CanAddPair))] private Task AddCoaxialAsync()=>AddAxisAsync(AssemblyConstraintKind.Coaxial);
    [RelayCommand(CanExecute=nameof(CanAddPair))] private Task AddAngleAsync()=>AddAxisAsync(AssemblyConstraintKind.AngleAxes);
    [RelayCommand(CanExecute=nameof(CanAddPair))] private Task AddPlaneAsync()=>AddAxisAsync(AssemblyConstraintKind.PlanarMate);
    private Task AddAxisAsync(AssemblyConstraintKind kind)
    {
        if(!CanCreate||IsBusy||document.Selection.Occurrence is not {} path||SelectedReference is not {} reference)
            return Task.CompletedTask;
        var name=kind switch
        {
            AssemblyConstraintKind.Coaxial=>Label("AssemblyCoaxialName","Coaxial"),
            AssemblyConstraintKind.ParallelAxes=>Label("AssemblyParallelName","Parallel"),
            AssemblyConstraintKind.AngleAxes=>Label("AssemblyAngleName","Angle"),
            _=>Label("AssemblyPlaneName","Plane")
        };
        return ExecuteAsync(AssemblyConstraintCommands.AddAxisPair(AssemblyConstraintId.New(),
            name+" "+(Constraints.Count+1),kind,reference.Path,path,PrimaryPoint,SecondaryPoint,
            PrimaryAxis,SecondaryAxis,kind==AssemblyConstraintKind.AngleAxes?AngleDegrees*Math.PI/180:0));
    }
    private Vector3d PrimaryPoint=>new(PrimaryX,PrimaryY,PrimaryZ);
    private Vector3d SecondaryPoint=>new(SecondaryX,SecondaryY,SecondaryZ);
    private Vector3d PrimaryAxis=>new(PrimaryAxisX,PrimaryAxisY,PrimaryAxisZ);
    private Vector3d SecondaryAxis=>new(SecondaryAxisX,SecondaryAxisY,SecondaryAxisZ);
    /// <summary>
    /// The names the user reads, in the user's language (2026-12-06: new relations were called "PlanarMate 3", their state
    /// "Satisfied", a picked face "PlaneFace · 3f2a…/7c1e… · #12", and the two step-by-step lists showed the raw values).
    /// </summary>
    public static string RelationName(AssemblyConstraintKind kind)=>kind switch
    {
        AssemblyConstraintKind.Fixed=>Label("AssemblyFixedName","Fixed"),AssemblyConstraintKind.Coincident=>Label("AssemblyCoincidentName","Coincident"),
        AssemblyConstraintKind.Distance=>Label("AssemblyDistanceName","Distance"),AssemblyConstraintKind.ParallelAxes=>Label("AssemblyParallelName","Parallel"),
        AssemblyConstraintKind.Coaxial=>Label("AssemblyCoaxialName","Coaxial"),AssemblyConstraintKind.AngleAxes=>Label("AssemblyAngleName","Angle"),
        AssemblyConstraintKind.PlanarMate=>Label("AssemblyPlaneName","Plane"),AssemblyConstraintKind.Tangent=>Label("AssemblyTangentName","Tangent"),
        _=>kind.ToString()
    };
    public static string StatusName(AssemblyConstraintStatus status)=>Label("AssemblyStatus"+status,status.ToString());
    public static string GeometryName(AssemblyDatumGeometry geometry)=>Label("AssemblyDatum"+geometry,geometry.ToString());
    private string DatumLabel(AssemblyDatumReference datum,OccurrencePath path,int index)=>
        GeometryName(datum.Geometry)+" · "+(document.Session.Snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(path))?.Name??"")+" · #"+index;
    public IReadOnlyList<LabeledChoice<TopologyKind>> DatumKindChoices=>[..DatumKinds.Select(k=>new LabeledChoice<TopologyKind>(k,k==TopologyKind.Face?Label("Face","Face"):Label("Edge","Edge")))];
    public IReadOnlyList<LabeledChoice<AssemblyConstraintKind>> DatumRelationChoices=>[..DatumRelationKinds.Select(k=>new LabeledChoice<AssemblyConstraintKind>(k,RelationName(k)))];
    /// <summary>
    /// A mate in one go (2026-12-06, user: "装配配合要六次按钮加两次点选"): after this the next two clicks in the view are the face or
    /// edge that stays and the one that moves; the relation is proposed from what was clicked (<see cref="ProposeRelation"/>),
    /// added, and the assembly is solved at once. Before, it took "Pick reference", a click, "Pick moving", a click, "Add
    /// geometric relation", "Preview assembly positions" and "Confirm positions". The relation and the solve are one edit: one
    /// Ctrl+Z takes both back. Esc in the view gives the mate up; a click that hits no usable face keeps it waiting.
    /// </summary>
    [RelayCommand] private void StartMate()
    {
        if(IsBusy||document.IsReadOnly||document.IsClosingRequested)return;
        // An editor holds the document: the main window says so and shows it (review of 2026-12-06: the ribbon's Mate went past it).
        if(document.RefuseEdit())return;
        // Insert component takes the view's clicks too: the mate ends it (2026-12-09).
        if(document.IsInsertingComponent)document.ComponentInsertion.Stop();
        if(document.IsViewportSketching)document.CancelViewportSketch();
        if(document.ModelingMode!=CadModelingMode.None)document.CancelModeling();
        if(document.Session.IsRolledBack){Status=Strings.HistoryEditRequiresEnd;return;}
        CancelSolvePreview();
        referenceDatum=null;movingDatum=null;ReferenceDatumLabel="—";MovingDatumLabel="—";
        IsMating=true;pickingReference=true;
        Tell(Label("AssemblyMatePickFirst","Mate: click the face that stays where it is."));
        RequestPick(TopologyKind.Face);
    }
    /// <summary>
    /// The relation two clicked datums are mated by: two flat faces lie on each other, two round ones (a hole and a pin, or their
    /// rims) share their axis, a flat or round face and a face that can touch it are tangent; anything else has its points
    /// brought together. The other relations (a distance, an angle, parallel axes) are added step by step, as before.
    /// </summary>
    internal static AssemblyConstraintKind ProposeRelation(AssemblyDatumGeometry reference,AssemblyDatumGeometry moving)=>(reference,moving) switch
    {
        (AssemblyDatumGeometry.PlaneFace,AssemblyDatumGeometry.PlaneFace)=>AssemblyConstraintKind.PlanarMate,
        (AssemblyDatumGeometry.CylinderFace or AssemblyDatumGeometry.CircleEdge,AssemblyDatumGeometry.CylinderFace or AssemblyDatumGeometry.CircleEdge)=>AssemblyConstraintKind.Coaxial,
        _ when AssemblyConstraint.ContactOf(reference,moving) is not null=>AssemblyConstraintKind.Tangent,
        _=>AssemblyConstraintKind.Coincident
    };
    private async Task MateAsync()
    {
        if(referenceDatum is not {} first||movingDatum is not {} second)return;
        DatumRelationKind=ProposeRelation(first.Geometry,second.Geometry);
        // The relation and the solve in one edit: a relation that cannot be added, or a solve that conflicts, changes nothing.
        var id=AssemblyConstraintId.New();
        var mate=AssemblySolveCommands.AddAndSolve(AssemblyConstraintCommands.AddDatumPair(id,
            RelationName(DatumRelationKind)+" "+(Constraints.Count+1),DatumRelationKind,first,second),Label("AssemblyMateStep","Mate"));
        await ExecuteAsync(mate);
        // The new mate is selected: its flip and distance are at the top of the Properties panel at once (2026-12-09, A2).
        if(Status==""&&Constraints.FirstOrDefault(c=>c.Id==id) is {} made){SelectedConstraint=made;Options.Show(made);}
        Tell(Status!=""?Status:mate.Report?.Explanation??"");
    }
    /// <summary>Selects a mate (from the model tree): its options show at the top of the Properties panel.</summary>
    public void SelectMate(AssemblyConstraintId? id)
    {
        SelectedConstraint=id is {} value?Constraints.FirstOrDefault(c=>c.Id==value):null;
        Options.Show(SelectedConstraint);
    }
    /// <summary>
    /// A change to a mate and the solve after it, as one step (2026-12-09): what the solve says, or why the change was refused, goes to
    /// the status bar. A change the assembly cannot meet changes nothing.
    /// </summary>
    internal async Task<bool> EditMateAsync(ICadDocumentCommand edit,string name)
    {
        var command=AssemblySolveCommands.AddAndSolve(edit,name);
        await ExecuteAsync(command);
        bool done=Status=="";
        Tell(done?command.Report?.Explanation??"":Status);
        return done;
    }
    [RelayCommand] private void PickReferenceDatum()
    {
        IsMating=false;pickingReference=true;Status=Label("AssemblyPickAnalyticDatum","Pick one analytic face or circular edge in the viewport.");
        RequestPick(DatumPickKind);
    }
    [RelayCommand] private void PickMovingDatum()
    {
        IsMating=false;pickingReference=false;Status=Label("AssemblyPickAnalyticDatum","Pick one analytic face or circular edge in the viewport.");
        RequestPick(DatumPickKind);
    }
    public async Task ReceiveDatumPickAsync(OccurrencePath path,BodyId body,int index,string fingerprint)
    {
        IsPickPending=false;
        // While a close asks about saving nothing is added; a click then gives the pick up.
        if(document.IsClosingRequested){CancelPick();return;}
        try
        {
            if(document.GeometryKernel is not IAssemblyDatumResolver resolver)
                throw CadMessage.Failure("Ui.AssemblyDatumKernelMissing","The active geometry kernel cannot resolve analytic assembly datums.");
            var snapshot=document.Session.Snapshot;
            var datum=await resolver.ResolveAssemblyDatumAsync(snapshot,path,body,index,fingerprint,
                document.Session.Assets);
            if(document.Session.Snapshot.StateId!=snapshot.StateId)
                throw CadMessage.Failure("Ui.DocumentChangedWhilePickingDatum","The document changed while picking; reselect the datum.");
            if(pickingReference)
            {referenceDatum=datum;ReferenceDatumLabel=DatumLabel(datum,path,index);}
            else
            {movingDatum=datum;MovingDatumLabel=DatumLabel(datum,path,index);}
            if(IsMating)
            {
                // The first click of a mate asks for the second by itself; the second adds the relation and solves.
                if(pickingReference)
                {
                    pickingReference=false;Tell(Label("AssemblyMatePickSecond","Now click the face of the part that moves."));
                    RequestPick(TopologyKind.Face);
                    return;
                }
                IsMating=false;await MateAsync();
                return;
            }
            Status=Label("AssemblyDatumPickedPickOther","Datum selected. Pick the other side, then create the relation.");
        }
        catch(Exception error)
        {
            // A face the mate cannot use (not flat, round or otherwise analytic): it keeps waiting and says why.
            if(IsMating){ReportDatumPickFailure(CadMessageText.Of(error));return;}
            Tell(CadMessageText.Of(error));document.Report(error);
        }
    }
    /// <summary>
    /// A click that hit nothing usable (beside the model, an edge where a face is wanted): a mate keeps waiting for its click and
    /// says why (2026-12-06: before, it was given up silently and the next click was taken as a step-by-step pick).
    /// </summary>
    public void ReportDatumPickFailure(string message)
    {
        if(!IsMating){Status=message;return;}
        Tell(message+" "+(pickingReference?Label("AssemblyMatePickFirst","Mate: click the face that stays where it is."):Label("AssemblyMatePickSecond","Now click the face of the part that moves.")));
        RequestPick(TopologyKind.Face);
    }
    /// <summary>Esc in the view: a mate or a pick that waits for a click is given up, and the view picks bodies again.</summary>
    public void CancelPick()
    {
        if(!IsMating&&!IsPickPending)return;
        bool mating=IsMating;IsMating=false;IsPickPending=false;
        DatumPickRequested?.Invoke(this,null);
        if(mating)Tell(Label("AssemblyMateCanceled","Mate given up."));
    }
    /// <summary>Whether a click in the view is waited for: by a mate, or by a step-by-step pick.</summary>
    public bool IsPickPending {get;private set;}
    private void RequestPick(TopologyKind kind){IsPickPending=true;DatumPickRequested?.Invoke(this,kind);}
    // What a mate says goes to the status bar as well (as a tool's status does), where it is seen while the view is clicked.
    private void Tell(string message){Status=message;if(message.Length>0)document.ToolStatus=message;}
    [RelayCommand] private async Task AddDatumRelationAsync()
    {
        if(IsBusy||referenceDatum is not {} first||movingDatum is not {} second)return;
        double target=DatumRelationKind switch
        {
            AssemblyConstraintKind.Distance=>DistanceMm,
            AssemblyConstraintKind.AngleAxes=>AngleDegrees*Math.PI/180,
            _=>0
        };
        await ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(AssemblyConstraintId.New(),
            RelationName(DatumRelationKind)+" "+(Constraints.Count+1),DatumRelationKind,first,second,target));
    }
    [RelayCommand] private async Task ReselectDatumRelationAsync()
    {
        if(IsBusy||SelectedConstraint is not {} selected||referenceDatum is not {} first||
           movingDatum is not {} second)return;
        await ExecuteAsync(AssemblyConstraintCommands.ReselectDatums(selected.Id,first,second));
    }
    [RelayCommand] private async Task AdjustAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.AdjustPair(row.Id));
    }
    [RelayCommand] private async Task ApplyDistanceAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.SetDistance(row.Id,DistanceMm));
    }
    [RelayCommand] private async Task ApplyAnchorsAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.SetAnchors(row.Id,PrimaryPoint,SecondaryPoint));
    }
    [RelayCommand] private async Task ApplyAxesAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.SetAxes(row.Id,PrimaryAxis,SecondaryAxis));
    }
    [RelayCommand] private async Task ApplyAngleAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.SetAngle(row.Id,AngleDegrees*Math.PI/180));
    }
    [RelayCommand] private async Task SolveAllAsync()
    {
        if(IsBusy||document.IsReadOnly||document.IsClosingRequested)return;
        var command=AssemblySolveCommands.Solve();
        await ExecuteAsync(command);
        if(command.Report is {} report)Status=report.Explanation;
    }
    [RelayCommand] private async Task PreviewSolveAsync()
    {
        if(disposed||IsBusy||document.IsReadOnly||document.IsClosingRequested||document.IsWorking||document.HasPreview)return;
        if(document.Session.IsRolledBack){Status=Strings.HistoryEditRequiresEnd;return;}
        CancelSolvePreview();
        using var capture=document.Session.Capture();var snapshot=capture.Snapshot;
        var generation=document.Session.Generation;
        using var cancel=new CancellationTokenSource();solvePreviewCancellation=cancel;IsBusy=true;
        try
        {
            var plan=await AssemblySolveCommands.PreparePreviewAsync(new(snapshot,generation,
                document.Session.Assets,document.GeometryKernel),cancel.Token);
            if(disposed||cancel.IsCancellationRequested||document.IsClosingRequested||document.Session.Snapshot.StateId!=snapshot.StateId||
                document.Session.Generation!=generation)
            {Status=Strings.AssemblySolvePreviewChanged;return;}
            var report=plan.Report;
            LastSolveReport=report;
            SolvePreviewSummary=string.Format(Label("AssemblySolvePreviewSummary",
                    "{0} Components: {1}; local free motions: {2}; redundant relations: {3}; unanchored groups: {4}."),
                report.Explanation,report.Components.Length,report.Components.Sum(c=>c.LocalFreedom),
                report.RedundantRelations.Length,report.UnanchoredRoots.Length);
            if(report.Components.Any(c=>c.RankUncertain))SolvePreviewSummary+=" "+
                string.Format(Strings.AssemblySolveRankUncertain,report.Components.Count(c=>c.RankUncertain));
            Status=SolvePreviewSummary;
            if(report.Status is AssemblySolveStatus.Conflict or AssemblySolveStatus.StaleOrUnsupported)return;
            document.SetAssemblyPreview(plan.Candidate);
            preparedSolve=plan;solvePreviewState=snapshot.StateId;solvePreviewGeneration=generation;HasSolvePreview=true;
        }
        catch(OperationCanceledException){Status=Strings.AssemblySolvePreviewCanceled;}
        catch(Exception error){Status=CadMessageText.Of(error);document.Report(error);}
        finally{if(ReferenceEquals(solvePreviewCancellation,cancel))solvePreviewCancellation=null;IsBusy=false;}
    }
    [RelayCommand] private async Task ConfirmSolveAsync()
    {
        if(disposed||IsBusy||document.IsReadOnly||document.IsClosingRequested||!HasSolvePreview||
            solvePreviewState!=document.Session.Snapshot.StateId||solvePreviewGeneration!=document.Session.Generation||
            preparedSolve is not {} prepared)
        {CancelSolvePreview();Status=Strings.AssemblySolvePreviewChanged;return;}
        CancelSolvePreview();
        await ExecuteAsync(prepared);
        if(Status=="")Status=prepared.Report.Explanation;
    }
    [RelayCommand] private void CancelSolvePreview()
    {
        solvePreviewCancellation?.Cancel();
        if(HasSolvePreview)document.SetAssemblyPreview(null);
        preparedSolve=null;solvePreviewState=null;HasSolvePreview=false;SolvePreviewSummary="";
    }
    [RelayCommand] private async Task RetargetAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row||document.Selection.Occurrence is not {} path)return;
        await ExecuteAsync(row.Kind==AssemblyConstraintKind.Fixed
            ?AssemblyConstraintCommands.Retarget(row.Id,path)
            :SelectedReference is {} reference
                ?AssemblyConstraintCommands.Retarget(row.Id,reference.Path,path)
                :throw CadMessage.Failure("Ui.SelectReferenceInstance","Select a reference instance."));
    }
    [RelayCommand] private async Task ToggleAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.SetEnabled(row.Id,!row.IsEnabled));
    }
    [RelayCommand] private async Task RemoveAsync()
    {
        if(!CanEditSelected||IsBusy||SelectedConstraint is not {} row)return;
        await ExecuteAsync(AssemblyConstraintCommands.Remove(row.Id));
    }
    private async Task ExecuteAsync(ICadDocumentCommand command)
    {
        try{IsBusy=true;await document.Session.ExecuteAsync(command);Status="";}
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
        finally{IsBusy=false;}
    }
    public void Dispose()
    {disposed=true;CancelSolvePreview();document.Selection.Changed-=Refresh;document.SceneChanged-=Refresh;document.PropertyChanged-=OnDocumentProperty;}
}

public sealed record AssemblyConstraintRow(AssemblyConstraintId Id,string Name,AssemblyConstraintKind Kind,bool IsEnabled,
    AssemblyConstraintStatus State,double ErrorMm,string Explanation,double AngleErrorRad)
{
    public string Display=>Name+" · "+AssemblyConstraintsViewModel.StatusName(State)+(State!=AssemblyConstraintStatus.Unsatisfied?"":
        Kind is AssemblyConstraintKind.ParallelAxes or AssemblyConstraintKind.Coaxial
            ?$" ({ErrorMm:G4} mm, {AngleErrorRad*180/Math.PI:G4}°)":$" ({ErrorMm:G4} mm)");
}
public sealed record AssemblyOccurrenceChoice(string Name,OccurrencePath Path);
/// <summary>A value of a list with the name the user reads.</summary>
public sealed record LabeledChoice<T>(T Value,string Label);
